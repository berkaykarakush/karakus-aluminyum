using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Demirbaş ve araçlar: muayene, sigorta, kasko ve bakım tarihleri; bakım/onarım geçmişi ve masrafları.
[Area("Admin"), Authorize(Roles = "Admin,Editor,Accountant"), Route("yonetim/demirbaslar")]
public sealed class AssetsController : Controller
{
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public AssetsController(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    // Panel menüsü ve bildirim zili: muayenesi, sigortası, kaskosu veya bakımı 30 gün içinde dolan ya da geçmiş kayıtlar.
    public static async Task<int> AttentionCountAsync(AppDbContext db, DateOnly today)
    {
        var limit = today.AddDays(AssetLabels.WarnDays);
        return await db.Assets.CountAsync(x => x.IsActive && ((x.InspectionDue != null && x.InspectionDue <= limit) || (x.InsuranceDue != null && x.InsuranceDue <= limit)
            || (x.CascoDue != null && x.CascoDue <= limit) || (x.ServiceDue != null && x.ServiceDue <= limit)));
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tur, bool pasif = false, bool uyari = false)
    {
        var query = _db.Assets.AsNoTracking().Include(x => x.Employee).Include(x => x.Logs).AsQueryable();
        if (!pasif) query = query.Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(tur)) query = query.Where(x => x.Kind == tur);
        var today = PrintDates.Today;
        var rows = await query.OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync();
        if (uyari) rows = rows.Where(x => AssetLabels.NeedsAttention(x, today)).ToList();
        (ViewBag.Kind, ViewBag.Passive, ViewBag.Warn) = (tur, pasif, uyari);
        return View(rows);
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create()
    {
        await LoadOptions();
        return View("Edit", new Asset());
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Asset input)
    {
        input.Id = 0;
        Validate(input);
        if (!ModelState.IsValid) { await LoadOptions(); return View("Edit", input); }
        input.CreatedUtc = DateTime.UtcNow;
        input.Logs = new();
        _db.Assets.Add(input);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "Asset", input.Id.ToString(), input.Name);
        return RedirectToAction(nameof(Details), new { id = input.Id });
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var row = await _db.Assets.AsNoTracking().Include(x => x.Employee).Include(x => x.Logs).FirstOrDefaultAsync(x => x.Id == id);
        return row is null ? NotFound() : View(row);
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        await LoadOptions();
        return View(row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Asset input)
    {
        var row = await _db.Assets.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        input.Id = id;
        Validate(input);
        if (!ModelState.IsValid) { await LoadOptions(); return View(input); }
        (row.Name, row.Kind, row.Code, row.BrandModel, row.SerialNo, row.PurchaseDate, row.PurchaseCost, row.EmployeeId, row.Location) =
            (input.Name.Trim(), input.Kind, Clean(input.Code), Clean(input.BrandModel), Clean(input.SerialNo), input.PurchaseDate, input.PurchaseCost, input.EmployeeId, Clean(input.Location));
        (row.InspectionDue, row.InsuranceDue, row.CascoDue, row.ServiceDue, row.Km, row.Notes, row.IsActive) =
            (input.InspectionDue, input.InsuranceDue, input.CascoDue, input.ServiceDue, input.Km, Clean(input.Notes), input.IsActive);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "Asset", id.ToString(), row.Name);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Assets.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        _db.Assets.Remove(row);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("delete", "Asset", id.ToString(), row.Name);
        TempData["Notice"] = $"{row.Name} silindi.";
        return RedirectToAction(nameof(Index));
    }

    // Bakım, onarım, muayene veya sigorta kaydı. "Sonraki tarih" girilirse ilgili takip tarihi güncellenir; km girilirse aracın km'si.
    [HttpPost("kayit/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddLog(int id, AssetLog input)
    {
        var asset = await _db.Assets.FirstOrDefaultAsync(x => x.Id == id);
        if (asset is null) return NotFound();
        if (string.IsNullOrWhiteSpace(input.Description) || !AssetLabels.LogKinds.Contains(input.Kind) || input.Cost < 0)
        {
            TempData["Notice"] = "Tür ve açıklama girin; masraf eksi olamaz.";
            return RedirectToAction(nameof(Details), new { id });
        }
        var log = new AssetLog { AssetId = id, Date = input.Date == default ? PrintDates.Today : input.Date, Kind = input.Kind, Description = input.Description.Trim(), Cost = input.Cost, Km = input.Km, NextDue = input.NextDue, CreatedBy = User.Identity?.Name };
        _db.AssetLogs.Add(log);
        if (input.NextDue is DateOnly next)
        {
            switch (input.Kind)
            {
                case "Muayene": asset.InspectionDue = next; break;
                case "Trafik sigortası": asset.InsuranceDue = next; break;
                case "Kasko": asset.CascoDue = next; break;
                case "Bakım" or "Onarım" or "Lastik": asset.ServiceDue = next; break;
            }
        }
        if (input.Km is int km && km > (asset.Km ?? 0)) asset.Km = km;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "AssetLog", log.Id.ToString(), $"{asset.Name}: {log.Kind}");
        TempData["Notice"] = "Kayıt eklendi.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("kayit-sil/{logId:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteLog(int logId)
    {
        var log = await _db.AssetLogs.FirstOrDefaultAsync(x => x.Id == logId);
        if (log is null) return NotFound();
        _db.AssetLogs.Remove(log);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("delete", "AssetLog", logId.ToString(), log.Description);
        return RedirectToAction(nameof(Details), new { id = log.AssetId });
    }

    private void Validate(Asset input)
    {
        if (!AssetLabels.Kinds.Contains(input.Kind)) ModelState.AddModelError(nameof(input.Kind), "Tür seçin.");
        if (input.EmployeeId is int e && !_db.Employees.Any(x => x.Id == e)) ModelState.AddModelError(nameof(input.EmployeeId), "Personel bulunamadı.");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task LoadOptions()
        => ViewBag.Employees = new SelectList(await _db.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
}
