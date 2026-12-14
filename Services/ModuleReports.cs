using KarakusAluminyum.Web.Areas.Admin.Models;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Documents;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Services;

// Her modülün kendi raporu: liste sayfasının üstündeki özet, yazdırılabilir ayrıntılı rapor ve CSV aynı veriden üretilir.
public sealed record ModuleBreakdown(string Title, IReadOnlyList<BarRow> Rows);
public sealed record ModuleReport(ModuleDefinition Module, ReportRange Range, IReadOnlyList<KpiVm> Kpis, IReadOnlyList<ModuleBreakdown> Breakdowns,
    IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows, IReadOnlyList<int> NumberColumns);

public sealed record ModuleDefinition(string Key, string Title, string ListUrl, string Roles, string RecordsTitle, string DateNote)
{
    public bool Allows(System.Security.Claims.ClaimsPrincipal user) => Roles.Split(',').Any(user.IsInRole);
}

public static class ModuleReports
{
    private const string Business = "Admin,Editor";
    private const string Accounting = "Admin,Accountant";

    public static readonly ModuleDefinition[] All =
    {
        new("teklifler", "Teklifler", "/yonetim/crm/teklifler", Business, "Teklifler", "teklifin oluşturulduğu güne göre"),
        new("sozlesmeler", "Sözleşmeler", "/yonetim/sozlesmeler", Business, "Sözleşmeler", "sözleşme tarihine göre"),
        new("siparisler", "Siparişler", "/yonetim/siparisler", Business, "Siparişler", "sipariş tarihine göre"),
        new("servis", "Servis", "/yonetim/servis", Business, "Servis talepleri", "talebin alındığı güne göre"),
        new("kesif", "Keşifler", "/yonetim/kesif", Business, "Keşifler", "keşfin açıldığı güne göre"),
        new("musteriler", "Müşteriler", "/yonetim/crm/musteriler", "Admin,Editor,Accountant", "Yeni müşteriler", "kartın açıldığı güne göre"),
        new("mesajlar", "İletişim mesajları", "/yonetim/mesajlar", Business, "Mesajlar", "mesajın geldiği güne göre"),
        new("faturalar", "Faturalar", "/yonetim/muhasebe/faturalar", Accounting, "Faturalar", "fatura tarihine göre; iptaller hariç"),
        new("giderler", "Giderler", "/yonetim/muhasebe/giderler", Accounting, "Giderler", "gider tarihine göre; iptaller hariç"),
        new("kasa-banka", "Kasa ve banka", "/yonetim/muhasebe/kasa-banka", Accounting, "Hareketler", "hareket tarihine göre; iptaller hariç")
    };

    public static ModuleDefinition? Find(string? key) => All.FirstOrDefault(x => x.Key == key);
}

public sealed class ModuleReportService
{
    private const int MaxRows = 2000;
    private readonly AppDbContext _db;
    public ModuleReportService(AppDbContext db) => _db = db;

    private static string M(decimal v) => TurkishNumbers.Money(v);
    private static string N(decimal v) => v.ToString("N2", TurkishNumbers.Culture);
    private static string C(int v) => v.ToString("N0", TurkishNumbers.Culture);
    private static string D(DateOnly? d) => d?.ToString("dd.MM.yyyy") ?? "";
    private static string D(DateTime utc) => (utc + ReportRange.Offset).ToString("dd.MM.yyyy");
    private static decimal? Rate(int part, int whole) => whole == 0 ? null : Math.Round(part * 100m / whole, 1, MidpointRounding.AwayFromZero);
    private static string Pct(decimal? v) => v is null ? "-" : "%" + v.Value.ToString("0.#", TurkishNumbers.Culture);
    private static KpiVm Kpi(string label, int current, int? previous = null) => new(label, C(current), current, previous);
    private static KpiVm Money(string label, decimal current, decimal? previous = null) => new(label, M(current), current, previous);

    private static List<BarRow> Count<T>(IEnumerable<T> rows, Func<T, string> key, int take = 10) => rows.GroupBy(key).Select(g => new { g.Key, Count = g.Count() })
        .OrderByDescending(x => x.Count).Take(take).Select(x => new BarRow(x.Key, x.Count, C(x.Count))).ToList();
    private static List<BarRow> Sum<T>(IEnumerable<T> rows, Func<T, string> key, Func<T, decimal> value, int take = 10) => rows.GroupBy(key).Select(g => new { g.Key, Total = g.Sum(value) })
        .Where(x => x.Total != 0).OrderByDescending(x => x.Total).Take(take).Select(x => new BarRow(x.Key, x.Total, M(x.Total))).ToList();

