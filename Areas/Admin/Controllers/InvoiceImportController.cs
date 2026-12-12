using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services.Accounting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed class InvoiceImportItem
{
    public int FileId { get; set; }
    public bool Selected { get; set; }
    public InvoiceKind? Kind { get; set; }
    public int? CustomerId { get; set; } // 0 veya boş: eşleşen cari, yoksa yeni cari
    public string? Number { get; set; }
    public DateOnly? Date { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal? ExchangeRate { get; set; }
}

// Fatura yükleme (Paraşüt "gelen e-faturaları içeri al" akışı): dosyaları yükle → okunanları gör → seçilenleri kaydet.
// XML (UBL-TR) kesin okunur; PDF önce içindeki XML ekiyle, yoksa metninden okunur. ZIP içindeki her fatura ayrı satırdır.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/faturalar/yukle")]
public sealed class InvoiceImportController : Controller
{
    private readonly AppDbContext _db;
    private readonly InvoiceImportService _import;
    public InvoiceImportController(AppDbContext db, InvoiceImportService import) { _db = db; _import = import; }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        ViewBag.OwnTaxNumber = string.Join(", ", await _import.OwnTaxNumbersAsync());
        ViewBag.Recent = await _db.InvoiceFiles.AsNoTracking().Where(x => x.InvoiceId != null).OrderByDescending(x => x.Id).Take(8)
            .Select(x => new RecentImport(x.InvoiceId!.Value, x.FileName, x.Invoice!.Number, x.Invoice.Customer!.Name, x.Invoice.Kind, x.Invoice.PayableTry, x.CreatedUtc)).ToListAsync();
        return View();
    }

    public sealed record RecentImport(int InvoiceId, string FileName, string? Number, string Customer, InvoiceKind Kind, decimal Amount, DateTime CreatedUtc);

    [HttpPost(""), ValidateAntiForgeryToken, RequestSizeLimit(80_000_000), RequestFormLimits(MultipartBodyLengthLimit = 80_000_000)]
    public async Task<IActionResult> Upload(List<IFormFile> files, string? ownTaxNumber, string mode = "onizle")
    {
        if (!string.IsNullOrWhiteSpace(ownTaxNumber)) await _import.SaveOwnTaxNumberAsync(ownTaxNumber);
        files = files.Where(f => f.Length > 0).ToList();
        if (files.Count == 0) { TempData["Notice"] = "Yüklenecek dosya seçin."; return RedirectToAction(nameof(Index)); }
        var uploads = new List<InvoiceFileEntry>();
        var rejected = new List<string>();
        foreach (var file in files.Take(InvoiceFileReader.MaxInvoices))
        {
            if (file.Length > InvoiceFileReader.MaxFileBytes * 4L) { rejected.Add($"{file.FileName}: dosya çok büyük"); continue; }
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer);
            uploads.Add(new InvoiceFileEntry(Path.GetFileName(file.FileName), buffer.ToArray()));
        }
        var (ids, failures) = await _import.StoreAsync(uploads, User.Identity?.Name);
        rejected.AddRange(failures.Select(f => $"{f.FileName}: {f.Error}"));
        if (rejected.Count > 0) TempData["ImportRejected"] = string.Join("\n", rejected.Take(30));
        if (ids.Count == 0) { TempData["Notice"] = "Okunabilecek fatura dosyası bulunamadı."; return RedirectToAction(nameof(Index)); }

        if (mode is "taslak" or "onayla")
        {
            // Önizlemesiz: okunan, mükerrer olmayan faturalar doğrudan kaydedilir; kalanlar önizlemede gösterilir.
            var outcomes = await _import.SaveAsync(ids.Select(id => new ImportChoice(id, null, null, null, null, null, null)).ToList(), mode == "onayla");
            return AfterSave(outcomes, ids);
        }
        return RedirectToAction(nameof(Preview), new { id = ids });
    }

    [HttpGet("onizle")]
    public async Task<IActionResult> Preview([FromQuery] List<int> id)
    {
        var previews = await _import.PreviewAsync(id.Take(InvoiceFileReader.MaxInvoices).ToList());
        if (previews.Count == 0) { TempData["Notice"] = "Bekleyen fatura dosyası yok; dosyaları yeniden yükleyin."; return RedirectToAction(nameof(Index)); }
        ViewBag.Customers = await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync();
        ViewBag.Own = await _import.OwnTaxNumbersAsync();
        return View(previews);
    }

    [HttpPost("kaydet"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(List<InvoiceImportItem> items, string islem = "taslak")
    {
        var chosen = items.Where(x => x.Selected).ToList();
        if (chosen.Count == 0) { TempData["Notice"] = "Kaydedilecek faturayı seçin."; return RedirectToAction(nameof(Preview), new { id = items.Select(x => x.FileId).ToList() }); }
        var outcomes = await _import.SaveAsync(chosen.Select(x => new ImportChoice(x.FileId, x.Kind, x.CustomerId is > 0 ? x.CustomerId : null, x.Number, x.Date, x.DueDate, x.ExchangeRate)).ToList(), islem == "onayla");
        // Tek fatura "düzenleyerek kaydet" ile kaydedildiyse düzenleyici açılır.
        if (islem == "duzenle" && outcomes is [{ InvoiceId: { } editId, Error: null }]) return Redirect($"/yonetim/muhasebe/faturalar/duzenle/{editId}");
        return AfterSave(outcomes, items.Select(x => x.FileId).ToList());
    }

    private IActionResult AfterSave(List<ImportOutcome> outcomes, List<int> allIds)
    {
        var saved = outcomes.Where(x => x.InvoiceId is not null && x.Error is null || x.Error?.StartsWith("Taslak kaydedildi") == true).ToList();
        var duplicates = outcomes.Count(x => x.Error == "Bu fatura zaten kayıtlı.");
        var failed = outcomes.Where(x => x.InvoiceId is null).ToList();
        var parts = new List<string>();
        if (saved.Count > 0) parts.Add($"{saved.Count} fatura kaydedildi ({saved.Count(x => x.Approved)} onaylı, {saved.Count(x => !x.Approved)} taslak)");
        if (duplicates > 0) parts.Add($"{duplicates} fatura zaten kayıtlıydı");
        if (failed.Count > 0) parts.Add($"{failed.Count} fatura kaydedilemedi: {string.Join("; ", failed.Take(3).Select(x => $"{x.FileName} – {x.Error}"))}");
        var notApproved = saved.Where(x => x.Error is not null).ToList();
        if (notApproved.Count > 0) parts.Add(notApproved[0].Error!);
        TempData["Notice"] = string.Join(". ", parts) + ".";
        // Kaydedilmeyenler önizlemede kalır; hepsi işlendiyse tek fatura detayına, çok fatura listeye gidilir.
        var remaining = allIds.Except(outcomes.Where(x => x.InvoiceId is not null).Select(x => x.FileId)).ToList();
        if (failed.Count > 0 && remaining.Count > 0) return RedirectToAction(nameof(Preview), new { id = remaining });
        if (saved.Count == 1 && outcomes.Count == 1) return Redirect($"/yonetim/muhasebe/faturalar/detay/{saved[0].InvoiceId}");
        return Redirect("/yonetim/muhasebe/faturalar?yuklenen=true");
    }

    // Yüklenen asıl dosya: yalnızca muhasebe yetkisiyle açılır.
    [HttpGet("dosya/{id:int}")]
    public async Task<IActionResult> Download(int id)
    {
        var file = await _db.InvoiceFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (file is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var name = Path.GetFileName(file.FileName.Split(" / ").Last());
        // XML tarayıcıda düz metin olarak gösterilir (betik çalışmaz); PDF tarayıcının görüntüleyicisinde açılır.
        if (file.ContentType == "application/pdf") { Response.Headers.ContentDisposition = $"inline; filename*=UTF-8''{Uri.EscapeDataString(name)}"; return File(file.Data, "application/pdf"); }
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(file.Data, "text/plain; charset=utf-8", name);
    }
}
