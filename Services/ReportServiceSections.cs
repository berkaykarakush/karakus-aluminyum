using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Services;

// Sipariş, keşif ve servis: dönemde açılan, teslim edilen ve kapanan işler.
public sealed record OperationsReport(int NewOrders, int PreviousNewOrders, decimal NewOrderValue, int Delivered, int PreviousDelivered, int LateOpen, int Cancelled,
    int Surveys, int SurveysDone, int ServiceRequests, int PreviousServiceRequests, int ServicesCompleted, int ServicesOpen, decimal? AverageServiceDays,
    IReadOnlyList<BarRow> OrdersByStatus, IReadOnlyList<BarRow> ServicesByCategory, IReadOnlyList<BarRow> ServicesByWarranty, IReadOnlyList<BarRow> SurveysBySurveyor, TimeChart Chart);

// Ön muhasebe: gelir-gider (KDV hariç, onaylı fatura + gider + maaş), nakit giriş-çıkış, KDV, cari bakiyeler.
public sealed record AccountingReport(decimal Revenue, decimal PreviousRevenue, decimal Costs, decimal PreviousCosts, decimal Profit, decimal PreviousProfit,
    decimal CashIn, decimal PreviousCashIn, decimal CashOut, decimal PreviousCashOut, decimal SaleVat, decimal PurchaseVat, decimal Receivable, decimal Payable,
    decimal Sales, decimal SaleReturns, decimal Purchases, decimal PurchaseReturns, decimal Expenses, decimal Salaries,
    IReadOnlyList<BarRow> ExpensesByCategory, IReadOnlyList<BarRow> TopCustomers, IReadOnlyList<BarRow> TopSuppliers, IReadOnlyList<BarRow> CashByKind, TimeChart Chart, TimeChart CashChart);

