using System.Globalization;
using System.Net;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services.Accounting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KarakusAluminyum.Tests;

public sealed class ObligationRulesTests
{
    [Fact]
    public void State_FollowsPaymentsAndDueDate()
    {
        var today = new DateOnly(2026, 3, 10);
        var row = new Obligation { Amount = 100, DueDate = today };
        Assert.Equal(ObligationState.Open, ObligationRules.State(row, 0, today));
        Assert.Equal(ObligationState.Partial, ObligationRules.State(row, 40, today));
        Assert.Equal(ObligationState.Late, ObligationRules.State(row, 40, today.AddDays(1)));
        Assert.Equal(ObligationState.Paid, ObligationRules.State(row, 100, today.AddDays(9)));
        row.IsCancelled = true;
        Assert.Equal(ObligationState.Cancelled, ObligationRules.State(row, 0, today));
    }

    [Fact]
    public void Shift_MovesWeeklyAndMonthly()
    {
        var day = new DateOnly(2026, 1, 31);
        Assert.Equal(new DateOnly(2026, 2, 14), ObligationRules.Shift(day, Recurrence.Weekly, 2));
        Assert.Equal(new DateOnly(2026, 2, 28), ObligationRules.Shift(day, Recurrence.Monthly, 1));
    }
}

[Collection("postgres")]
public sealed class ObligationFlowTests(PostgresFixture postgres)
{
    private static string Inv(decimal v) => v.ToString(CultureInfo.InvariantCulture);
    private static string Tag() => "V" + Guid.NewGuid().ToString("N")[..8];

    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync("/yonetim/muhasebe/vadeli/ekle"));
    }

    private static Task<int> AccountAsync(AppFactory app, decimal opening) => app.WithDbAsync(async db =>
    {
        var row = new FinanceAccount { Name = "Hesap " + Tag(), Currency = "TRY", OpeningBalance = opening, Kind = FinanceAccountKind.Cash };
        db.FinanceAccounts.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    });

    private static Task<int> CustomerAsync(AppFactory app) => app.WithDbAsync(async db =>
    {
        var row = new Customer { Name = "Cari " + Tag(), PartyType = PartyType.Supplier };
        db.Customers.Add(row);
        await db.SaveChangesAsync();
        return row.Id;
    });

    private static Task<T> Q<T>(AppFactory app, Func<AccountingQueries, Task<T>> action) => app.WithServiceAsync(action);
    private static Task<decimal> CashAsync(AppFactory app, int account) => Q(app, async q => (await q.AccountBalancesAsync()).Single(x => x.Account.Id == account).Balance);
    private static Task<decimal> BalanceAsync(AppFactory app, int customer) => Q(app, async q => (await q.BalancesAsync()).GetValueOrDefault(customer));
    private static Task<List<ObligationRow>> RowsAsync(AppFactory app, Func<IQueryable<Obligation>, IQueryable<Obligation>> filter) => Q(app, q => q.ObligationsAsync(filter));

    private static Task<HttpResponseMessage> PayAsync(HttpClient client, string token, int obligation, int account, decimal amount, string date = "2026-03-13")
        => client.PostFormAsync($"/yonetim/muhasebe/vadeli/ode/{obligation}", token, ("accountId", account.ToString()), ("date", date), ("amount", Inv(amount)));

    // Kullanıcının örneği: işçinin haftalık 10.000 TL ücreti yazılır, bakiye olarak durur, ödendikçe düşer.
    [Fact]
    public async Task WeeklyWage_IsOwedUntilPaid_AndPartialPaymentsReduceIt()
    {
        await using var app = postgres.CreateApp("obligation_wage");
        var (client, token) = await AdminAsync(app);
        var account = await AccountAsync(app, 100_000);
        await client.PostFormAsync("/yonetim/muhasebe/personel/ekle", token, ("Name", "Usta Bir"), ("NetSalary", "40000"), ("IsActive", "true"));
        var employee = await app.WithDbAsync(db => db.Employees.Select(x => x.Id).SingleAsync());

        var created = await client.PostFormAsync("/yonetim/muhasebe/vadeli/ekle", token, ("Kind", "Employee"), ("EmployeeId", employee.ToString()), ("Amount", "10000"),
            ("Date", "2026-03-06"), ("DueDate", "2026-03-06"), ("Repeat", "Weekly"), ("Count", "4"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var rows = await RowsAsync(app, q => q.Where(x => x.EmployeeId == employee));
        Assert.Equal(new[] { new DateOnly(2026, 3, 6), new DateOnly(2026, 3, 13), new DateOnly(2026, 3, 20), new DateOnly(2026, 3, 27) }, rows.Select(x => x.Row.DueDate));
        Assert.All(rows, x => Assert.Equal(ObligationDirection.Payable, x.Row.Direction));
        Assert.Equal("Usta Bir hakedişi (1/4)", rows[0].Row.Description);
        Assert.Equal(40_000m, (await Q(app, q => q.EmployeeDuesAsync()))[employee]);
        Assert.Equal(100_000m, await CashAsync(app, account)); // yazmak kasayı etkilemez

        await PayAsync(client, token, rows[0].Row.Id, account, 10_000);
        await PayAsync(client, token, rows[1].Row.Id, account, 4_000);
        await PayAsync(client, token, rows[1].Row.Id, account, 7_000); // kalandan fazla: reddedilir
        Assert.Equal(26_000m, (await Q(app, q => q.EmployeeDuesAsync()))[employee]);
        Assert.Equal(86_000m, await CashAsync(app, account));

        var after = await RowsAsync(app, q => q.Where(x => x.EmployeeId == employee));
        Assert.Equal(ObligationState.Paid, after[0].StateOn(new DateOnly(2026, 3, 30)));
        Assert.Equal(ObligationState.Late, after[1].StateOn(new DateOnly(2026, 3, 30)));
        Assert.Equal(6_000m, after[1].Open);
        // Ödeme maaş hareketidir: kâr-zararda personel gideri olarak görünür.
        Assert.Equal(14_000m, (await Q(app, q => q.ProfitAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)))).Salaries);

        // Ödenmiş kayıt iptal edilemez; tutar ödenen kısmın altına inemez.
        await client.PostFormAsync($"/yonetim/muhasebe/vadeli/iptal/{rows[0].Row.Id}", token, ("reason", "x"));
        await client.PostFormAsync($"/yonetim/muhasebe/vadeli/duzenle/{rows[1].Row.Id}", token, ("Amount", "3000"), ("Date", "2026-03-13"), ("DueDate", "2026-03-13"), ("Description", "x"));
        Assert.False(await app.WithDbAsync(db => db.Obligations.AnyAsync(x => x.EmployeeId == employee && x.IsCancelled)));
        Assert.Equal(10_000m, await app.WithDbAsync(db => db.Obligations.Where(x => x.Id == rows[1].Row.Id).Select(x => x.Amount).SingleAsync()));

        // Ödeme kasa hareketinden iptal edilince kalan yeniden açılır.
        var payment = await app.WithDbAsync(db => db.CashTransactions.Where(x => x.ObligationId == rows[1].Row.Id).Select(x => x.Id).SingleAsync());
        await client.PostFormAsync($"/yonetim/muhasebe/kasa-banka/iptal/{payment}", token, ("reason", "Yanlış"));
        Assert.Equal(30_000m, (await Q(app, q => q.EmployeeDuesAsync()))[employee]);

        foreach (var url in new[] { "/yonetim/muhasebe/personel", "/yonetim/muhasebe/vadeli", "/yonetim/muhasebe/vadeli?durum=tumu&yon=odenecek&tur=Employee", $"/yonetim/muhasebe/vadeli/detay/{rows[0].Row.Id}", "/yonetim/muhasebe", "/yonetim/muhasebe/vadeli/ekle?tur=Employee&personel=" + employee })
        {
            var html = WebUtility.HtmlDecode(await client.GetStringAsync(url));
            Assert.Contains("Usta Bir", html);
        }
    }

    [Fact]
    public async Task PartyObligation_MovesCariBalance_AndTrashRestoresPayments()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var account = await AccountAsync(app, 20_000);
        var supplier = await CustomerAsync(app);
        var mark = Tag();

        await client.PostFormAsync("/yonetim/muhasebe/vadeli/ekle", token, ("Kind", "Party"), ("Direction", "Payable"), ("CustomerId", supplier.ToString()), ("Amount", "5000"),
            ("Date", "2026-03-01"), ("DueDate", "2026-04-01"), ("Description", mark));
        var id = await app.WithDbAsync(db => db.Obligations.Where(x => x.Description == mark).Select(x => x.Id).SingleAsync());
        Assert.Equal(-5_000m, await BalanceAsync(app, supplier));
        Assert.Contains(await Q(app, q => q.AgingAsync(false, new DateOnly(2026, 3, 10))), x => x.CustomerId == supplier && x.Current == 5_000m);
        Assert.Contains(await Q(app, q => q.StatementAsync(supplier)), x => x.Type == "Vadeli borç" && x.Credit == 5_000m);

        await PayAsync(client, token, id, account, 2_000);
        Assert.Equal(-3_000m, await BalanceAsync(app, supplier));
        Assert.Equal(18_000m, await CashAsync(app, account));
        Assert.Empty(await app.WithDbAsync(db => db.PaymentAllocations.Where(x => x.CashTransaction!.ObligationId == id).ToListAsync()));

        // Ödemesi düzenlenirken kalan aşılamaz.
        var payment = await app.WithDbAsync(db => db.CashTransactions.Where(x => x.ObligationId == id).Select(x => x.Id).SingleAsync());
        await client.PostFormAsync($"/yonetim/muhasebe/kasa-banka/duzenle/{payment}", token, ("date", "2026-03-13"), ("amount", "6000"));
        Assert.Equal(18_000m, await CashAsync(app, account));

        await client.PostFormAsync($"/yonetim/muhasebe/vadeli/sil/{id}", token);
        Assert.False(await app.WithDbAsync(db => db.Obligations.AnyAsync(x => x.Id == id)));
        Assert.Equal(0m, await BalanceAsync(app, supplier));
        Assert.Equal(20_000m, await CashAsync(app, account));

        var trash = await app.WithDbAsync(db => db.TrashItems.Where(x => x.EntityId == id && x.Kind == "Vadeli kayıt").Select(x => x.Id).SingleAsync());
        var restoreToken = await client.GetTokenAsync("/yonetim/cop-kutusu");
        await client.PostFormAsync($"/yonetim/cop-kutusu/geri-yukle/{trash}", restoreToken);
        Assert.Equal(-3_000m, await BalanceAsync(app, supplier));
        Assert.Equal(18_000m, await CashAsync(app, account));
    }

    [Fact]
    public async Task DeferredExpense_IsCostNow_AndPaidLater()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var account = await AccountAsync(app, 10_000);
        var category = await app.WithDbAsync(db => db.ExpenseCategories.Select(x => x.Id).FirstAsync());
        var mark = Tag();

        var response = await client.PostFormAsync("/yonetim/muhasebe/giderler/ekle", token, ("odeme", "vadeli"), ("CategoryId", category.ToString()), ("Description", mark),
            ("Date", "2026-03-10"), ("DueDate", "2026-04-10"), ("Net", "1000"), ("VatRate", "20"), ("AccountId", account.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var expense = await app.WithDbAsync(db => db.Expenses.SingleAsync(x => x.Description == mark));
        Assert.Null(expense.AccountId); // vadelide hesap yok sayılır
        var due = (await RowsAsync(app, q => q.Where(x => x.ExpenseId == expense.Id))).Single();
        Assert.Equal((1_200m, new DateOnly(2026, 4, 10), ObligationKind.Expense), (due.Row.Amount, due.Row.DueDate, due.Row.Kind));
        Assert.Equal(10_000m, await CashAsync(app, account));

        await PayAsync(client, token, due.Row.Id, account, 1_200, "2026-04-10");
        Assert.Equal(8_800m, await CashAsync(app, account));
        Assert.Equal(CashKind.DuePayment, await app.WithDbAsync(db => db.CashTransactions.Where(x => x.ObligationId == due.Row.Id).Select(x => x.Kind).SingleAsync()));

        // Ödemesi yapılmış gider iptal edilemez; tutarı ödenenin altına inemez.
        await client.PostFormAsync($"/yonetim/muhasebe/giderler/iptal/{expense.Id}", token, ("reason", "x"));
        Assert.False(await app.WithDbAsync(db => db.Expenses.Where(x => x.Id == expense.Id).Select(x => x.IsCancelled).SingleAsync()));
        await client.PostFormAsync($"/yonetim/muhasebe/giderler/duzenle/{expense.Id}", token, ("CategoryId", category.ToString()), ("Description", mark), ("Date", "2026-03-10"), ("DueDate", "2026-04-10"), ("Net", "500"), ("VatRate", "20"));
        Assert.Equal(1_200m, await app.WithDbAsync(db => db.Expenses.Where(x => x.Id == expense.Id).Select(x => x.Total).SingleAsync()));

        // Gider silinince vadeli kayıt ve ödemesi de gider; kasa geri döner.
        await client.PostFormAsync($"/yonetim/muhasebe/giderler/sil/{expense.Id}", token);
        Assert.False(await app.WithDbAsync(db => db.Obligations.AnyAsync(x => x.Id == due.Row.Id)));
        Assert.Equal(10_000m, await CashAsync(app, account));
        Assert.Contains("Vadeli", WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/giderler/ekle?vadeli=true")));
    }

    [Fact]
    public async Task CashForm_CanRecordCollectionAsDeferred()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var account = await AccountAsync(app, 0);
        var customer = await CustomerAsync(app);

        var response = await client.PostFormAsync("/yonetim/muhasebe/kasa-banka/yeni", token, ("tur", "tahsilat"), ("vadeli", "true"), ("customerId", customer.ToString()), ("date", "2026-03-10"), ("dueDate", "2026-03-20"), ("amount", "750"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(750m, await BalanceAsync(app, customer));
        Assert.Equal(0m, await CashAsync(app, account));
        var row = (await RowsAsync(app, q => q.Where(x => x.CustomerId == customer))).Single();
        Assert.Equal((ObligationDirection.Receivable, new DateOnly(2026, 3, 20)), (row.Row.Direction, row.Row.DueDate));
        Assert.Contains(await Q(app, q => q.CashFlowAsync(new DateOnly(2026, 3, 10), new DateOnly(2026, 4, 10))), x => x.In == 750m && x.Party.StartsWith("Cari"));

        await PayAsync(client, token, row.Row.Id, account, 750);
        Assert.Equal(0m, await BalanceAsync(app, customer));
        Assert.Equal(750m, await CashAsync(app, account));
        Assert.Equal(CashKind.Collection, await app.WithDbAsync(db => db.CashTransactions.Where(x => x.ObligationId == row.Row.Id).Select(x => x.Kind).SingleAsync()));

        // Diğer (vergi) vadeli ödeme: açıklama zorunlu.
        var before = await app.WithDbAsync(db => db.Obligations.CountAsync());
        await client.PostFormAsync("/yonetim/muhasebe/kasa-banka/yeni", token, ("tur", "cikis"), ("vadeli", "true"), ("date", "2026-03-10"), ("dueDate", "2026-03-26"), ("amount", "300"));
        var mark = Tag();
        await client.PostFormAsync("/yonetim/muhasebe/kasa-banka/yeni", token, ("tur", "cikis"), ("vadeli", "true"), ("date", "2026-03-10"), ("dueDate", "2026-03-26"), ("amount", "300"), ("description", mark));
        Assert.Equal(before + 1, await app.WithDbAsync(db => db.Obligations.CountAsync()));
        Assert.Equal(ObligationKind.Other, await app.WithDbAsync(db => db.Obligations.Where(x => x.Description == mark).Select(x => x.Kind).SingleAsync()));
    }
}
