using System.Security.Cryptography;
using System.Text.RegularExpressions;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Services.Accounting;

// Yüklenen faturanın önizlemesi: türü, karşı taraf eşleşmesi, ürün eşleşmeleri, mükerrer kontrolü ve hesaplanan toplamlar.
public sealed class ImportPreview
{
    public int FileId { get; init; }
    public ImportedInvoice Data { get; init; } = new();
    public InvoiceKind Kind { get; set; }
    public bool KindKnown { get; set; } // kendi VKN'mize göre belirlendi
    public ImportedParty Party { get; set; } = new(); // karşı taraf (müşteri veya tedarikçi)
    public Customer? Customer { get; set; } // kayıtlı cari eşleşmesi; yoksa kayıtta yeni cari açılır
    public string? MatchedBy { get; set; }
    public Invoice? Duplicate { get; set; }
    public List<Product?> Products { get; set; } = new();
    public decimal Net { get; set; }
    public decimal Vat { get; set; }
    public decimal Withholding { get; set; }
    public decimal Payable { get; set; }
    public bool TotalsMatch { get; set; } = true;
    public bool CanSave => Data.Error is null && Duplicate is null;
}

public sealed record ImportChoice(int FileId, InvoiceKind? Kind, int? CustomerId, string? Number, DateOnly? Date, DateOnly? DueDate, decimal? ExchangeRate);
public sealed record ImportOutcome(int FileId, string FileName, int? InvoiceId, string? Error, bool Approved);

public sealed class InvoiceImportService
{
    public const string TaxNumberSetting = "AccountingTaxNumber";
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly IAuditService _audit;
    public InvoiceImportService(AppDbContext db, AccountingService accounting, IAuditService audit) { _db = db; _accounting = accounting; _audit = audit; }

    public static string Digits(string? value) => Regex.Replace(value ?? "", @"\D", "");

    // Firmanın kendi VKN/TCKN'si: muhasebe ayarı, yoksa belge şablonlarındaki "Vergi dairesi ve no" alanı.
    public async Task<HashSet<string>> OwnTaxNumbersAsync()
    {
        var set = new HashSet<string>();
        var setting = await _db.SiteSettingRecords.AsNoTracking().Where(x => x.Key == TaxNumberSetting).Select(x => x.Value).FirstOrDefaultAsync();
        foreach (Match m in Regex.Matches(setting ?? "", @"\b\d{10,11}\b")) set.Add(m.Value);
        if (set.Count > 0) return set;
        foreach (var info in await _db.DocumentTemplates.AsNoTracking().Where(x => x.SellerTaxInfo != null).Select(x => x.SellerTaxInfo!).ToListAsync())
            foreach (Match m in Regex.Matches(info, @"\b\d{10,11}\b")) set.Add(m.Value);
        return set;
    }

    public async Task SaveOwnTaxNumberAsync(string? value)
    {
        var digits = Digits(value);
        if (digits.Length is not (10 or 11)) return;
        var row = await _db.SiteSettingRecords.FirstOrDefaultAsync(x => x.Key == TaxNumberSetting);
        if (row is null) _db.SiteSettingRecords.Add(new SiteSettingRecord { Key = TaxNumberSetting, Value = digits, Description = "Ön muhasebe: firmanın VKN/TCKN'si (fatura aktarımında satış/alış ayrımı)" });
        else row.Value = digits;
        await _db.SaveChangesAsync();
    }

    // Yüklenen dosyalar önizleme için saklanır (henüz faturaya bağlı değil). Eski bekleyen dosyalar silinir.
    public async Task<(List<int> Ids, List<ImportedInvoice> Failures)> StoreAsync(IEnumerable<InvoiceFileEntry> uploads, string? user)
    {
        var stale = DateTime.UtcNow.AddDays(-2);
        await _db.InvoiceFiles.Where(x => x.InvoiceId == null && x.CreatedUtc < stale).ExecuteDeleteAsync();
        var failures = new List<ImportedInvoice>();
        var rows = new List<InvoiceFile>();
        foreach (var upload in uploads)
            foreach (var entry in InvoiceFileReader.Expand(upload.FileName, upload.Data, failures))
            {
                if (rows.Count >= InvoiceFileReader.MaxInvoices) { failures.Add(new ImportedInvoice { FileName = entry.FileName, Error = $"Bir seferde en fazla {InvoiceFileReader.MaxInvoices} fatura yüklenebilir." }); continue; }
                var name = entry.FileName.Length > 260 ? entry.FileName[^260..] : entry.FileName;
                rows.Add(new InvoiceFile { FileName = name, ContentType = InvoiceFileReader.ContentType(entry.Data), Data = entry.Data, Sha256 = Convert.ToHexString(SHA256.HashData(entry.Data)).ToLowerInvariant(), UploadedBy = user });
            }
        _db.InvoiceFiles.AddRange(rows);
        await _db.SaveChangesAsync();
        return (rows.Select(x => x.Id).ToList(), failures);
    }