public sealed partial class ReportService
{
    private static DateTime Utc(DateOnly date) => DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue) - ReportRange.Offset, DateTimeKind.Utc);
    private static string Money(decimal value) => TurkishNumbers.Money(value);

    private async Task<OperationsReport> OperationsAsync(ReportRange range)
    {
        var (from, to, prev) = (range.FromDate, range.ToDate, range.Previous);
        var today = PrintDates.Today;
        var orders = await _db.ProductionOrders.AsNoTracking().Where(o => o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => new { o.Status, o.OrderDate, Value = o.Contract != null ? o.Contract.TotalAmount : o.Quote != null ? o.Quote.GrandTotal : 0m }).ToListAsync();
        var previousOrders = await _db.ProductionOrders.CountAsync(o => o.OrderDate >= prev.FromDate && o.OrderDate <= prev.ToDate);
        var delivered = await _db.ProductionOrders.AsNoTracking().Where(o => o.DeliveredOn >= from && o.DeliveredOn <= to).Select(o => o.DeliveredOn!.Value).ToListAsync();
        var previousDelivered = await _db.ProductionOrders.CountAsync(o => o.DeliveredOn >= prev.FromDate && o.DeliveredOn <= prev.ToDate);
        var late = await _db.ProductionOrders.CountAsync(o => o.PlannedShipDate < today && o.Status != OrderStatus.Delivered && o.Status != OrderStatus.Cancelled);
        var surveys = await _db.SiteSurveys.AsNoTracking().Where(x => x.CreatedUtc >= range.FromUtc && x.CreatedUtc < range.ToUtc).Select(x => new { x.Status, x.Surveyor }).ToListAsync();
        var services = await _db.ServiceRequests.AsNoTracking().Where(x => x.ReceivedOn >= from && x.ReceivedOn <= to).Select(x => new { x.Category, x.Warranty, x.Status }).ToListAsync();
        var previousServices = await _db.ServiceRequests.CountAsync(x => x.ReceivedOn >= prev.FromDate && x.ReceivedOn <= prev.ToDate);
        var completed = await _db.ServiceRequests.AsNoTracking().Where(x => x.CompletedOn >= from && x.CompletedOn <= to).Select(x => new { x.ReceivedOn, CompletedOn = x.CompletedOn!.Value }).ToListAsync();
        var open = await _db.ServiceRequests.CountAsync(x => x.Status == ServiceStatus.Open || x.Status == ServiceStatus.Scheduled);

        return new OperationsReport(
            orders.Count(o => o.Status != OrderStatus.Cancelled), previousOrders, orders.Where(o => o.Status != OrderStatus.Cancelled).Sum(o => o.Value), delivered.Count, previousDelivered, late, orders.Count(o => o.Status == OrderStatus.Cancelled),
            surveys.Count(x => x.Status != SurveyStatus.Cancelled), surveys.Count(x => x.Status == SurveyStatus.Done), services.Count(x => x.Status != ServiceStatus.Cancelled), previousServices, completed.Count, open,
            completed.Count == 0 ? null : Math.Round((decimal)completed.Average(x => x.CompletedOn.DayNumber - x.ReceivedOn.DayNumber), 1),
            orders.GroupBy(o => o.Status).OrderBy(g => g.Key).Select(g => new BarRow(OrderStatuses.Label(g.Key), g.Count(), Count(g.Count()))).ToList(),
            services.GroupBy(x => x.Category).Select(g => new { g.Key, Count = g.Count() }).OrderByDescending(x => x.Count).Take(10).Select(x => new BarRow(x.Key, x.Count, Count(x.Count))).ToList(),
            services.GroupBy(x => x.Warranty).OrderBy(g => g.Key).Select(g => new BarRow(ServiceLabels.Label(g.Key), g.Count(), Count(g.Count()))).ToList(),
            surveys.Where(x => x.Status != SurveyStatus.Cancelled).GroupBy(x => string.IsNullOrWhiteSpace(x.Surveyor) ? "Belirtilmedi" : x.Surveyor!).Select(g => new { g.Key, Count = g.Count() }).OrderByDescending(x => x.Count).Take(10).Select(x => new BarRow(x.Key, x.Count, Count(x.Count))).ToList(),
            Chart(range, false, true, ("Yeni sipariş", orders.Where(o => o.Status != OrderStatus.Cancelled).Select(o => (Utc(o.OrderDate), 1m))), ("Teslim edilen", delivered.Select(d => (Utc(d), 1m)))));
    }

    private async Task<AccountingReport> AccountingAsync(ReportRange range)
    {
        var (from, to, prev) = (range.FromDate, range.ToDate, range.Previous);
        var profit = await _accounting.ProfitAsync(from, to);
        var previous = await _accounting.ProfitAsync(prev.FromDate, prev.ToDate);
        var invoices = await _db.Invoices.AsNoTracking().Where(x => x.Status == InvoiceStatus.Approved && x.Date >= from && x.Date <= to)
            .Select(x => new { x.Kind, x.Date, x.Net, x.VatTotal, x.ExchangeRate, Customer = x.Customer!.Name }).ToListAsync();
        var expenses = await _db.Expenses.AsNoTracking().Where(x => !x.IsCancelled && x.Date >= from && x.Date <= to).Select(x => new { x.Date, x.Net, x.Vat }).ToListAsync();
        var salaries = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Kind == CashKind.Salary && x.Date >= from && x.Date <= to).Select(x => new { x.Date, x.AmountTry }).ToListAsync();
        // Virman hesaplar arası taşımadır; nakit giriş-çıkışa sayılmaz.
        var cash = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Kind != CashKind.Transfer && x.Date >= from && x.Date <= to).Select(x => new { x.Date, x.Kind, x.IsIn, x.AmountTry }).ToListAsync();
        var previousCash = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled && x.Kind != CashKind.Transfer && x.Date >= prev.FromDate && x.Date <= prev.ToDate).Select(x => new { x.IsIn, x.AmountTry }).ToListAsync();
        var balances = await _accounting.BalancesAsync();
        decimal Try(decimal amount, decimal rate) => Math.Round(amount * rate, 2, MidpointRounding.AwayFromZero);
        decimal Sign(InvoiceKind k) => k is InvoiceKind.SaleReturn or InvoiceKind.PurchaseReturn ? -1 : 1;
        bool IsSale(InvoiceKind k) => k is InvoiceKind.Sale or InvoiceKind.SaleReturn;

        List<BarRow> Top(bool sale) => invoices.Where(x => IsSale(x.Kind) == sale).GroupBy(x => x.Customer)
            .Select(g => new { g.Key, Total = g.Sum(x => Sign(x.Kind) * Try(x.Net, x.ExchangeRate)) }).Where(x => x.Total != 0).OrderByDescending(x => x.Total).Take(10)
            .Select(x => new BarRow(x.Key, x.Total, Money(x.Total))).ToList();

        var costPoints = invoices.Where(x => !IsSale(x.Kind)).Select(x => (Utc(x.Date), Sign(x.Kind) * Try(x.Net, x.ExchangeRate)))
            .Concat(expenses.Select(x => (Utc(x.Date), x.Net))).Concat(salaries.Select(x => (Utc(x.Date), x.AmountTry)));
        return new AccountingReport(
            profit.Revenue, previous.Revenue, profit.Costs, previous.Costs, profit.Profit, previous.Profit,
            cash.Where(x => x.IsIn).Sum(x => x.AmountTry), previousCash.Where(x => x.IsIn).Sum(x => x.AmountTry), cash.Where(x => !x.IsIn).Sum(x => x.AmountTry), previousCash.Where(x => !x.IsIn).Sum(x => x.AmountTry),
            invoices.Where(x => IsSale(x.Kind)).Sum(x => Sign(x.Kind) * Try(x.VatTotal, x.ExchangeRate)),
            invoices.Where(x => !IsSale(x.Kind)).Sum(x => Sign(x.Kind) * Try(x.VatTotal, x.ExchangeRate)) + expenses.Sum(x => x.Vat),
            balances.Values.Where(x => x > 0).Sum(), -balances.Values.Where(x => x < 0).Sum(),
            profit.Sales, profit.SaleReturns, profit.Purchases, profit.PurchaseReturns, profit.Expenses, profit.Salaries,
            profit.ByCategory.Select(x => new BarRow(x.Name, x.Amount, Money(x.Amount))).ToList(), Top(true), Top(false),
            cash.GroupBy(x => (x.Kind, x.IsIn)).Select(g => new { Label = AccountingLabels.Label(g.Key.Kind) + (g.Key.IsIn ? " (giriş)" : " (çıkış)"), Total = g.Sum(x => x.AmountTry) })
                .OrderByDescending(x => x.Total).Select(x => new BarRow(x.Label, x.Total, Money(x.Total))).ToList(),
            Chart(range, true, true, ("Gelir", invoices.Where(x => IsSale(x.Kind)).Select(x => (Utc(x.Date), Sign(x.Kind) * Try(x.Net, x.ExchangeRate)))), ("Maliyet ve gider", costPoints)),
            Chart(range, true, true, ("Nakit giriş", cash.Where(x => x.IsIn).Select(x => (Utc(x.Date), x.AmountTry))), ("Nakit çıkış", cash.Where(x => !x.IsIn).Select(x => (Utc(x.Date), x.AmountTry)))));
    }
}
