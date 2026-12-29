using System.Net;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KarakusAluminyum.Tests;

public sealed class ReportPeriodTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ThisMonth_RunsFromTheFirstToToday_AndComparesWithTheSameDaysLastMonth()
    {
        var range = ReportRange.Parse("buay", null, null, Now);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14)), (range.FromDate, range.ToDate));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 14)), (range.Previous.FromDate, range.Previous.ToDate));
        Assert.Equal("Aralık 2026", range.Label);
    }

    [Fact]
    public void LastMonth_AndChosenMonth_AreWholeCalendarMonths()
    {
        var last = ReportRange.Parse("gecenay", null, null, Now);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), (last.FromDate, last.ToDate));
        var february = ReportRange.Parse("ay", "2026-02", null, Now);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)), (february.FromDate, february.ToDate));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)), (february.Previous.FromDate, february.Previous.ToDate));
        Assert.Equal("aralik=ay&bas=2026-02", february.Query);
    }

    [Fact]
    public void Years_AreCalendarYears_AndComparedWithTheYearBefore()
    {
        var year = ReportRange.Parse("yil", "2025", null, Now);
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), (year.FromDate, year.ToDate));
        Assert.Equal(new DateOnly(2024, 1, 1), year.Previous.FromDate);
        var thisYear = ReportRange.Parse("buyil", null, null, Now);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 14)), (thisYear.FromDate, thisYear.ToDate));
        Assert.Equal((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 14)), (thisYear.Previous.FromDate, thisYear.Previous.ToDate));
        Assert.Equal(new DateOnly(2025, 12, 31), ReportRange.Parse("gecenyil", null, null, Now).ToDate);
    }

    [Theory]
    [InlineData("ay", "2027-01")]   // gelecek ay
    [InlineData("ay", "bozuk")]
    [InlineData("yil", "2030")]     // gelecek yıl
    [InlineData("yil", "1990")]
    public void InvalidMonthOrYear_FallsBackToThirtyDays(string key, string value)
        => Assert.Equal(30, ReportRange.Parse(key, value, null, Now).Days);

    [Fact]
    public void ModuleRoles_KeepAccountingModulesForAccountants()
    {
        Assert.Equal(10, ModuleReports.All.Length);
        Assert.All(new[] { "faturalar", "giderler", "kasa-banka" }, key => Assert.Equal("Admin,Accountant", ModuleReports.Find(key)!.Roles));
        Assert.Equal("Admin,Editor", ModuleReports.Find("teklifler")!.Roles);
    }
}

[Collection("postgres")]
public sealed class ReportsModuleTests(PostgresFixture postgres)
{
    private static string Tag() => "R" + Guid.NewGuid().ToString("N")[..8];

