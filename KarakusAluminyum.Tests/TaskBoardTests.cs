using System.Net;
using System.Net.Http.Json;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Drawing;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services.Production;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KarakusAluminyum.Tests;

// İş panosu: sipariş bazlı işler, sürükle-bırak, planın personel takvimine yazılması ve rapor.
[Collection("postgres")]
public sealed class TaskBoardTests(PostgresFixture postgres)
{
    private static DateOnly Today => KarakusAluminyum.Web.Services.Documents.PrintDates.Today;

    [Fact]
    public void Task_LateAndDurations()
    {
        var t = new ProjectTask { Status = ProjectTaskStatus.Planned, PlannedStart = Today.AddDays(-4), PlannedEnd = Today.AddDays(-1) };
        Assert.True(t.IsLate(Today));
        Assert.Equal(4, t.PlannedDays);
        (t.Status, t.StartedOn, t.DoneOn) = (ProjectTaskStatus.Done, Today.AddDays(-4), Today);
        Assert.False(t.IsLate(Today));
        Assert.Equal((5, 1), (t.ActualDays!.Value, t.DelayDays!.Value));
        Assert.True(new TaskType { Categories = "railing" }.SuggestedFor(new[] { "railing", "pvc" }));
        Assert.False(new TaskType { Categories = "railing" }.SuggestedFor(new[] { "pvc" }));
        Assert.True(new TaskType().SuggestedFor(new[] { "pvc" }));
    }

