using System.Globalization;
using System.Text;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using KarakusAluminyum.Web.Services.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed record TaskOption(int Id, int OrderId, string Title, string Activity);

// Personel takvimi: kim hangi gün hangi işte; iş başına adam-gün metrikleri.
[Area("Admin"), Authorize(Roles = "Admin,Editor"), Route("yonetim/takvim")]
public sealed class WorkCalendarController : Controller
{
    private const int MaxRangeDays = 62;
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public WorkCalendarController(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    private static DateOnly Today => PrintDates.Today;

    [HttpGet("")]
    public async Task<IActionResult> Index(DateOnly? hafta)
    {
        var start = WorkStats.WeekStart(hafta ?? Today);
        var logs = await Logs().Where(x => x.Date >= start && x.Date < start.AddDays(7)).ToListAsync();
        var employeeIds = logs.Where(x => x.EmployeeId != null).Select(x => x.EmployeeId!.Value).ToHashSet();
        var teamIds = logs.Where(x => x.InstallerId != null).Select(x => x.InstallerId!.Value).ToHashSet();
        ViewBag.Employees = await _db.Employees.AsNoTracking().Where(x => x.IsActive || employeeIds.Contains(x.Id)).OrderBy(x => x.Name).ToListAsync();
        ViewBag.Teams = await _db.Installers.AsNoTracking().Where(x => x.IsActive || teamIds.Contains(x.Id)).OrderBy(x => x.IsSubcontractor).ThenBy(x => x.Name).ToListAsync();
        ViewBag.Start = start;
        ViewBag.Logs = logs;
        ViewBag.Overbooked = WorkStats.Overbooked(logs);
        ViewBag.Week = WorkStats.ByProject(logs, Today);
        return View();
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(int? personel, int? ekip, DateOnly? tarih, int? siparis, int? servis, DateOnly? hafta, [FromQuery(Name = "is")] int? taskId)
    {
        var input = new WorkLogInputVm { From = tarih ?? Today, ProductionOrderId = siparis, ServiceRequestId = servis, ProjectTaskId = taskId, ReturnWeek = hafta?.ToString("yyyy-MM-dd") };
        if (personel is int id) input.EmployeeIds.Add(id);
        if (ekip is int team) input.InstallerIds.Add(team);
        if (servis is not null) input.Activity = WorkActivities.Service;
        await LoadOptions();
        return View("Editor", input);
    }

    // Seçilen her personel ve tarih aralığındaki her gün için bir kayıt; aynısı varsa tekrar eklenmez.
    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(WorkLogInputVm input)
    {
        var to = input.To ?? input.From;
        if (input.EmployeeIds.Count == 0 && input.InstallerIds.Count == 0) ModelState.AddModelError(nameof(input.EmployeeIds), "En az bir personel veya montaj ekibi seçin.");
        else if (await _db.Employees.CountAsync(x => input.EmployeeIds.Contains(x.Id)) != input.EmployeeIds.Distinct().Count()) ModelState.AddModelError(nameof(input.EmployeeIds), "Personel bulunamadı.");
        var teams = await _db.Installers.AsNoTracking().Where(x => input.InstallerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        if (teams.Count != input.InstallerIds.Distinct().Count()) ModelState.AddModelError(nameof(input.InstallerIds), "Montaj ekibi bulunamadı.");
        if (to < input.From) ModelState.AddModelError(nameof(input.To), "Bitiş tarihi başlangıçtan önce olamaz.");
        else if (to.DayNumber - input.From.DayNumber >= MaxRangeDays) ModelState.AddModelError(nameof(input.To), $"Tek seferde en fazla {MaxRangeDays} gün girilebilir.");
        if (input.ProductionOrderId is not null && input.ServiceRequestId is not null) ModelState.AddModelError(string.Empty, "Kayıt ya siparişe ya servis talebine bağlanır.");
        // İş panosundaki işe bağlanan kayıt o işin siparişine yazılır.
        if (input.ProjectTaskId is int taskId)
        {
            var taskOrder = await _db.ProjectTasks.Where(x => x.Id == taskId).Select(x => (int?)x.ProductionOrderId).FirstOrDefaultAsync();
            if (taskOrder is null) ModelState.AddModelError(nameof(input.ProjectTaskId), "İş bulunamadı.");
            else if (input.ProductionOrderId is not null && input.ProductionOrderId != taskOrder) ModelState.AddModelError(nameof(input.ProjectTaskId), "Seçilen iş bu siparişe ait değil.");
            else input.ProductionOrderId = taskOrder;
        }
        if (input.ProductionOrderId is int orderId && !await _db.ProductionOrders.AnyAsync(x => x.Id == orderId)) ModelState.AddModelError(nameof(input.ProductionOrderId), "Sipariş bulunamadı.");
        if (input.ServiceRequestId is int serviceId && !await _db.ServiceRequests.AnyAsync(x => x.Id == serviceId)) ModelState.AddModelError(nameof(input.ServiceRequestId), "Servis talebi bulunamadı.");
        if (!WorkActivities.All.Contains(input.Activity)) ModelState.AddModelError(nameof(input.Activity), "Geçersiz faaliyet.");
        if (input.Days is not (0.25m or 0.5m or 0.75m or 1m)) ModelState.AddModelError(nameof(input.Days), "Süre tam gün, yarım gün veya çeyrek gün olmalıdır.");
        var dates = Enumerable.Range(0, Math.Max(0, to.DayNumber - input.From.DayNumber + 1)).Select(input.From.AddDays)
            .Where(d => !input.SkipSundays || d.DayOfWeek != DayOfWeek.Sunday).ToList();
        if (ModelState.IsValid && dates.Count == 0) ModelState.AddModelError(nameof(input.From), "Seçilen aralıkta Pazar dışında gün yok.");
        if (!ModelState.IsValid) { await LoadOptions(); return View("Editor", input); }

        var ids = input.EmployeeIds.Distinct().ToList();
        var teamIds = teams.Keys.ToList();
        var existing = (await _db.WorkLogs.AsNoTracking().Where(x => ((x.EmployeeId != null && ids.Contains(x.EmployeeId.Value)) || (x.InstallerId != null && teamIds.Contains(x.InstallerId.Value)))
                && x.Date >= input.From && x.Date <= to && x.ProductionOrderId == input.ProductionOrderId && x.ServiceRequestId == input.ServiceRequestId && x.ProjectTaskId == input.ProjectTaskId && x.Activity == input.Activity)
            .Select(x => new { x.EmployeeId, x.InstallerId, x.Date }).ToListAsync()).Select(x => (Worker: x.InstallerId is int t ? $"t{t}" : $"e{x.EmployeeId}", x.Date)).ToHashSet();
        var workers = ids.Select(id => (Key: $"e{id}", Employee: (int?)id, Team: (int?)null, People: 1))
            .Concat(teams.Values.Select(t => (Key: $"t{t.Id}", Employee: (int?)null, Team: (int?)t.Id, People: Math.Max(1, t.TeamSize)))).ToList();
        var added = 0;
        foreach (var worker in workers)
            foreach (var date in dates.Where(d => !existing.Contains((worker.Key, d))))
            {
                _db.WorkLogs.Add(new WorkLog { EmployeeId = worker.Employee, InstallerId = worker.Team, People = worker.People, Date = date, ProductionOrderId = input.ProductionOrderId, ServiceRequestId = input.ServiceRequestId, ProjectTaskId = input.ProjectTaskId, Activity = input.Activity, Days = input.Days, Note = input.Note?.Trim(), CreatedBy = User.Identity?.Name });
                added++;
            }
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "WorkLog", "batch", $"{added} kayıt");
        TempData["Notice"] = $"{added} çalışma kaydı eklendi." + (added < workers.Count * dates.Count ? $" {workers.Count * dates.Count - added} kayıt zaten vardı." : "");
        return RedirectToAction(nameof(Index), new { hafta = WorkStats.WeekStart(input.From).ToString("yyyy-MM-dd") });
    }

    // Tek kaydın tarihi, faaliyeti, süresi ve notu değişir; kişi veya iş değişecekse kayıt silinip yeniden girilir.
    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var log = await _db.WorkLogs.AsNoTracking().Include(x => x.Employee).Include(x => x.Installer).Include(x => x.ProductionOrder).Include(x => x.ServiceRequest).Include(x => x.ProjectTask).FirstOrDefaultAsync(x => x.Id == id);
        return log is null ? NotFound() : View(log);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, DateOnly date, string activity, decimal days, string? note)
    {
        var log = await _db.WorkLogs.Include(x => x.Employee).Include(x => x.Installer).Include(x => x.ProductionOrder).Include(x => x.ServiceRequest).Include(x => x.ProjectTask).FirstOrDefaultAsync(x => x.Id == id);
        if (log is null) return NotFound();
        if (!WorkActivities.All.Contains(activity)) ModelState.AddModelError(string.Empty, "Geçersiz faaliyet.");
        if (days is not (0.25m or 0.5m or 0.75m or 1m)) ModelState.AddModelError(string.Empty, "Süre tam gün, yarım gün veya çeyrek gün olmalıdır.");
        if ((note?.Trim().Length ?? 0) > 300) ModelState.AddModelError(string.Empty, "Not en fazla 300 karakter olabilir.");
        (log.Date, log.Activity, log.Days, log.Note) = (date, activity, days, note?.Trim());
        if (!ModelState.IsValid) return View(log);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "WorkLog", id.ToString(), $"{log.Date:yyyy-MM-dd}");
        TempData["Notice"] = "Çalışma kaydı güncellendi.";
        return RedirectToAction(nameof(Index), new { hafta = WorkStats.WeekStart(log.Date).ToString("yyyy-MM-dd") });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var log = await _db.WorkLogs.Include(x => x.Employee).Include(x => x.Installer).FirstOrDefaultAsync(x => x.Id == id);
        if (log is null) return NotFound();
        await this.TrashAsync(log, "Takvim kaydı", $"{log.Installer?.Name ?? log.Employee?.Name} · {log.Date:dd.MM.yyyy} · {WorkActivities.Label(log.Activity)}", $"/yonetim/takvim?hafta={WorkStats.WeekStart(log.Date):yyyy-MM-dd}");
        TempData["Notice"] = "Çalışma kaydı çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index), new { hafta = WorkStats.WeekStart(log.Date).ToString("yyyy-MM-dd") });
    }

