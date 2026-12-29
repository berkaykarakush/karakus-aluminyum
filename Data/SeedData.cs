using KarakusAluminyum.Web.Models.Accounting;
using System.Text.Json;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Models.Drawing;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Data;

public static class SeedData
{
    private sealed record ServiceSeed(string Name, string Slug, string Description, string ImageUrl);

    private static readonly ServiceSeed[] Services =
    {
        new("Alüminyum Doğrama", 
            "aluminyum-dograma", 
            "Konut ve ticari yapılar için projeye uygun alüminyum doğrama çözümleri.", 
            "/images/aluminyum-dograma.webp"),
        new("PVC Doğrama", 
            "pvc-dograma", 
            "Kapı ve pencere uygulamaları için kullanım ihtiyacına uygun PVC doğrama çözümleri."
            ,"/images/pvc-dograma.webp"),
        new("Otomatik Giyotin Camlama Sistemleri", 
            "otomatik-giyotin-camlama-sistemleri", 
            "Dikey hareketli cam uygulamaları için otomatik giyotin camlama sistemleri.",
            "/images/otomatik-giyotin-camlama-sistemleri.webp"),
        new("Manuel Giyotin Rüzgâr Kırıcı Sistemleri", 
            "manuel-giyotin-ruzgar-kirici-sistemleri", 
            "Teras ve açık alanlarda değerlendirilebilen manuel giyotin cam ve rüzgâr kırıcı çözümleri.",
            "/images/manuel-giyotin-ruzgar-kirici-sistemleri.webp"),
        new("Katlanır Cam Sistemleri", 
            "katlanir-cam-sistemleri", 
            "Balkon, teras ve benzeri alanlar için katlanır cam sistemi seçenekleri.",
            "/images/katlanir-cam-sistemleri.webp"),
        new("Yana Kayar Sürme Cam Sistemleri", 
            "yana-kayar-surme-cam-sistemleri", 
            "Geniş açıklıklar ve iç-dış mekân geçişleri için yana kayar sürme cam sistemleri.",
            "/images/yana-kayar-surme-cam-sistemleri.webp"),
        new("Otomatik Tente", 
            "otomatik-tente", 
            "Dış mekân gölgelendirmesi için otomatik tente çözümleri.",
            "/images/otomatik-tente.webp"),
        new("Fotoselli Döner Kapı", 
            "fotoselli-doner-kapi", 
            "Bina girişleri için fotoselli ve döner kapı sistemleri.",
            "/images/fotoselli-doner-kapi.webp"),
        new("Sarmal Kepenk ve Panjur Sistemleri", 
            "sarmal-kepenk-ve-panjur-sistemleri", 
            "Yapıların kapı ve pencere açıklıkları için kepenk ve panjur sistemleri.",
            "/images/sarmal-kepenk-ve-panjur-sistemleri.webp"),
        new("Ofis Bölme Sistemleri", 
            "ofis-bolme-sistemleri", 
            "Ofis alanlarının kullanım ihtiyacına göre düzenlenmesine yönelik bölme sistemleri.",
            "/images/ofis-bolme-sistemleri.webp"),
        new("Endüstriyel ve Garaj Kapı Sistemleri", 
            "endustriyel-ve-garaj-kapi-sistemleri", 
            "Endüstriyel alanlar ve garajlar için kapı sistemi çözümleri.",
            "/images/endustriyel-ve-garaj-kapi-sistemleri.webp"),
        new("Bahçe Kapısı ve Bariyer Sistemleri", 
            "bahce-kapisi-ve-bariyer-sistemleri", 
            "Araç ve yaya girişleri için bahçe kapısı ve bariyer sistemleri.",
            "/images/bahce-kapisi-ve-bariyer-sistemleri.webp"),
    };

    // Görselleri sonradan eklenen hizmetler: genel görselde kalmışsa kendi görseline geçer.
    private static readonly string[] DedicatedImageSlugs = { "endustriyel-ve-garaj-kapi-sistemleri", "bahce-kapisi-ve-bariyer-sistemleri" };

