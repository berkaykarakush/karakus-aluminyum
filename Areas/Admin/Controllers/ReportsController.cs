using System.Text;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Kapsamlı rapor: teklif, sözleşme, sipariş, servis, web ve ön muhasebe. Ön muhasebe bölümünü Admin ve muhasebe görür;
// yalnızca muhasebe rolündeki kullanıcı yalnızca ön muhasebe bölümünü görür.
[Area("Admin"), Authorize(Roles = "Admin,Editor,Accountant"), Route("yonetim/raporlar")]
public sealed class ReportsController : Controller
{
    private readonly ReportService _reports;
    private readonly ModuleReportService _modules;
    private readonly SiteSettingsProvider _settings;
    public ReportsController(ReportService reports, ModuleReportService modules, SiteSettingsProvider settings) { _reports = reports; _modules = modules; _settings = settings; }

    // Modül raporu: liste sayfasındaki özetin ayrıntısı; özet, dağılımlar ve dönemin tüm kayıtları (yazdırılabilir).
    [HttpGet("modul/{modul}")]
    public async Task<IActionResult> Module(string modul, string? aralik, string? bas, string? bit)
    {
        var module = ModuleReports.Find(modul);
        if (module is null) return NotFound();
        if (!module.Allows(User)) return Forbid();
        return View(await _modules.BuildAsync(module, ReportRange.Parse(aralik ?? "buay", bas, bit)));
    }

    [HttpGet("modul/{modul}/csv")]
    public async Task<IActionResult> ModuleCsv(string modul, string? aralik, string? bas, string? bit)
    {
        var module = ModuleReports.Find(modul);
        if (module is null) return NotFound();
        if (!module.Allows(User)) return Forbid();
        var report = await _modules.BuildAsync(module, ReportRange.Parse(aralik ?? "buay", bas, bit));
        var csv = new StringBuilder();
        csv.AppendLine($"{Cell(module.Title)} raporu;{report.Range.FromText};{report.Range.ToText}");
        csv.AppendLine().AppendLine("Özet");
        foreach (var kpi in report.Kpis) csv.AppendLine($"{Cell(kpi.Label)};{kpi.Current.ToString(TurkishNumbers.Culture)}");
        foreach (var part in report.Breakdowns)
        {
            csv.AppendLine().AppendLine(Cell(part.Title));
            foreach (var row in part.Rows) csv.AppendLine($"{Cell(row.Label)};{row.Value.ToString(TurkishNumbers.Culture)}");
        }
        csv.AppendLine().AppendLine(Cell(module.RecordsTitle)).AppendLine(string.Join(";", report.Columns.Select(Cell)));
        // Tutar sütunları sayı olarak kalır (eksi tutar formül sayılıp bozulmasın).
        foreach (var row in report.Rows) csv.AppendLine(string.Join(";", row.Select((v, i) => report.NumberColumns.Contains(i) ? v.Replace(".", "") : Cell(v))));
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", $"rapor-{module.Key}-{report.Range.FromText}-{report.Range.ToText}.csv");
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? aralik, string? bas, string? bit)
    {
        var settings = await _settings.GetAsync();
        ViewBag.Ga4Connected = !string.IsNullOrWhiteSpace(settings.Ga4MeasurementId);
        ViewBag.PixelConnected = !string.IsNullOrWhiteSpace(settings.MetaPixelId);
        ViewBag.Business = SeesBusiness;
        return View(await _reports.BuildAsync(ReportRange.Parse(aralik, bas, bit), SeesAccounting));
    }