    [Fact]
    public async Task Board_SuggestsPlansMovesAndReports()
    {
        await using var app = postgres.CreateApp("task_board");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var customer = await QuoteDocumentTests.NewCustomerAsync(app);
        var (orderId, ali, team) = await app.WithDbAsync(async db =>
        {
            var list = new DrawingList { Name = "Korkuluklu iş", CustomerId = customer, Items = { new WindowDesign { Name = "Balkon", Category = ProductCategories.Railing, WidthMm = 3000, HeightMm = 1100, Quantity = 1 } } };
            var order = new ProductionOrder { OrderNumber = "SP-PANO", CustomerId = customer, Title = "Balkon korkuluğu", OrderDate = Today, DrawingList = list };
            var a = new Employee { Name = "Ali Usta" };
            var t = new Installer { Name = "Montaj Ekibi", TeamSize = 3 };
            db.AddRange(order, a, t);
            await db.SaveChangesAsync();
            return (order.Id, a.Id, t.Id);
        });

        // Varsayılan iş türleri eklendi; korkuluklu siparişe korkuluk işleri önerilir, doğrama işleri önerilmez.
        Assert.Equal(TaskTypeSeed.Defaults.Length, await app.WithDbAsync(db => db.TaskTypes.CountAsync()));
        var details = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/siparisler/detay/{orderId}"));
        Assert.Contains("Balkon korkuluklarının yapılması", details);
        Assert.Contains("İmalat ölçüsü", details);
        Assert.DoesNotContain("Doğramaların takılması", details);
        var types = await app.WithDbAsync(db => db.TaskTypes.AsNoTracking().Where(x => x.Name == "İmalat ölçüsü" || x.Name == "Balkon korkuluklarının yapılması" || x.Name == "Korkuluk camlarının takılması").ToListAsync());
        await client.PostFormAsync($"/yonetim/isler/oneriler/{orderId}", token, types.Select(t => ("types", t.Id.ToString())).ToArray());
        await client.PostFormAsync($"/yonetim/isler/oneriler/{orderId}", token, types.Select(t => ("types", t.Id.ToString())).ToArray()); // tekrar eklenmez
        Assert.Equal(3, await app.WithDbAsync(db => db.ProjectTasks.CountAsync(x => x.ProductionOrderId == orderId && x.Status == ProjectTaskStatus.Todo)));

        // Elle iş + plan: 2 gün × (Ali + 3 kişilik ekip) takvime yazılır, iş "Planlandı" olur.
        Assert.Contains("İş türü seçin veya iş adını elle yazın", WebUtility.HtmlDecode(await (await client.PostFormAsync("/yonetim/isler/ekle", token, ("ProductionOrderId", orderId.ToString()))).Content.ReadAsStringAsync()));
        var start = Today.AddDays(1).DayOfWeek == DayOfWeek.Sunday ? Today.AddDays(2) : Today.AddDays(1);
        var end = start.AddDays(1).DayOfWeek == DayOfWeek.Sunday ? start.AddDays(2) : start.AddDays(1);
        var created = await client.PostFormAsync("/yonetim/isler/ekle", token, ("ProductionOrderId", orderId.ToString()), ("Title", "Merdiven küpeştesinin değişmesi"), ("PlannedStart", start.ToString("yyyy-MM-dd")),
            ("PlannedEnd", end.ToString("yyyy-MM-dd")), ("EmployeeIds", ali.ToString()), ("InstallerIds", team.ToString()), ("SkipSundays", "true"), ("Days", "1"), ("Back", $"/yonetim/siparisler/detay/{orderId}#isler"));
        Assert.Equal($"/yonetim/siparisler/detay/{orderId}#isler", created.Headers.Location!.OriginalString);
        var manual = await app.WithDbAsync(db => db.ProjectTasks.Include(x => x.WorkLogs).AsNoTracking().SingleAsync(x => x.Title == "Merdiven küpeştesinin değişmesi"));
        Assert.Equal((ProjectTaskStatus.Planned, (int?)null, 4), (manual.Status, manual.TaskTypeId, manual.WorkLogs.Count));
        Assert.All(manual.WorkLogs, l => Assert.Equal(orderId, l.ProductionOrderId));
        Assert.Equal(8m, manual.WorkLogs.Sum(WorkStats.ManDays)); // 2 gün × (1 + 3 kişi)

        // Pano ve takvimde görünür
        var board = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/isler"));
        Assert.Contains("Merdiven küpeştesinin değişmesi", board);
        Assert.Contains("SP-PANO", board);
        Assert.Contains("SP-PANO · Merdiven küpeştesinin değişmesi", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/takvim?hafta={WorkStats.WeekStart(start):yyyy-MM-dd}")));

        // Sürükle-bırak: Devam ediyor → başlangıç günü; Bitti → bitiş günü ve ileri tarihli plan silinir.
        var inProgress = await client.PostJsonAsync("/yonetim/isler/tasi", token, new { id = manual.Id, status = (int)ProjectTaskStatus.InProgress, beforeId = (int?)null });
        Assert.Equal(HttpStatusCode.OK, inProgress.StatusCode);
        var done = await client.PostJsonAsync("/yonetim/isler/tasi", token, new { id = manual.Id, status = (int)ProjectTaskStatus.Done, beforeId = (int?)null });
        Assert.Contains("ileri tarihli plan", WebUtility.HtmlDecode(await done.Content.ReadAsStringAsync()));
        manual = await app.WithDbAsync(db => db.ProjectTasks.Include(x => x.WorkLogs).AsNoTracking().SingleAsync(x => x.Id == manual.Id));
        Assert.Equal((ProjectTaskStatus.Done, Today, Today, 0), (manual.Status, manual.StartedOn!.Value, manual.DoneOn!.Value, manual.WorkLogs.Count));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync("/yonetim/isler/tasi", token, new { id = manual.Id, status = 9, beforeId = (int?)null })).StatusCode);

        // Sütun içi sıra: üçüncü kart birincinin önüne
        var todo = await app.WithDbAsync(db => db.ProjectTasks.AsNoTracking().Where(x => x.Status == ProjectTaskStatus.Todo).OrderBy(x => x.SortOrder).Select(x => x.Id).ToListAsync());
        await client.PostJsonAsync("/yonetim/isler/tasi", token, new { id = todo[2], status = (int)ProjectTaskStatus.Todo, beforeId = (int?)todo[0] });
        Assert.Equal(new[] { todo[2], todo[0], todo[1] }, await app.WithDbAsync(db => db.ProjectTasks.AsNoTracking().Where(x => x.Status == ProjectTaskStatus.Todo).OrderBy(x => x.SortOrder).Select(x => x.Id).ToListAsync()));