    // Artık sunulmayan hizmetler: önceden seed edilmiş veritabanlarından bir kez kaldırılır (SSS ve galeri görselleri de silinir).
    private static readonly string[] RetiredServiceSlugs = { "rampa-ve-koruk-sistemleri" };
    public const string RetiredServicesKey = "RetiredServicesRemoved";
    private const string RetiredServicesVersion = "1";

    public static string? OriginalDescription(string slug) => Services.FirstOrDefault(x => x.Slug == slug)?.Description;

    public const string GallerySeededKey = "GallerySeeded";
    public const string HomeFaqsSeededKey = "HomeFaqsSeeded";
    public const string DrawingSeededKey = "DrawingSeeded";
    public const string ClausesSeededKey = "ClausesSeeded";
    public const string ProductSystemsSeededKey = "ProductSystemsSeeded";
    public const string BrandsSeededKey = "BrandsSeeded";
    public const string AccountingSeededKey = "AccountingSeeded";
    public const string PresentationSeededKey = "PresentationSeeded";
    public const string ProspectingSeededKey = "ProspectingSeeded";
    private const string BrandSeedVersion = "2";

    // Listeye marka eklenince BrandSeedVersion artırılır.
    private static readonly (string Name, string Category)[] Brands =
    {
        ("Linea Rossa", ProductCategories.Aluminum), ("Asaş", ProductCategories.Aluminum), ("Çuhadaroğlu", ProductCategories.Aluminum), ("Burak Alüminyum", ProductCategories.Aluminum),
        ("Sistem Alüminyum", ProductCategories.Aluminum), ("Alutem", ProductCategories.Aluminum), ("Özgür", ProductCategories.Aluminum), ("Reynaers", ProductCategories.Aluminum),
        ("Schüco", ProductCategories.Aluminum), ("Alumil", ProductCategories.Aluminum),
        ("Winer", ProductCategories.Pvc), ("Egepen", ProductCategories.Pvc), ("Winsa", ProductCategories.Pvc), ("Fıratpen", ProductCategories.Pvc),
        ("Pimapen", ProductCategories.Pvc), ("Adopen", ProductCategories.Pvc), ("Kalde", ProductCategories.Pvc), ("Rehau", ProductCategories.Pvc),
        ("Veka", ProductCategories.Pvc), ("Gealan", ProductCategories.Pvc), ("Penhouse", ProductCategories.Pvc), ("Baywin", ProductCategories.Pvc),
        ("Aline", ProductCategories.Pvc), ("Kompen", ProductCategories.Pvc),
        ("Asaş", ProductCategories.Shutter),
        ("Vitrum", ProductCategories.Railing), ("Apart Grup", ProductCategories.Railing), ("Alutem", ProductCategories.Railing),
        ("Albert Genau", ProductCategories.GlassBalcony), ("Vitrum", ProductCategories.GlassBalcony), ("Apart Grup", ProductCategories.GlassBalcony), ("Black Cam Balkon", ProductCategories.GlassBalcony)
    };


    public const string WhatsAppOffKey = "WhatsAppAutoOff";
    public const string WinBackSeededKey = "QuoteWinBackSeeded";
    public const string TaskTypesSeededKey = "TaskTypesSeeded";