    [HttpGet("csv")]
    public async Task<IActionResult> Csv(string? bolum, string? aralik, string? bas, string? bit)
    {
        if (bolum == "muhasebe" ? !SeesAccounting : !SeesBusiness) return Forbid();
        var report = await _reports.BuildAsync(ReportRange.Parse(aralik, bas, bit), bolum == "muhasebe");
        var (name, sections) = bolum switch
        {
            "muhasebe" when report.Accounting is { } a => ("muhasebe", new (string, IReadOnlyList<BarRow>)[] {
                ("Özet", new List<BarRow> { new("Gelir (KDV hariç)", a.Revenue, ""), new("Maliyet ve gider", a.Costs, ""), new("Kâr / zarar", a.Profit, ""), new("Nakit giriş", a.CashIn, ""), new("Nakit çıkış", a.CashOut, ""),
                    new("Hesaplanan KDV", a.SaleVat, ""), new("İndirilecek KDV", a.PurchaseVat, ""), new("Alacak (bugün)", a.Receivable, ""), new("Borç (bugün)", a.Payable, "") }),
                ("Gelir-gider kalemleri", new List<BarRow> { new("Satışlar", a.Sales, ""), new("Satış iadeleri", a.SaleReturns, ""), new("Alışlar", a.Purchases, ""), new("Alış iadeleri", a.PurchaseReturns, ""), new("Giderler", a.Expenses, ""), new("Maaş ve avans", a.Salaries, "") }),
                ("Gider kategorileri", a.ExpensesByCategory), ("Satış yapılan cariler", a.TopCustomers), ("Alış yapılan cariler", a.TopSuppliers), ("Nakit hareket türleri", a.CashByKind) }),
            "operasyon" when report.Operations is { } o => ("operasyon", new (string, IReadOnlyList<BarRow>)[] {
                ("Özet", new List<BarRow> { new("Yeni sipariş", o.NewOrders, ""), new("Yeni sipariş tutarı", o.NewOrderValue, ""), new("Teslim edilen", o.Delivered, ""), new("Geciken açık sipariş (bugün)", o.LateOpen, ""), new("İptal edilen sipariş", o.Cancelled, ""),
                    new("Keşif", o.Surveys, ""), new("Yapılan keşif", o.SurveysDone, ""), new("Servis talebi", o.ServiceRequests, ""), new("Tamamlanan servis", o.ServicesCompleted, ""), new("Açık servis (bugün)", o.ServicesOpen, "") }),
                ("Duruma göre yeni siparişler", o.OrdersByStatus), ("Konuya göre servis", o.ServicesByCategory), ("Garantiye göre servis", o.ServicesByWarranty), ("Keşfe gidene göre", o.SurveysBySurveyor) }),
            "donusum" => ("donusum", new (string, IReadOnlyList<BarRow>)[] {
                ("Huni", report.Conversion.Funnel.Select(f => new BarRow(f.Label, f.Count, f.Count.ToString())).ToList()),
                ("Kaynağa göre kabul edilen teklif tutarı", report.Conversion.BySource.Select(x => new BarRow(x.Source, x.AcceptedTotal, $"{x.Accepted}/{x.Quotes}")).ToList()),
                ("Kayıp nedenleri", report.Conversion.LostReasons), ("Tercih edilen rakipler", report.Conversion.Competitors) }),
            "uretim" => ("uretim", new (string, IReadOnlyList<BarRow>)[] { ("Ürün türüne göre adet", report.Production.UnitsByCategory), ("Cam tipine göre alan", report.Production.GlassByType) }),
            "iletisim" => ("iletisim", new (string, IReadOnlyList<BarRow>)[] { ("Hizmete göre mesaj", report.Contact.ByService) }),
            "web" => ("web", new (string, IReadOnlyList<BarRow>)[] { ("En çok görüntülenen sayfalar", report.Web.TopPages), ("Kaynaklar", report.Web.Sources), ("Cihazlar", report.Web.Devices), ("Olaylar", report.Web.Events), ("Kaynağa göre form", report.Web.LeadsBySource) }),
            _ => ("satis", new (string, IReadOnlyList<BarRow>)[] { ("Duruma göre teklif", report.Sales.QuotesByStatus), ("En yüksek tutarlı müşteriler", report.Sales.TopCustomers), ("Ödeme planı", report.Sales.PaymentsByKind), ("Duruma göre sözleşme", report.Sales.ContractsByStatus) })
        };

        var csv = new StringBuilder();
        csv.AppendLine($"Tarih aralığı;{report.Range.FromText};{report.Range.ToText}");
        foreach (var (title, rows) in sections)
        {
            csv.AppendLine().AppendLine(Cell(title));
            foreach (var row in rows) csv.AppendLine($"{Cell(row.Label)};{row.Value.ToString(TurkishNumbers.Culture)}");
        }
        // Excel'in Türkçe karakterleri doğru açması için BOM eklenir.
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", $"rapor-{name}-{report.Range.FromText}-{report.Range.ToText}.csv");
    }

    private bool SeesBusiness => User.IsInRole("Admin") || User.IsInRole("Editor");
    private bool SeesAccounting => User.IsInRole("Admin") || User.IsInRole("Accountant");

    // Excel'de formül olarak çalışmasın diye kullanıcı verisi korunur.
    public static string Cell(string value)
    {
        var clean = value.Replace("\"", "\"\"");
        if (clean.Length > 0 && "=+-@\t\r".Contains(clean[0])) clean = "'" + clean;
        return clean.Contains(';') || clean.Contains('"') || clean.Contains('\n') ? $"\"{clean}\"" : clean;
    }
}