        // ◀ ▶ düğmeleri (sürüklemeden)
        await client.PostFormAsync($"/yonetim/isler/adim/{todo[1]}", token, ("yon", "1"));
        Assert.Equal(ProjectTaskStatus.Planned, await app.WithDbAsync(db => db.ProjectTasks.Where(x => x.Id == todo[1]).Select(x => x.Status).SingleAsync()));

        // Takvimden işe bağlı çalışma (geçmiş gün = gerçekleşen) ve rapor
        var yesterday = Today.AddDays(-1);
        await client.PostFormAsync("/yonetim/takvim/ekle", token, ("EmployeeIds", ali.ToString()), ("From", yesterday.ToString("yyyy-MM-dd")), ("SkipSundays", "false"), ("ProjectTaskId", todo[1].ToString()), ("Activity", WorkActivities.Installation), ("Days", "1"));
        var log = await app.WithDbAsync(db => db.WorkLogs.AsNoTracking().SingleAsync(x => x.ProjectTaskId == todo[1]));
        Assert.Equal(orderId, log.ProductionOrderId); // iş seçilince sipariş işten gelir
        var report = await app.WithDbAsync(db => TaskBoard.ReportAsync(db, Today.AddDays(-30), Today.AddDays(30), Today));
        var orderRow = report.Orders.Single(x => x.OrderId == orderId);
        Assert.Equal((1, 1m), (orderRow.Done, orderRow.ManDays));
        Assert.Contains(report.Finished, t => t.Id == manual.Id);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/yonetim/isler/rapor")).StatusCode);

