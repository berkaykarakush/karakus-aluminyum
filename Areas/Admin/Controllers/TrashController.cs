using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Silinen belgeler 30 gün burada durur: geri yüklenebilir veya kalıcı silinebilir. Herkes yalnızca kendi rolünün sildiği kayıtları görür.
[Area("Admin"), Authorize(Roles = "Admin,Editor,Accountant"), Route("yonetim/cop-kutusu")]
public sealed class TrashController : Controller
{
    private readonly AppDbContext _db;
    private readonly TrashBin _trash;
    private readonly IAuditService _audit;
    public TrashController(AppDbContext db, TrashBin trash, IAuditService audit) { _db = db; _trash = trash; _audit = audit; }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        await _trash.PurgeExpiredAsync();
        var rows = await _db.TrashItems.AsNoTracking().OrderByDescending(x => x.DeletedUtc)
            .Select(x => new KarakusAluminyum.Web.Models.TrashItem { Id = x.Id, Kind = x.Kind, Title = x.Title, EntityType = x.EntityType, EntityId = x.EntityId, Url = x.Url, Roles = x.Roles, DeletedUtc = x.DeletedUtc, DeletedBy = x.DeletedBy })
            .ToListAsync();
        return View(rows.Where(x => TrashBin.CanSee(x, User)).ToList());
    }

    [HttpPost("geri-yukle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id)
    {
        var item = await _db.TrashItems.FirstOrDefaultAsync(x => x.Id == id);
        if (item is null || !TrashBin.CanSee(item, User)) return NotFound();
        try { await _trash.RestoreAsync(item); }
        catch (TrashException error) { TempData["Notice"] = error.Message; return RedirectToAction(nameof(Index)); }
        TempData["Notice"] = $"{item.Kind} geri yüklendi: {item.Title}";
        return item.Url is null ? RedirectToAction(nameof(Index)) : Redirect(item.Url.Replace("{id}", item.EntityId.ToString()));
    }

    [HttpPost("kalici-sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Purge(int id)
    {
        var item = await _db.TrashItems.FirstOrDefaultAsync(x => x.Id == id);
        if (item is null || !TrashBin.CanSee(item, User)) return NotFound();
        _db.TrashItems.Remove(item);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("purge", item.EntityType.Split('.').Last(), item.EntityId.ToString(), $"{item.Kind}: {item.Title}");
        TempData["Notice"] = $"{item.Kind} kalıcı olarak silindi.";
        return RedirectToAction(nameof(Index));
    }

    // Kullanıcının görebildiği tüm kayıtları kalıcı olarak siler.
    [HttpPost("bosalt"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EmptyAll()
    {
        var items = (await _db.TrashItems.Select(x => new { x.Id, x.Roles }).ToListAsync())
            .Where(x => TrashBin.CanSee(new KarakusAluminyum.Web.Models.TrashItem { Roles = x.Roles }, User)).Select(x => x.Id).ToList();
        var removed = await _db.TrashItems.Where(x => items.Contains(x.Id)).ExecuteDeleteAsync();
        await _audit.RecordAsync("purge", "TrashItem", null, $"Çöp kutusu boşaltıldı ({removed} kayıt)");
        TempData["Notice"] = removed == 0 ? "Çöp kutusu zaten boş." : $"Çöp kutusu boşaltıldı ({removed} kayıt).";
        return RedirectToAction(nameof(Index));
    }
}
