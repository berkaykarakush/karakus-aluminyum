using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using KarakusAluminyum.Web.Controllers;
using System.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<TrashBin>();
if (builder.Configuration.GetValue("Trash:PurgeEnabled", true)) builder.Services.AddHostedService<TrashPurgeWorker>();
builder.Services.AddRazorPages();
// Türkçe harfler HTML'de kodlanmadan yazılır; ham kaynağı okuyan tarayıcı ve yapay zekâ metni doğrudan görür. < > & " yine kaçırılır.
builder.Services.AddWebEncoders(options => options.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
// Container yeniden başladığında kimlik doğrulama çerezlerinin geçerli kalması için anahtar deposu kalıcı tutulur.
var dataProtectionPath = builder.Configuration["DataProtection:KeysPath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, ".keys");
Directory.CreateDirectory(dataProtectionPath);
builder.Services.AddDataProtection()
    .SetApplicationName("KarakusAluminyum")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
builder.Services.AddHealthChecks();
builder.Services.Configure<SiteSettings>(builder.Configuration.GetSection("SiteSettings"));
builder.Services.AddScoped<SeoService>();
builder.Services.AddScoped<LengthUnits>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ModuleReportService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Production.OrderService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Production.ServiceDesk>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Production.MaterialPlanning>();
builder.Services.AddHttpClient(KarakusAluminyum.Web.Services.Production.PriceLists.TcmbClient, client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Documents.DocumentBrandingProvider>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Accounting.AccountingService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Accounting.AccountingQueries>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Accounting.InvoiceImportService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Accounting.PeriodReportService>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Seo.SiteContentIndex>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Seo.IndexNowPublisher>();
builder.Services.AddHttpClient(KarakusAluminyum.Web.Services.Seo.IndexNowPublisher.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
if (!builder.Environment.IsDevelopment()) builder.Services.AddHostedService<KarakusAluminyum.Web.Services.Seo.IndexNowBackgroundService>();
// Uygulama TLS'i sonlandıran proxy arkasında çalışır. Başlıklara yalnızca özel ağdan gelen istekte güvenilir;
// bu yüzden web konteyneri internete doğrudan açılmamalıdır.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var network in new[] { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "::1/128", "fc00::/7" })
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AnalyticsController.RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    // Tek IP saatte en fazla 10 form gönderebilir; böylece tek kaynak saatlik bildirim sınırını tek başına dolduramaz.
    options.AddPolicy(ContactController.RateLimitPolicy, context => PerIp(context, 10, TimeSpan.FromHours(1)));
    // Hesap kilidi tek hesabı korur; bu sınır farklı hesaplar üzerinde şifre denemeyi yavaşlatır.
    options.AddPolicy(AccountController.RateLimitPolicy, context => PerIp(context, 10, TimeSpan.FromMinutes(5)));
    // QR ile açılan belgeler: anahtar denemesini yavaşlatır, gerçek kullanımı etkilemez.
    options.AddPolicy(KarakusAluminyum.Web.Controllers.DocumentLinksController.RateLimitPolicy, context => PerIp(context, 60, TimeSpan.FromMinutes(1)));

    static RateLimitPartition<string> PerIp(HttpContext context, int limit, TimeSpan window)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString();
        // Gerçek sunucuda IP her zaman vardır; yalnızca bellek içi test sunucusunda boş gelir.
        return ip is null
            ? RateLimitPartition.GetNoLimiter("no-ip")
            : RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window });
    }
});
builder.Services.AddScoped<SiteSettingsProvider>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Documents.PresentationBuilder>();
builder.Services.Configure<KarakusAluminyum.Web.Services.Prospecting.ProspectingOptions>(builder.Configuration.GetSection(KarakusAluminyum.Web.Services.Prospecting.ProspectingOptions.SectionName));
builder.Services.AddHttpClient(KarakusAluminyum.Web.Services.Prospecting.GooglePlacesClient.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient(KarakusAluminyum.Web.Services.Prospecting.WebsiteReader.ClientName, client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(KarakusAluminyum.Web.Services.Prospecting.WebsiteReader.CreateHandler);
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Prospecting.IPlacesClient, KarakusAluminyum.Web.Services.Prospecting.GooglePlacesClient>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Prospecting.IWebsiteReader, KarakusAluminyum.Web.Services.Prospecting.WebsiteReader>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Prospecting.ProspectScanner>();
builder.Services.AddSingleton<KarakusAluminyum.Web.Services.Prospecting.ProspectSignal>();
if (builder.Configuration.GetValue("Prospecting:WorkerEnabled", true)) builder.Services.AddHostedService<KarakusAluminyum.Web.Services.Prospecting.ProspectWorker>();
builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection(NotificationOptions.SectionName));
builder.Services.AddHttpClient(KarakusAluminyum.Web.Services.Notifications.WhatsAppCloudSender.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<KarakusAluminyum.Web.Services.Notifications.NotificationSignal>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.IEmailSender, KarakusAluminyum.Web.Services.Notifications.SmtpEmailSender>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.IWhatsAppSender, KarakusAluminyum.Web.Services.Notifications.WhatsAppCloudSender>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.NotificationQueue>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.NotificationDispatcher>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.CustomerNotifier>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.MaintenanceReminders>();
builder.Services.AddScoped<KarakusAluminyum.Web.Services.Notifications.ReviewRequests>();
if (builder.Configuration.GetValue("Notifications:WorkerEnabled", true)) builder.Services.AddHostedService<KarakusAluminyum.Web.Services.Notifications.NotificationWorker>();
builder.Services.AddSingleton<KarakusAluminyum.Web.Services.Production.ExchangeRateCache>();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"), npgsql => npgsql.EnableRetryOnFailure(3))
        .AddInterceptors(KarakusAluminyum.Web.Services.Production.ProfileSystemRateInterceptor.Instance));
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 8;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedEmail = false;
    options.Lockout.AllowedForNewUsers = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/yonetim-giris";
    options.AccessDeniedPath = "/erisim-engellendi";
    options.Cookie.Name = "KarakusAluminyum.AdminAuth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
});