    // Metrikler: tarih aralığında iş ve personel bazında adam-gün. Varsayılan bu ay.
    [HttpGet("rapor")]
    public async Task<IActionResult> Report(DateOnly? bas, DateOnly? bit, int? siparis, bool csv = false)
    {
        var from = bas ?? new DateOnly(Today.Year, Today.Month, 1);
        var to = bit ?? from.AddMonths(1).AddDays(-1);
        if (to < from) (from, to) = (to, from);
        var query = Logs().Where(x => x.Date >= from && x.Date <= to);
        if (siparis is int orderId) query = query.Where(x => x.ProductionOrderId == orderId);
        var logs = await query.ToListAsync();
        var projects = WorkStats.ByProject(logs, Today);
        var employees = WorkStats.ByEmployee(logs, Today);
        // İşçilik maliyeti maaş bilgisinden gelir; yalnızca yönetici ve muhasebeci görür.
        var showCost = User.IsInRole("Admin") || User.IsInRole("Accountant");
        if (showCost) (projects, employees) = (WorkStats.WithCost(projects, logs, Today), WorkStats.WithCost(employees, logs, Today));
        if (csv) return Csv(projects, employees, from, to, showCost);
        ViewBag.ShowCost = showCost;
        (ViewBag.From, ViewBag.To, ViewBag.Order) = (from, to, siparis);
        ViewBag.Employees = employees;
        ViewBag.Overbooked = WorkStats.Overbooked(logs).Count;
        return View(projects);
    }

