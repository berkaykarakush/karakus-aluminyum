using System.Net;
using KarakusAluminyum.Web.Areas.Admin.Controllers;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Production;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KarakusAluminyum.Tests;

// ERP eklemeleri: demirbaş/araç takibi, personel izinleri, stok sayımı ve garanti belgesi.
[Collection("postgres")]
public sealed class ErpModuleTests(PostgresFixture postgres)
{
    private static DateOnly Today => KarakusAluminyum.Web.Services.Documents.PrintDates.Today;

    [Theory]
    [InlineData(0, 0)]   // bir yılı doldurmamış
    [InlineData(1, 14)]
    [InlineData(5, 70)]  // 5 x 14
    [InlineData(6, 90)]  // 5 x 14 + 20
    [InlineData(15, 276)] // 70 + 9 x 20 + 26 (15. yıl 26 gün)
    public void AnnualLeave_FollowsLabourLaw(int years, int expected)
        => Assert.Equal(expected, LeaveLabels.Earned(Today.AddYears(-years).AddDays(-1), Today));

    [Fact]
    public void LeaveWorkDays_SkipSundays()
        => Assert.Equal(6m, LeaveLabels.WorkDays(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13))); // pzt-paz

    [Fact]
    public void AssetAttention_UsesThirtyDayWindow()
    {
        Assert.True(AssetLabels.NeedsAttention(new Asset { InspectionDue = Today.AddDays(10) }, Today));
        Assert.True(AssetLabels.NeedsAttention(new Asset { CascoDue = Today.AddDays(-3) }, Today));
        Assert.False(AssetLabels.NeedsAttention(new Asset { ServiceDue = Today.AddDays(60) }, Today));
        Assert.False(AssetLabels.NeedsAttention(new Asset { InspectionDue = Today, IsActive = false }, Today));
    }

    [Fact]
    public async Task Assets_TrackDatesLogsAndAlert()
    {
        await using var app = postgres.CreateApp("erp_assets");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var created = await client.PostFormAsync("/yonetim/demirbaslar/ekle", token, ("Name", "Ford Transit"), ("Kind", "Araç"), ("Code", "35 KA 123"),
            ("PurchaseCost", "850000"), ("InspectionDue", Today.AddDays(12).ToString("yyyy-MM-dd")), ("IsActive", "true"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var id = await app.WithDbAsync(db => db.Assets.Where(x => x.Name == "Ford Transit").Select(x => x.Id).SingleAsync());

        var list = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/demirbaslar"));
        Assert.Contains("35 KA 123", list);
        Assert.Contains("Muayene: " + Today.AddDays(12).ToString("dd.MM.yyyy"), list);
        Assert.Contains("Tarihi yaklaşan demirbaş / araç", list); // bildirim zili
        Assert.Contains("data-print-parts=\"costs\"", list);

        // Muayene kaydı sonraki tarihi ve km'yi günceller
        await client.PostFormAsync($"/yonetim/demirbaslar/kayit/{id}", token, ("Date", Today.ToString("yyyy-MM-dd")), ("Kind", "Muayene"), ("Description", "Periyodik muayene"),
            ("Cost", "1850"), ("Km", "120500"), ("NextDue", Today.AddYears(2).ToString("yyyy-MM-dd")));
        var asset = await app.WithDbAsync(db => db.Assets.AsNoTracking().Include(x => x.Logs).SingleAsync(x => x.Id == id));
        Assert.Equal((Today.AddYears(2), 120500, 1850m), (asset.InspectionDue!.Value, asset.Km!.Value, Assert.Single(asset.Logs).Cost));
        Assert.Equal(0, await app.WithDbAsync(db => AssetsController.AttentionCountAsync(db, Today)));
        Assert.Contains("Periyodik muayene", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/demirbaslar/detay/{id}")));

        await client.PostFormAsync($"/yonetim/demirbaslar/sil/{id}", token);
        Assert.Equal(0, await app.WithDbAsync(db => db.AssetLogs.CountAsync()));
    }

    [Fact]
    public async Task Leaves_RecordBalanceAndForm()
    {
        await using var app = postgres.CreateApp("erp_leaves");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var employee = await app.WithDbAsync(async db =>
        {
            var e = new Employee { Name = "Ali Usta", StartDate = Today.AddYears(-3).AddDays(-10), NetSalary = 30000 };
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            return e.Id;
        });
        var start = Today.AddDays(7);
        await client.PostFormAsync("/yonetim/muhasebe/personel/izinler/ekle", token, ("EmployeeId", employee.ToString()), ("Kind", LeaveLabels.Annual),
            ("StartDate", start.ToString("yyyy-MM-dd")), ("EndDate", start.AddDays(6).ToString("yyyy-MM-dd")), ("Days", "0"));
        var leave = await app.WithDbAsync(db => db.EmployeeLeaves.AsNoTracking().SingleAsync(x => x.EmployeeId == employee));
        Assert.Equal(6m, leave.Days); // 7 gün, pazar hariç

        // Çakışan izin reddedilir
        await client.PostFormAsync("/yonetim/muhasebe/personel/izinler/ekle", token, ("EmployeeId", employee.ToString()), ("Kind", "Mazeret izni"),
            ("StartDate", start.AddDays(2).ToString("yyyy-MM-dd")), ("EndDate", start.AddDays(2).ToString("yyyy-MM-dd")), ("Days", "1"));
        Assert.Equal(1, await app.WithDbAsync(db => db.EmployeeLeaves.CountAsync(x => x.EmployeeId == employee)));

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/muhasebe/personel/izinler"));
        Assert.Contains("42 gün", page); // 3 yıl x 14
        Assert.Contains("36 gün", page); // kalan
        var form = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/muhasebe/personel/izinler/belge/{leave.Id}"));
        Assert.Contains("İZİN FORMU", form);
        Assert.Contains("Ali Usta", form);
    }

    [Fact]
    public async Task StockCount_AppliesDifferencesAgainstCurrentStock()
    {
        await using var app = postgres.CreateApp("erp_stock_count");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var (a, b) = await app.WithDbAsync(async db =>
        {
            var p1 = new Product { Name = "Köşe takozu", Unit = "Adet" };
            var p2 = new Product { Name = "Conta", Unit = "Metre" };
            db.Products.AddRange(p1, p2);
            await db.SaveChangesAsync();
            db.StockMovements.AddRange(new StockMovement { ProductId = p1.Id, Date = Today, Kind = StockMovementKind.Opening, Quantity = 100 },
                new StockMovement { ProductId = p2.Id, Date = Today, Kind = StockMovementKind.Opening, Quantity = 50 });
            await db.SaveChangesAsync();
            return (p1.Id, p2.Id);
        });
        await client.PostFormAsync("/yonetim/muhasebe/urunler/sayim/ac", token, ("date", Today.ToString("yyyy-MM-dd")));
        var count = await app.WithDbAsync(db => db.StockCounts.AsNoTracking().Include(x => x.Lines).SingleAsync());
        Assert.Equal(100m, count.Lines.Single(x => x.ProductId == a).Expected);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/muhasebe/urunler/sayim/{count.Id}"));
        Assert.Contains("Sayım formu (kör)", page);

        // Sayım açıkken 10 adet daha çıkış oldu: fark onay anındaki stoğa göre hesaplanır.
        await app.WithDbAsync(async db => { db.StockMovements.Add(new StockMovement { ProductId = a, Date = Today, Kind = StockMovementKind.Adjustment, Quantity = -10 }); await db.SaveChangesAsync(); return 0; });
        var lineA = count.Lines.Single(x => x.ProductId == a).Id;
        await client.PostFormAsync($"/yonetim/muhasebe/urunler/sayim/{count.Id}", token, ($"sayilan_{lineA}", "87"), ("onayla", "true"));
        var stockA = await app.WithDbAsync(db => db.StockMovements.Where(x => x.ProductId == a).SumAsync(x => x.Quantity));
        var stockB = await app.WithDbAsync(db => db.StockMovements.Where(x => x.ProductId == b).SumAsync(x => x.Quantity));
        Assert.Equal((87m, 50m), (stockA, stockB)); // sayılmayan conta değişmez
        Assert.Equal(StockCountStatus.Applied, await app.WithDbAsync(db => db.StockCounts.Select(x => x.Status).SingleAsync()));
    }

    [Fact]
    public async Task WarrantyCertificate_ListsProductsAndEndDate()
    {
        await using var app = postgres.CreateApp("erp_warranty");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var customer = await QuoteDocumentTests.NewCustomerAsync(app);
        await DrawingLists.PostAsync(client, token, "Garanti listesi", DrawingLists.Rows(DrawingLists.Row("Salon", 1200, 1400, quantity: 2)));
        var listId = await DrawingLists.ListIdAsync(app, "Garanti listesi");
        await client.PostFormAsync("/yonetim/siparisler/ekle", token, ("CustomerId", customer.ToString()), ("Title", "Garantili iş"), ("DrawingListId", listId.ToString()), ("OrderDate", "2026-10-01"));
        var orderId = await app.WithDbAsync(db => db.ProductionOrders.Where(o => o.Title == "Garantili iş").Select(o => o.Id).SingleAsync());
        await app.WithDbAsync(db => db.ProductionOrders.Where(o => o.Id == orderId).ExecuteUpdateAsync(s => s.SetProperty(o => o.DeliveredOn, new DateOnly(2026, 11, 1))));

        Assert.Contains($"/yonetim/siparisler/garanti-belgesi/{orderId}", await client.GetStringAsync($"/yonetim/siparisler/detay/{orderId}"));
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/siparisler/garanti-belgesi/{orderId}"));
        Assert.Contains("GARANTİ BELGESİ", html);
        Assert.Contains("Salon", html);
        Assert.Contains("2 yıl (01.11.2028 tarihine kadar)", html);
    }
}
