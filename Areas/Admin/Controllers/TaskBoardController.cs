using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using KarakusAluminyum.Web.Services.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed record TaskCard(ProjectTask Task, IReadOnlyList<string> Crew, decimal ManDays, decimal PlannedManDays);
public sealed record TaskBoardFilter(int? Order, int? Type, string? Worker, bool AllDone);
public sealed record TaskBoardVm(IReadOnlyDictionary<ProjectTaskStatus, List<TaskCard>> Columns, TaskBoardFilter Filter, int HiddenDone, DateOnly Today);
public sealed record TaskMoveInput(int Id, ProjectTaskStatus Status, int? BeforeId);

// İş panosu (README: proje bazlı işler): Yapılacak · Planlandı · Devam ediyor · Bitti. Kart sürüklenerek taşınır;
// plan personel takvimine yazılır ve takvim raporlarına girer.
[Area("Admin"), Authorize(Roles = "Admin,Editor"), Route("yonetim/isler")]
public sealed class TaskBoardController : Controller
{
    private const int DoneDays = 30; // "Bitti" sütununda son 30 günde bitenler görünür
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public TaskBoardController(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    private static DateOnly Today => PrintDates.Today;

    [HttpGet("")]
    public async Task<IActionResult> Index(int? siparis, int? tur, string? kisi, bool tumu = false)
    {
        var filter = new TaskBoardFilter(siparis, tur, kisi, tumu);
        var (board, hidden) = await BoardAsync(filter);
        await LoadOptionsAsync();
        return View(new TaskBoardVm(board, filter, hidden, Today));
    }

    // Sipariş sayfasındaki pano da aynı veriyi kullanır.
    public static async Task<(Dictionary<ProjectTaskStatus, List<TaskCard>> Board, int HiddenDone)> BoardAsync(AppDbContext db, TaskBoardFilter filter, DateOnly today)
    {
        var query = db.ProjectTasks.AsNoTracking().Include(x => x.ProductionOrder).ThenInclude(x => x!.Customer).Include(x => x.TaskType)
            .Include(x => x.WorkLogs).ThenInclude(x => x.Employee).Include(x => x.WorkLogs).ThenInclude(x => x.Installer).AsSplitQuery().AsQueryable();
        if (filter.Order is int order) query = query.Where(x => x.ProductionOrderId == order);
        if (filter.Type is int type) query = query.Where(x => x.TaskTypeId == type);
        if (filter.Worker is { Length: > 1 } worker && int.TryParse(worker[1..], out var workerId))
            query = worker[0] == 't' ? query.Where(x => x.WorkLogs.Any(l => l.InstallerId == workerId)) : query.Where(x => x.WorkLogs.Any(l => l.EmployeeId == workerId));
        var tasks = await query.ToListAsync();
        var cutoff = today.AddDays(-DoneDays);
        var showAll = filter.AllDone || filter.Order is not null;
        var hidden = showAll ? 0 : tasks.Count(t => t.Status == ProjectTaskStatus.Done && t.DoneOn < cutoff);
        if (!showAll) tasks = tasks.Where(t => t.Status != ProjectTaskStatus.Done || t.DoneOn is null || t.DoneOn >= cutoff).ToList();
        var board = ProjectTaskLabels.Columns.ToDictionary(c => c, c => tasks.Where(t => t.Status == c)
            .OrderBy(t => c == ProjectTaskStatus.Done ? -(t.DoneOn?.DayNumber ?? 0) : t.SortOrder).ThenBy(t => t.SortOrder).ThenBy(t => t.Id)
            .Select(t => new TaskCard(t, t.WorkLogs.Select(l => l.InstallerId is not null ? l.Installer?.Name ?? "Ekip" : l.Employee?.Name ?? "Personel").Distinct().ToList(),
                t.WorkLogs.Where(l => l.Date <= today).Sum(WorkStats.ManDays), t.WorkLogs.Where(l => l.Date > today).Sum(WorkStats.ManDays)))
            .ToList());
        return (board, hidden);
    }

    private Task<(Dictionary<ProjectTaskStatus, List<TaskCard>> Board, int HiddenDone)> BoardAsync(TaskBoardFilter filter) => BoardAsync(_db, filter, Today);

    // Sürükle-bırak: kartın yeni sütunu ve sırası. Yanıt kartın güncel tarihlerini döner.
    [HttpPost("tasi"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Move([FromBody] TaskMoveInput input)
    {
        if (!Enum.IsDefined(input.Status)) return BadRequest(new { error = "Geçersiz sütun." });
        var task = await _db.ProjectTasks.FirstOrDefaultAsync(x => x.Id == input.Id);
        if (task is null) return NotFound(new { error = "İş bulunamadı." });
        var before = task.Status;
        var removed = await TaskBoard.MoveAsync(_db, task, input.Status, input.BeforeId, Today);
        await _db.SaveChangesAsync();
        if (before != task.Status) await _audit.RecordAsync("move", "ProjectTask", task.Id.ToString(), $"{task.Title}: {ProjectTaskLabels.Label(before)} → {ProjectTaskLabels.Label(task.Status)}");
        return Json(new
        {
            id = task.Id, status = (int)task.Status, startedOn = task.StartedOn?.ToString("dd.MM.yyyy"), doneOn = task.DoneOn?.ToString("dd.MM.yyyy"),
            message = removed > 0 ? $"İş bitti; takvimdeki {removed} ileri tarihli plan kaydı kaldırıldı." : null
        });
    }

    // Klavye / dokunmatik için: kartı bir sütun ileri veya geri alır (sürüklemeden).
    [HttpPost("adim/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Step(int id, int yon, string? geri)
    {
        var task = await _db.ProjectTasks.FirstOrDefaultAsync(x => x.Id == id);
        if (task is null) return NotFound();
        var next = (ProjectTaskStatus)Math.Clamp((int)task.Status + Math.Sign(yon), 0, (int)ProjectTaskStatus.Done);
        if (next != task.Status)
        {
            var removed = await TaskBoard.MoveAsync(_db, task, next, null, Today);
            await _db.SaveChangesAsync();
            TempData["Notice"] = $"{task.Title}: {ProjectTaskLabels.Label(next)}." + (removed > 0 ? $" Takvimdeki {removed} ileri tarihli plan kaydı kaldırıldı." : "");
        }
        return Back(geri);
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(int? siparis, string? geri)
    {
        await LoadOptionsAsync();
        return View("Editor", new ProjectTaskInputVm { ProductionOrderId = siparis ?? 0, Back = geri });
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ProjectTaskInputVm input)
    {
        var type = await ValidateAsync(input);
        if (!ModelState.IsValid) { await LoadOptionsAsync(); return View("Editor", input); }
        var task = new ProjectTask
        {
            ProductionOrderId = input.ProductionOrderId, TaskTypeId = type?.Id, Title = string.IsNullOrWhiteSpace(input.Title) ? type!.Name : input.Title.Trim(),
            Activity = type?.Activity ?? WorkActivities.Installation, Note = Clean(input.Note), CreatedBy = User.Identity?.Name,
            Status = ProjectTaskStatus.Todo, SortOrder = await TaskBoard.NextSortAsync(_db, ProjectTaskStatus.Todo)
        };
        _db.ProjectTasks.Add(task);
        var added = Plan(input) is { } plan ? await TaskBoard.PlanAsync(_db, task, plan, Today, User.Identity?.Name) : 0;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "ProjectTask", task.Id.ToString(), task.Title);
        TempData["Notice"] = $"\"{task.Title}\" eklendi." + (added > 0 ? $" Takvime {added} plan kaydı yazıldı." : "");
        return Back(input.Back);
    }

    // Sipariş sayfasından önerilen işler tek seferde eklenir.
    [HttpPost("oneriler/{orderId:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSuggested(int orderId, List<int>? types)
    {
        if (!await _db.ProductionOrders.AnyAsync(x => x.Id == orderId)) return NotFound();
        var ids = (types ?? new()).Distinct().ToList();
        var existing = await _db.ProjectTasks.Where(x => x.ProductionOrderId == orderId && x.TaskTypeId != null).Select(x => x.TaskTypeId!.Value).ToListAsync();
        var rows = await _db.TaskTypes.AsNoTracking().Where(x => ids.Contains(x.Id) && !existing.Contains(x.Id)).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
        var sort = await TaskBoard.NextSortAsync(_db, ProjectTaskStatus.Todo);
        foreach (var t in rows)
            _db.ProjectTasks.Add(new ProjectTask { ProductionOrderId = orderId, TaskTypeId = t.Id, Title = t.Name, Activity = t.Activity, SortOrder = sort++, CreatedBy = User.Identity?.Name });
        await _db.SaveChangesAsync();
        TempData["Notice"] = rows.Count == 0 ? "Eklenecek iş seçilmedi." : $"{rows.Count} iş eklendi.";
        return Redirect($"/yonetim/siparisler/detay/{orderId}#isler");
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, string? geri)
    {
        var task = await _db.ProjectTasks.AsNoTracking().Include(x => x.ProductionOrder).ThenInclude(x => x!.Customer)
            .Include(x => x.WorkLogs).ThenInclude(x => x.Employee).Include(x => x.WorkLogs).ThenInclude(x => x.Installer).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (task is null) return NotFound();
        await LoadOptionsAsync();
        ViewBag.Task = task;
        var future = task.WorkLogs.Where(x => x.Date > Today).ToList();
        return View("Editor", new ProjectTaskInputVm
        {
            Id = id, ProductionOrderId = task.ProductionOrderId, TaskTypeId = task.TaskTypeId, Title = task.Title, Status = task.Status, Note = task.Note, Back = geri,
            PlannedStart = task.PlannedStart, PlannedEnd = task.PlannedEnd,
            EmployeeIds = future.Where(x => x.EmployeeId != null).Select(x => x.EmployeeId!.Value).Distinct().ToList(),
            InstallerIds = future.Where(x => x.InstallerId != null).Select(x => x.InstallerId!.Value).Distinct().ToList(),
            Days = future.FirstOrDefault()?.Days ?? 1, ApplyPlan = false
        });
    }

    [HttpPost("{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ProjectTaskInputVm input)
    {
        var task = await _db.ProjectTasks.FirstOrDefaultAsync(x => x.Id == id);
        if (task is null) return NotFound();
        input.Id = id;
        var type = await ValidateAsync(input);
        if (!ModelState.IsValid)
        {
            await LoadOptionsAsync();
            ViewBag.Task = await _db.ProjectTasks.AsNoTracking().Include(x => x.ProductionOrder).Include(x => x.WorkLogs).ThenInclude(x => x.Employee).Include(x => x.WorkLogs).ThenInclude(x => x.Installer).AsSplitQuery().FirstAsync(x => x.Id == id);
            return View("Editor", input);
        }
        task.ProductionOrderId = input.ProductionOrderId;
        task.TaskTypeId = type?.Id;
        task.Title = string.IsNullOrWhiteSpace(input.Title) ? type!.Name : input.Title.Trim();
        if (type is not null) task.Activity = type.Activity;
        task.Note = Clean(input.Note);
        // Takvim kayıtları siparişle birlikte taşınır.
        await _db.WorkLogs.Where(x => x.ProjectTaskId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProductionOrderId, input.ProductionOrderId).SetProperty(x => x.Activity, task.Activity));
        var added = input.ApplyPlan && Plan(input) is { } plan ? await TaskBoard.PlanAsync(_db, task, plan, Today, User.Identity?.Name) : 0;
        var removed = Enum.IsDefined(input.Status) && input.Status != task.Status ? await TaskBoard.MoveAsync(_db, task, input.Status, null, Today) : 0;
        task.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "ProjectTask", id.ToString(), task.Title);
        TempData["Notice"] = "İş kaydedildi." + (added > 0 ? $" Takvime {added} plan kaydı yazıldı." : "") + (removed > 0 ? $" {removed} ileri tarihli plan kaydı kaldırıldı." : "");
        return Back(input.Back);
    }

    // İş silinince ileri tarihli plan kayıtları silinir; gerçekleşmiş çalışma takvimde siparişe bağlı kalır (işçilik maliyeti kaybolmaz).
    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? geri)
    {
        var task = await _db.ProjectTasks.FirstOrDefaultAsync(x => x.Id == id);
        if (task is null) return NotFound();
        var today = Today;
        await _db.WorkLogs.Where(x => x.ProjectTaskId == id && x.Date > today).ExecuteDeleteAsync();
        await _db.WorkLogs.Where(x => x.ProjectTaskId == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ProjectTaskId, (int?)null));
        _db.ProjectTasks.Remove(task);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("delete", "ProjectTask", id.ToString(), task.Title);
        TempData["Notice"] = $"\"{task.Title}\" silindi. Gerçekleşmiş çalışma kayıtları takvimde kaldı.";
        return Back(geri);
    }

    [HttpGet("rapor")]
    public async Task<IActionResult> Report(DateOnly? bas, DateOnly? bit)
    {
        var from = bas ?? new DateOnly(Today.Year, Today.Month, 1);
        var to = bit ?? from.AddMonths(1).AddDays(-1);
        if (to < from) (from, to) = (to, from);
        return View(await TaskBoard.ReportAsync(_db, from, to, Today));
    }

    // ---- İş türleri ----

    [HttpGet("turler")]
    public async Task<IActionResult> Types()
    {
        ViewBag.Counts = await _db.ProjectTasks.Where(x => x.TaskTypeId != null).GroupBy(x => x.TaskTypeId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(await _db.TaskTypes.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync());
    }

    [HttpPost("turler"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveType(int id, string? name, string? activity, List<string>? categories, decimal defaultDays = 1, int sortOrder = 0, bool isActive = false)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120) { TempData["Notice"] = "İş türü adı 1-120 karakter olmalıdır."; return RedirectToAction(nameof(Types)); }
        if (defaultDays is < 0.25m or > 60) { TempData["Notice"] = "Tahmini süre 0,25 ile 60 gün arasında olmalıdır."; return RedirectToAction(nameof(Types)); }
        var row = id == 0 ? new TaskType { IsActive = true } : await _db.TaskTypes.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        row.Name = name.Trim();
        row.Activity = WorkActivities.All.Contains(activity ?? "") ? activity! : WorkActivities.Installation;
        var cats = (categories ?? new()).Where(KarakusAluminyum.Web.Models.Drawing.ProductCategories.All.Contains).Distinct().ToList();
        row.Categories = cats.Count == 0 ? null : string.Join(',', cats);
        row.DefaultDays = defaultDays;
        row.SortOrder = id == 0 ? (await _db.TaskTypes.MaxAsync(x => (int?)x.SortOrder) ?? -1) + 1 : sortOrder;
        if (id != 0) row.IsActive = isActive;
        if (id == 0) _db.TaskTypes.Add(row);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync(id == 0 ? "create" : "update", "TaskType", row.Id.ToString(), row.Name);
        TempData["Notice"] = id == 0 ? $"\"{row.Name}\" iş türü eklendi." : "İş türü kaydedildi.";
        return RedirectToAction(nameof(Types));
    }

    private async Task<TaskType?> ValidateAsync(ProjectTaskInputVm input)
    {
        if (!await _db.ProductionOrders.AnyAsync(x => x.Id == input.ProductionOrderId)) ModelState.AddModelError(nameof(input.ProductionOrderId), "Sipariş (proje) seçin.");
        var type = input.TaskTypeId is int typeId ? await _db.TaskTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == typeId) : null;
        if (input.TaskTypeId is not null && type is null) ModelState.AddModelError(nameof(input.TaskTypeId), "İş türü bulunamadı.");
        if (type is null && string.IsNullOrWhiteSpace(input.Title)) ModelState.AddModelError(nameof(input.Title), "İş türü seçin veya iş adını elle yazın.");
        if (input.ApplyPlan && (input.PlannedStart is not null || input.PlannedEnd is not null || input.EmployeeIds.Count > 0 || input.InstallerIds.Count > 0))
        {
            if (input.PlannedStart is null) ModelState.AddModelError(nameof(input.PlannedStart), "Plan için başlangıç gününü seçin.");
            else
            {
                if (await _db.Employees.CountAsync(x => input.EmployeeIds.Contains(x.Id)) != input.EmployeeIds.Distinct().Count()) ModelState.AddModelError(nameof(input.EmployeeIds), "Personel bulunamadı.");
                if (await _db.Installers.CountAsync(x => input.InstallerIds.Contains(x.Id)) != input.InstallerIds.Distinct().Count()) ModelState.AddModelError(nameof(input.InstallerIds), "Montaj ekibi bulunamadı.");
                foreach (var error in TaskBoard.ValidatePlan(Plan(input)!)) ModelState.AddModelError(nameof(input.PlannedStart), error);
            }
        }
        return type;
    }

    // Başlangıç günü yazılmışsa plan vardır; bitiş boşsa tek gün.
    private static TaskPlan? Plan(ProjectTaskInputVm input)
        => input.PlannedStart is DateOnly start ? new TaskPlan(start, input.PlannedEnd ?? start, input.EmployeeIds.Distinct().ToList(), input.InstallerIds.Distinct().ToList(), input.SkipSundays, input.Days) : null;

    private IActionResult Back(string? back)
        => back is not null && back.StartsWith("/yonetim/", StringComparison.Ordinal) && !back.StartsWith("//") ? Redirect(back) : RedirectToAction(nameof(Index));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task LoadOptionsAsync()
    {
        ViewBag.Types = await _db.TaskTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
        ViewBag.Employees = await _db.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync();
        ViewBag.Teams = await _db.Installers.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.IsSubcontractor).ThenBy(x => x.Name).ToListAsync();
        var orders = await _db.ProductionOrders.AsNoTracking().Where(x => x.Status != OrderStatus.Cancelled).OrderBy(x => x.Status == OrderStatus.Delivered).ThenByDescending(x => x.Id).Take(400)
            .Select(x => new { x.Id, x.CustomerId, x.OrderNumber, Customer = x.Customer!.Name, x.Title }).ToListAsync();
        ViewBag.Orders = orders.Select(x => new OrderOption(x.Id, x.CustomerId, $"{x.OrderNumber} · {x.Customer} · {x.Title}")).ToList();
    }
}