    public Task<ModuleReport> BuildAsync(ModuleDefinition module, ReportRange range) => module.Key switch
    {
        "teklifler" => QuotesAsync(module, range),
        "sozlesmeler" => ContractsAsync(module, range),
        "siparisler" => OrdersAsync(module, range),
        "servis" => ServiceAsync(module, range),
        "kesif" => SurveysAsync(module, range),
        "musteriler" => CustomersAsync(module, range),
        "mesajlar" => MessagesAsync(module, range),
        "faturalar" => InvoicesAsync(module, range),
        "giderler" => ExpensesAsync(module, range),
        _ => CashAsync(module, range)
    };

    private async Task<ModuleReport> QuotesAsync(ModuleDefinition m, ReportRange r)
    {
        var p = r.Previous;
        var rows = await _db.Quotes.AsNoTracking().Where(x => x.CreatedUtc >= r.FromUtc && x.CreatedUtc < r.ToUtc).OrderByDescending(x => x.CreatedUtc)
            .Select(x => new { x.QuoteNumber, x.CreatedUtc, x.Title, x.Status, x.GrandTotal, x.LostReason, Customer = x.Customer!.Name, x.Customer.Source }).ToListAsync();
        var prev = await _db.Quotes.AsNoTracking().Where(x => x.CreatedUtc >= p.FromUtc && x.CreatedUtc < p.ToUtc).Select(x => new { x.Status, x.GrandTotal }).ToListAsync();
        static bool Won(QuoteStatus s) => s is QuoteStatus.Accepted or QuoteStatus.Converted;
        var offered = rows.Where(x => x.Status != QuoteStatus.Draft).ToList();
        return new(m, r, new[]
        {
            Kpi("Teklif", rows.Count, prev.Count), Money("Teklif tutarı", rows.Sum(x => x.GrandTotal), prev.Sum(x => x.GrandTotal)),
            Money("Kabul edilen tutar", rows.Where(x => Won(x.Status)).Sum(x => x.GrandTotal), prev.Where(x => Won(x.Status)).Sum(x => x.GrandTotal)),
            new KpiVm("Kabul oranı", Pct(ReportService.AcceptanceRate(rows.Select(x => x.Status))), ReportService.AcceptanceRate(rows.Select(x => x.Status)) ?? 0, ReportService.AcceptanceRate(prev.Select(x => x.Status)), true)
        }, new[]
        {
            new ModuleBreakdown("Duruma göre", Count(rows, x => ReportService.QuoteStatusLabel(x.Status))),
            new ModuleBreakdown("Müşteri kaynağına göre kabul edilen tutar", Sum(offered.Where(x => Won(x.Status)), x => CustomerSources.Normalize(x.Source), x => x.GrandTotal)),
            new ModuleBreakdown("Kayıp nedenleri", Count(rows.Where(x => x.Status is QuoteStatus.Rejected or QuoteStatus.Expired), x => x.LostReason ?? (x.Status == QuoteStatus.Expired ? "Süresi doldu" : "Belirtilmedi")))
        }, new[] { "No", "Tarih", "Müşteri", "Başlık", "Durum", "Tutar" },
        rows.Take(MaxRows).Select(x => new[] { x.QuoteNumber, D(x.CreatedUtc), x.Customer, x.Title, ReportService.QuoteStatusLabel(x.Status), N(x.GrandTotal) }).ToList(), new[] { 5 });
    }

