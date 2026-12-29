using System.Text.Json;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Data;

// Sitenin şantiye odağı (28.12.2026, bkz. docs/pazarlama-arastirmasi.md): cephe ve korkuluk hizmetleri eklenir, altı ana hizmet
// öne alınır, varsayılan metinler yenilenir. Yalnızca bir kez çalışır; yöneticinin değiştirdiği metne, sonraki sıralamaya ve silmelere dokunmaz.
public static class ConstructionFocusSeed
{
    public const string MarkerKey = "ConstructionFocusSeeded";
    public const string FacadeSlug = "cephe-sistemleri";
    public const string RailingSlug = "merdiven-ve-balkon-korkuluklari";

    // Ana sayfada bu sırayla öne çıkar; diğer hizmetler kendi sıralarıyla arkadan gelir.
    public static readonly string[] MainSlugs =
    {
        "aluminyum-dograma", FacadeSlug, RailingSlug, "pvc-dograma", "otomatik-giyotin-camlama-sistemleri", "katlanir-cam-sistemleri"
    };

    private sealed record NewService(string Name, string Slug, string Image, string[] Gallery, string Short, string Intro, string[] Benefits, string SeoTitle, string SeoDescription, (string Q, string A)[] Faqs);

    private static readonly NewService[] NewServices =
    {
        new("Cephe Sistemleri", FacadeSlug, "/images/giydirme-cephe-sistemleri.webp", new[] { "/images/giydirme-cephe-sistemleri.webp", "/images/cephe-koyu.webp" },
            "Konut, ofis ve ticari yapıların alüminyum ve cam giydirme cephelerini şantiye programına uygun biçimde projelendirip uyguluyoruz.",
            "Giydirme cephe, yapının taşıyıcısına ankrajlarla bağlanan alüminyum profil ve camdan oluşan dış kabuktur. Kapaklı sistemlerde profil dışarıdan görünür; silikon cephelerde ise cam yüzey kesintisiz algılanır. Hangi sistemin uygun olduğunu mimari görünüm, kat yüksekliği, rüzgâr yükü ve bütçe birlikte belirler.\n\nCephe işinde sonucu çoğunlukla ayrıntılar belirler: ankraj noktaları, kat arası geçişler, açılır kanatlar, su tahliyesi ve doğramayla birleşim. Bu detayları mimari proje üzerinden inceliyor, yerinde aldığımız ölçülerle karşılaştırıyor ve imalattan önce onayınıza sunuyoruz. Doğrama ve korkulukla birlikte planlandığında renk, kot ve montaj sırası tek elden yürür.",
            new[] { "Kapaklı ve silikon giydirme cephe seçenekleri", "Mimari projeden çizim ve poz listesi", "İmalat öncesi yerinde ölçü ve kot kontrolü", "Doğrama ve korkulukla uyumlu renk ve detay", "Şantiye programına göre sevk ve montaj planı" },
            "Cephe Sistemleri ve Giydirme Cephe İzmir | Karakuş Alüminyum",
            "İzmir'de konut, ofis ve ticari yapılar için alüminyum giydirme cephe sistemleri. Mimari projenizi gönderin, cephe için keşif ve teklif alın.",
            new[]
            {
                ("Kapaklı cephe ile silikon cephe arasındaki fark nedir?", "Kapaklı cephede camı tutan alüminyum kapaklar dışarıdan görünür ve cepheye çizgisel bir ifade verir. Silikon cephede cam, yapısal silikonla taşıyıcı çerçeveye bağlandığı için yüzey daha kesintisiz görünür. Seçimi mimari görünüm, bakım ve bütçeye göre birlikte yapıyoruz."),
                ("Cephe teklifi için hangi bilgiler gerekir?", "Cephe görünüşleri, kat planları, kesitler ve varsa teknik şartname ilk değerlendirme için yeterlidir. Proje kesinleşmemişse yaklaşık cephe alanı ve kat sayısıyla da ön görüşme yapabiliriz."),
                ("Cephe firması projeye ne zaman dahil olmalı?", "Mümkünse kaba inşaat bitmeden. Ankraj yerleri ve döşeme kenarı detayları erken netleşirse şantiyede sonradan kırma ve düzeltme ihtiyacı azalır.")
            }),
        new("Merdiven ve Balkon Korkuluğu", RailingSlug, "/images/cam-balkon.webp", Array.Empty<string>(),
            "Konut projeleri ve ticari yapılar için camlı ve camsız alüminyum balkon, teras ve merdiven korkulukları uyguluyoruz.",
            "Korkuluk, hem can güvenliğini sağlayan hem de cephenin görünümünü belirleyen bir yapı elemanıdır. Balkon ve teraslarda camlı veya camsız alüminyum profilli sistemleri, merdivenlerde ise küpeşteli boru profilli çözümleri projeye göre değerlendiriyoruz.\n\nÇok daireli projelerde aynı detay yüzlerce kez tekrarlanır; ölçüdeki veya bağlantıdaki küçük bir hata bütün cepheye yansır. Bu yüzden bağlantı noktasını, döşeme kenarını, bitmiş zemin kotunu ve cam tipini seri imalattan önce netleştiriyoruz. Doğramayla aynı renkte ve aynı programda uygulandığında cephede bütünlük sağlanır, şantiyede ekipler birbirini beklemez.",
            new[] { "Camlı ve camsız alüminyum balkon korkuluğu", "Merdivenler için küpeşteli korkuluk", "Döşeme üstü ve yandan bağlantı seçenekleri", "Doğrama ve cepheyle aynı renk seçimi", "Çok daireli projelerde blok ve kat bazında planlama" },
            "Alüminyum Balkon ve Merdiven Korkuluğu İzmir | Karakuş",
            "İzmir'de konut projeleri ve ticari yapılar için camlı, camsız alüminyum balkon ve merdiven korkuluğu. Şantiyeniz için ölçü ve teklif alın.",
            new[]
            {
                ("Balkon korkuluğu en az ne kadar yüksek olmalı?", "Planlı Alanlar İmar Yönetmeliği'nin korkuluklarla ilgili maddesi, döşeme kotundan itibaren en az 1,10 metre yükseklik ister. Bu yüzden ölçüyü kaba döşemeden değil, bitmiş zemin kotundan planlıyoruz. Projenize özel şartları mimarınız ve ilgili idareyle teyit etmenizi öneririz."),
                ("Cam korkulukta hangi cam kullanılmalı?", "Yönetmelik, korkuluğun kırılmaz veya kırıldığında dağılmayan malzemeden yapılmasını ister. Bu nedenle korkulukta, kırıldığında parçaları ara tabakada tutan lamine cam tercih edilir. Kalınlığı açıklığa ve bağlantı tipine göre belirliyoruz."),
                ("Korkuluk montajı şantiyede ne zaman yapılır?", "Ölçüyü bitmiş zemin kotu belli olduğunda alıyoruz. Montaj sırasını şap, seramik, dış cephe boyası ve doğrama işlerine göre şantiye şefiyle birlikte planlıyoruz.")
            })
    };