    public async Task<List<ImportPreview>> PreviewAsync(IReadOnlyCollection<int> fileIds)
    {
        var files = await _db.InvoiceFiles.AsNoTracking().Where(x => fileIds.Contains(x.Id) && x.InvoiceId == null).OrderBy(x => x.Id).ToListAsync();
        var parsed = files.Select(f => (File: f, Data: InvoiceFileReader.ReadOne(f.FileName, f.Data))).ToList();
        var own = await OwnTaxNumbersAsync();
        // VKN tanımlı değilse: birden çok faturanın hepsinde geçen numara firmanın kendisidir.
        if (own.Count == 0 && parsed.Count(p => p.Data.Error is null) >= 2)
        {
            var common = parsed.Where(p => p.Data.Error is null).Select(p => new[] { p.Data.Supplier.TaxNumber, p.Data.Buyer.TaxNumber }.Where(t => t is not null).Select(t => t!).ToHashSet())
                .Aggregate((a, b) => { a.IntersectWith(b); return a; });
            if (common.Count == 1) own.Add(common.First());
        }
        var products = await _db.Products.AsNoTracking().Where(x => x.IsActive).ToListAsync();
        var previews = new List<ImportPreview>();
        foreach (var (file, data) in parsed)
        {
            var preview = new ImportPreview { FileId = file.Id, Data = data };
            if (data.Error is null) await FillAsync(preview, own, products, file.Sha256);
            previews.Add(preview);
        }
        return previews;
    }

    private async Task FillAsync(ImportPreview p, HashSet<string> own, List<Product> products, string sha)
    {
        var d = p.Data;
        var weSell = d.Supplier.TaxNumber is { } s && own.Contains(s);
        var weBuy = d.Buyer.TaxNumber is { } b && own.Contains(b);
        p.KindKnown = weSell || weBuy;
        p.Kind = weSell ? (d.IsReturn ? InvoiceKind.PurchaseReturn : InvoiceKind.Sale) : (d.IsReturn ? InvoiceKind.SaleReturn : InvoiceKind.Purchase);
        if (!p.KindKnown) d.Warnings.Add(own.Count == 0 ? "Firmanızın VKN'si tanımlı değil; fatura gelen (alış) kabul edildi. Türü kontrol edin." : "Faturada firmanızın VKN'si yok; alış kabul edildi. Türü kontrol edin.");
        await SetPartyAsync(p);
        p.Products = d.Lines.Select(l => MatchProduct(products, l)).ToList();

        // Mükerrer: aynı ETTN, aynı dosya veya aynı karşı tarafın aynı numaralı belgesi.
        var query = _db.Invoices.AsNoTracking().Include(x => x.Customer);
        p.Duplicate = d.Ettn is not null ? await query.FirstOrDefaultAsync(x => x.Ettn == d.Ettn) : null;
        p.Duplicate ??= await query.FirstOrDefaultAsync(x => x.Files.Any(f => f.Sha256 == sha));
        if (p.Duplicate is null && d.Number is not null && p.Customer is not null)
            p.Duplicate = await query.FirstOrDefaultAsync(x => x.CustomerId == p.Customer.Id && x.Number == d.Number && x.Status != InvoiceStatus.Cancelled);

        var invoice = Build(d, p.Kind, 0, d.Number, d.Date, d.DueDate, d.ExchangeRate, p.Products);
        (p.Net, p.Vat, p.Withholding, p.Payable) = (invoice.Net, invoice.VatTotal, invoice.WithholdingTotal, invoice.Payable);
        if (d.FilePayable is { } payable && Math.Abs(payable - invoice.Payable) > 0.05m)
        {
            p.TotalsMatch = false;
            d.Warnings.Add($"Hesaplanan ödenecek tutar ({TurkishNumbers.Money(invoice.Payable)}) dosyadakinden ({TurkishNumbers.Money(payable)}) farklı; satırları kontrol edin.");
        }
    }

