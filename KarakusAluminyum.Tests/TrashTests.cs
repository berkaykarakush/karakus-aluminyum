using System.Net;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KarakusAluminyum.Tests;

// Çöp kutusu: silinen belge alt kayıtlarıyla 30 gün saklanır, aynı numarasıyla ve bağlarıyla geri yüklenir.
[Collection("postgres")]
public sealed class TrashTests(PostgresFixture postgres)
{
    [Fact]
    public async Task DeletedQuote_RestoresWithItems_AndRelinksItsOrder()
    {
        var app = postgres.Shared;
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var (quoteId, _, _) = await OrderTests.AcceptedQuoteAsync(app, client, token);
        await app.WithDbAsync(async db =>
        {
            db.QuoteItems.Add(new QuoteItem { QuoteId = quoteId, Description = "Pencere", Quantity = 2, UnitPrice = 100, LineTotal = 200 });
            return await db.SaveChangesAsync();
        });
        await client.PostFormAsync($"/yonetim/siparisler/tekliften/{quoteId}", token);
        var orderId = (await OrderTests.OrderAsync(app, quoteId)).Id;

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/yonetim/crm/teklifler/sil/{quoteId}", token)).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.Quotes.AnyAsync(x => x.Id == quoteId)));
        Assert.Null(await app.WithDbAsync(db => db.ProductionOrders.Where(x => x.Id == orderId).Select(x => x.QuoteId).SingleAsync()));

        var item = await app.WithDbAsync(db => db.TrashItems.AsNoTracking().SingleAsync(x => x.Kind == "Teklif" && x.EntityId == quoteId));
        Assert.Equal(AppFactory.AdminEmail, item.DeletedBy);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cop-kutusu"));
        Assert.Contains(item.Title, page);
        Assert.Contains("30 gün", page);

        var restore = await client.PostFormAsync($"/yonetim/cop-kutusu/geri-yukle/{item.Id}", token);
        Assert.Equal($"/yonetim/crm/teklifler/detay/{quoteId}", restore.Headers.Location?.OriginalString);
        var quote = await app.WithDbAsync(db => db.Quotes.AsNoTracking().Include(x => x.Items).SingleAsync(x => x.Id == quoteId));
        Assert.Equal("Pencere", Assert.Single(quote.Items).Description);
        Assert.Equal(quoteId, await app.WithDbAsync(db => db.ProductionOrders.Where(x => x.Id == orderId).Select(x => x.QuoteId).SingleAsync()));
        Assert.False(await app.WithDbAsync(db => db.TrashItems.AnyAsync(x => x.Id == item.Id)));
    }

    [Fact]
    public async Task ShippedOrder_GoesToTrashWithDeliveryNotesAndPlan_AndComesBack()
    {
        var app = postgres.Shared;
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var (quoteId, _, designs) = await OrderTests.AcceptedQuoteAsync(app, client, token);
        await client.PostFormAsync($"/yonetim/siparisler/tekliften/{quoteId}", token);
        var orderId = (await OrderTests.OrderAsync(app, quoteId)).Id;
        await client.PostFormAsync($"/yonetim/siparisler/irsaliye/ekle/{orderId}", token, ("Date", "2026-11-20"),
            ("Lines[0].WindowDesignId", designs[0].ToString()), ("Lines[0].Quantity", "3"), ("Lines[1].WindowDesignId", designs[1].ToString()), ("Lines[1].Quantity", "2"));
        await app.WithDbAsync(async db =>
        {
            db.OrderInstallments.Add(new OrderInstallment { ProductionOrderId = orderId, Label = "Peşinat", Amount = 1000 });
            return await db.SaveChangesAsync();
        });
        var before = await OrderTests.OrderAsync(app, quoteId);
        Assert.Equal(OrderStatus.Shipped, before.Status);
        var noteId = Assert.Single(before.DeliveryNotes).Id;

        await client.PostFormAsync($"/yonetim/siparisler/sil/{orderId}", token);
        Assert.False(await app.WithDbAsync(db => db.ProductionOrders.AnyAsync(x => x.Id == orderId)));
        Assert.False(await app.WithDbAsync(db => db.DeliveryNotes.AnyAsync(x => x.Id == noteId)));
        Assert.False(await app.WithDbAsync(db => db.OrderInstallments.AnyAsync(x => x.ProductionOrderId == orderId)));

        var item = await app.WithDbAsync(db => db.TrashItems.SingleAsync(x => x.Kind == "Sipariş" && x.EntityId == orderId));
        await client.PostFormAsync($"/yonetim/cop-kutusu/geri-yukle/{item.Id}", token);
        var after = await OrderTests.OrderAsync(app, quoteId);
        Assert.Equal((orderId, before.OrderNumber, OrderStatus.Shipped), (after.Id, after.OrderNumber, after.Status));
        Assert.Equal(5m, Assert.Single(after.DeliveryNotes).Lines.Sum(l => l.Quantity));
        Assert.Equal(before.Events.Count, after.Events.Count);
        Assert.Equal(1000m, await app.WithDbAsync(db => db.OrderInstallments.Where(x => x.ProductionOrderId == orderId).SumAsync(x => x.Amount)));
    }

