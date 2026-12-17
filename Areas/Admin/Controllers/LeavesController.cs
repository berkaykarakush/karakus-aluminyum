using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Personel izinleri ve yıllık izin bakiyesi (İş Kanunu m.53). Hak, personel kartındaki işe başlama tarihinden hesaplanır.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/personel/izinler")]
public sealed class LeavesController : Controller
{
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public LeavesController(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    public sealed record Balance(Employee Employee, int Years, int Earned, decimal Used, decimal Remaining, decimal OtherDays);

    public static List<Balance> Balances(IEnumerable<Employee> employees, IEnumerable<EmployeeLeave> leaves, DateOnly today)
        => employees.Select(e =>
        {
            var own = leaves.Where(l => l.EmployeeId == e.Id).ToList();
            var earned = LeaveLabels.Earned(e.StartDate, today);
            var used = own.Where(l => l.Kind == LeaveLabels.Annual).Sum(l => l.Days);
            return new Balance(e, LeaveLabels.CompletedYears(e.StartDate, today), earned, used, earned - used,
                own.Where(l => l.Kind != LeaveLabels.Annual && l.StartDate.Year == today.Year).Sum(l => l.Days));
        }).ToList();

    [HttpGet("")]
    public async Task<IActionResult> Index(int? personel, int? yil)
    {
        var today = PrintDates.Today;
        var employees = await _db.Employees.AsNoTracking().Where(x => x.IsActive || x.Id == personel).OrderBy(x => x.Name).ToListAsync();
        var leaves = await _db.EmployeeLeaves.AsNoTracking().Include(x => x.Employee).ToListAsync();
        ViewBag.Balances = Balances(employees, leaves, today);
        var year = yil ?? today.Year;
        var list = leaves.Where(x => (personel is null || x.EmployeeId == personel) && (x.StartDate.Year == year || x.EndDate.Year == year))
            .OrderByDescending(x => x.StartDate).ToList();
        ViewBag.Employees = new SelectList(employees.Select(x => new { x.Id, x.Name }), "Id", "Name", personel);
        (ViewBag.Employee, ViewBag.Year, ViewBag.OnLeave) = (personel, year, leaves.Where(x => x.StartDate <= today && x.EndDate >= today).ToList());
        return View(list);
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EmployeeLeave input)
    {
        var error = Validate(input);
        if (error is null && !await _db.Employees.AnyAsync(x => x.Id == input.EmployeeId)) error = "Personel seçin.";
        if (error is null && await _db.EmployeeLeaves.AnyAsync(x => x.EmployeeId == input.EmployeeId && x.StartDate <= input.EndDate && x.EndDate >= input.StartDate))
            error = "Bu tarihlerde personelin başka bir izni var.";
        if (error is not null) { TempData["Notice"] = error; return RedirectToAction(nameof(Index), new { personel = input.EmployeeId }); }
        var leave = new EmployeeLeave { EmployeeId = input.EmployeeId, Kind = input.Kind, StartDate = input.StartDate, EndDate = input.EndDate,
            Days = input.Days > 0 ? input.Days : LeaveLabels.WorkDays(input.StartDate, input.EndDate), Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim() };
        _db.EmployeeLeaves.Add(leave);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "EmployeeLeave", leave.Id.ToString(), $"{leave.Kind} {leave.StartDate:dd.MM.yyyy}-{leave.EndDate:dd.MM.yyyy}");
        TempData["Notice"] = $"İzin kaydedildi: {leave.Days:0.#} iş günü.";
        return RedirectToAction(nameof(Index), new { personel = input.EmployeeId });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var leave = await _db.EmployeeLeaves.FirstOrDefaultAsync(x => x.Id == id);
        if (leave is null) return NotFound();
        _db.EmployeeLeaves.Remove(leave);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("delete", "EmployeeLeave", id.ToString(), leave.Kind);
        return RedirectToAction(nameof(Index), new { personel = leave.EmployeeId });
    }

    // İzin belgesi: personelin imzalayacağı yıllık izin formu (İş Kanunu yıllık izin yönetmeliği izin defteri yerine).
    [HttpGet("belge/{id:int}")]
    public async Task<IActionResult> Print(int id)
    {
        var leave = await _db.EmployeeLeaves.AsNoTracking().Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
        if (leave is null) return NotFound();
        var all = await _db.EmployeeLeaves.AsNoTracking().Where(x => x.EmployeeId == leave.EmployeeId).ToListAsync();
        ViewBag.Balance = Balances(new[] { leave.Employee! }, all, leave.StartDate).Single();
        ViewBag.Template = await DocumentViews.CurrentTemplateAsync(_db, KarakusAluminyum.Web.Models.Documents.DocumentKinds.Contract);
        return View(leave);
    }

    private static string? Validate(EmployeeLeave input)
    {
        if (!LeaveLabels.Kinds.Contains(input.Kind)) return "İzin türü seçin.";
        if (input.StartDate == default || input.EndDate == default) return "Başlangıç ve bitiş tarihi girin.";
        if (input.EndDate < input.StartDate) return "Bitiş tarihi başlangıçtan önce olamaz.";
        if (input.EndDate.DayNumber - input.StartDate.DayNumber > 365) return "Bir kayıt en fazla bir yıl olabilir.";
        if (input.Days < 0 || input.Days > 400) return "Gün sayısı geçersiz.";
        return null;
    }
}
