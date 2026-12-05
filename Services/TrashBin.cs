using System.Linq.Expressions;
using System.Text.Json;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace KarakusAluminyum.Web.Services;

public sealed class TrashException(string message) : Exception(message);

// Extra: yabancı anahtarı olmayan ama kayıtla birlikte gitmesi gereken kayıtlar (ör. giderin kasa hareketi).
// Take: normalde silmeyi engelleyen veya bağı koparılan alt kayıt türlerinden kayıtla birlikte saklanacaklar
// (ör. faturanın stok hareketleri ve ödeme eşleşmeleri; silinince bakiyeden düşer, geri yüklenince geri gelir).
public sealed record TrashOptions(IEnumerable<object>? Extra = null, IReadOnlyCollection<Type>? Take = null);

// Silme işlemi kaydı ve ona "cascade" ile bağlı alt kayıtları (kalemler, satırlar, olaylar...) anlık görüntü olarak saklar, sonra siler.
// Kayda "set null" ile bağlı başka kayıtların (ör. teklife bağlı sipariş) bağı da not edilir; geri yüklemede bağ yeniden kurulur.
// Geri yükleme kayıtları aynı numaralarıyla yeniden ekler. 30 günü geçen kayıtlar kalıcı olarak silinir.
public sealed class TrashBin
{
    public const int KeepDays = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);
    // Sırası geçmiş bildirimler geri yüklenince yeniden gönderilmesin diye saklanmaz.
    private static readonly HashSet<Type> NotKept = new() { typeof(NotificationJob) };

    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    public TrashBin(AppDbContext db, IAuditService audit) { _db = db; _audit = audit; }

    public sealed record Entity(string Type, Dictionary<string, JsonElement> Values);
    public sealed record Link(string Type, int Id, string Property, int Value);
    public sealed record Snapshot(List<Entity> Entities, List<Link> Links);

    // Kaydı çöp kutusuna taşır. Kaydı silen değişiklikler (ör. sipariş geçmişine not) aynı SaveChanges ile yazılır.
    public async Task<TrashItem> MoveAsync<T>(T entity, string kind, string title, string? url, string? user, string roles = "Admin,Editor", TrashOptions? options = null) where T : class
    {
        var entry = _db.Entry(entity);
        if (entry.State == EntityState.Detached) _db.Attach(entity);
        var graph = new List<object>();
        var links = new List<Link>();
        var seen = new HashSet<(Type, int)>();
        var take = options?.Take ?? Array.Empty<Type>();
        foreach (var extra in options?.Extra ?? Enumerable.Empty<object>()) await CollectAsync(extra, graph, links, seen, take);
        await CollectAsync(entity, graph, links, seen, take);
        // Ek kayıtlar sonradan eklendiği için onları gösteren bağlar ayıklanır.
        links.RemoveAll(l => seen.Contains((Find(l.Type).ClrType, l.Id)));

        var snapshot = new Snapshot(graph.Where(x => !NotKept.Contains(x.GetType())).Select(Capture).ToList(), links);
        var item = new TrashItem
        {
            Kind = kind, Title = Cut(title, 200), EntityType = _db.Entry(entity).Metadata.ClrType.FullName!, EntityId = KeyOf(entity),
            Url = url, Roles = roles, DataJson = JsonSerializer.Serialize(snapshot, Json), DeletedUtc = DateTime.UtcNow, DeletedBy = user
        };
        _db.TrashItems.Add(item);
        // Alt kayıtlar önce silinir; "set null" ile bağlı yüklenmiş kayıtların bağı EF tarafından boşaltılır.
        for (var i = graph.Count - 1; i >= 0; i--) _db.Remove(graph[i]);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("trash", entry.Metadata.ClrType.Name, item.EntityId.ToString(), $"{kind}: {item.Title}");
        return item;
    }

    // Kaydı ve alt kayıtlarını aynı numaralarıyla geri ekler; bağlı kayıtların bağını yeniden kurar.
    public async Task RestoreAsync(TrashItem item)
    {
        var snapshot = JsonSerializer.Deserialize<Snapshot>(item.DataJson, Json) ?? throw new TrashException("Çöp kutusu kaydı okunamadı.");
        var added = new List<object>();
        foreach (var data in snapshot.Entities)
        {
            var type = Find(data.Type);
            var instance = Activator.CreateInstance(type.ClrType)!;
            foreach (var property in type.GetProperties().Where(p => p.PropertyInfo is not null && data.Values.ContainsKey(p.Name)))
                property.PropertyInfo!.SetValue(instance, data.Values[property.Name].Deserialize(property.ClrType, Json));
            var entry = _db.Add(instance);
            foreach (var property in type.GetProperties().Where(p => p.IsShadowProperty() && data.Values.ContainsKey(p.Name)))
                entry.Property(property.Name).CurrentValue = data.Values[property.Name].Deserialize(property.ClrType, Json);
            added.Add(instance);
        }
        _db.TrashItems.Remove(item);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            foreach (var instance in added) _db.Entry(instance).State = EntityState.Detached;
            _db.Entry(item).State = EntityState.Unchanged;
            throw new TrashException("Geri yüklenemedi: bağlı olduğu kayıt (ör. müşteri veya sipariş) silinmiş ya da aynı numarayla yeni bir kayıt açılmış.");
        }

        // Bağı koparılan kayıt hâlâ duruyor ve başka bir kayda bağlanmamışsa eski bağ geri gelir.
        foreach (var link in snapshot.Links)
        {
            var type = Find(link.Type);
            var table = type.GetTableName();
            if (table is null) continue;
            var store = StoreObjectIdentifier.Table(table, type.GetSchema());
            var column = type.FindProperty(link.Property)?.GetColumnName(store);
            var key = type.FindPrimaryKey()!.Properties[0].GetColumnName(store);
            if (column is null || key is null) continue;
            await _db.Database.ExecuteSqlRawAsync($"UPDATE \"{table}\" SET \"{column}\" = {{0}} WHERE \"{key}\" = {{1}} AND \"{column}\" IS NULL", link.Value, link.Id);
        }
        await _audit.RecordAsync("restore", item.EntityType.Split('.').Last(), item.EntityId.ToString(), $"{item.Kind}: {item.Title}");
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        var limit = DateTime.UtcNow.AddDays(-KeepDays);
        return await _db.TrashItems.Where(x => x.DeletedUtc < limit).ExecuteDeleteAsync(cancellationToken);
    }

    public static DateTime PurgeDate(TrashItem item) => item.DeletedUtc.AddDays(KeepDays);

    public static bool CanSee(TrashItem item, System.Security.Claims.ClaimsPrincipal user) =>
        item.Roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(user.IsInRole);

    private async Task CollectAsync(object entity, List<object> graph, List<Link> links, HashSet<(Type, int)> seen, IReadOnlyCollection<Type> take)
    {
        var type = _db.Entry(entity).Metadata;
        var id = KeyOf(entity);
        if (!seen.Add((type.ClrType, id))) return;
        graph.Add(entity);
        foreach (var foreignKey in type.GetReferencingForeignKeys().Concat(type.GetDerivedTypes().SelectMany(x => x.GetDeclaredReferencingForeignKeys())))
        {
            if (foreignKey.Properties.Count != 1 || foreignKey.DeclaringEntityType.IsOwned()) continue;
            var dependentType = foreignKey.DeclaringEntityType;
            var property = foreignKey.Properties[0];
            var rows = await DependentsAsync(dependentType, property, id);
            if (rows.Count == 0) continue;
            var behavior = take.Contains(dependentType.ClrType) ? DeleteBehavior.Cascade : foreignKey.DeleteBehavior;
            switch (behavior)
            {
                case DeleteBehavior.Cascade or DeleteBehavior.ClientCascade:
                    foreach (var row in rows) await CollectAsync(row, graph, links, seen, take);
                    break;
                case DeleteBehavior.SetNull or DeleteBehavior.ClientSetNull:
                    if (dependentType.ClrType == type.ClrType && rows.Any(r => KeyOf(r) == id)) break;
                    links.AddRange(rows.Where(r => !seen.Contains((dependentType.ClrType, KeyOf(r))))
                        .Select(r => new Link(dependentType.ClrType.FullName!, KeyOf(r), property.Name, id)));
                    break;
                default:
                    if (rows.All(r => seen.Contains((dependentType.ClrType, KeyOf(r))))) break;
                    throw new TrashException($"Bu kayda bağlı {rows.Count} başka kayıt var ({dependentType.ClrType.Name}); önce onları kaldırın.");
            }
        }
    }

    private async Task<List<object>> DependentsAsync(IEntityType type, IProperty property, int id)
    {
        var set = (IQueryable)typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(type.ClrType).Invoke(_db, null)!;
        var x = Expression.Parameter(type.ClrType, "x");
        var value = Expression.Call(typeof(EF), nameof(EF.Property), new[] { property.ClrType }, x, Expression.Constant(property.Name));
        var lambda = Expression.Lambda(Expression.Equal(value, Expression.Constant(id, property.ClrType)), x);
        var where = Expression.Call(typeof(Queryable), nameof(Queryable.Where), new[] { type.ClrType }, set.Expression, Expression.Quote(lambda));
        return await ((IQueryable<object>)set.Provider.CreateQuery(where)).ToListAsync();
    }

    private Entity Capture(object entity)
    {
        var entry = _db.Entry(entity);
        return new Entity(entry.Metadata.ClrType.FullName!, entry.Properties.ToDictionary(p => p.Metadata.Name, p => JsonSerializer.SerializeToElement(p.CurrentValue, p.Metadata.ClrType, Json)));
    }

    private IEntityType Find(string clrName) =>
        _db.Model.GetEntityTypes().FirstOrDefault(x => x.ClrType.FullName == clrName && !x.IsOwned()) ?? throw new TrashException($"Kayıt türü bulunamadı: {clrName}");

    private int KeyOf(object entity)
    {
        var entry = _db.Entry(entity);
        var key = entry.Metadata.FindPrimaryKey()!.Properties;
        if (key.Count != 1 || key[0].ClrType != typeof(int)) throw new TrashException("Bu kayıt türü çöp kutusuna taşınamaz.");
        return (int)entry.Property(key[0].Name).CurrentValue!;
    }

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;
}

// Günde bir kez 30 günü geçen çöp kutusu kayıtlarını kalıcı olarak siler.
public sealed class TrashPurgeWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<TrashPurgeWorker> _logger;
    public TrashPurgeWorker(IServiceScopeFactory scopes, ILogger<TrashPurgeWorker> logger) { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var removed = await scope.ServiceProvider.GetRequiredService<TrashBin>().PurgeExpiredAsync(stoppingToken);
                if (removed > 0) _logger.LogInformation("Çöp kutusundan {Count} kayıt kalıcı olarak silindi.", removed);
            }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogWarning(error, "Çöp kutusu temizlenemedi."); }
            try { await Task.Delay(TimeSpan.FromHours(6), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}

public static class TrashExtensions
{
    // Kaydı çöp kutusuna taşır; silen kullanıcı oturumdan alınır.
    public static Task<TrashItem> TrashAsync<T>(this Microsoft.AspNetCore.Mvc.ControllerBase controller, T entity, string kind, string title, string? url, string roles = "Admin,Editor", TrashOptions? options = null) where T : class
        => controller.HttpContext.RequestServices.GetRequiredService<TrashBin>().MoveAsync(entity, kind, title, url, controller.User.Identity?.Name, roles, options);
}
