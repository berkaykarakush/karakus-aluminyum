using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Documents;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Services.Accounting;

// Ay sonu / yıl sonu dönem raporu: teklifler, satışlar, ön muhasebe ve cari durum tek belgede.
// Tutarlar TL'dir; satış, alış ve gider KDV hariç, cari bakiyeler KDV dahil ödenecek tutardır.
public sealed record PeriodRange(DateOnly From, DateOnly To, bool Yearly)
{
    private static readonly string[] Months = { "Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık" };
    public static string MonthName(int month) => Months[month - 1];

    public string Title => Yearly ? $"{From.Year} Yılı" : $"{MonthName(From.Month)} {From.Year}";
    public string Key => Yearly ? From.Year.ToString() : $"{From.Year}-{From.Month:00}";
    public string FileName => $"donem-raporu-{Key}";
    // Teklif ve sözleşme tarihleri UTC saklanır; Türkiye saatiyle gün sınırı (UTC+3).
    public DateTime FromUtc => From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-3);
    public DateTime ToUtc => To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-3);

    // tur=yil&yil=2026 veya ay=2026-11 (varsayılan: içinde bulunulan ay).
    public static PeriodRange Parse(string? tur, string? ay, int? yil, DateOnly today)
    {
        if (tur == "yil")
        {
            var year = yil is >= 2000 and <= 2100 ? yil.Value : today.Year;
            return new PeriodRange(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), true);
        }
        var first = new DateOnly(today.Year, today.Month, 1);
        if (!string.IsNullOrWhiteSpace(ay) && DateOnly.TryParseExact(ay + "-01", "yyyy-MM-dd", out var parsed) && parsed.Year is >= 2000 and <= 2100) first = parsed;
        return new PeriodRange(first, first.AddMonths(1).AddDays(-1), false);
    }
}

public sealed record PeriodQuote(int Id, string Number, DateOnly Date, string Customer, string Status, decimal Total);
public sealed record PeriodInvoice(int Id, string Number, DateOnly Date, string Customer, InvoiceKind Kind, decimal Net, decimal Vat, decimal Total);
public sealed record PeriodContract(int Id, string Number, DateOnly Date, string Customer, decimal Total);
public sealed record PeriodStatus(string Label, int Count, decimal Total);
public sealed record PeriodMonth(string Label, int Quotes, decimal QuoteTotal, decimal SignedTotal, decimal Revenue, decimal Costs, decimal CashIn, decimal CashOut)
{
    public decimal Profit => Revenue - Costs;
}

public sealed record PeriodReport(
    PeriodRange Range,
    int QuoteCount, decimal QuoteTotal, int AcceptedCount, decimal AcceptedTotal, IReadOnlyList<PeriodStatus> QuotesByStatus, IReadOnlyList<PeriodQuote> Quotes,
    IReadOnlyList<PeriodContract> Contracts, IReadOnlyList<PeriodInvoice> SalesInvoices, decimal SalesVat,
    ProfitRow Profit, VatRow Vat, decimal CashIn, decimal CashOut, IReadOnlyList<AccountBalance> Accounts,
    IReadOnlyList<CariPeriodRow> Cari, IReadOnlyList<PeriodMonth> Months)
{
    public decimal SignedTotal => Contracts.Sum(x => x.Total);
    public decimal Receivable => Cari.Where(x => x.Closing > 0).Sum(x => x.Closing);
    public decimal Payable => -Cari.Where(x => x.Closing < 0).Sum(x => x.Closing);
    public decimal CashTotal => Accounts.Where(x => x.Account.Currency == "TRY").Sum(x => x.Balance);
}

public sealed class PeriodReportService
{
    private readonly AppDbContext _db;
    private readonly AccountingQueries _queries;
    public PeriodReportService(AppDbContext db, AccountingQueries queries) => (_db, _queries) = (db, queries);