    private async Task<ModuleReport> ContractsAsync(ModuleDefinition m, ReportRange r)
    {
        var p = r.Previous;
        var rows = await _db.Contracts.AsNoTracking().Where(x => x.DocumentDate >= r.FromUtc && x.DocumentDate < r.ToUtc).OrderByDescending(x => x.DocumentDate)
            .Select(x => new { x.ContractNumber, x.DocumentDate, x.BuyerName, x.Title, x.Status, x.TotalAmount }).ToListAsync();
        var prev = await _db.Contracts.AsNoTracking().Where(x => x.DocumentDate >= p.FromUtc && x.DocumentDate < p.ToUtc).Select(x => new { x.Status, x.TotalAmount }).ToListAsync();
        static string Label(ContractStatus s) => s switch { ContractStatus.Signed => "İmzalandı", ContractStatus.Cancelled => "İptal", _ => "Taslak" };
        var signed = rows.Where(x => x.Status == ContractStatus.Signed).ToList();
        return new(m, r, new[]
        {
            Kpi("Sözleşme", rows.Count, prev.Count), Kpi("İmzalanan", signed.Count, prev.Count(x => x.Status == ContractStatus.Signed)),
            Money("İmzalı sözleşme bedeli", signed.Sum(x => x.TotalAmount), prev.Where(x => x.Status == ContractStatus.Signed).Sum(x => x.TotalAmount)),
            Money("Ortalama imzalı bedel", signed.Count == 0 ? 0 : Math.Round(signed.Average(x => x.TotalAmount), 2))
        }, new[]
        {
            new ModuleBreakdown("Duruma göre", Count(rows, x => Label(x.Status))),
            new ModuleBreakdown("En yüksek bedelli alıcılar", Sum(signed, x => x.BuyerName, x => x.TotalAmount))
        }, new[] { "No", "Tarih", "Alıcı", "Konu", "Durum", "Bedel" },
        rows.Take(MaxRows).Select(x => new[] { x.ContractNumber, D(x.DocumentDate), x.BuyerName, x.Title, Label(x.Status), N(x.TotalAmount) }).ToList(), new[] { 5 });
    }

    private async Task<ModuleReport> OrdersAsync(ModuleDefinition m, ReportRange r)
    {
        var (from, to, p) = (r.FromDate, r.ToDate, r.Previous);
        var today = PrintDates.Today;
        var rows = await _db.ProductionOrders.AsNoTracking().Where(x => x.OrderDate >= from && x.OrderDate <= to).OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
            .Select(x => new { x.OrderNumber, x.OrderDate, x.Title, x.Status, x.PlannedShipDate, x.DeliveredOn, Customer = x.Customer!.Name, Installer = x.Installer == null ? null : x.Installer.Name,
                Value = x.Contract != null ? x.Contract.TotalAmount : x.Quote != null ? x.Quote.GrandTotal : 0m }).ToListAsync();
        var prev = await _db.ProductionOrders.CountAsync(x => x.OrderDate >= p.FromDate && x.OrderDate <= p.ToDate && x.Status != OrderStatus.Cancelled);
        var delivered = await _db.ProductionOrders.CountAsync(x => x.DeliveredOn >= from && x.DeliveredOn <= to);
        var prevDelivered = await _db.ProductionOrders.CountAsync(x => x.DeliveredOn >= p.FromDate && x.DeliveredOn <= p.ToDate);
        var active = rows.Where(x => x.Status != OrderStatus.Cancelled).ToList();
        return new(m, r, new[]
        {
            Kpi("Yeni sipariş", active.Count, prev), Money("Sipariş tutarı", active.Sum(x => x.Value)), Kpi("Teslim edilen", delivered, prevDelivered),
            Kpi("Geciken (bu dönemin siparişleri)", active.Count(x => x.PlannedShipDate < today && x.Status != OrderStatus.Delivered))
        }, new[]
        {
            new ModuleBreakdown("Duruma göre", rows.GroupBy(x => x.Status).OrderBy(g => g.Key).Select(g => new BarRow(OrderStatuses.Label(g.Key), g.Count(), C(g.Count()))).ToList()),
            new ModuleBreakdown("Montaj ekibine göre", Count(active, x => x.Installer ?? "Atanmadı")),
            new ModuleBreakdown("En yüksek tutarlı müşteriler", Sum(active, x => x.Customer, x => x.Value))
        }, new[] { "No", "Tarih", "Müşteri", "Başlık", "Durum", "Sevk", "Teslim", "Tutar" },
        rows.Take(MaxRows).Select(x => new[] { x.OrderNumber, D(x.OrderDate), x.Customer, x.Title, OrderStatuses.Label(x.Status), D(x.PlannedShipDate), D(x.DeliveredOn), N(x.Value) }).ToList(), new[] { 7 });
    }