        // İş silinince gerçekleşmiş takvim kaydı siparişte kalır
        await client.PostFormAsync($"/yonetim/isler/sil/{todo[1]}", token);
        var kept = await app.WithDbAsync(db => db.WorkLogs.AsNoTracking().SingleAsync(x => x.Id == log.Id));
        Assert.Equal(((int?)null, (int?)orderId), (kept.ProjectTaskId, kept.ProductionOrderId));
    }

    [Fact]
    public async Task Replan_KeepsPastAndReplacesFuture_AndTypesAreEditable()
    {
        await using var app = postgres.CreateApp("task_replan");
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var customer = await QuoteDocumentTests.NewCustomerAsync(app);
        var (orderId, ali, veli) = await app.WithDbAsync(async db =>
        {
            var order = new ProductionOrder { OrderNumber = "SP-PLAN", CustomerId = customer, Title = "Doğrama", OrderDate = Today };
            var a = new Employee { Name = "Ali" }; var v = new Employee { Name = "Veli" };
            db.AddRange(order, a, v); await db.SaveChangesAsync(); return (order.Id, a.Id, v.Id);
        });
        // Geçmişten başlayan ilk plan: geçmiş günler de yazılır (sonradan girilen iş).
        await client.PostFormAsync("/yonetim/isler/ekle", token, ("ProductionOrderId", orderId.ToString()), ("Title", "Cam montajı"), ("PlannedStart", Today.AddDays(-2).ToString("yyyy-MM-dd")),
            ("PlannedEnd", Today.AddDays(3).ToString("yyyy-MM-dd")), ("EmployeeIds", ali.ToString()), ("SkipSundays", "false"), ("Days", "1"));
        var task = await app.WithDbAsync(db => db.ProjectTasks.AsNoTracking().SingleAsync(x => x.Title == "Cam montajı"));
        Assert.Equal(6, await app.WithDbAsync(db => db.WorkLogs.CountAsync(x => x.ProjectTaskId == task.Id)));

        // Düzenlemede "yeniden yaz" işaretli değilse plan değişmez.
        await client.PostFormAsync($"/yonetim/isler/{task.Id}", token, ("ProductionOrderId", orderId.ToString()), ("Title", "Cam montajı"), ("Status", "Planned"), ("Note", "Asansör yok"), ("ApplyPlan", "false"),
            ("PlannedStart", Today.ToString("yyyy-MM-dd")), ("EmployeeIds", veli.ToString()));
        Assert.Equal(6, await app.WithDbAsync(db => db.WorkLogs.CountAsync(x => x.ProjectTaskId == task.Id && x.EmployeeId == ali)));
        Assert.Equal("Asansör yok", await app.WithDbAsync(db => db.ProjectTasks.Where(x => x.Id == task.Id).Select(x => x.Note).SingleAsync()));

        // Yeniden plan: Veli'ye geçer; bugün ve öncesindeki Ali kayıtları kalır, gelecekteki Ali kayıtları silinir, geçmişe yeni kayıt eklenmez.
        await client.PostFormAsync($"/yonetim/isler/{task.Id}", token, ("ProductionOrderId", orderId.ToString()), ("Title", "Cam montajı"), ("Status", "Planned"), ("ApplyPlan", "true"),
            ("PlannedStart", Today.AddDays(-2).ToString("yyyy-MM-dd")), ("PlannedEnd", Today.AddDays(2).ToString("yyyy-MM-dd")), ("EmployeeIds", veli.ToString()), ("SkipSundays", "false"), ("Days", "1"));
        var logs = await app.WithDbAsync(db => db.WorkLogs.AsNoTracking().Where(x => x.ProjectTaskId == task.Id).ToListAsync());
        Assert.Equal(3, logs.Count(x => x.EmployeeId == ali)); // -2, -1, bugün
        Assert.All(logs.Where(x => x.EmployeeId == ali), x => Assert.True(x.Date <= Today));
        Assert.Equal(new[] { Today, Today.AddDays(1), Today.AddDays(2) }, logs.Where(x => x.EmployeeId == veli).Select(x => x.Date).OrderBy(x => x).ToArray());

        // İş türü eklenir ve düzenlenir; pasif tür önerilmez.
        await client.PostFormAsync("/yonetim/isler/turler", token, ("id", "0"), ("name", "Sineklik montajı"), ("activity", WorkActivities.Installation), ("categories", ProductCategories.Pvc), ("defaultDays", "0.5"));
        var type = await app.WithDbAsync(db => db.TaskTypes.AsNoTracking().SingleAsync(x => x.Name == "Sineklik montajı"));
        Assert.Equal(("pvc", 0.5m, true), (type.Categories!, type.DefaultDays, type.IsActive));
        await client.PostFormAsync("/yonetim/isler/turler", token, ("id", type.Id.ToString()), ("name", "Sineklik montajı"), ("activity", WorkActivities.Installation), ("defaultDays", "1"));
        Assert.False(await app.WithDbAsync(db => db.TaskTypes.Where(x => x.Id == type.Id).Select(x => x.IsActive).SingleAsync()));
        Assert.Contains("Sineklik montajı", WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/isler/turler")));
        Assert.Contains("href=\"/yonetim/isler\"", await client.GetStringAsync("/yonetim/isler/turler")); // menüde
    }

    [Fact]
    public async Task ExistingDatabase_GetsTaskTables()
    {
        await using (var first = postgres.CreateApp("task_upgrade"))
        {
            first.NewClient();
            await first.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE \"WorkLogs\" DROP COLUMN \"ProjectTaskId\"; DROP TABLE \"ProjectTasks\"; DROP TABLE \"TaskTypes\"; DELETE FROM \"SiteSettingRecords\" WHERE \"Key\" = 'TaskTypesSeeded';"));
        }
        await using var second = postgres.CreateApp("task_upgrade", schemaMode: "existing");
        var (client, _) = await QuoteDocumentTests.AdminAsync(second);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/yonetim/isler")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/yonetim/takvim")).StatusCode);
        Assert.Equal(TaskTypeSeed.Defaults.Length, await second.WithDbAsync(db => db.TaskTypes.CountAsync()));
    }
}

internal static class JsonPostExtensions
{
    public static Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string url, string token, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        return client.SendAsync(request);
    }
}