// Tarayıcı siteyi bir yıl boyunca yalnızca HTTPS ile açar. Alt alan adları (e-posta paneli vb.) kapsanmaz.
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

var app = builder.Build();

// Şema yönetimi açıkça seçilir. Production'da var olan DB'yi EnsureCreated ile değiştirmeyin.
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var schemaMode = app.Configuration["Database:SchemaMode"] ?? (app.Environment.IsDevelopment() ? "ensurecreated" : "existing");
    if (schemaMode.Equals("ensurecreated", StringComparison.OrdinalIgnoreCase))
        await db.Database.EnsureCreatedAsync();
    else if (schemaMode.Equals("migrate", StringComparison.OrdinalIgnoreCase))
    {
        if (!db.Database.GetMigrations().Any())
            throw new InvalidOperationException("Database:SchemaMode=migrate seçildi ancak EF Core migration bulunamadı. Önce migration oluşturun ve mevcut veritabanı için baseline planını uygulayın.");
        await db.Database.MigrateAsync();
    }
    else if (!schemaMode.Equals("existing", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Database:SchemaMode yalnızca ensurecreated, migrate veya existing olabilir.");

    // Idempotent CRM/audit DDL, mevcut kurulumlarda geçiş sırasında korunması gereken şemayı ekler.
    await CrmSchemaInitializer.EnsureCreatedAsync(db);
    await scope.ServiceProvider.GetRequiredService<KarakusAluminyum.Web.Services.Production.ExchangeRateCache>().ReloadAsync(db);
    // Seed, galeriyi adrese göre karşılaştırır; eski adresler önce taşınmalıdır. Görsel hatası sitenin açılmasını engellemez.
    try { await KarakusAluminyum.Web.Services.ImageMigration.RunAsync(db, app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), app.Logger); }
    catch (Exception error) when (error is not OperationCanceledException) { app.Logger.LogError(error, "Görsel geçişi tamamlanamadı."); }
    await SeedData.InitializeAsync(scope.ServiceProvider, app.Configuration);
    await SampleSystemValues.ApplyAsync(db);
    await DocumentTemplateUpgrade.ApplyAsync(db);
    // Seed sistemleri oluşturup değerlerini yazdıktan sonra çalışmalı.
    await KarakusAluminyum.Web.Services.Drawing.LegacyDrawingSystems.RunAsync(db);
    // Marka serileri eski çizimlere otomatik atanmasın diye en sonda eklenir.
    await BrandSeriesCatalog.ApplyAsync(db);
    await BrandLogos.ApplyAsync(db);
}

// Şema, IP ve yönlendirmeler gerçek istemciye göre işlensin diye en başta çalışır.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/hata/500");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/hata/{0}");
app.UseHttpsRedirection();
// Panel ve iç adresler bağlantı verilse de arama sonuçlarına girmez.
app.Use((context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/yonetim") || path.StartsWithSegments("/yonetim-giris") || path.StartsWithSegments("/t") || path.StartsWithSegments("/belge") || path.StartsWithSegments("/hata") || path.StartsWithSegments("/health"))
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
    return next();
});
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // Yüklenen dosyanın adı benzersizdir, sürümlü CSS/JS adresi içerik değişince değişir: ikisi de uzun süre saklanabilir.
        var request = context.Context.Request;
        var longLived = request.Path.StartsWithSegments("/uploads") || request.Path.StartsWithSegments("/fonts") || request.Query.ContainsKey("v");
        context.Context.Response.Headers.CacheControl = longLived ? "public,max-age=31536000,immutable"
            : request.Path.StartsWithSegments("/images") ? "public,max-age=2592000" : "public,max-age=3600";
    }
});
// Eski PNG/JPG adresleri (arama motoru, dış bağlantı, eski belge kopyası) WebP karşılığına yönlenir.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase) && extension is ".png" or ".jpg" or ".jpeg")
        {
            var target = Path.ChangeExtension(path, ".webp");
            if (app.Environment.WebRootFileProvider.GetFileInfo(target).Exists)
            {
                context.Response.Redirect(new PathString(target).ToUriComponent() + context.Request.QueryString, permanent: true);
                return;
            }
        }
    }
    await next();
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "areas", pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapRazorPages();
app.MapGet("/health", async (AppDbContext db, CancellationToken cancellationToken) =>
{
    try
    {
        return await db.Database.CanConnectAsync(cancellationToken)
            ? Results.Ok(new { status = "healthy", database = "reachable" })
            : Results.Json(new { status = "unhealthy", database = "unreachable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch
    {
        return Results.Json(new { status = "unhealthy", database = "unreachable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();
app.Run();

// Entegrasyon testlerinde WebApplicationFactory<Program> için gerekli.
public partial class Program { }