    private async Task<ModuleReport> ServiceAsync(ModuleDefinition m, ReportRange r)
    {
        var (from, to, p) = (r.FromDate, r.ToDate, r.Previous);
        var rows = await _db.ServiceRequests.AsNoTracking().Where(x => x.ReceivedOn >= from && x.ReceivedOn <= to).OrderByDescending(x => x.ReceivedOn).ThenByDescending(x => x.Id)
            .Select(x => new { x.Number, x.ReceivedOn, x.Category, x.Status, x.Warranty, x.CompletedOn, x.Channel, Customer = x.Customer!.Name, Installer = x.Installer == null ? null : x.Installer.Name }).ToListAsync();
        var prev = await _db.ServiceRequests.CountAsync(x => x.ReceivedOn >= p.FromDate && x.ReceivedOn <= p.ToDate);
        var done = rows.Where(x => x.CompletedOn is not null).ToList();
        var days = done.Count == 0 ? (decimal?)null : Math.Round((decimal)done.Average(x => x.CompletedOn!.Value.DayNumber - x.ReceivedOn.DayNumber), 1);
        return new(m, r, new[]
        {
            Kpi("Servis talebi", rows.Count, prev), Kpi("Tamamlanan", rows.Count(x => x.Status == ServiceStatus.Completed)),
            Kpi("Açık / planlı", rows.Count(x => x.Status is ServiceStatus.Open or ServiceStatus.Scheduled)),
            new KpiVm("Ortalama kapanma süresi", days is null ? "-" : days.Value.ToString("0.#", TurkishNumbers.Culture) + " gün", days ?? 0, null)
        }, new[]
        {
            new ModuleBreakdown("Konuya göre", Count(rows, x => x.Category)),
            new ModuleBreakdown("Duruma göre", rows.GroupBy(x => x.Status).OrderBy(g => g.Key).Select(g => new BarRow(ServiceLabels.Label(g.Key), g.Count(), C(g.Count()))).ToList()),
            new ModuleBreakdown("Garantiye göre", rows.GroupBy(x => x.Warranty).OrderBy(g => g.Key).Select(g => new BarRow(ServiceLabels.Label(g.Key), g.Count(), C(g.Count()))).ToList()),
            new ModuleBreakdown("Ekibe göre", Count(rows, x => x.Installer ?? "Atanmadı"))
        }, new[] { "No", "Tarih", "Müşteri", "Konu", "Kanal", "Garanti", "Durum", "Tamamlanma" },
        rows.Take(MaxRows).Select(x => new[] { x.Number, D(x.ReceivedOn), x.Customer, x.Category, x.Channel, ServiceLabels.Label(x.Warranty), ServiceLabels.Label(x.Status), D(x.CompletedOn) }).ToList(), Array.Empty<int>());
    }

    private async Task<ModuleReport> SurveysAsync(ModuleDefinition m, ReportRange r)
    {
        var p = r.Previous;
        var rows = await _db.SiteSurveys.AsNoTracking().Where(x => x.CreatedUtc >= r.FromUtc && x.CreatedUtc < r.ToUtc).OrderByDescending(x => x.CreatedUtc)
            .Select(x => new { x.Number, x.CreatedUtc, x.PlannedOn, x.Status, x.Surveyor, x.DrawingListId, FromWeb = x.ContactMessageId != null, Customer = x.Customer!.Name, Lines = x.Lines.Count }).ToListAsync();
        var prev = await _db.SiteSurveys.CountAsync(x => x.CreatedUtc >= p.FromUtc && x.CreatedUtc < p.ToUtc);
        return new(m, r, new[]
        {
            Kpi("Keşif", rows.Count, prev), Kpi("Yapıldı", rows.Count(x => x.Status == SurveyStatus.Done)), Kpi("Çizime aktarılan", rows.Count(x => x.DrawingListId != null)),
            Kpi("Web talebinden", rows.Count(x => x.FromWeb))
        }, new[]
        {
            new ModuleBreakdown("Duruma göre", rows.GroupBy(x => x.Status).OrderBy(g => g.Key).Select(g => new BarRow(SurveyLabels.Label(g.Key), g.Count(), C(g.Count()))).ToList()),
            new ModuleBreakdown("Keşfe gidene göre", Count(rows, x => string.IsNullOrWhiteSpace(x.Surveyor) ? "Belirtilmedi" : x.Surveyor!))
        }, new[] { "No", "Açılış", "Randevu", "Müşteri", "Keşfe giden", "Ölçü", "Durum" },
        rows.Take(MaxRows).Select(x => new[] { x.Number, D(x.CreatedUtc), D(x.PlannedOn), x.Customer, x.Surveyor ?? "", x.Lines.ToString(), SurveyLabels.Label(x.Status) }).ToList(), new[] { 5 });
    }

