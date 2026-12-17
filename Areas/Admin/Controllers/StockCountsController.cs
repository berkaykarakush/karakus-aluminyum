using System.Globalization;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Stok sayımı: sayım formu basılır (kayıtlı miktar gizlenebilir), sayılan miktarlar girilir, onayda farklar
// "Düzeltme" stok hareketi olarak işlenir. Fark, onay anındaki kayıtlı miktara göre hesaplanır; aradaki hareketler kaybolmaz.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/urunler/sayim")]
public sealed class StockCountsController : Controller
{
    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public StockCountsController(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    [HttpGet("")]
    public async Task<IActionResult> Index()
        => View(await _db.StockCounts.AsNoTracking().Include(x => x.Lines).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(200).ToListAsync());

    [HttpPost("ac"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(DateOnly? date, string? note)
    {
        var quantities = await QuantitiesAsync();
        var products = await _db.Products.AsNoTracking().Where(x => x.Kind == ProductKind.Stock && x.IsActive).OrderBy(x => x.Name).Select(x => x.Id).ToListAsync();
        if (products.Count == 0) { TempData["Notice"] = "Sayılacak aktif stok kartı yok."; return RedirectToAction(nameof(Index)); }
        var count = new StockCount { Date = date ?? PrintDates.Today, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), CreatedBy = User.Identity?.Name,
            Lines = products.Select(id => new StockCountLine { ProductId = id, Expected = quantities.GetValueOrDefault(id) }).ToList() };
        _db.StockCounts.Add(count);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "StockCount", count.Id.ToString(), $"{count.Lines.Count} kalem");
        return RedirectToAction(nameof(Details), new { id = count.Id });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var count = await _db.StockCounts.AsNoTracking().Include(x => x.Lines).ThenInclude(x => x.Product).FirstOrDefaultAsync(x => x.Id == id);
        if (count is null) return NotFound();
        count.Lines = count.Lines.OrderBy(x => x.Product?.Name).ToList();
        return View(count);
    }

    // Sayılan miktarlar: sayilan_{satırId} alanları. Boş bırakılan satır sayılmamış kabul edilir ve onayda değiştirilmez.
    [HttpPost("{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id, bool onayla = false)
    {
        var count = await _db.StockCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (count is null) return NotFound();
        if (count.Status == StockCountStatus.Applied) { TempData["Notice"] = "Onaylanmış sayım değiştirilemez."; return RedirectToAction(nameof(Details), new { id }); }
        foreach (var line in count.Lines)
        {
            var raw = Request.Form[$"sayilan_{line.Id}"].ToString().Trim().Replace(',', '.');
            line.Counted = raw.Length == 0 ? null : decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : line.Counted;
        }
        if (onayla)
        {
            var quantities = await QuantitiesAsync();
            var changed = 0;
            foreach (var line in count.Lines.Where(x => x.Counted is not null))
            {
                var diff = line.Counted!.Value - quantities.GetValueOrDefault(line.ProductId);
                line.Applied = diff;
                if (diff == 0) continue;
                changed++;
                _db.StockMovements.Add(new StockMovement { ProductId = line.ProductId, Date = count.Date, Kind = StockMovementKind.Adjustment, Quantity = diff, Note = $"Stok sayımı #{count.Id}" });
            }
            count.Status = StockCountStatus.Applied;
            count.AppliedUtc = DateTime.UtcNow;
            TempData["Notice"] = $"Sayım onaylandı; {changed} kalemde fark stoğa işlendi.";
            await _audit.RecordAsync("apply", "StockCount", id.ToString(), $"{changed} fark");
        }
        else TempData["Notice"] = "Sayılan miktarlar kaydedildi.";
        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var count = await _db.StockCounts.FirstOrDefaultAsync(x => x.Id == id);
        if (count is null) return NotFound();
        if (count.Status == StockCountStatus.Applied) { TempData["Notice"] = "Onaylanmış sayım silinemez; düzeltme hareketleri stokta kalır."; return RedirectToAction(nameof(Details), new { id }); }
        _db.StockCounts.Remove(count);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("delete", "StockCount", id.ToString(), "taslak sayım");
        return RedirectToAction(nameof(Index));
    }

    private async Task<Dictionary<int, decimal>> QuantitiesAsync()
        => (await _db.StockMovements.AsNoTracking().Select(x => new { x.ProductId, x.Quantity }).ToListAsync())
            .GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
}