    // Var olan iki ana hizmetin yeni metinleri; yalnızca içerik yenilemesinin varsayılanı duruyorsa yazılır.
    private static readonly (string Slug, string Short, string Intro, string SeoDescription)[] Rewrites =
    {
        ("aluminyum-dograma", "Konut projeleri, ofis ve ticari yapılar için pencere, kapı ve sürme sistemlerde alüminyum doğrama işlerini ölçüden montaja yürütüyoruz.",
            "Alüminyum doğrama; ince profil görünümü, yüksek taşıyıcılığı ve uzun ömürlü yüzey seçenekleriyle konut projelerinde, ofislerde ve ticari yapılarda tercih edilir. Geniş cam yüzeylere imkân verir, cephe ve korkuluk sistemleriyle aynı renk ve detay dilinde kullanılabilir.\n\nÇok daireli projelerde doğramayı tek tek pencere olarak değil, bir liste olarak ele alıyoruz: her açıklığa bir poz numarası veriyor; ölçü, adet, açılım, cam ve renk bilgisini aynı listede topluyoruz. Teklif, imalat ve montaj bu liste üzerinden ilerliyor. Tekil konut ve yenileme işlerinde de aynı düzenle çalışıyoruz.",
            "İzmir'de konut projeleri ve ticari yapılar için ısı yalıtımlı alüminyum pencere, kapı ve sürme doğrama. Çiziminizi gönderin, ölçü ve teklif alın."),
        ("pvc-dograma", "Konut projelerinde ısı ve ses yalıtımını uygun bütçeyle sağlayan PVC kapı ve pencere doğramalarını uyguluyoruz.",
            "PVC doğrama, çok odacıklı profil yapısı sayesinde ısı ve ses yalıtımında güçlü bir seçenektir. Boya gerektirmemesi ve kolay temizlenmesi nedeniyle özellikle konut projelerinde yaygın olarak tercih edilir.\n\nToplu işlerde daire tiplerine göre poz listesi hazırlıyor; profil serisini, camı, rengi ve açılımı liste üzerinde netleştiriyoruz. Aynı projede PVC ve alüminyum birlikte de kullanılabilir: örneğin dairelerde PVC, bina girişi ve geniş açıklıklarda alüminyum. Büyük ölçülerde kanat ağırlığını ve profil dayanımını ayrıca değerlendiriyoruz.",
            "İzmir'de konut projeleri ve yenileme işleri için ısı ve ses yalıtımlı PVC kapı ve pencere. Daire tiplerinize göre poz listesi ve teklif alın.")
    };