    private async Task<ModuleReport> CustomersAsync(ModuleDefinition m, ReportRange r)
    {
        var p = r.Previous;
        var rows = await _db.Customers.AsNoTracking().Where(x => x.CreatedUtc >= r.FromUtc && x.CreatedUtc < r.ToUtc).OrderByDescending(x => x.CreatedUtc)
            .Select(x => new { x.Name, x.CreatedUtc, x.Kind, x.PartyType, x.Source, x.City, x.District, Quotes = x.Quotes.Count }).ToListAsync();
        var prev = await _db.Customers.CountAsync(x => x.CreatedUtc >= p.FromUtc && x.CreatedUtc < p.ToUtc);
        static string Kind(CustomerKind k) => k == CustomerKind.Company ? "Firma" : "Bireysel";
        static string Party(PartyType t) => t switch { PartyType.Supplier => "Tedarikçi", PartyType.Both => "Müşteri ve tedarikçi", _ => "Müşteri" };
        return new(m, r, new[]
        {
            Kpi("Yeni kart", rows.Count, prev), Kpi("Bireysel", rows.Count(x => x.Kind == CustomerKind.Individual)), Kpi("Firma", rows.Count(x => x.Kind == CustomerKind.Company)),
            new KpiVm("Teklif verilen", $"{C(rows.Count(x => x.Quotes > 0))} ({Pct(Rate(rows.Count(x => x.Quotes > 0), rows.Count))})", rows.Count(x => x.Quotes > 0), null)
        }, new[]
        {
            new ModuleBreakdown("Kaynağa göre", Count(rows, x => CustomerSources.Normalize(x.Source))),
            new ModuleBreakdown("İlçe / şehre göre", Count(rows, x => string.IsNullOrWhiteSpace(x.District) ? x.City ?? "Belirtilmedi" : x.District!)),
            new ModuleBreakdown("Cari türüne göre", Count(rows, x => Party(x.PartyType)))
        }, new[] { "Ad", "Açılış", "Tür", "Cari türü", "Kaynak", "Yer", "Teklif" },
        rows.Take(MaxRows).Select(x => new[] { x.Name, D(x.CreatedUtc), Kind(x.Kind), Party(x.PartyType), CustomerSources.Normalize(x.Source), string.Join(" / ", new[] { x.District, x.City }.Where(v => !string.IsNullOrWhiteSpace(v))), x.Quotes.ToString() }).ToList(), new[] { 6 });
    }

    private async Task<ModuleReport> MessagesAsync(ModuleDefinition m, ReportRange r)
    {
        var p = r.Previous;
        var rows = await _db.ContactMessages.AsNoTracking().Where(x => x.CreatedUtc >= r.FromUtc && x.CreatedUtc < r.ToUtc).OrderByDescending(x => x.CreatedUtc)
            .Select(x => new { x.Name, x.CreatedUtc, x.Service, x.ProjectLocation, x.IsRead }).ToListAsync();
        var prev = await _db.ContactMessages.CountAsync(x => x.CreatedUtc >= p.FromUtc && x.CreatedUtc < p.ToUtc);
        var surveys = await _db.SiteSurveys.CountAsync(x => x.ContactMessageId != null && _db.ContactMessages.Any(c => c.Id == x.ContactMessageId && c.CreatedUtc >= r.FromUtc && c.CreatedUtc < r.ToUtc));
        return new(m, r, new[]
        {
            Kpi("Mesaj", rows.Count, prev), Kpi("Okunmamış", rows.Count(x => !x.IsRead)),
            new KpiVm("Keşfe dönen", $"{C(surveys)} ({Pct(Rate(surveys, rows.Count))})", surveys, null)
        }, new[]
        {
            new ModuleBreakdown("Hizmete göre", Count(rows, x => string.IsNullOrWhiteSpace(x.Service) ? "Belirtilmedi" : x.Service!)),
            new ModuleBreakdown("Proje yerine göre", Count(rows, x => string.IsNullOrWhiteSpace(x.ProjectLocation) ? "Belirtilmedi" : x.ProjectLocation!))
        }, new[] { "Tarih", "Ad", "Hizmet", "Proje yeri", "Okundu" },
        rows.Take(MaxRows).Select(x => new[] { D(x.CreatedUtc), x.Name, x.Service ?? "", x.ProjectLocation ?? "", x.IsRead ? "Evet" : "Hayır" }).ToList(), Array.Empty<int>());
    }