    private static DateOnly TrDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(3));
    private static bool Won(QuoteStatus s) => s is QuoteStatus.Accepted or QuoteStatus.Converted;

    public async Task<PeriodReport> BuildAsync(PeriodRange range)
    {
        var (fromUtc, toUtc) = (range.FromUtc, range.ToUtc);
        var quotes = await _db.Quotes.AsNoTracking().Where(q => q.CreatedUtc >= fromUtc && q.CreatedUtc < toUtc)
            .OrderBy(q => q.CreatedUtc).ThenBy(q => q.Id)
            .Select(q => new { q.Id, q.QuoteNumber, q.CreatedUtc, Customer = q.Customer!.Name, q.Status, q.GrandTotal }).ToListAsync();
        var byStatus = quotes.GroupBy(q => q.Status).OrderBy(g => g.Key)
            .Select(g => new PeriodStatus(ReportService.QuoteStatusLabel(g.Key), g.Count(), g.Sum(q => q.GrandTotal))).ToList();

        var contracts = (await _db.Contracts.AsNoTracking().Where(c => c.Status == ContractStatus.Signed && c.DocumentDate >= fromUtc && c.DocumentDate < toUtc)
                .OrderBy(c => c.DocumentDate).Select(c => new { c.Id, c.ContractNumber, c.DocumentDate, Customer = c.Customer!.Name, c.TotalAmount }).ToListAsync())
            .Select(c => new PeriodContract(c.Id, c.ContractNumber, TrDate(c.DocumentDate), c.Customer, c.TotalAmount)).ToList();

        var invoices = (await _db.Invoices.AsNoTracking()
                .Where(x => x.Status == InvoiceStatus.Approved && (x.Kind == InvoiceKind.Sale || x.Kind == InvoiceKind.SaleReturn) && x.Date >= range.From && x.Date <= range.To)
                .OrderBy(x => x.Date).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.Number, x.Date, Customer = x.Customer!.Name, x.Kind, x.Net, x.VatTotal, x.PayableTry, x.ExchangeRate }).ToListAsync())
            .Select(x => new PeriodInvoice(x.Id, x.Number ?? "", x.Date, x.Customer, x.Kind, InvoiceRules.Money(x.Net * x.ExchangeRate), InvoiceRules.Money(x.VatTotal * x.ExchangeRate), x.PayableTry)).ToList();
        decimal Signed(PeriodInvoice x) => x.Kind == InvoiceKind.SaleReturn ? -1 : 1;

        var cash = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Kind != CashKind.Transfer && x.Date >= range.From && x.Date <= range.To)
            .Select(x => new { x.Date.Month, x.IsIn, x.AmountTry }).ToListAsync();

        var vatRows = (await _queries.VatAsync(range.From.Year)).Skip(range.From.Month - 1).Take(range.Yearly ? 12 : 1).ToList();
        var vat = new VatRow(range.Title, vatRows.Sum(x => x.SaleNet), vatRows.Sum(x => x.SaleVat), vatRows.Sum(x => x.SaleWithholding), vatRows.Sum(x => x.PurchaseNet),
            vatRows.Sum(x => x.PurchaseVat), vatRows.Sum(x => x.PurchaseWithholding), vatRows.Sum(x => x.ExpenseVat));

        var months = new List<PeriodMonth>();
        if (range.Yearly)
        {
            var signedByMonth = contracts.GroupBy(c => c.Date.Month).ToDictionary(g => g.Key, g => g.Sum(c => c.Total));
            for (var month = 1; month <= 12; month++)
            {
                var first = new DateOnly(range.From.Year, month, 1);
                var profit = await _queries.ProfitAsync(first, first.AddMonths(1).AddDays(-1));
                var monthQuotes = quotes.Where(q => TrDate(q.CreatedUtc).Month == month).ToList();
                months.Add(new PeriodMonth(PeriodRange.MonthName(month), monthQuotes.Count, monthQuotes.Sum(q => q.GrandTotal), signedByMonth.GetValueOrDefault(month),
                    profit.Revenue, profit.Costs, cash.Where(x => x.Month == month && x.IsIn).Sum(x => x.AmountTry), cash.Where(x => x.Month == month && !x.IsIn).Sum(x => x.AmountTry)));
            }
        }

        return new PeriodReport(range,
            quotes.Count, quotes.Sum(q => q.GrandTotal), quotes.Count(q => Won(q.Status)), quotes.Where(q => Won(q.Status)).Sum(q => q.GrandTotal), byStatus,
            quotes.Select(q => new PeriodQuote(q.Id, q.QuoteNumber, TrDate(q.CreatedUtc), q.Customer, ReportService.QuoteStatusLabel(q.Status), q.GrandTotal)).ToList(),
            contracts, invoices, invoices.Sum(x => Signed(x) * x.Vat),
            await _queries.ProfitAsync(range.From, range.To), vat,
            cash.Where(x => x.IsIn).Sum(x => x.AmountTry), cash.Where(x => !x.IsIn).Sum(x => x.AmountTry),
            (await _queries.AccountBalancesAsync(range.To)).Where(x => x.Account.IsActive || x.Balance != 0).ToList(),
            await _queries.CariPeriodAsync(range.From, range.To), months);
    }
}
