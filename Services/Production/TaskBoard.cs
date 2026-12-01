using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Production;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Services.Production;

public sealed record TaskPlan(DateOnly Start, DateOnly End, IReadOnlyCollection<int> EmployeeIds, IReadOnlyCollection<int> InstallerIds, bool SkipSundays, decimal Days);

public sealed record TaskTypeReportRow(string Name, int Total, int Done, int Open, int Late, decimal ManDays, decimal PlannedManDays, double? AvgActualDays, double? AvgPlannedDays, double? AvgDelayDays);
public sealed record TaskOrderReportRow(int OrderId, string OrderNumber, string Customer, string Title, int Total, int Done, int Late, decimal ManDays, decimal PlannedManDays, DateOnly? LastDone);
public sealed record TaskReport(DateOnly From, DateOnly To, IReadOnlyList<TaskTypeReportRow> Types, IReadOnlyList<TaskOrderReportRow> Orders, IReadOnlyList<ProjectTask> Late, IReadOnlyList<ProjectTask> Finished);

// İş panosu kuralları: kart taşıma, planın personel takvimine yazılması, sipariş için iş önerisi ve rapor.
public static class TaskBoard
{
    public const int MaxPlanDays = 62;

    // Kart başka sütuna veya aynı sütunda başka sıraya taşınır. Devam ediyor: başlangıç günü yazılır; Bitti: bitiş günü yazılır ve
    // gerçekleşmeyen ileri tarihli plan kayıtları takvimden silinir (adam-gün raporu şişmesin). Bitti'den geri alınınca bitiş günü silinir.
    // beforeId: kartın önüne bırakıldığı kart (filtreli panoda da doğru sıra); yoksa sütunun sonuna.
    public static async Task<int> MoveAsync(AppDbContext db, ProjectTask task, ProjectTaskStatus status, int? beforeId, DateOnly today)
    {
        var removed = 0;
        if (task.Status != status)
        {
            if (status is ProjectTaskStatus.InProgress or ProjectTaskStatus.Done) task.StartedOn ??= today;
            if (status == ProjectTaskStatus.Done)
            {
                task.DoneOn = today;
                var future = await db.WorkLogs.Where(x => x.ProjectTaskId == task.Id && x.Date > today).ToListAsync();
                db.WorkLogs.RemoveRange(future);
                removed = future.Count;
            }
            else task.DoneOn = null;
            if (status == ProjectTaskStatus.Todo) task.StartedOn = null;
            task.Status = status;
        }
        // Sütundaki kartlar yeniden numaralanır; kart istenen sıraya girer.
        var column = await db.ProjectTasks.Where(x => x.Status == status && x.Id != task.Id).OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
        var at = beforeId is int b ? column.FindIndex(x => x.Id == b) : -1;
        column.Insert(at < 0 ? column.Count : at, task);
        for (var i = 0; i < column.Count; i++) column[i].SortOrder = i;
        task.UpdatedUtc = DateTime.UtcNow;
        return removed;
    }

    public static async Task<int> NextSortAsync(AppDbContext db, ProjectTaskStatus status)
        => (await db.ProjectTasks.Where(x => x.Status == status).MaxAsync(x => (int?)x.SortOrder) ?? -1) + 1;

    public static IEnumerable<string> ValidatePlan(TaskPlan plan)
    {
        if (plan.End < plan.Start) yield return "Bitiş günü başlangıçtan önce olamaz.";
        else if (plan.End.DayNumber - plan.Start.DayNumber >= MaxPlanDays) yield return $"Tek seferde en fazla {MaxPlanDays} gün planlanabilir.";
        if (plan.EmployeeIds.Count == 0 && plan.InstallerIds.Count == 0) yield return "Plan için en az bir personel veya montaj ekibi seçin.";
        if (plan.Days is not (0.25m or 0.5m or 0.75m or 1m)) yield return "Günlük süre tam gün, yarım gün veya çeyrek gün olmalıdır.";
        if (plan.End >= plan.Start && Dates(plan).Count == 0) yield return "Seçilen aralıkta Pazar dışında gün yok.";
    }

    public static List<DateOnly> Dates(TaskPlan plan)
        => Enumerable.Range(0, Math.Max(0, plan.End.DayNumber - plan.Start.DayNumber + 1)).Select(plan.Start.AddDays)
            .Where(d => !plan.SkipSundays || d.DayOfWeek != DayOfWeek.Sunday).ToList();

    // Plan takvime yazılır: her gün × her personel/ekip için bir kayıt. Yeniden planlanınca bugünden sonraki eski plan silinir,
    // gerçekleşmiş (bugün ve öncesi) kayıtlar korunur; aynı gün aynı kişi için kayıt tekrar eklenmez. "Yapılacak" iş "Planlandı" olur.
    // İlk planda geçmiş günler de yazılır (sonradan girilen iş); daha önce planlanmış işte geçmişe yeni kayıt eklenmez.
    public static async Task<int> PlanAsync(AppDbContext db, ProjectTask task, TaskPlan plan, DateOnly today, string? user)
    {
        var replan = task.PlannedStart is not null;
        var old = await db.WorkLogs.Where(x => x.ProjectTaskId == task.Id && x.Date > today).ToListAsync();
        db.WorkLogs.RemoveRange(old);
        var kept = (await db.WorkLogs.AsNoTracking().Where(x => x.ProjectTaskId == task.Id && x.Date <= today).Select(x => new { x.EmployeeId, x.InstallerId, x.Date }).ToListAsync())
            .Select(x => (x.EmployeeId, x.InstallerId, x.Date)).ToHashSet();
        var teams = await db.Installers.AsNoTracking().Where(x => plan.InstallerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => Math.Max(1, x.TeamSize));
        var added = 0;
        foreach (var date in Dates(plan).Where(d => !replan || d >= today))
        {
            foreach (var employee in plan.EmployeeIds.Distinct())
                if (kept.Add(((int?)employee, (int?)null, date))) { db.WorkLogs.Add(Log(task, date, employee, null, 1, plan.Days, user)); added++; }
            foreach (var (team, people) in teams)
                if (kept.Add(((int?)null, (int?)team, date))) { db.WorkLogs.Add(Log(task, date, null, team, people, plan.Days, user)); added++; }
        }
        (task.PlannedStart, task.PlannedEnd) = (plan.Start, plan.End);
        if (task.Status == ProjectTaskStatus.Todo)
        {
            task.Status = ProjectTaskStatus.Planned;
            task.SortOrder = await NextSortAsync(db, ProjectTaskStatus.Planned);
        }
        task.UpdatedUtc = DateTime.UtcNow;
        return added;
    }