    private async Task<ModuleReport> InvoicesAsync(ModuleDefinition m, ReportRange r)
    {
        var (from, to, p) = (r.FromDate, r.ToDate, r.Previous);
        var rows = await _db.Invoices.AsNoTracking().Where(x => x.Status != InvoiceStatus.Cancelled && x.Date >= from && x.Date <= to).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .Select(x => new { x.Number, x.Date, x.DueDate, x.Kind, x.Status, x.Net, x.VatTotal, x.GrandTotal, x.ExchangeRate, x.Currency, Customer = x.Customer!.Name }).ToListAsync();
        var prev = await _db.Invoices.AsNoTracking().Where(x => x.Status == InvoiceStatus.Approved && x.Date >= p.FromDate && x.Date <= p.ToDate).Select(x => new { x.Kind, x.Net, x.ExchangeRate }).ToListAsync();
        decimal Try(decimal v, decimal rate) => Math.Round(v * rate, 2, MidpointRounding.AwayFromZero);
        var approved = rows.Where(x => x.Status == InvoiceStatus.Approved).ToList();
        decimal Side(IEnumerable<(InvoiceKind Kind, decimal Net, decimal Rate)> list, InvoiceKind main, InvoiceKind back) => list.Where(x => x.Kind == main).Sum(x => Try(x.Net, x.Rate)) - list.Where(x => x.Kind == back).Sum(x => Try(x.Net, x.Rate));
        var now = approved.Select(x => (x.Kind, x.Net, x.ExchangeRate)).ToList();
        var before = prev.Select(x => (x.Kind, x.Net, x.ExchangeRate)).ToList();
        bool IsSale(InvoiceKind k) => k is InvoiceKind.Sale or InvoiceKind.SaleReturn;
        return new(m, r, new[]
        {
            Money("Satış (KDV hariç)", Side(now, InvoiceKind.Sale, InvoiceKind.SaleReturn), Side(before, InvoiceKind.Sale, InvoiceKind.SaleReturn)),
            Money("Alış (KDV hariç)", Side(now, InvoiceKind.Purchase, InvoiceKind.PurchaseReturn), Side(before, InvoiceKind.Purchase, InvoiceKind.PurchaseReturn)),
            Money("Hesaplanan KDV", approved.Where(x => x.Kind == InvoiceKind.Sale).Sum(x => Try(x.VatTotal, x.ExchangeRate)) - approved.Where(x => x.Kind == InvoiceKind.SaleReturn).Sum(x => Try(x.VatTotal, x.ExchangeRate))),
            Kpi("Taslak fatura", rows.Count(x => x.Status == InvoiceStatus.Draft))
        }, new[]
        {
            new ModuleBreakdown("Türe göre (onaylı, KDV hariç)", Sum(approved, x => AccountingLabels.Label(x.Kind), x => Try(x.Net, x.ExchangeRate))),
            new ModuleBreakdown("Satış yapılan cariler", Sum(approved.Where(x => IsSale(x.Kind)), x => x.Customer, x => (x.Kind == InvoiceKind.SaleReturn ? -1 : 1) * Try(x.Net, x.ExchangeRate))),
            new ModuleBreakdown("Alış yapılan cariler", Sum(approved.Where(x => !IsSale(x.Kind)), x => x.Customer, x => (x.Kind == InvoiceKind.PurchaseReturn ? -1 : 1) * Try(x.Net, x.ExchangeRate)))
        }, new[] { "Tarih", "No", "Tür", "Cari", "Durum", "Vade", "KDV hariç", "KDV", "Toplam", "Para birimi" },
        rows.Take(MaxRows).Select(x => new[] { D(x.Date), x.Number ?? "", AccountingLabels.Label(x.Kind), x.Customer, AccountingLabels.Label(x.Status), D(x.DueDate), N(x.Net), N(x.VatTotal), N(x.GrandTotal), x.Currency }).ToList(), new[] { 6, 7, 8 });
    }