    [Fact]
    public async Task DeliveryNote_CanBeEdited_WithinRemainingQuantities()
    {
        var app = postgres.Shared;
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var (quoteId, _, designs) = await OrderTests.AcceptedQuoteAsync(app, client, token);
        await client.PostFormAsync($"/yonetim/siparisler/tekliften/{quoteId}", token);
        var orderId = (await OrderTests.OrderAsync(app, quoteId)).Id;
        await client.PostFormAsync($"/yonetim/siparisler/irsaliye/ekle/{orderId}", token, ("Date", "2026-11-20"), ("Lines[0].WindowDesignId", designs[0].ToString()), ("Lines[0].Quantity", "2"));
        var note = Assert.Single((await OrderTests.OrderAsync(app, quoteId)).DeliveryNotes);

        var form = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/siparisler/irsaliye/duzenle/{note.Id}"));
        Assert.Contains("name=\"Lines[0].Quantity\" value=\"2\"", form); // irsaliyedeki adet
        Assert.Contains($"İrsaliye {note.Number}", form);

        var over = await client.PostFormAsync($"/yonetim/siparisler/irsaliye/duzenle/{note.Id}", token, ("Date", "2026-11-22"), ("Lines[0].WindowDesignId", designs[0].ToString()), ("Lines[0].Quantity", "4"));
        Assert.Contains("en fazla 3 adet", WebUtility.HtmlDecode(await over.Content.ReadAsStringAsync()));

        await client.PostFormAsync($"/yonetim/siparisler/irsaliye/duzenle/{note.Id}", token, ("Date", "2026-11-22"), ("Driver", "Ali"),
            ("Lines[0].WindowDesignId", designs[0].ToString()), ("Lines[0].Quantity", "3"), ("Lines[1].Description", "Sineklik"), ("Lines[1].Quantity", "1"));
        var edited = Assert.Single((await OrderTests.OrderAsync(app, quoteId)).DeliveryNotes);
        Assert.Equal((note.Number, new DateOnly(2026, 11, 22), "Ali"), (edited.Number, edited.Date, edited.Driver));
        Assert.Equal(new[] { 3m, 1m }, edited.Lines.OrderBy(l => l.SortOrder).Select(l => l.Quantity));
    }

    [Fact]
    public async Task ExpiredItems_ArePurged_AndPermanentDeleteRemovesItem()
    {
        var app = postgres.Shared;
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var customer = await QuoteDocumentTests.NewCustomerAsync(app);
        var ids = await app.WithDbAsync(async db =>
        {
            var quotes = Enumerable.Range(0, 2).Select(i => new Quote { QuoteNumber = "C-" + Guid.NewGuid().ToString("N")[..10], Title = "Çöp " + i, CustomerId = customer }).ToList();
            db.Quotes.AddRange(quotes);
            await db.SaveChangesAsync();
            return quotes.Select(q => q.Id).ToArray();
        });
        foreach (var id in ids) await client.PostFormAsync($"/yonetim/crm/teklifler/sil/{id}", token);
        var items = await app.WithDbAsync(db => db.TrashItems.Where(x => x.Kind == "Teklif" && ids.Contains(x.EntityId)).OrderBy(x => x.EntityId).Select(x => x.Id).ToListAsync());
        Assert.Equal(2, items.Count);

        await app.WithDbAsync(db => db.TrashItems.Where(x => x.Id == items[0]).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedUtc, DateTime.UtcNow.AddDays(-TrashBin.KeepDays - 1))));
        await client.GetStringAsync("/yonetim/cop-kutusu");
        Assert.False(await app.WithDbAsync(db => db.TrashItems.AnyAsync(x => x.Id == items[0])));

        await client.PostFormAsync($"/yonetim/cop-kutusu/kalici-sil/{items[1]}", token);
        Assert.False(await app.WithDbAsync(db => db.TrashItems.AnyAsync(x => x.Id == items[1])));
        Assert.False(await app.WithDbAsync(db => db.Quotes.AnyAsync(x => ids.Contains(x.Id))));
    }

    [Fact]
    public async Task WorkLog_CanBeEdited_AndRestoredFromTrash()
    {
        var app = postgres.Shared;
        var (client, token) = await QuoteDocumentTests.AdminAsync(app);
        var id = await app.WithDbAsync(async db =>
        {
            var employee = new KarakusAluminyum.Web.Models.Accounting.Employee { Name = "Usta " + Guid.NewGuid().ToString("N")[..6] };
            db.Employees.Add(employee);
            await db.SaveChangesAsync();
            var log = new WorkLog { EmployeeId = employee.Id, Date = new DateOnly(2026, 11, 3), Activity = WorkActivities.Installation, Days = 1 };
            db.WorkLogs.Add(log);
            await db.SaveChangesAsync();
            return log.Id;
        });

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/yonetim/takvim/duzenle/{id}")).StatusCode);
        await client.PostFormAsync($"/yonetim/takvim/duzenle/{id}", token, ("date", "2026-11-04"), ("activity", WorkActivities.Production), ("days", "0.5"), ("note", "Atölye"));
        var log = await app.WithDbAsync(db => db.WorkLogs.AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal((new DateOnly(2026, 11, 4), WorkActivities.Production, 0.5m, "Atölye"), (log.Date, log.Activity, log.Days, log.Note));

        await client.PostFormAsync($"/yonetim/takvim/sil/{id}", token);
        Assert.False(await app.WithDbAsync(db => db.WorkLogs.AnyAsync(x => x.Id == id)));
        var item = await app.WithDbAsync(db => db.TrashItems.SingleAsync(x => x.Kind == "Takvim kaydı" && x.EntityId == id));
        await client.PostFormAsync($"/yonetim/cop-kutusu/geri-yukle/{item.Id}", token);
        Assert.True(await app.WithDbAsync(db => db.WorkLogs.AnyAsync(x => x.Id == id && x.Note == "Atölye")));
    }
}