    private static readonly (string Q, string A)[] HomeFaqs =
    {
        ("Müteahhitlerle toplu proje çalışıyor musunuz?", "Evet, ağırlıklı olarak şantiye işleri yapıyoruz. Konut ve ticari projelerin doğrama, korkuluk ve cephe işlerini tek teklifte ele alabiliyoruz."),
        ("Şantiye teklifi için hangi belgeleri göndermeliyim?", "Mimari kat planları, cephe görünüşleri, varsa doğrama listesi ve teknik şartname yeterlidir. Daire sayısını, konumu ve planlanan montaj dönemini de yazarsanız değerlendirme hızlanır."),
        ("Doğrama, korkuluk ve cephe işlerini birlikte verebilir miyim?", "Evet. Üçünü birlikte planlamak renk, kot ve montaj sırasını tek elden yönetmeyi sağlar. Dilerseniz yalnızca bir kalem için de teklif veriyoruz.")
    };

    // Önceki varsayılanlar: ayar hâlâ bu değerdeyse kataloğun yeni varsayılanına geçer.
    private static readonly Dictionary<string, string> OldSettings = new()
    {
        ["SiteDescription"] = "Karakuş Alüminyum, İzmir'de alüminyum ve PVC doğrama, cam balkon, giyotin ve sürme cam sistemleri, panjur, ofis bölme, otomatik ve endüstriyel kapı çözümleri sunan bir firmadır.",
        ["HeroEyebrow"] = "İzmir Alüminyum ve Cam Sistemleri",
        ["HeroTitle"] = "İzmir’de mimariye değer katan",
        ["HeroTitleEmphasis"] = "alüminyum çözümleri.",
        ["HeroText"] = "Alüminyum ve PVC doğrama, cam balkon, giyotin ve sürme cam sistemleri ile otomatik kapı çözümleri sunuyoruz. Projenizi ölçüden uygulamaya birlikte planlıyoruz.",
        ["ApproachTitle"] = "Doğru sistemi doğru detayla kuruyoruz.",
        ["ApproachText"] = "Her yapının ölçüsü, cephesi ve kullanım beklentisi farklıdır. Profil, cam, donanım ve montaj detaylarını projenizin koşullarına göre ele alıyor, seçenekleri açık biçimde paylaşıyoruz.",
        ["CtaTitle"] = "Projeniz için doğru sistemi birlikte belirleyelim.",
        ["CtaText"] = "Ölçü, çizim veya yalnızca fikrinizi paylaşın; size uygun seçenekleri birlikte değerlendirelim.",
        ["AboutIntro"] = "Karakuş Alüminyum olarak 2001'den beri Bornova/İzmir'de konut, ticari ve endüstriyel yapılar için alüminyum, cam ve kapı sistemleri alanında hizmet veriyoruz.",
        ["AboutText"] = "İlk görüşmeden uygulamaya kadar süreci şeffaf biçimde yürütüyoruz. Önce ihtiyacınızı ve yapının koşullarını dinliyor, ardından yerinde ölçü alıyor ve kullanım amacınıza uygun sistem seçeneklerini teklifimizle birlikte sunuyoruz. Onaylanan detaylar doğrultusunda uygulamayı planlıyoruz.",
        ["FooterText"] = "İzmir'de konut, ticari ve endüstriyel yapılar için alüminyum doğrama, cam ve kapı sistemleri alanında hizmet veriyoruz."
    };