    private FileContentResult Csv(List<WorkProjectRow> projects, List<WorkEmployeeRow> employees, DateOnly from, DateOnly to, bool showCost)
    {
        var culture = TurkishNumbers.Culture;
        string N(decimal v) => v.ToString("0.##", culture);
        string Cell(string v) => v.Contains(';') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var text = new StringBuilder();
        var cost = showCost ? ";İşçilik maliyeti (TL)" : "";
        text.Append("İş;Adam-gün (gerçekleşen);Adam-gün (planlanan);Kişi;Çalışılan gün;İlk gün;Son gün" + cost + "\r\n");
        foreach (var p in projects)
            text.Append(string.Join(';', Cell(p.Label), N(p.ManDays), N(p.PlannedManDays), p.People, p.WorkDays, p.First?.ToString("dd.MM.yyyy") ?? "", p.Last?.ToString("dd.MM.yyyy") ?? "") + (showCost ? ";" + p.LaborCost.ToString("0.00", culture) : "")).Append("\r\n");
        text.Append("\r\nPersonel / ekip;Adam-gün (gerçekleşen);Adam-gün (planlanan);İş sayısı;Çalışılan gün" + cost + "\r\n");
        foreach (var e in employees)
            text.Append(string.Join(';', Cell(e.Name), N(e.ManDays), N(e.PlannedManDays), e.Projects, e.WorkDays) + (showCost ? ";" + e.LaborCost.ToString("0.00", culture) : "")).Append("\r\n");
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray(); // Excel Türkçe karakterleri doğru açsın
        return File(bytes, "text/csv", $"adam-gun-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv");
    }