    public async Task SetPartyAsync(ImportPreview p, int? customerId = null)
    {
        p.Party = WeIssued(p.Kind) ? p.Data.Buyer : p.Data.Supplier;
        if (customerId is > 0) { p.Customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId); p.MatchedBy = "seçildi"; return; }
        p.Customer = null;
        var tax = Digits(p.Party.TaxNumber);
        if (tax.Length >= 10)
        {
            p.Customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.TaxNumber == tax || x.TaxNumber == p.Party.TaxNumber);
            if (p.Customer is not null) { p.MatchedBy = "VKN/TCKN"; return; }
        }
        if (!string.IsNullOrWhiteSpace(p.Party.Name))
        {
            p.Customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => EF.Functions.ILike(x.Name, p.Party.Name.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")));
            if (p.Customer is not null) p.MatchedBy = "unvan";
        }
    }

    // Satış ve alış iadesini biz keseriz (karşı taraf alıcıdır); alış ve satış iadesi bize kesilir (karşı taraf satıcıdır).
    public static bool WeIssued(InvoiceKind kind) => kind is InvoiceKind.Sale or InvoiceKind.PurchaseReturn;

    private static Product? MatchProduct(List<Product> products, ImportedLine line)
    {
        if (!string.IsNullOrWhiteSpace(line.Code) && products.FirstOrDefault(x => string.Equals(x.Code, line.Code, StringComparison.OrdinalIgnoreCase)) is { } byCode) return byCode;
        return products.FirstOrDefault(x => string.Equals(x.Name.Trim(), line.Description.Trim(), StringComparison.CurrentCultureIgnoreCase));
    }

    private static Invoice Build(ImportedInvoice d, InvoiceKind kind, int customerId, string? number, DateOnly? date, DateOnly? due, decimal rate, List<Product?> products)
    {
        var day = date ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        var invoice = new Invoice
        {
            Kind = kind, CustomerId = customerId, Number = number?.Trim(), EDocumentNumber = d.Ettn is not null ? number?.Trim() : null, Ettn = d.Ettn,
            Date = day, DueDate = due is { } dd && dd >= day ? dd : day, Currency = AccountingLabels.Currencies.Contains(d.Currency) ? d.Currency : "TRY",
            ExchangeRate = d.Currency == "TRY" ? 1m : rate, Notes = Trim(string.Join(" · ", new[] { $"Aktarılan dosya: {d.FileName}", d.Notes }.Where(x => !string.IsNullOrWhiteSpace(x))), 2000)
        };
        invoice.Lines.AddRange(d.Lines.Select((l, i) => new InvoiceLine
        {
            SortOrder = i, ProductId = i < products.Count ? products[i]?.Id : null, Description = Trim(l.Description, 300), Quantity = l.Quantity, Unit = Trim(l.Unit, 20),
            UnitPrice = l.UnitPrice, DiscountRate = l.DiscountRate, VatRate = l.VatRate, WithholdingRate = l.WithholdingRate
        }));
        InvoiceRules.Calculate(invoice);
        return invoice;
    }

    private static string Trim(string value, int max) => value.Length > max ? value[..max] : value;

    // Seçilen faturalar kaydedilir. Her fatura ayrı işlenir: biri hatalıysa diğerleri yine kaydedilir.
    public async Task<List<ImportOutcome>> SaveAsync(IReadOnlyList<ImportChoice> choices, bool approve)
    {
        var outcomes = new List<ImportOutcome>();
        var previews = (await PreviewAsync(choices.Select(c => c.FileId).ToList())).ToDictionary(p => p.FileId);
        foreach (var choice in choices)
        {
            if (!previews.TryGetValue(choice.FileId, out var p)) { outcomes.Add(new(choice.FileId, "", null, "Dosya bulunamadı veya zaten kaydedildi.", false)); continue; }
            var name = p.Data.FileName;
            if (p.Data.Error is not null) { outcomes.Add(new(choice.FileId, name, null, p.Data.Error, false)); continue; }
            if (p.Duplicate is not null) { outcomes.Add(new(choice.FileId, name, p.Duplicate.Id, "Bu fatura zaten kayıtlı.", false)); continue; }
            if (choice.Kind is { } kind && Enum.IsDefined(kind) && kind != p.Kind) p.Kind = kind;
            await SetPartyAsync(p, choice.CustomerId); // aynı yüklemede az önce açılan cari de bulunur
            if (p.Data.Ettn is not null && await _db.Invoices.Where(x => x.Ettn == p.Data.Ettn).Select(x => (int?)x.Id).FirstOrDefaultAsync() is { } same) { outcomes.Add(new(choice.FileId, name, same, "Bu fatura zaten kayıtlı.", false)); continue; }
            var number = string.IsNullOrWhiteSpace(choice.Number) ? p.Data.Number : choice.Number.Trim();
            var date = choice.Date ?? p.Data.Date;
            var rate = choice.ExchangeRate ?? p.Data.ExchangeRate;
            if (date is null) { outcomes.Add(new(choice.FileId, name, null, "Fatura tarihi okunamadı; tarihi yazın.", false)); continue; }
            var inputs = p.Data.Lines.Select(l => new InvoiceLineInput { Description = l.Description, Quantity = l.Quantity, Unit = l.Unit, UnitPrice = l.UnitPrice, DiscountRate = l.DiscountRate, VatRate = l.VatRate, WithholdingRate = l.WithholdingRate }).ToList();
            var due = choice.DueDate ?? p.Data.DueDate ?? date.Value;
            if (due < date.Value) due = date.Value;
            var errors = InvoiceRules.Validate(inputs, p.Data.Currency == "TRY" ? 1m : rate, p.Data.Currency, date.Value, due);
            if (errors.Count > 0) { outcomes.Add(new(choice.FileId, name, null, string.Join(" ", errors.Take(3)), false)); continue; }

            int invoiceId;
            var existing = p.Customer?.Id;
            var created = false;
            try
            {
                // Cari, fatura ve dosya bağlantısı birlikte yazılır; bağlantı koparsa hepsi yeniden denenir.
                invoiceId = await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync();
                    var customerId = existing ?? await CreatePartyAsync(p);
                    created = existing is null;
                    await MarkRoleAsync(customerId, p.Kind);
                    var invoice = Build(p.Data, p.Kind, customerId, number, date, due, rate, p.Products);
                    _db.Invoices.Add(invoice);
                    await _db.SaveChangesAsync();
                    var file = await _db.InvoiceFiles.FirstAsync(x => x.Id == p.FileId && x.InvoiceId == null);
                    file.InvoiceId = invoice.Id;
                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                    return invoice.Id;
                });
            }
            catch (Exception error) when (error is DbUpdateException or InvalidOperationException)
            {
                _db.ChangeTracker.Clear();
                outcomes.Add(new(choice.FileId, name, null, "Kaydedilemedi.", false));
                continue;
            }
            _db.ChangeTracker.Clear();
            await _audit.RecordAsync("import", "Invoice", invoiceId.ToString(), $"{AccountingLabels.Label(p.Kind)}; {number}; {p.Data.Source}{(created ? "; yeni cari" : "")}");
            var approved = false;
            string? note = null;
            if (approve)
            {
                try { await _accounting.ApproveAsync(invoiceId); approved = true; }
                catch (AccountingException error) { note = "Taslak kaydedildi, onaylanamadı: " + error.Message; }
            }
            outcomes.Add(new(choice.FileId, name, invoiceId, note, approved));
        }
        return outcomes;
    }

    private async Task<int> CreatePartyAsync(ImportPreview p)
    {
        var party = p.Party;
        var tax = Digits(party.TaxNumber);
        var customer = new Customer
        {
            Name = Trim(string.IsNullOrWhiteSpace(party.Name) ? (tax.Length > 0 ? $"VKN {tax}" : "Fatura aktarımı") : party.Name.Trim(), 160),
            Kind = tax.Length == 11 ? CustomerKind.Individual : CustomerKind.Company,
            Status = CustomerStatus.Active,
            PartyType = AccountingLabels.IsSaleSide(p.Kind) ? PartyType.Customer : PartyType.Supplier,
            TaxNumber = tax.Length > 0 ? tax : null, TaxOffice = Cut(party.TaxOffice, 120), Address = Cut(party.Address, 500), City = Cut(party.City, 100), District = Cut(party.District, 100),
            Phone = Cut(party.Phone, 40), Email = Cut(party.Email, 180), Notes = "Fatura aktarımında oluşturuldu."
        };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();
        return customer.Id;
    }

    private static string? Cut(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length > max ? value.Trim()[..max] : value.Trim();

    // Müşteri olarak kayıtlı cariden alış faturası gelirse cari "müşteri ve tedarikçi" olur.
    private async Task MarkRoleAsync(int customerId, InvoiceKind kind)
    {
        var customer = await _db.Customers.FirstAsync(x => x.Id == customerId);
        var needed = AccountingLabels.IsSaleSide(kind) ? PartyType.Customer : PartyType.Supplier;
        if (customer.PartyType != needed && customer.PartyType != PartyType.Both) customer.PartyType = PartyType.Both;
        if (customer.Status == CustomerStatus.Lead) customer.Status = CustomerStatus.Active;
    }
}