    // Çağıran, bekleyen değişiklikleri önce kaydetmiş olmalıdır.
    public static async Task ApplyAsync(AppDbContext db)
    {
        if (await db.SiteSettingRecords.AnyAsync(x => x.Key == MarkerKey)) return;
        var now = DateTime.UtcNow;

        var services = await db.Services.ToListAsync();
        foreach (var seed in NewServices)
        {
            if (services.Any(x => x.Slug == seed.Slug)) continue;
            var service = new ServiceContent
            {
                Name = seed.Name, Slug = seed.Slug, Image = seed.Image, ShortDescription = seed.Short, Intro = seed.Intro,
                BenefitsJson = JsonSerializer.Serialize(seed.Benefits), SeoTitle = seed.SeoTitle, SeoDescription = seed.SeoDescription, IsPublished = true
            };
            db.Services.Add(service);
            services.Add(service);
            await db.SaveChangesAsync(); // SSS ve galeri kayıtları hizmet numarasını ister
            db.FaqItems.AddRange(seed.Faqs.Select((f, i) => new FaqItem { ServiceId = service.Id, Question = f.Q, Answer = f.A, SortOrder = i }));
            db.GalleryImages.AddRange(seed.Gallery.Select((path, i) => new GalleryImage { ServiceId = service.Id, ImagePath = path, SortOrder = i, IsPublished = true }));
        }

        foreach (var copy in Rewrites)
        {
            if (services.FirstOrDefault(x => x.Slug == copy.Slug) is not { } row || ContentSeed.DefaultCopy(copy.Slug) is not { } old) continue;
            if (row.ShortDescription == old.Short) { row.ShortDescription = copy.Short; row.UpdatedUtc = now; }
            if (row.Intro == old.Intro) { row.Intro = copy.Intro; row.UpdatedUtc = now; }
            if (row.SeoDescription == old.SeoDescription) { row.SeoDescription = copy.SeoDescription; row.UpdatedUtc = now; }
        }

        var order = 0;
        foreach (var service in services.OrderBy(x => Array.IndexOf(MainSlugs, x.Slug) is var i && i < 0 ? int.MaxValue : i).ThenBy(x => x.SortOrder).ThenBy(x => x.Id))
            service.SortOrder = order++;

        foreach (var setting in await db.SiteSettingRecords.ToListAsync())
            if (OldSettings.TryGetValue(setting.Key, out var old) && setting.Value == old)
                setting.Value = SiteSettingCatalog.Find(setting.Key)!.Default;

        var home = await db.FaqItems.Where(x => x.ServiceId == null).ToListAsync();
        foreach (var faq in home) faq.SortOrder += HomeFaqs.Length;
        db.FaqItems.AddRange(HomeFaqs.Select((f, i) => new FaqItem { Question = f.Q, Answer = f.A, SortOrder = i }));

        db.SiteSettingRecords.Add(new SiteSettingRecord { Key = MarkerKey, Value = "2026-12-28", Description = "Şantiye odaklı içerik uygulandı" });
        await db.SaveChangesAsync();
    }
}