    private static WorkLog Log(ProjectTask task, DateOnly date, int? employee, int? team, int people, decimal days, string? user) => new()
    {
        Date = date, EmployeeId = employee, InstallerId = team, People = people, Days = days, ProductionOrderId = task.ProductionOrderId,
        ProjectTask = task, Activity = task.Activity, Note = task.Title.Length > 300 ? task.Title[..300] : task.Title, CreatedBy = user
    };

    // Siparişin çizimlerindeki ürünlere göre önerilen iş türleri (henüz eklenmemiş olanlar).
    public static async Task<List<TaskType>> SuggestionsAsync(AppDbContext db, ProductionOrder order)
    {
        var categories = order.DrawingListId is int listId
            ? await db.WindowDesigns.AsNoTracking().Where(x => x.DrawingListId == listId).Select(x => x.Category).Distinct().ToListAsync()
            : new List<string>();
        var existing = await db.ProjectTasks.AsNoTracking().Where(x => x.ProductionOrderId == order.Id && x.TaskTypeId != null).Select(x => x.TaskTypeId!.Value).ToListAsync();
        var types = await db.TaskTypes.AsNoTracking().Where(x => x.IsActive && !existing.Contains(x.Id)).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
        // Çizim yoksa (ürün bilinmiyorsa) tüm türler önerilir; kullanıcı işaretleyerek seçer.
        return categories.Count == 0 ? types : types.Where(t => t.SuggestedFor(categories)).ToList();
    }

    // Rapor: aralıkta takvim kaydı olan veya biten, ya da geciken işler. Adam-gün takvimden (bugüne kadar gerçekleşen / sonrası plan).
    public static async Task<TaskReport> ReportAsync(AppDbContext db, DateOnly from, DateOnly to, DateOnly today)
    {
        var logs = await db.WorkLogs.AsNoTracking().Where(x => x.ProjectTaskId != null && x.Date >= from && x.Date <= to)
            .Select(x => new { Task = x.ProjectTaskId!.Value, x.Date, x.Days, x.People }).ToListAsync();
        var logTasks = logs.Select(x => x.Task).Distinct().ToList();
        var tasks = await db.ProjectTasks.AsNoTracking().Include(x => x.TaskType).Include(x => x.ProductionOrder).ThenInclude(x => x!.Customer)
            .Where(x => logTasks.Contains(x.Id) || (x.DoneOn != null && x.DoneOn >= from && x.DoneOn <= to) || (x.Status != ProjectTaskStatus.Done && x.PlannedEnd != null && x.PlannedEnd < today))
            .ToListAsync();
        decimal Done(int id) => logs.Where(l => l.Task == id && l.Date <= today).Sum(l => l.Days * Math.Max(1, l.People));
        decimal Planned(int id) => logs.Where(l => l.Task == id && l.Date > today).Sum(l => l.Days * Math.Max(1, l.People));
        double? Avg(IEnumerable<int?> values) { var list = values.OfType<int>().ToList(); return list.Count == 0 ? null : list.Average(); }

        var types = tasks.GroupBy(t => t.TaskType?.Name ?? "Elle eklenen işler").Select(g => new TaskTypeReportRow(g.Key, g.Count(), g.Count(t => t.Status == ProjectTaskStatus.Done),
                g.Count(t => t.Status != ProjectTaskStatus.Done), g.Count(t => t.IsLate(today)), g.Sum(t => Done(t.Id)), g.Sum(t => Planned(t.Id)),
                Avg(g.Select(t => t.ActualDays)), Avg(g.Where(t => t.Status == ProjectTaskStatus.Done).Select(t => t.PlannedDays)), Avg(g.Select(t => t.DelayDays))))
            .OrderByDescending(x => x.ManDays).ThenBy(x => x.Name).ToList();
        var orders = tasks.GroupBy(t => t.ProductionOrderId).Select(g =>
            {
                var o = g.First().ProductionOrder!;
                return new TaskOrderReportRow(o.Id, o.OrderNumber, o.Customer?.Name ?? "", o.Title, g.Count(), g.Count(t => t.Status == ProjectTaskStatus.Done), g.Count(t => t.IsLate(today)),
                    g.Sum(t => Done(t.Id)), g.Sum(t => Planned(t.Id)), g.Max(t => t.DoneOn));
            }).OrderByDescending(x => x.ManDays).ThenBy(x => x.OrderNumber).ToList();
        return new TaskReport(from, to, types, orders,
            tasks.Where(t => t.IsLate(today)).OrderBy(t => t.PlannedEnd).ToList(),
            tasks.Where(t => t.DoneOn is DateOnly d && d >= from && d <= to).OrderByDescending(t => t.DoneOn).ToList());
    }
}