    // Tek seferlik seed'lerin işaretçileri; site ayarları ekranında gösterilmez.
    public static readonly string[] InternalSettingKeys = { GallerySeededKey, PresentationSeededKey, ProspectingSeededKey, HomeFaqsSeededKey, DrawingSeededKey, ClausesSeededKey, ContentSeed.VersionKey, ConstructionFocusSeed.MarkerKey, ProductSystemsSeededKey, BrandsSeededKey, AccountingSeededKey, RetiredServicesKey, KarakusAluminyum.Web.Services.Seo.IndexNowPublisher.KeySetting, KarakusAluminyum.Web.Services.Seo.IndexNowPublisher.MarkerSetting, KarakusAluminyum.Web.Services.Drawing.LegacyDrawingSystems.MarkerKey, SampleSystemValues.MarkerKey, BrandSeriesCatalog.MarkerKey, BrandLogos.MarkerKey, DocumentTemplateUpgrade.MarkerKey, WhatsAppOffKey, WinBackSeededKey, TaskTypesSeededKey, KarakusAluminyum.Web.Areas.Admin.Controllers.OrdersController.CapacityKey, KarakusAluminyum.Web.Services.Documents.DocumentBrandingProvider.Key };

    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in new[] { "Admin", "Editor", "Accountant" })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole(role));
                if (!roleResult.Succeeded)
                    throw new InvalidOperationException($"'{role}' rolü oluşturulamadı: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
            }
        }

        var adminEmail = Environment.GetEnvironmentVariable("KARAKUS_ADMIN_EMAIL") ?? config["AdminSeed:Email"];
        var adminPassword = Environment.GetEnvironmentVariable("KARAKUS_ADMIN_PASSWORD") ?? config["AdminSeed:Password"];
        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
        {
            var admin = await userManager.FindByEmailAsync(adminEmail);
            if (admin is null)
            {
                admin = new ApplicationUser { UserName = adminEmail.Trim(), Email = adminEmail.Trim(), EmailConfirmed = true };
                var result = await userManager.CreateAsync(admin, adminPassword);
                if (!result.Succeeded)
                    throw new InvalidOperationException("Admin hesabı oluşturulamadı: " + string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            if (!await userManager.IsInRoleAsync(admin, "Admin"))
            {
                var roleResult = await userManager.AddToRoleAsync(admin, "Admin");
                if (!roleResult.Succeeded)
                    throw new InvalidOperationException("Admin rolü atanamadı: " + string.Join("; ", roleResult.Errors.Select(e => e.Description)));
            }
        }

        // Listeden çıkarılan hizmetler bir kez silinir; yönetici aynı adla sonradan yeniden eklerse dokunulmaz.
        var retiredMarker = await db.SiteSettingRecords.FirstOrDefaultAsync(x => x.Key == RetiredServicesKey);
        if (retiredMarker?.Value != RetiredServicesVersion)
        {
            await db.Services.Where(x => RetiredServiceSlugs.Contains(x.Slug)).ExecuteDeleteAsync();
            if (retiredMarker is null) db.SiteSettingRecords.Add(new SiteSettingRecord { Key = RetiredServicesKey, Value = RetiredServicesVersion, Description = "Kaldırılan hizmetler silindi" });
            else retiredMarker.Value = RetiredServicesVersion;
        }

        // Eksik hizmetleri ekle. Mevcut yönetici içeriğini koru; yalnızca boş/placeholder görsel yolunu düzelt.
        var existingServices = await db.Services.ToListAsync();
        var nextServiceOrder = (existingServices.Select(x => (int?)x.SortOrder).Max() ?? -1) + 1;

        foreach (var seed in Services)
        {
            var existing = existingServices.FirstOrDefault(x =>
                string.Equals(x.Slug, seed.Slug, StringComparison.OrdinalIgnoreCase));

            if (existing is null)
            {
                var service = new ServiceContent
                {
                    Name = seed.Name,
                    Slug = seed.Slug,
                    ShortDescription = seed.Description,
                    Intro = seed.Description + " Uygun sistem seçimi; alanın ölçüleri, kullanım amacı ve uygulama koşulları değerlendirilerek yapılmalıdır. Projeniz için detay ve teklif almak üzere bizimle iletişime geçebilirsiniz.",
                    Image = seed.ImageUrl,
                    SeoTitle = seed.Name + " | Karakuş Alüminyum",
                    SeoDescription = "İzmir'de " + seed.Name.ToLowerInvariant() + " çözümleri. Projeniz hakkında bilgi ve teklif almak için Karakuş Alüminyum ile iletişime geçin.",
                    BenefitsJson = JsonSerializer.Serialize(new[] { "Projeye göre değerlendirme", "Kullanım ihtiyacına uygun sistem seçimi", "Uygulama öncesi ölçü ve detayların değerlendirilmesi" }),
                    FaqsJson = JsonSerializer.Serialize(new[]
                    {
                        "Sistem seçimi nasıl yapılır?|Ölçüler, kullanım amacı, uygulama koşulları ve beklentiler değerlendirilerek uygun seçenekler belirlenir.",
                        "Teklif almak için hangi bilgiler gerekir?|Proje konumu, yaklaşık ölçüler, varsa çizimler ve istenen sistem bilgileri ilk değerlendirmeyi kolaylaştırır."
                    }),
                    SortOrder = nextServiceOrder++,
                    IsPublished = true
                };
                db.Services.Add(service);
                existingServices.Add(service);
            }
            else if (string.IsNullOrWhiteSpace(existing.Image)
                || existing.Image.Contains("image-placeholder", StringComparison.OrdinalIgnoreCase)
                || (DedicatedImageSlugs.Contains(seed.Slug) && existing.Image == "/images/otomatik-kapi-ve-diger-sistemler.webp"))
            {
                // Önceki seed sürümü tüm hizmetlere placeholder atıyordu; bu hatalı yolu düzelt.
                existing.Image = seed.ImageUrl;
            }
        }

        // Örnek/placeholder proje kayıtlarını kaldır; gerçek proje adları kullanıcı tarafından sağlandı.
        var placeholderSlugs = new[] { "ornek-konut-projesi", "ornek-ticari-yapi", "ornek-surme-sistem" };
        var placeholders = await db.Projects.Where(p => placeholderSlugs.Contains(p.Slug)).ToListAsync();
        if (placeholders.Count > 0) db.Projects.RemoveRange(placeholders);

        var projectSeeds = new[]
        {
            new PortfolioProject { Slug = "nisu-insaat-a-evleri", Title = "Nisu İnşaat A Evleri", Type = "Konut Projesi", Summary = "Nisu İnşaat A Evleri projesi. Uygulanan sistemler ve proje detayları firma tarafından doğrulandıktan sonra bu alana eklenebilir.", Image = "/images/image-placeholder.svg", Location = "İzmir", IsPublished = true },
            new PortfolioProject { Slug = "firat-insaat-b-evleri", Title = "Fırat İnşaat B Evleri", Type = "Konut Projesi", Summary = "Fırat İnşaat B Evleri projesi. Uygulanan sistemler ve proje detayları firma tarafından doğrulandıktan sonra bu alana eklenebilir.", Image = "/images/image-placeholder.svg", Location = "İzmir", IsPublished = true },
            new PortfolioProject { Slug = "orhan-insaat-rm-evleri", Title = "Orhan İnşaat RM Evleri", Type = "Konut Projesi", Summary = "Orhan İnşaat RM Evleri projesi. Uygulanan sistemler ve proje detayları firma tarafından doğrulandıktan sonra bu alana eklenebilir.", Image = "/images/image-placeholder.svg", Location = "İzmir", IsPublished = true }
        };
        foreach (var project in projectSeeds)
        {
            var existing = await db.Projects.FirstOrDefaultAsync(p => p.Slug == project.Slug);
            if (existing is null) db.Projects.Add(project);
        }

        // Kaldırılan ayar panelde "Diğer" altında kalmasın.
        await db.SiteSettingRecords.Where(s => s.Key == "TrustItems").ExecuteDeleteAsync();

        // Eksik ayarları ekle. Yöneticinin değerine dokunma; yalnızca eski yer tutucular düzeltilir.
        var existingSettings = await db.SiteSettingRecords.ToListAsync();
        // Yayına yanlış varsayılanla çıkan sosyal medya adresleri; yöneticinin yazdığı başka bir değer korunur.
        string[] wrongSocialDefaults = { "https://www.instagram.com/karakus-aluminyum", "https://www.facebook.com/karakus-aluminyum", "https://www.linkedin.com/karakus-aluminyum" };
        // Yerel aramada "İzmir" geçsin diye değişen varsayılanlar; yönetici metni değiştirdiyse dokunulmaz.
        var oldDefaults = new Dictionary<string, string>
        {
            ["HeroEyebrow"] = "Mimari Alüminyum Sistemleri",
            ["HeroTitle"] = "Mimariye değer katan",
            ["AboutIntro"] = "Karakuş Alüminyum olarak İzmir'de konut, ticari ve endüstriyel yapılar için alüminyum, cam ve kapı sistemleri alanında hizmet veriyoruz."
        };
        foreach (var definition in SiteSettingCatalog.All)
        {
            var setting = existingSettings.FirstOrDefault(s => s.Key == definition.Key);
            if (setting is null)
                db.SiteSettingRecords.Add(new SiteSettingRecord { Key = definition.Key, Value = definition.Default, Description = definition.Label });
            else if (setting.Value.Contains("DOMAININIZ", StringComparison.OrdinalIgnoreCase) || setting.Value.Contains("XXX", StringComparison.OrdinalIgnoreCase) || wrongSocialDefaults.Contains(setting.Value)
                     || (oldDefaults.TryGetValue(definition.Key, out var old) && setting.Value == old))
                setting.Value = definition.Default;
        }

        // Otomatik WhatsApp bildirimleri bir kez kapatılır (2026-11-28 kararı); yönetici sonradan açarsa dokunulmaz.
        if (!existingSettings.Any(s => s.Key == WhatsAppOffKey))
        {
            foreach (var key in new[] { "NotifyWhatsAppEnabled", "CustomerNotifyWhatsAppEnabled" })
                if (existingSettings.FirstOrDefault(s => s.Key == key) is { } toggle) toggle.Value = "false";
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = WhatsAppOffKey, Value = "2026-11-28", Description = "Otomatik WhatsApp bildirimleri kapatıldı" });
        }

        // İş panosunun başlangıç iş türleri bir kez eklenir; yönetici sildiğini geri getirmez.
        if (!existingSettings.Any(s => s.Key == TaskTypesSeededKey))
        {
            if (!await db.TaskTypes.AnyAsync())
                for (var i = 0; i < KarakusAluminyum.Web.Models.Production.TaskTypeSeed.Defaults.Length; i++)
                {
                    var (name, activity, categories, days) = KarakusAluminyum.Web.Models.Production.TaskTypeSeed.Defaults[i];
                    db.TaskTypes.Add(new KarakusAluminyum.Web.Models.Production.TaskType { Name = name, Activity = activity, Categories = categories, DefaultDays = days, SortOrder = i });
                }
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = TaskTypesSeededKey, Value = "2026-11-28", Description = "İş panosu iş türleri eklendi" });
        }

        // Geri arama listesi açılmadan önce reddedilen teklifler bir kez listeye alınır: teklif tarihinden kayıp nedenine göre gün sonra.
        if (!existingSettings.Any(s => s.Key == WinBackSeededKey))
        {
            foreach (var quote in await db.Quotes.Where(x => x.Status == KarakusAluminyum.Web.Models.Crm.QuoteStatus.Rejected && x.WinBackOn == null && x.LostReason != null).ToListAsync())
                if (KarakusAluminyum.Web.Models.Crm.QuoteLoss.WinBackDays(quote.LostReason) is int days) quote.WinBackOn = DateOnly.FromDateTime(quote.DocumentDate).AddDays(days);
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = WinBackSeededKey, Value = "2026-11-28", Description = "Reddedilen teklifler geri arama listesine alındı" });
        }

        // Anonim ziyaret kayıtları 400 günden uzun tutulmaz.
        await db.AnalyticsEvents.Where(e => e.OccurredUtc < DateTime.UtcNow.AddDays(-400)).ExecuteDeleteAsync();

        // Yeni eklenen hizmet/projeler galeri seed'inin sorgularında görünsün diye önce kaydedilir.
        await db.SaveChangesAsync();

        // Hizmetlerdeki eski "soru|cevap" JSON kayıtlarını FaqItems'a taşı. Taşınan satır "[]" olduğu için tekrar çalışmaz;
        // bozuk JSON olduğu gibi bırakılır, veri kaybolmaz.
        foreach (var service in await db.Services.Where(s => s.FaqsJson != "[]").ToListAsync())
        {
            List<string>? legacyFaqs;
            try { legacyFaqs = JsonSerializer.Deserialize<List<string>>(service.FaqsJson); }
            catch (JsonException) { continue; }

            var order = 0;
            foreach (var entry in (legacyFaqs ?? new()).Where(e => !string.IsNullOrWhiteSpace(e)))
            {
                var parts = entry.Split('|', 2);
                var answer = parts.Length > 1 ? parts[1].Trim() : "";
                // Cevabı olmayan kayıt yayında boş görünmesin diye taslak olarak taşınır.
                db.FaqItems.Add(new FaqItem { ServiceId = service.Id, Question = parts[0].Trim(), Answer = answer, SortOrder = order++, IsPublished = answer.Length > 0 });
            }
            service.FaqsJson = "[]";
        }

        await db.SaveChangesAsync(); // taşınan SSS'ler içerik yenilemesinde görünsün
        await ContentSeed.ApplyAsync(db);

        // Ana sayfa SSS'leri: yalnızca bir kez eklenir; yöneticinin sildikleri geri gelmez.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == HomeFaqsSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = HomeFaqsSeededKey, Value = "true", Description = "Ana sayfa SSS seed'i uygulandı" });
            db.FaqItems.AddRange(
                new FaqItem { Question = ContentSeed.HomeFaqQuestion, Answer = ContentSeed.HomeFaqAnswer, SortOrder = 0 },
                new FaqItem { Question = "Projem için nasıl teklif alabilirim?", Answer = "Proje konumu, yaklaşık ölçüler, tercih edilen sistem ve varsa çizimleri iletişim formu üzerinden paylaşabilirsiniz.", SortOrder = 1 },
                // Cevabı firma tarafından doldurulacak şablon metin; doldurulana kadar yayınlanmaz.
                new FaqItem { Question = "İzmir dışında hizmet veriyor musunuz?", Answer = "Hizmet verdiğiniz il ve ilçeleri gerçek operasyon kapsamınıza göre burada belirtin.", SortOrder = 2, IsPublished = false });
        }

        // Çizim modülü başlangıç tanımları; değerleri SampleSystemValues doldurur.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == DrawingSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = DrawingSeededKey, Value = "true", Description = "Çizim modülü seed'i uygulandı" });
            db.ProfileSystems.Add(new ProfileSystem { Name = SampleSystemValues.LegacyAluminumName });
            db.GlassTypes.Add(new GlassType { Name = SampleSystemValues.LegacyGlassName });
        }

        // Ürün türü başına başlangıç sistemi; değerleri SampleSystemValues doldurur.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == ProductSystemsSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = ProductSystemsSeededKey, Value = "true", Description = "Ürün türü sistemleri eklendi" });
            await db.SaveChangesAsync(); // üstteki örnek sistem aşağıdaki kontrolde görünsün
            foreach (var category in ProductCategories.All)
                if (!await db.ProfileSystems.AnyAsync(p => p.Category == category))
                    db.ProfileSystems.Add(new ProfileSystem { Name = SampleSystemValues.LegacyName(category), Category = category, Material = ProductCategories.Label(category) });
        }

        // Başlangıç markaları: logolar panelden yüklenir, o zamana kadar marka adı yazılır.
        // Yalnızca sürüm değişince eksikler eklenir; panelden silinen marka her açılışta geri gelmez.
        var brandMarker = await db.SiteSettingRecords.FirstOrDefaultAsync(s => s.Key == BrandsSeededKey);
        if (brandMarker?.Value != BrandSeedVersion)
        {
            if (brandMarker is null) db.SiteSettingRecords.Add(brandMarker = new SiteSettingRecord { Key = BrandsSeededKey, Description = "Başlangıç markaları eklendi" });
            brandMarker.Value = BrandSeedVersion;
            var existingBrands = (await db.Brands.AsNoTracking().Select(b => new { b.Name, b.Category }).ToListAsync()).Select(b => (b.Name, b.Category)).ToHashSet();
            for (var i = 0; i < Brands.Length; i++)
                if (!existingBrands.Contains(Brands[i]))
                    db.Brands.Add(new Brand { Name = Brands[i].Name, Category = Brands[i].Category, SortOrder = i + 1 });
        }

        // Muhasebe başlangıcı: merkez kasa ve yaygın gider kategorileri.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == AccountingSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = AccountingSeededKey, Value = "true", Description = "Muhasebe başlangıç kayıtları eklendi" });
            db.FinanceAccounts.Add(new FinanceAccount { Name = "Merkez Kasa", Kind = FinanceAccountKind.Cash });
            foreach (var name in new[] { "Kira", "Elektrik, su, doğalgaz", "Telefon ve internet", "Yakıt ve ulaşım", "Araç giderleri", "Ofis ve kırtasiye", "Vergi ve harçlar", "SGK", "Banka masrafları", "Muhasebe ve danışmanlık", "Reklam", "Yemek", "Bakım ve onarım", "Diğer" })
                db.ExpenseCategories.Add(new ExpenseCategory { Name = name });
        }

        // Belge şablonları her zaman vardır; hazır maddeler yalnızca bir kez eklenir.
        if (!await db.DocumentTemplates.AnyAsync(t => t.Kind == Models.Documents.DocumentKinds.Quote)) db.DocumentTemplates.Add(DocumentSeed.QuoteTemplate());
        if (!await db.DocumentTemplates.AnyAsync(t => t.Kind == Models.Documents.DocumentKinds.Contract)) db.DocumentTemplates.Add(DocumentSeed.ContractTemplate());
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == ClausesSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = ClausesSeededKey, Value = "true", Description = "Hazır belge maddeleri eklendi" });
            db.TemplateClauses.AddRange(DocumentSeed.Clauses());
        }

        // Kurumsal sunum bölümleri bir kez eklenir; yöneticinin sildiği bölüm yeniden başlatınca geri gelmez.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == PresentationSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = PresentationSeededKey, Value = "true", Description = "Kurumsal sunum bölümleri eklendi" });
            if (!await db.PresentationSections.AnyAsync()) db.PresentationSections.AddRange(PresentationSeed.Sections());
        }

        // Firma havuzu: İzmir ilçeleri ve inşaat sektörleri bir kez eklenir; sonrası panelden yönetilir.
        if (!await db.SiteSettingRecords.AnyAsync(s => s.Key == ProspectingSeededKey))
        {
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = ProspectingSeededKey, Value = "true", Description = "Firma havuzu sektörleri ve ilçeleri eklendi" });
            if (!await db.ProspectSectors.AnyAsync() && !await db.ProspectDistricts.AnyAsync()) KarakusAluminyum.Web.Services.Prospecting.ProspectSeed.AddTo(db);
        }

        // Galeri seed: mevcut wwwroot görselleriyle hizmet/proje galerilerini doldur.
        // Yalnızca bir kez çalışır; yöneticinin sildiği görseller yeniden başlatınca geri gelmez.
        var gallerySeeded = await db.SiteSettingRecords.AnyAsync(s => s.Key == GallerySeededKey);
        if (!gallerySeeded)
            db.SiteSettingRecords.Add(new SiteSettingRecord { Key = GallerySeededKey, Value = "true", Description = "Galeri seed'i uygulandı" });
        if (!gallerySeeded && !await db.GalleryImages.AnyAsync())
        {
            var serviceIds = await db.Services.ToDictionaryAsync(s => s.Slug, s => s.Id);
            var projectIds = await db.Projects.ToDictionaryAsync(p => p.Slug, p => p.Id);

            void AddImages(int? serviceId, int? projectId, params string[] paths)
            {
                for (var i = 0; i < paths.Length; i++)
                    db.GalleryImages.Add(new GalleryImage
                    {
                        ServiceId = serviceId, ProjectId = projectId,
                        ImagePath = paths[i], SortOrder = i, IsPublished = true
                    });
            }

            // Hizmet galerileri
            if (serviceIds.TryGetValue("aluminyum-dograma", out var id))
                AddImages(id, null, "/images/aluminyum-dograma.webp", "/images/kapi-ve-pencere-sistemleri.webp", "/images/sarmal-kepenk-ve-panjur-sistemleri.webp");
            if (serviceIds.TryGetValue("pvc-dograma", out id))
                AddImages(id, null, "/images/pvc-dograma.webp", "/images/kapi-ve-pencere-sistemleri.webp");
            if (serviceIds.TryGetValue("yana-kayar-surme-cam-sistemleri", out id))
                AddImages(id, null, "/images/yana-kayar-surme-cam-sistemleri.webp", "/images/sürme-sistemleri.webp", "/images/cam-balkon.webp");
            if (serviceIds.TryGetValue("katlanir-cam-sistemleri", out id))
                AddImages(id, null, "/images/katlanir-cam-sistemleri.webp", "/images/cam-balkon.webp");
            if (serviceIds.TryGetValue("otomatik-giyotin-camlama-sistemleri", out id))
                AddImages(id, null, "/images/otomatik-giyotin-camlama-sistemleri.webp", "/images/manuel-giyotin-ruzgar-kirici-sistemleri.webp");
            if (serviceIds.TryGetValue("manuel-giyotin-ruzgar-kirici-sistemleri", out id))
                AddImages(id, null, "/images/manuel-giyotin-ruzgar-kirici-sistemleri.webp");
            if (serviceIds.TryGetValue("otomatik-tente", out id))
                AddImages(id, null, "/images/otomatik-tente.webp");
            if (serviceIds.TryGetValue("fotoselli-doner-kapi", out id))
                AddImages(id, null, "/images/fotoselli-doner-kapi.webp", "/images/otomatik-kapi-ve-diger-sistemler.webp");
            if (serviceIds.TryGetValue("sarmal-kepenk-ve-panjur-sistemleri", out id))
                AddImages(id, null, "/images/sarmal-kepenk-ve-panjur-sistemleri.webp");
            if (serviceIds.TryGetValue("ofis-bolme-sistemleri", out id))
                AddImages(id, null, "/images/ofis-bolme-sistemleri.webp");
            if (serviceIds.TryGetValue("endustriyel-ve-garaj-kapi-sistemleri", out id))
                AddImages(id, null, "/images/endustriyel-ve-garaj-kapi-sistemleri.webp");
            if (serviceIds.TryGetValue("bahce-kapisi-ve-bariyer-sistemleri", out id))
                AddImages(id, null, "/images/bahce-kapisi-ve-bariyer-sistemleri.webp");

            // Proje galerileri
            if (projectIds.TryGetValue("nisu-insaat-a-evleri", out var pid))
                AddImages(null, pid, "/images/aluminyum-dograma.webp", "/images/yana-kayar-surme-cam-sistemleri.webp", "/images/katlanir-cam-sistemleri.webp");
            if (projectIds.TryGetValue("firat-insaat-b-evleri", out pid))
                AddImages(null, pid, "/images/kapi-ve-pencere-sistemleri.webp", "/images/otomatik-giyotin-camlama-sistemleri.webp");
            if (projectIds.TryGetValue("orhan-insaat-rm-evleri", out pid))
                AddImages(null, pid, "/images/cam-balkon.webp", "/images/sarmal-kepenk-ve-panjur-sistemleri.webp");

            await db.SaveChangesAsync();
        }
        await db.SaveChangesAsync();
        await ConstructionFocusSeed.ApplyAsync(db);
    }
}