using System.Text.Json;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Accounting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/faturalar")]
public sealed class InvoicesController : Controller
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly IAuditService _audit;
    private readonly AccountingQueries _queries;
    public InvoicesController(AppDbContext db, AccountingService accounting, IAuditService audit, AccountingQueries queries) { _db = db; _accounting = accounting; _audit = audit; _queries = queries; }

    public sealed record InvoiceSummary(decimal Late, int LateCount, decimal Open, int OpenCount, int DraftCount, decimal Draft, decimal Paid, int PaidCount);

    // Liste QuickBooks düzeninde: üstte tarafın (satış / alış) para çubuğu, altında görünüm sekmeleri ve arama.
    [HttpGet("")]
    public async Task<IActionResult> Index(InvoiceKind? tur, InvoiceStatus? durum, string? q, bool acik = false, string? taraf = null, string? gorunum = null, bool yuklenen = false)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        taraf ??= tur is null ? null : AccountingLabels.IsSaleSide(tur.Value) ? "satis" : "alis";
        var query = _db.Invoices.AsNoTracking().Include(x => x.Customer).Include(x => x.Allocations).AsQueryable();
        if (tur is not null) query = query.Where(x => x.Kind == tur);
        else if (taraf == "satis") query = query.Where(x => x.Kind == InvoiceKind.Sale || x.Kind == InvoiceKind.SaleReturn);
        else if (taraf == "alis") query = query.Where(x => x.Kind == InvoiceKind.Purchase || x.Kind == InvoiceKind.PurchaseReturn);
        var sideQuery = query;
        if (durum is not null) query = query.Where(x => x.Status == durum);
        if (gorunum == "taslak") query = query.Where(x => x.Status == InvoiceStatus.Draft);
        if (yuklenen) query = query.Where(x => x.Files.Any());
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => EF.Functions.ILike(x.Customer!.Name, $"%{q}%") || (x.Number != null && EF.Functions.ILike(x.Number, $"%{q}%")));
        var rows = await query.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(500).ToListAsync();
        bool IsOpen(Invoice x) => x.Status == InvoiceStatus.Approved && x.PayableTry > x.Allocations.Sum(a => a.Amount);
        if (acik || gorunum == "acik") rows = rows.Where(IsOpen).ToList();
        if (gorunum == "geciken") rows = rows.Where(x => IsOpen(x) && x.DueDate < today).ToList();
        if (gorunum == "odenen") rows = rows.Where(x => x.Status == InvoiceStatus.Approved && !IsOpen(x)).ToList();

        // Para çubuğu iadeleri ayrı tutmaz: tarafın satış/alış faturalarına bakar.
        var side = await sideQuery.Where(x => x.Status != InvoiceStatus.Cancelled && (x.Kind == InvoiceKind.Sale || x.Kind == InvoiceKind.Purchase))
            .Select(x => new { x.Status, x.DueDate, x.Date, x.PayableTry, Paid = x.Allocations.Sum(a => a.Amount) }).ToListAsync();
        var approved = side.Where(x => x.Status == InvoiceStatus.Approved).ToList();
        var late = approved.Where(x => x.PayableTry > x.Paid && x.DueDate < today).ToList();
        var notDue = approved.Where(x => x.PayableTry > x.Paid && x.DueDate >= today).ToList();
        var paid = approved.Where(x => x.PayableTry <= x.Paid && x.Date >= today.AddDays(-30)).ToList();
        var drafts = side.Where(x => x.Status == InvoiceStatus.Draft).ToList();
        ViewBag.Summary = new InvoiceSummary(late.Sum(x => x.PayableTry - x.Paid), late.Count, notDue.Sum(x => x.PayableTry - x.Paid), notDue.Count, drafts.Count, drafts.Sum(x => x.PayableTry), paid.Sum(x => x.PayableTry), paid.Count);
        (ViewBag.Kind, ViewBag.Status, ViewBag.Query, ViewBag.Open, ViewBag.Side, ViewBag.View, ViewBag.Today, ViewBag.Uploaded) = (tur, durum, q, acik, taraf, acik ? "acik" : gorunum, today, yuklenen);
        return View(rows);
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(InvoiceKind tur = InvoiceKind.Sale, int? cari = null, int? teklif = null, int? sozlesme = null, int? proje = null)
    {
        var input = new InvoiceInputVm { Kind = tur, CustomerId = cari ?? 0, ProjectId = proje };
        if (teklif is not null)
        {
            var quote = await _db.Quotes.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == teklif);
            if (quote is null) return NotFound();
            input.Kind = InvoiceKind.Sale;
            input.CustomerId = quote.CustomerId;
            input.QuoteId = quote.Id;
            input.Notes = $"Teklif: {quote.QuoteNumber}";
            // Satır iskontosu birim fiyata yansıtılır; genel iskonto fatura satırının iskontosu olarak kalır.
            input.LinesJson = JsonSerializer.Serialize(quote.Items.OrderBy(x => x.SortOrder).Select(x => FromDocument(x.Description, x.Quantity, x.Unit, x.UnitPrice * (1 - x.DiscountRate / 100m), quote.DiscountRate, quote.TaxRate, quote.VatMode)), Json);
        }
        else if (sozlesme is not null)
        {
            var contract = await _db.Contracts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sozlesme);
            if (contract is null) return NotFound();
            input.Kind = InvoiceKind.Sale;
            input.CustomerId = contract.CustomerId;
            input.ContractId = contract.Id;
            input.QuoteId = contract.QuoteId;
            input.Notes = $"Sözleşme: {contract.ContractNumber}";
            // Kalemli sözleşme kalemleriyle, kalemsiz sözleşme toplam bedelle faturalanır.
            var lines = KarakusAluminyum.Web.Services.Documents.DocumentJson.ParseContent(contract.DocumentJson).Blocks.SelectMany(b => b.Items).Where(i => !string.IsNullOrWhiteSpace(i.Description)).ToList();
            input.LinesJson = lines.Count > 0
                ? JsonSerializer.Serialize(lines.Select(i => FromDocument(i.Description!.Trim(), i.Quantity, string.IsNullOrWhiteSpace(i.Unit) ? "Adet" : i.Unit.Trim(), i.UnitPrice * (1 - i.DiscountRate / 100m), contract.DiscountRate, contract.TaxRate, contract.VatMode)), Json)
                : JsonSerializer.Serialize(new[] { FromDocument(contract.Title, 1, "Adet", contract.TotalAmount, 0, contract.TaxRate, contract.VatMode) }, Json);
        }
        // Teklif veya sözleşme bir projeye bağlıysa fatura da o projeye yazılır.
        input.ProjectId ??= input.ContractId is not null ? await _db.CostProjects.Where(x => x.ContractId == input.ContractId).Select(x => (int?)x.Id).FirstOrDefaultAsync() : null;
        input.ProjectId ??= input.QuoteId is not null ? await _db.CostProjects.Where(x => x.QuoteId == input.QuoteId).Select(x => (int?)x.Id).FirstOrDefaultAsync() : null;
        await LoadOptions(input.Kind, input.ProjectId);
        return View("Editor", input);
    }

    // Teklif KDV dahil yazıldıysa birim fiyat KDV hariçe çevrilir; fatura hep KDV hariç fiyatla hesaplanır.
    private static InvoiceLineInput FromDocument(string description, decimal quantity, string unit, decimal price, decimal discount, decimal taxRate, VatMode mode) => new()
    {
        Description = description.Length > 300 ? description[..300] : description, Quantity = quantity, Unit = unit, DiscountRate = discount,
        UnitPrice = mode == VatMode.Included ? decimal.Round(price / (1 + taxRate / 100m), 4, MidpointRounding.AwayFromZero) : price,
        VatRate = mode == VatMode.None ? 0 : taxRate
    };

    [HttpPost("ekle"), ValidateAntiForgeryToken, RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Create(InvoiceInputVm input)
    {
        input.Id = 0;
        var invoice = new Invoice { Kind = input.Kind };
        if (!await ApplyAsync(invoice, input)) { await LoadOptions(input.Kind, input.ProjectId); return View("Editor", input); }
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "Invoice", invoice.Id.ToString(), $"{AccountingLabels.Label(invoice.Kind)}; {invoice.PayableTry} TL");
        return RedirectToAction(nameof(Details), new { id = invoice.Id });
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Invoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (row.Status != InvoiceStatus.Draft) { TempData["Notice"] = "Onaylı faturayı düzenlemek için önce Düzenle ile taslağa alın."; return RedirectToAction(nameof(Details), new { id }); }
        await LoadOptions(row.Kind, row.ProjectId);
        return View("Editor", new InvoiceInputVm
        {
            Id = row.Id, Kind = row.Kind, CustomerId = row.CustomerId, Date = row.Date, DueDate = row.DueDate, Currency = row.Currency, ExchangeRate = row.ExchangeRate, Number = row.Number,
            EDocumentNumber = row.EDocumentNumber, Notes = row.Notes, QuoteId = row.QuoteId, ContractId = row.ContractId, ProjectId = row.ProjectId,
            LinesJson = JsonSerializer.Serialize(row.Lines.OrderBy(x => x.SortOrder).Select(x => new InvoiceLineInput { ProductId = x.ProductId, Description = x.Description, Quantity = x.Quantity, Unit = x.Unit, UnitPrice = x.UnitPrice, DiscountRate = x.DiscountRate, VatRate = x.VatRate, WithholdingRate = x.WithholdingRate }), Json)
        });
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken, RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Edit(int id, InvoiceInputVm input)
    {
        var invoice = await _db.Invoices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (invoice is null) return NotFound();
        if (invoice.Status != InvoiceStatus.Draft) { TempData["Notice"] = "Onaylı faturayı düzenlemek için önce Düzenle ile taslağa alın."; return RedirectToAction(nameof(Details), new { id }); }
        input.Id = id;
        input.Kind = invoice.Kind; // tür sonradan değişmez
        if (!await ApplyAsync(invoice, input)) { await LoadOptions(input.Kind, input.ProjectId); return View("Editor", input); }
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "Invoice", id.ToString(), $"{invoice.PayableTry} TL");
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var row = await Load(id);
        if (row is null) return NotFound();
        ViewBag.Projects = await _queries.ProjectOptionsAsync(row.ProjectId);
        // Aktarılan faturanın asıl dosyası (içerik yüklenmez, yalnız ad)
        ViewBag.Files = await _db.InvoiceFiles.AsNoTracking().Where(x => x.InvoiceId == id).Select(x => new KeyValuePair<int, string>(x.Id, x.FileName)).ToListAsync();
        return View(row);
    }

    [HttpGet("yazdir/{id:int}")]
    public async Task<IActionResult> Print(int id)
    {
        var row = await Load(id);
        return row is null ? NotFound() : View(row);
    }

    private Task<Invoice?> Load(int id) => _db.Invoices.AsNoTracking().Include(x => x.Customer).Include(x => x.Lines)
        .Include(x => x.Allocations).ThenInclude(x => x.CashTransaction).ThenInclude(x => x!.Account).Include(x => x.Allocations).ThenInclude(x => x.Cheque)
        .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);

    [HttpPost("onayla/{id:int}"), ValidateAntiForgeryToken]
    public Task<IActionResult> Approve(int id) => RunAsync(id, () => _accounting.ApproveAsync(id), "Fatura onaylandı.");

    [HttpPost("iptal/{id:int}"), ValidateAntiForgeryToken]
    public Task<IActionResult> Cancel(int id, string? reason) => RunAsync(id, () => _accounting.CancelInvoiceAsync(id, reason), "Fatura iptal edildi.");

    // e-Belge numarası resmi fatura kesildikten sonra girilebilir; tutarlara dokunmaz.
    [HttpPost("e-belge/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EDocument(int id, string? number)
    {
        var row = await _db.Invoices.FindAsync(id);
        if (row is null) return NotFound();
        row.EDocumentNumber = string.IsNullOrWhiteSpace(number) ? null : number.Trim()[..Math.Min(number.Trim().Length, 60)];
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("e-document", "Invoice", id.ToString(), row.EDocumentNumber ?? "");
        TempData["Notice"] = "e-Belge numarası kaydedildi.";
        return RedirectToAction(nameof(Details), new { id });
    }

    // Proje bağlantısı resmi kayda dokunmaz; bu yüzden onaylı faturada da değiştirilebilir.
    [HttpPost("proje/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SetProject(int id, int? projectId)
    {
        var row = await _db.Invoices.FindAsync(id);
        if (row is null) return NotFound();
        if (projectId is not null && !await _db.CostProjects.AnyAsync(x => x.Id == projectId)) TempData["Notice"] = "Proje bulunamadı.";
        else
        {
            row.ProjectId = projectId;
            await _db.SaveChangesAsync();
            await _audit.RecordAsync("project", "Invoice", id.ToString(), projectId?.ToString() ?? "kaldırıldı");
            TempData["Notice"] = "Proje bağlantısı kaydedildi.";
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    // Onaylı veya iptal fatura düzenlenmek üzere taslağa alınır; kaydedip yeniden onaylayınca numarası korunur.
    [HttpPost("taslaga-al/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Reopen(int id)
    {
        try { await _accounting.ReopenInvoiceAsync(id); }
        catch (AccountingException error) { TempData["Notice"] = error.Message; return RedirectToAction(nameof(Details), new { id }); }
        TempData["Notice"] = "Fatura taslağa alındı: stok hareketleri ve ödeme eşleşmeleri kaldırıldı. Düzenleyip yeniden onaylayın.";
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Invoices.FindAsync(id);
        if (row is null) return NotFound();
        // Onaylı faturanın stok hareketleri ve ödeme eşleşmeleri de birlikte gider: stok ve cari bakiyesinden düşer, geri yüklenince geri gelir.
        await this.TrashAsync(row, row.Status == InvoiceStatus.Draft ? "Taslak fatura" : AccountingLabels.Label(row.Kind), string.IsNullOrWhiteSpace(row.Number) ? $"Taslak #{row.Id}" : row.Number,
            "/yonetim/muhasebe/faturalar/detay/{id}", "Admin,Accountant", new TrashOptions(Take: new[] { typeof(StockMovement), typeof(PaymentAllocation) }));
        TempData["Notice"] = "Fatura çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> RunAsync(int id, Func<Task> action, string message)
    {
        try { await action(); TempData["Notice"] = message; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<bool> ApplyAsync(Invoice invoice, InvoiceInputVm input)
    {
        List<InvoiceLineInput>? lines = null;
        try { lines = JsonSerializer.Deserialize<List<InvoiceLineInput>>(input.LinesJson, Json); }
        catch (JsonException) { }
        if (lines is null) { ModelState.AddModelError(nameof(input.LinesJson), "Fatura satırları okunamadı."); return false; }
        if (!Enum.IsDefined(input.Kind)) ModelState.AddModelError(nameof(input.Kind), "Geçersiz fatura türü.");
        if (!await _db.Customers.AnyAsync(x => x.Id == input.CustomerId)) ModelState.AddModelError(nameof(input.CustomerId), "Cari seçin.");
        foreach (var error in InvoiceRules.Validate(lines, input.ExchangeRate, input.Currency, input.Date, input.DueDate)) ModelState.AddModelError(string.Empty, error);
        var productIds = lines.Where(x => x.ProductId is not null).Select(x => x.ProductId!.Value).Distinct().ToList();
        if (await _db.Products.CountAsync(x => productIds.Contains(x.Id)) != productIds.Count) ModelState.AddModelError(string.Empty, "Satırlardaki ürünlerden biri bulunamadı.");
        if (input.ProjectId is not null && !await _db.CostProjects.AnyAsync(x => x.Id == input.ProjectId)) ModelState.AddModelError(nameof(input.ProjectId), "Proje bulunamadı.");
        if (!ModelState.IsValid) return false;

        invoice.CustomerId = input.CustomerId;
        invoice.Date = input.Date;
        invoice.DueDate = input.DueDate;
        invoice.Currency = input.Currency;
        invoice.ExchangeRate = input.ExchangeRate;
        invoice.Number = AccountingLabels.IsSaleSide(invoice.Kind) ? invoice.Number : input.Number?.Trim(); // satış numarası onayda verilir; taslağa alınan fatura numarasını korur
        invoice.EDocumentNumber = input.EDocumentNumber?.Trim();
        invoice.Notes = input.Notes?.Trim();
        invoice.QuoteId = input.QuoteId;
        invoice.ContractId = input.ContractId;
        invoice.ProjectId = input.ProjectId;
        invoice.UpdatedUtc = DateTime.UtcNow;
        invoice.Lines.Clear();
        invoice.Lines.AddRange(lines.Select((x, i) => new InvoiceLine
        {
            SortOrder = i, ProductId = x.ProductId, Description = x.Description.Trim(), Quantity = x.Quantity, Unit = string.IsNullOrWhiteSpace(x.Unit) ? "Adet" : x.Unit.Trim(),
            UnitPrice = x.UnitPrice, DiscountRate = x.DiscountRate, VatRate = x.VatRate, WithholdingRate = x.WithholdingRate
        }));
        InvoiceRules.Calculate(invoice);
        return true;
    }

    private async Task LoadOptions(InvoiceKind kind, int? projectId)
    {
        ViewBag.Projects = new SelectList(await _queries.ProjectOptionsAsync(projectId), "Id", "Name");
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Products = await _db.Products.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { id = x.Id, name = x.Name, unit = x.Unit, price = AccountingLabels.IsSaleSide(kind) ? x.SalePrice : x.PurchasePrice, vat = x.VatRate }).ToListAsync();
    }
}