    private IQueryable<WorkLog> Logs() => _db.WorkLogs.AsNoTracking().Include(x => x.Employee).Include(x => x.Installer).Include(x => x.ProductionOrder).Include(x => x.ServiceRequest).Include(x => x.ProjectTask);

    private async Task LoadOptions()
    {
        ViewBag.Employees = await _db.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync();
        ViewBag.Teams = await _db.Installers.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.IsSubcontractor).ThenBy(x => x.Name).ToListAsync();
        // Açık siparişler önce; teslim edilenler montaj sonrası işler ve servis için listede kalır.
        var orders = await _db.ProductionOrders.AsNoTracking().Where(x => x.Status != OrderStatus.Cancelled).OrderBy(x => x.Status == OrderStatus.Delivered).ThenByDescending(x => x.Id).Take(400)
            .Select(x => new { x.Id, x.CustomerId, x.OrderNumber, Customer = x.Customer!.Name, x.Title }).ToListAsync();
        ViewBag.Orders = orders.Select(x => new OrderOption(x.Id, x.CustomerId, $"{x.OrderNumber} · {x.Customer} · {x.Title}")).ToList();
        var services = await _db.ServiceRequests.AsNoTracking().Where(x => x.Status == ServiceStatus.Open || x.Status == ServiceStatus.Scheduled).OrderByDescending(x => x.Id).Take(200)
            .Select(x => new { x.Id, x.CustomerId, x.Number, Customer = x.Customer!.Name, x.Category }).ToListAsync();
        ViewBag.Services = services.Select(x => new OrderOption(x.Id, x.CustomerId, $"{x.Number} · {x.Customer} · {x.Category}")).ToList();
        // Bitmemiş işler; editörde seçilen siparişe göre süzülür.
        ViewBag.Tasks = await _db.ProjectTasks.AsNoTracking().Where(x => x.Status != ProjectTaskStatus.Done).OrderBy(x => x.ProductionOrderId).ThenBy(x => x.Title)
            .Select(x => new TaskOption(x.Id, x.ProductionOrderId, x.Title, x.Activity)).ToListAsync();
    }
}