    private static async Task<HttpClient> UserAsync(AppFactory app, string role)
    {
        var email = $"{Tag()}@test.local";
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, AppFactory.Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }
        var client = app.NewClient();
        await client.LoginAsync(email);
        return client;
    }

    private static async Task<HttpClient> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return client;
    }

    [Theory]
    [InlineData("/yonetim/crm/teklifler", "teklifler")]
    [InlineData("/yonetim/sozlesmeler", "sozlesmeler")]
    [InlineData("/yonetim/siparisler", "siparisler")]
    [InlineData("/yonetim/servis", "servis")]
    [InlineData("/yonetim/kesif", "kesif")]
    [InlineData("/yonetim/crm/musteriler", "musteriler")]
    [InlineData("/yonetim/mesajlar", "mesajlar")]
    [InlineData("/yonetim/muhasebe/faturalar", "faturalar")]
    [InlineData("/yonetim/muhasebe/giderler", "giderler")]
    [InlineData("/yonetim/muhasebe/kasa-banka", "kasa-banka")]
    public async Task EveryModuleList_HasAReportSummary_WithDetailCsvAndPrint(string list, string key)
    {
        var client = await AdminAsync(postgres.Shared);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(list + "?aralik=gecenay"));
        Assert.Contains("Rapor özeti", html);
        Assert.Contains($"/yonetim/raporlar/modul/{key}?aralik=gecenay", html);
        Assert.Contains($"/yonetim/raporlar/modul/{key}/csv?aralik=gecenay", html);

        foreach (var range in new[] { "", "?aralik=buyil", "?aralik=ay&bas=2026-01", "?aralik=yil&bas=2025", "?aralik=ozel&bas=2026-01-01&bit=2026-03-31" })
        {
            var page = await client.GetAsync($"/yonetim/raporlar/modul/{key}{range}");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        }
        var csv = await client.GetAsync($"/yonetim/raporlar/modul/{key}/csv?aralik=buyil");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains("Özet", await csv.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ModuleReports_FollowRoles()
    {
        var app = postgres.Shared;
        var editor = await UserAsync(app, "Editor");
        var accountant = await UserAsync(app, "Accountant");
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync("/yonetim/raporlar/modul/teklifler")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await editor.GetAsync("/yonetim/raporlar/modul/faturalar")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await editor.GetAsync("/yonetim/raporlar/modul/kasa-banka/csv")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync("/yonetim/raporlar/modul/giderler")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await accountant.GetAsync("/yonetim/raporlar/modul/teklifler")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await accountant.GetAsync("/yonetim/raporlar/modul/yok")).StatusCode);
    }

    [Fact]
    public async Task CentralReport_ShowsAccountingOnlyToAdminAndAccountant()
    {
        var app = postgres.Shared;
        var admin = WebUtility.HtmlDecode(await (await AdminAsync(app)).GetStringAsync("/yonetim/raporlar?aralik=buay"));
        Assert.Contains("id=\"muhasebe\"", admin);
        Assert.Contains("id=\"operasyon\"", admin);
        Assert.Contains("id=\"satis\"", admin);

        var editor = WebUtility.HtmlDecode(await (await UserAsync(app, "Editor")).GetStringAsync("/yonetim/raporlar?aralik=buyil"));
        Assert.DoesNotContain("id=\"muhasebe\"", editor);
        Assert.Contains("id=\"operasyon\"", editor);

        var accountantClient = await UserAsync(app, "Accountant");
        var accountant = WebUtility.HtmlDecode(await accountantClient.GetStringAsync("/yonetim/raporlar?aralik=yil&bas=2026"));
        Assert.Contains("id=\"muhasebe\"", accountant);
        Assert.DoesNotContain("id=\"satis\"", accountant);
        Assert.Equal(HttpStatusCode.OK, (await accountantClient.GetAsync("/yonetim/raporlar/csv?bolum=muhasebe&aralik=buyil")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await accountantClient.GetAsync("/yonetim/raporlar/csv?bolum=satis")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await UserAsync(app, "Editor")).GetAsync("/yonetim/raporlar/csv?bolum=operasyon")).StatusCode);
    }

    [Fact]
    public async Task QuickEntry_RecordsIncomeExpenseAndPayment_AndReportsAddThemUp()
    {
        await using var app = postgres.CreateApp("reports_quick");
        var client = await AdminAsync(app);
        var (accountId, categoryId, customerId) = await app.WithDbAsync(async db =>
        {
            var account = new FinanceAccount { Name = "Kasa " + Tag(), Currency = "TRY", Kind = FinanceAccountKind.Cash };
            var category = new ExpenseCategory { Name = "Yakıt " + Tag() };
            var customer = new Customer { Name = "Müşteri " + Tag() };
            db.AddRange(account, category, customer);
            await db.SaveChangesAsync();
            return (account.Id, category.Id, customer.Id);
        });
        var token = await client.GetTokenAsync("/yonetim/muhasebe/hizli");
        var today = Web.Services.Documents.PrintDates.Today.ToString("yyyy-MM-dd");

        var income = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "gelen"), ("Amount", "5000"), ("Date", today), ("AccountId", accountId.ToString()), ("CustomerId", customerId.ToString()), ("Description", "Kapora"));
        Assert.Equal(HttpStatusCode.Redirect, income.StatusCode);
        Assert.Contains("ka_quick_account", string.Join(";", income.Headers.GetValues("Set-Cookie")));
        var expense = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "gider"), ("Amount", "1200"), ("VatRate", "20"), ("Date", today), ("AccountId", accountId.ToString()), ("CategoryId", categoryId.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, expense.StatusCode);
        var later = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "gider"), ("Amount", "600"), ("VatRate", "20"), ("Date", today), ("Later", "true"), ("DueDate", today), ("CategoryId", categoryId.ToString()), ("Description", "Kira"));
        Assert.Equal(HttpStatusCode.Redirect, later.StatusCode);
        var paid = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "giden"), ("Amount", "300"), ("Date", today), ("AccountId", accountId.ToString()), ("Description", "Nakliye"));
        Assert.Equal(HttpStatusCode.Redirect, paid.StatusCode);

        // Cari yok, açıklama yok: kayıt yapılmaz, form hatayla döner.
        var invalid = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "giden"), ("Amount", "50"), ("Date", today), ("AccountId", accountId.ToString()));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("açıklamaya yazın", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));

        var (expenses, cash) = await app.WithDbAsync(async db => (
            await db.Expenses.OrderBy(x => x.Id).Select(x => new { x.Net, x.Vat, x.Total, x.AccountId, x.Description }).ToListAsync(),
            await db.CashTransactions.Where(x => !x.IsCancelled).Select(x => new { x.Kind, x.IsIn, x.AmountTry, x.CustomerId }).ToListAsync()));
        Assert.Equal((1000m, 200m, 1200m), (expenses[0].Net, expenses[0].Vat, expenses[0].Total));
        Assert.StartsWith("Yakıt", expenses[0].Description);
        Assert.Null(expenses[1].AccountId);
        Assert.Contains(cash, x => x.IsIn && x.AmountTry == 5000m && x.CustomerId == customerId);
        Assert.Contains(cash, x => !x.IsIn && x.AmountTry == 300m && x.Kind == CashKind.OtherOut);
        Assert.Equal(1500m, cash.Where(x => !x.IsIn).Sum(x => x.AmountTry));

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/hizli"));
        Assert.Contains("Kapora", page.Replace("Ör. Kapora", ""));

        var report = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/raporlar/modul/kasa-banka?aralik=buay"));
        Assert.Contains("5.000,00", report);
        Assert.Contains("1.500,00", report);
        var expenseReport = await client.GetStringAsync("/yonetim/raporlar/modul/giderler/csv?aralik=buay");
        Assert.Contains("Gider (KDV hariç);1500", expenseReport);
        var central = await client.GetStringAsync("/yonetim/raporlar/csv?bolum=muhasebe&aralik=buay");
        Assert.Contains("Nakit giriş;5000", central);
        Assert.Contains("Nakit çıkış;1500", central);
    }

    [Fact]
    public async Task QuickEntry_ClockButtonRecordsLater_ForPaymentsStaffAndTransfers()
    {
        await using var app = postgres.CreateApp("reports_quick_later");
        var client = await AdminAsync(app);
        var (cashId, bankId, customerId, employeeId) = await app.WithDbAsync(async db =>
        {
            var cash = new FinanceAccount { Name = "Kasa " + Tag(), Currency = "TRY", Kind = FinanceAccountKind.Cash };
            var bank = new FinanceAccount { Name = "Banka " + Tag(), Currency = "TRY", Kind = FinanceAccountKind.Bank };
            var customer = new Customer { Name = "Tedarikçi " + Tag() };
            var employee = new Employee { Name = "Usta " + Tag(), NetSalary = 10000m };
            db.AddRange(cash, bank, customer, employee);
            await db.SaveChangesAsync();
            return (cash.Id, bank.Id, customer.Id, employee.Id);
        });
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/hizli?tur=personel&vadeli=true"));
        Assert.Contains("data-due-toggle", page);
        Assert.Contains("aria-pressed=\"true\"", page);
        var token = await client.GetTokenAsync("/yonetim/muhasebe/hizli");
        var today = Web.Services.Documents.PrintDates.Today;
        var due = today.AddDays(7).ToString("yyyy-MM-dd");

        // Vadeli ödeme: kasaya işlenmez, carinin borcu olarak vadeli kayda yazılır.
        var payLater = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "giden"), ("Amount", "2500"), ("Date", due), ("Later", "true"), ("CustomerId", customerId.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, payLater.StatusCode);
        Assert.Contains("vadeli=true", payLater.Headers.Location!.ToString());
        // Personel hakedişi her hafta, 4 kez.
        var wage = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "personel"), ("Amount", "10000"), ("Date", due), ("Later", "true"), ("EmployeeId", employeeId.ToString()), ("Repeat", "Weekly"), ("Count", "4"));
        Assert.Equal(HttpStatusCode.Redirect, wage.StatusCode);
        // Cari ve açıklama yoksa vadeli kayıt açılmaz.
        var invalid = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "gelen"), ("Amount", "100"), ("Date", due), ("Later", "true"));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        // Şimdi: personel ödemesi ve virman kasaya işlenir.
        var salary = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "personel"), ("Amount", "3000"), ("Date", today.ToString("yyyy-MM-dd")), ("AccountId", cashId.ToString()), ("EmployeeId", employeeId.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, salary.StatusCode);
        var transfer = await client.PostFormAsync("/yonetim/muhasebe/hizli", token, ("Mode", "virman"), ("Amount", "700"), ("Date", today.ToString("yyyy-MM-dd")), ("Later", "true"), ("AccountId", cashId.ToString()), ("ToAccountId", bankId.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, transfer.StatusCode);

        var (dues, cash) = await app.WithDbAsync(async db => (
            await db.Obligations.OrderBy(x => x.Id).Select(x => new { x.Kind, x.Direction, x.Amount, x.Date, x.DueDate, x.CustomerId, x.EmployeeId }).ToListAsync(),
            await db.CashTransactions.Where(x => !x.IsCancelled).Select(x => new { x.Kind, x.IsIn, x.AmountTry, x.AccountId }).ToListAsync()));
        Assert.Equal(5, dues.Count);
        Assert.Equal((ObligationKind.Party, ObligationDirection.Payable, 2500m, today, today.AddDays(7)), (dues[0].Kind, dues[0].Direction, dues[0].Amount, dues[0].Date, dues[0].DueDate));
        Assert.All(dues.Skip(1), x => Assert.Equal((ObligationKind.Employee, employeeId, 10000m), (x.Kind, x.EmployeeId!.Value, x.Amount)));
        Assert.Equal(today.AddDays(28), dues[^1].DueDate);
        Assert.Contains(cash, x => x.Kind == CashKind.Salary && x.AmountTry == 3000m);
        Assert.Contains(cash, x => x.IsIn && x.AccountId == bankId && x.AmountTry == 700m);
        Assert.Equal(3, cash.Count);

        var after = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/hizli"));
        Assert.Contains("Yaklaşan vadeler", after);
    }

    [Fact]
    public async Task AccountingOverview_ListsTasks_AndMenuHasQuickEntryAndReportsHub()
    {
        var client = await UserAsync(postgres.Shared, "Accountant");
        var home = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe"));
        Assert.Contains("İşlem ekle", home);
        Assert.Contains("/yonetim/muhasebe/hizli?tur=gider", home);
        Assert.Contains("/yonetim/muhasebe/hizli?tur=giden&vadeli=true", home);
        Assert.Contains("href=\"/yonetim/muhasebe/hizli\"", home);
        Assert.Contains("href=\"/yonetim/raporlar\"", home);
        var hub = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/raporlar"));
        Assert.Contains("Alacak yaşlandırma", hub);
        Assert.Contains("/yonetim/raporlar/modul/giderler", hub);
    }

    [Fact]
    public async Task PrintOutputs_AreMarked_SoTheyStayOutOfTheMoreMenu()
    {
        var client = await AdminAsync(postgres.Shared);
        foreach (var url in new[] { "/yonetim/raporlar", "/yonetim/raporlar/modul/teklifler", "/yonetim/servis", "/yonetim/kesif" })
            Assert.Contains("data-print-item", await client.GetStringAsync(url));
        var layout = await client.GetStringAsync("/yonetim/servis");
        Assert.Contains("id=\"print-icon-tpl\"", layout);
        Assert.Contains("/js/admin-layout.js", layout); // düğmeleri "Yazdır" menüsünde toplayan betik
    }
}