    private async Task<ModuleReport> ExpensesAsync(ModuleDefinition m, ReportRange r)
    {
        var (from, to, p) = (r.FromDate, r.ToDate, r.Previous);
        var rows = await _db.Expenses.AsNoTracking().Where(x => !x.IsCancelled && x.Date >= from && x.Date <= to).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .Select(x => new { x.Date, x.Description, x.DocumentNumber, x.Net, x.Vat, x.Total, Category = x.Category!.Name, Account = x.Account == null ? null : x.Account.Name, Supplier = x.Customer == null ? null : x.Customer.Name, Project = x.Project == null ? null : x.Project.Name }).ToListAsync();
        var prev = await _db.Expenses.AsNoTracking().Where(x => !x.IsCancelled && x.Date >= p.FromDate && x.Date <= p.ToDate).SumAsync(x => (decimal?)x.Net) ?? 0;
        static string Pay(string? account, string? supplier) => account is not null ? "Peşin" : supplier is not null ? "Veresiye" : "Vadeli";
        return new(m, r, new[]
        {
            Money("Gider (KDV hariç)", rows.Sum(x => x.Net), prev), Money("KDV", rows.Sum(x => x.Vat)), Money("Toplam (KDV dahil)", rows.Sum(x => x.Total)), Kpi("Kayıt", rows.Count)
        }, new[]
        {
            new ModuleBreakdown("Kategoriye göre", Sum(rows, x => x.Category, x => x.Net)),
            new ModuleBreakdown("Ödeme şekline göre", Sum(rows, x => Pay(x.Account, x.Supplier), x => x.Total)),
            new ModuleBreakdown("Projeye göre", Sum(rows.Where(x => x.Project is not null), x => x.Project!, x => x.Net))
        }, new[] { "Tarih", "Kategori", "Açıklama", "Belge", "Ödeme", "Proje", "KDV hariç", "KDV", "Toplam" },
        rows.Take(MaxRows).Select(x => new[] { D(x.Date), x.Category, x.Description, x.DocumentNumber ?? "", Pay(x.Account, x.Supplier), x.Project ?? "", N(x.Net), N(x.Vat), N(x.Total) }).ToList(), new[] { 6, 7, 8 });
    }

    private async Task<ModuleReport> CashAsync(ModuleDefinition m, ReportRange r)
    {
        var (from, to, p) = (r.FromDate, r.ToDate, r.Previous);
        var rows = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Date >= from && x.Date <= to).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id)
            .Select(x => new { x.Date, x.Kind, x.IsIn, x.Amount, x.AmountTry, x.Description, Account = x.Account!.Name, x.Account.Currency, Party = x.Customer != null ? x.Customer.Name : x.Employee != null ? x.Employee.Name : null }).ToListAsync();
        var prev = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Kind != CashKind.Transfer && x.Date >= p.FromDate && x.Date <= p.ToDate).Select(x => new { x.IsIn, x.AmountTry }).ToListAsync();
        // Virman hesaplar arası taşımadır; giriş-çıkış toplamlarına sayılmaz, tabloda görünür.
        var real = rows.Where(x => x.Kind != CashKind.Transfer).ToList();
        decimal In = real.Where(x => x.IsIn).Sum(x => x.AmountTry), Out = real.Where(x => !x.IsIn).Sum(x => x.AmountTry);
        decimal PrevIn = prev.Where(x => x.IsIn).Sum(x => x.AmountTry), PrevOut = prev.Where(x => !x.IsIn).Sum(x => x.AmountTry);
        return new(m, r, new[]
        {
            Money("Giriş", In, PrevIn), Money("Çıkış", Out, PrevOut), Money("Net", In - Out, PrevIn - PrevOut), Kpi("Hareket", rows.Count)
        }, new[]
        {
            new ModuleBreakdown("Giriş türleri", Sum(real.Where(x => x.IsIn), x => AccountingLabels.Label(x.Kind), x => x.AmountTry)),
            new ModuleBreakdown("Çıkış türleri", Sum(real.Where(x => !x.IsIn), x => AccountingLabels.Label(x.Kind), x => x.AmountTry)),
            new ModuleBreakdown("Hesaba göre net", rows.GroupBy(x => x.Account).Select(g => new { g.Key, Total = g.Sum(x => x.IsIn ? x.AmountTry : -x.AmountTry) }).OrderByDescending(x => x.Total).Select(x => new BarRow(x.Key, x.Total, M(x.Total))).ToList())
        }, new[] { "Tarih", "Hesap", "Tür", "Cari / personel", "Açıklama", "Giriş", "Çıkış", "Para birimi" },
        rows.Take(MaxRows).Select(x => new[] { D(x.Date), x.Account, AccountingLabels.Label(x.Kind), x.Party ?? "", x.Description ?? "", x.IsIn ? N(x.Amount) : "", x.IsIn ? "" : N(x.Amount), x.Currency }).ToList(), new[] { 5, 6 });
    }
}
