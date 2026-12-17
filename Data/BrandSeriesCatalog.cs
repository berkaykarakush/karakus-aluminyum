using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Models.Drawing;
using KarakusAluminyum.Web.Services.Drawing;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Data;

// Markaların serileri, üreticilerin kendi sitelerinden derlendi (Aralık 2026): PVC, alüminyum, panjur, korkuluk ve cam balkon.
// Bilgi alanları sitede yazdığı gibidir; sitede yazmayan değer boş bırakıldı, tahmin yazılmadı. Çizim ölçüleri (kasa/kanat
// görünür genişliği, lamel, kutu) sitelerde çoğunlukla verilmediğinden ürün türünün örnek değerleri yazılır, fiyatlar boştur:
// üretime ve teklife geçmeden teknik katalog ve fiyat listesine göre girilmelidir.
// Siteleri açılmayan veya sitesinde seri bilgisi bulunmayan markalar (Kalde, Winer, Penhouse, Baywin, Linea Rossa, Sistem Alüminyum,
// Vitrum, Apart Grup, Black Cam Balkon) için seri eklenmedi; bu markaların serileri panelden elle girilir.
// Yalnızca sürüm değişince eksik seriler eklenir; panelden silinen veya düzenlenen seriye dokunulmaz.
public static class BrandSeriesCatalog
{
    public const string MarkerKey = "BrandSeriesSeeded";
    public const string Version = "2026-12b";

    public const string Window = "Açılır pencere ve kapı";
    public const string Sliding = "Sürme";
    public const string LiftSlide = "Kaldır-sür";
    public const string Folding = "Katlanır";
    public const string NonInsulated = "Yalıtımsız açılır";
    public const string Block = "Blok pencere";

    // Panjur, korkuluk ve cam balkonda Depth: lamel / profil ölçüsü, Chambers: kutu ölçüleri veya et kalınlığı, Glass: cam.
    public sealed record Series(string Brand, string Name, string Kind, string? Depth, string? Chambers, string? Gaskets, string? Glass, string? Thermal, string Url,
        string Category = ProductCategories.Pvc, decimal? LamellaMm = null, decimal? BoxMm = null);

    private const string Al = ProductCategories.Aluminum;
    private const string Sh = ProductCategories.Shutter;
    private const string Ra = ProductCategories.Railing;
    private const string Gb = ProductCategories.GlassBalcony;

    public static readonly Series[] All =
    {
        new("Winsa", "Safir 76", Window, "76 mm", "5", "2", "24, 30, 36, 44, 52 mm", null, "https://www.winsa.com.tr/pencere-ve-kapi-sistemleri/safir-76"),
        new("Winsa", "Dorado 76", Window, "76 mm", "5", "3", "24, 30, 36, 44, 52 mm", "Uw 0,98 W/m²K", "https://www.winsa.com.tr/pencere-ve-kapi-sistemleri/dorado-76"),
        new("Winsa", "Revotech", Window, "84 mm", "7", "3", "24, 30, 36, 44, 52 mm", "Uf 0,90 W/m²K", "https://www.winsa.com.tr/pencere-ve-kapi-sistemleri/revotech"),
        new("Winsa", "Revotech Gold", Window, "90 mm", "7", "3", "24, 30, 36, 44, 52 mm", "Uf 0,90 W/m²K", "https://www.winsa.com.tr/pencere-ve-kapi-sistemleri/revotech-gold"),
        new("Winsa", "Comfort Slide Plus", Sliding, "Kasa 149 / Kanat 76 mm", "Kasa 5 / Kanat 5", "2", "24, 30, 36, 44, 52 mm", null, "https://www.winsa.com.tr/surme-sistemleri/comfort-slide-plus"),
        new("Winsa", "Panorama HS 76", LiftSlide, "Kasa 175 / Kanat 76 mm", "Kasa 8 / Kanat 4", "2", "4, 10, 20, 24, 26, 30, 36, 39 mm", null, "https://www.winsa.com.tr/surme-sistemleri/panorama-hs-76"),
        new("Winsa", "Lotus", Sliding, "Kasa 122 / Kanat 45 mm", "Kasa 4", null, "4, 5, 20, 24, 28 mm", null, "https://www.winsa.com.tr/surme-sistemleri/lotus"),

        new("Egepen", "Legend", Window, "80 mm", "6", "3 (orta contalı)", "24, 30, 36, 44, 52 mm", "Uf 0,92 W/m²K", "https://www.egepen.com.tr/legend-sistemi-42"),
        new("Egepen", "Legend Art", Window, "70 mm", "5", "2/3 (orta contalı)", "4, 24, 30, 36, 38, 44, 46, 48 mm", "Uf 1,1-1,5 W/m²K", "https://www.egepen.com.tr/legend-art-sistemi-43"),
        new("Egepen", "Zendow", Window, "70 mm", "5", "2/3 (orta conta isteğe bağlı)", "4, 20, 24, 30, 36, 44 mm", "Uf 1,4 W/m²K", "https://www.egepen.com.tr/zendow-sistemi-115"),
        new("Egepen", "Legend Sürme Plus", Sliding, null, null, null, null, null, "https://www.egepen.com.tr/legend-surme-plus-295"),
        new("Egepen", "Sürme Sistemi", Sliding, null, "Kanat 3", null, "4, 20, 24, 28 mm", "Uf 2,0 W/m²K", "https://www.egepen.com.tr/surme-sistemi-129"),
        new("Egepen", "HS76 Sürme", LiftSlide, "Kasa 175 / Kanat 76 mm", "Kasa 8 / Kanat 4", null, "4, 20, 24, 30, 35, 43 mm", "Uf 1,2 W/m²K", "https://www.egepen.com.tr/hs76-surme-sistemi-128"),
        new("Egepen", "Slimslide", Sliding, null, null, null, null, null, "https://www.egepen.com.tr/slimslide-247"),

        new("Pimapen", "Nirvana", Window, "80 mm", "6", "3", "24, 30, 36, 44, 52 mm", "Uf 0,95 W/m²K", "https://www.pimapen.com.tr/pvc-pencere-ve-pvc-kapi-sistemleri/nirvana"),
        new("Pimapen", "Carisma", Window, "70 mm", "5", null, "39 mm'ye kadar", null, "https://www.pimapen.com.tr/pvc-pencere-ve-pvc-kapi-sistemleri/carisma"),
        new("Pimapen", "Dynamic Power", Sliding, "Kasa 149 / Kanat 76 mm", "Kasa 5 / Kanat 5", null, "24, 30, 36, 44, 52 mm", null, "https://www.pimapen.com.tr/surme-pencere-ve-kapi-sistemleri/dynamic-power"),
        new("Pimapen", "Albatros", Sliding, null, null, null, "4, 20, 24 mm", null, "https://www.pimapen.com.tr/surme-pencere-ve-kapi-sistemleri/albatros"),
        new("Pimapen", "Infinity HBSB", LiftSlide, "Kasa 175 mm", "Kasa 8", null, "4-39 mm", null, "https://www.pimapen.com.tr/surme-pencere-ve-kapi-sistemleri/infinity-hbsb"),

        new("Fıratpen", "Garnet 70", Window, "70 mm", "5", "2-3", "40 mm'ye kadar", "Uf 1,12 W/m²K", "https://www.firatpen.com.tr/pvc-pencere-sistemleri/garnet-70"),
        new("Fıratpen", "Selenit 75", Window, "75 mm", "6", "2", "20, 24, 32, 42, 44 mm", "Uf 1,02 W/m²K", "https://www.firatpen.com.tr/pvc-pencere-sistemleri/selenit-75"),
        new("Fıratpen", "Elegance 80", Window, "80 mm", "6", "3 (orta contalı)", "24, 32, 36 mm", "Uf 1,02 W/m²K", "https://www.firatpen.com.tr/pvc-pencere-sistemleri/elegance-80"),
        new("Fıratpen", "Redonit 85", Window, "85 mm", "7", "3", "24, 30, 36, 44, 52 mm", "Uf 0,95 W/m²K", "https://www.firatpen.com.tr/pvc-pencere-sistemleri/redonit-85"),
        new("Fıratpen", "Maxenia Yalıtımlı Sürme", Sliding, "Kasa 163 / Kanat 75 mm", null, null, "20-42 mm", null, "https://www.firatpen.com.tr/pvc-pencere-sistemleri/maxenia-yalitimli-surme-sistemi"),

        new("Adopen", "Atlantik 777", Window, "70 mm", "5", "3 (orta contalı)", "24, 28, 32, 40 mm", "Uf 1,22 W/m²K", "https://www.adopen.com.tr/atlantik-777"),
        new("Adopen", "Pasifik 800-860", Window, "80 mm", "6", "2", "24, 32, 42 mm", "Uf 1,2 W/m²K", "https://www.adopen.com.tr/pasifik-800-860"),
        new("Adopen", "888 Seri", Window, "80 mm", "8", "3 (orta contalı)", "22, 24, 32-34, 42, 44, 48-50 mm", "Uf 0,90 W/m²K", "https://www.adopen.com.tr/888-seri"),
        new("Adopen", "770 Thermo Slide", Sliding, "Kasa 140 / Kanat 70 mm", "4", "2", "4, 20, 24, 28, 32, 40, 42 mm", "Uf 1,40 W/m²K", "https://www.adopen.com.tr/770-thermo-slide-yalitimli-surme-seri"),
        new("Adopen", "Perge 232 Sürme", Sliding, "Kasa 75 / Kanat 50 mm", "3", null, "4-6, 20, 24 mm", "Uf 1,80-2,10 W/m²K", "https://www.adopen.com.tr/perge-232-surme-seri"),

        new("Rehau", "Euro-Design 70", Window, "70 mm", null, "2 conta düzlemi", null, "Uf en fazla 1,3 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/brillant-euro-design"),
        new("Rehau", "Brillant-Design", Window, "70 mm", null, "2 conta düzlemi", null, "Uf en fazla 1,3 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/brillant-euro-design"),
        new("Rehau", "Synego", Window, "80 mm", null, null, null, "Uf en fazla 0,94 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/synego-pencereler"),
        new("Rehau", "Artevo", Window, "80 mm", null, null, "56 veya 72 mm", "Uf en fazla 0,97 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/artevo-pencereler"),
        new("Rehau", "Synego Slide", Sliding, "Kasa 156 / Kanat 80 mm", null, null, null, "Uf en fazla 1,3 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/synego-slide"),
        new("Rehau", "Synego Kaldır-sür", LiftSlide, "Kasa 190 / Kanat 80 mm", null, null, null, "Uf en fazla 1,3 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/synego-pencereler"),

        new("Kompen", "KOM 7600", Window, "76 mm", null, null, null, "Uf 1,30 W/m²K", "https://www.kompen.com.tr/tr/kom_7600.html"),
        new("Kompen", "Noble", Window, "91 mm", "7", "3", "24, 32, 44 mm", "Uf 1,1 / Uw 0,97 W/m²K", "https://www.kompen.com.tr/tr/urunler-4/noble-10.html"),
        new("Kompen", "Hyperline", Sliding, null, null, null, null, null, "https://www.kompen.com.tr/tr/urunler-4/hyperline-145.html"),
        new("Gealan", "S 9000", Window, "82,5 mm", "6", "3 conta düzlemine kadar", "56 mm'ye kadar", "Uf en fazla 0,89 W/m²K", "https://www.gealan.de/en/systems/s-9000"),
        new("Gealan", "S 8000", Window, "74 mm", "5 veya 6", null, "48 mm'ye kadar", "Uf en fazla 1,2 W/m²K", "https://www.gealan.de/en/systems/s-8000"),
        new("Gealan", "Kubus", Window, "82,5 mm", null, null, "48 mm'ye kadar", "Uf en fazla 0,88 W/m²K", "https://www.gealan.de/en/systems/gealan-kubus"),
        new("Veka", "Softline 76 MD", Window, "76 mm", null, "3 (orta contalı)", null, null, "https://veka.de/windows/softline-76-md/"),
        new("Veka", "Softline 82 MD", Window, "82 mm", null, "3 (orta contalı)", null, null, "https://veka.de/windows/softline-82-md/"),
        new("Aline", "Solid 82", Window, "82 mm", "6", "3 (orta contalı)", "24, 44 mm", "Uf 0,90 W/m²K", "https://alinepvc.com/solid-82/"),
        new("Aline", "Ancha 70", Window, "70 mm", null, null, null, null, "https://alinepvc.com/ancha-70-1/"),
        new("Aline", "Agena 60", Window, "60 mm", null, null, null, null, "https://alinepvc.com/agena-60/"),

        // Alüminyum doğrama
        new("Asaş", "Rescara RWT75", Window, "Kasa 75 / Kanat 65-85 mm", "Isı bariyeri 34 mm", null, "48-58 mm'ye kadar", "Uf 1,752 W/m²K", "https://www.rescara.com.tr/aluminyum-mimari-sistemler/kapi-ve-pencere-sistemleri/rwt75/", Al),
        new("Asaş", "Rescara RWT75F", Window, "Kasa 75 / Kanat 85 mm", "Isı bariyeri 34 mm", null, "48-58 mm", null, "https://www.rescara.com.tr/aluminyum-mimari-sistemler/kapi-ve-pencere-sistemleri/rwt75f/", Al),
        new("Asaş", "Rescara RWT95", Window, "Kasa 95 / Kanat 105 mm", "Isı bariyeri 54 mm", null, "85 mm'ye kadar", "Pasif ev sertifikalı", "https://www.rescara.com.tr/aluminyum-mimari-sistemler/kapi-ve-pencere-sistemleri/rwt95/", Al),
        new("Asaş", "Rescara RST102 Plus", LiftSlide, "Kasa 109,5-216,3 / Kanat 40,7-80,7 mm", "Isı bariyeri 20-24 mm", null, "20, 24, 28 mm", null, "https://www.rescara.com.tr/aluminyum-mimari-sistemler/surme-sistemleri/rst102-plus/", Al),
        new("Çuhadaroğlu", "interal DS 70", Window, null, "Isı bariyeri 34 mm", null, null, "Uf en fazla 2,46 W/m²K", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal DS 90", Window, null, null, null, null, "Uw 0,80 W/m²K altı, pasif ev", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal ST 70", Window, null, null, null, null, "Uw ≤ 2,1 W/m²K", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal ST 80", Window, null, null, null, null, "Uw ≤ 1,7 W/m²K", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal ST 80 HI", Window, null, null, null, null, "Uw 1,33 W/m²K", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal ST 80 S", Window, null, null, null, null, "Ses Rw 47 dB", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal DS 75 KT", Folding, null, null, null, null, "Uf 2,8-3,3 W/m²K", "https://www.interal.com.tr/kapi-ve-pencere-sistemleri", Al),
        new("Çuhadaroğlu", "interal S 36 KS", LiftSlide, null, null, null, null, "Uw 1,83 W/m²K", "https://www.interal.com.tr/surme-sistemler", Al),
        new("Çuhadaroğlu", "interal S 50", LiftSlide, null, null, null, null, "Uw ≤ 2,58 W/m²K", "https://www.interal.com.tr/surme-sistemler", Al),
        new("Çuhadaroğlu", "interal DS 72 IW", Sliding, null, null, null, null, "Uf 3,06 / Uw 1,92 W/m²K", "https://www.interal.com.tr/surme-sistemler", Al),
        new("Çuhadaroğlu", "interal MDS 50", Sliding, null, null, null, null, "Uf en fazla 3,49 W/m²K", "https://www.interal.com.tr/surme-sistemler", Al),
        new("Alutem", "TW64", Window, "64 mm", null, null, "20-40 mm", null, "https://www.alutem.com.tr/tw-64/", Al),
        new("Alutem", "Aldoks", NonInsulated, "45 mm", null, null, "4-20 mm", null, "https://www.alutem.com.tr/aldoks/", Al),
        new("Reynaers", "MasterLine 8", Window, "77 mm", null, null, null, "Uf 1,0 / Uw 0,88 W/m²K", "https://www.reynaers.com/products/windows/masterline-8", Al),
        new("Reynaers", "ConceptSystem 77", Window, "68 mm", null, null, null, "Uf 1,8 / Uw 1,3 W/m²K", "https://www.reynaers.com/products/windows/conceptsystem-77", Al),
        new("Reynaers", "SlimLine 38", Window, "99 mm", null, null, null, "Uf 1,9 / Uw 0,96 W/m²K", "https://www.reynaers.com/products/windows/slimline-38", Al),
        new("Schüco", "AWS 75.SI+", Window, null, null, null, null, "Uf 0,92 W/m²K", "https://www.schueco.com/tr/ev-sahipleri/pencereler/alueminyum-pencereler", Al),
        new("Schüco", "AWS 90.SI+", Window, null, null, null, null, "Uf 0,71 W/m²K", "https://www.schueco.com/tr/ev-sahipleri/pencereler/alueminyum-pencereler", Al),
        new("Schüco", "AWS 75 PD", Window, "75 mm", null, null, null, "Uf 1,7 W/m²K", "https://www.schueco.com/tr/ev-sahipleri/pencereler/alueminyum-pencereler", Al),
        new("Schüco", "AWS 90 BS.SI+", Block, "90 mm", null, null, null, "Uf 0,96 W/m²K", "https://www.schueco.com/tr/ev-sahipleri/pencereler/alueminyum-pencereler", Al),
        new("Schüco", "ASS 77 PD.HI", Sliding, null, null, null, null, null, "https://www.schueco.com/tr/ev-sahipleri/suerme-kapilar/alueminyum-suerme-kapilar", Al),
        new("Schüco", "ASE 80.HI", LiftSlide, null, null, null, null, null, "https://www.schueco.com/tr/ev-sahipleri/suerme-kapilar/alueminyum-suerme-kapilar", Al),

        // Panjur: lamel ve kutu ölçüleri sitedeki seçeneklerdir; çizimde ilk lamel ve kutu ölçüsü kullanılır.
        new("Winsa", "Winstor", "Monoblok PVC panjur, manuel/motorlu", "Lamel 37 / 55 mm", "Kutu 185×185, 220×220, 185×220, 220×225", null, null, null, "https://www.winsa.com.tr/panjur-ve-kepenk-sistemleri/winstor", Sh, 37, 185),
        new("Pimapen", "Storbox", "PVC panjur, manuel/motorlu", "Lamel 37 / 55 mm", "Kutu 165×165, 200×200, 165×200, 200×235", null, null, null, "https://www.pimapen.com.tr/panjur-sistemleri/storbox-panjur", Sh, 37, 165),
        new("Egepen", "Storbox", "Doğrama üstü PVC panjur", "Ege ve mini lamel", "Kutu 185×220, 220×255", null, null, null, "https://www.egepen.com.tr/storbox-panjur-sistemi-130", Sh, 37, 185),

        // Korkuluk
        new("Alutem", "Bazalı Küpeşte", "Alüminyum korkuluk", null, null, null, "8-12 mm güvenlik camı", null, "https://www.alutem.com.tr/bazali-kupeste", Ra),
        new("Alutem", "Kare Küpeşte", "Alüminyum korkuluk", null, null, null, "8-12 mm güvenlik camı", null, "https://www.alutem.com.tr/kare-kupeste", Ra),
        new("Alutem", "Yuvarlak Küpeşte", "Alüminyum korkuluk", null, null, null, "8-12 mm güvenlik camı", null, "https://www.alutem.com.tr/yuvarlak-kupeste", Ra),

        // Cam balkon
        new("Winsa", "Veranda", Folding, "Profil 47 mm", null, null, "8, 10 mm tek cam; 24, 30 mm ısıcam (temperli)", null, "https://www.winsa.com.tr/cam-balkon-sistemleri/katlanir-cam-balkon-sistemleri/veranda", Gb),
        new("Alutem", "Kayar Katlanır", Folding, "Kasa ve kanat 40 mm", "Et 1,2-2,1 mm", null, "8-10 mm", null, "https://alutem.com.tr/katlanir-cam-balkon/", Gb),
        new("Alutem", "Isıcamlı Katlanır", Folding, null, null, null, "Isıcam", null, "https://www.alutem.com.tr/isicamli-cam-balkon/", Gb),
        new("Alutem", "Sürme Cam Balkon", Sliding, null, null, null, null, null, "https://www.alutem.com.tr/surme-cam-balkon/", Gb),
        new("Albert Genau", "Tiara Twinmax", "Isıcamlı katlanır", null, null, null, "Isıcam, panel genişliği 800 mm'ye kadar", null, "https://www.albertgenau.com/tr/Isicamli-Cambalkon-Tiara", Gb)
    };

    // Kataloğun ihtiyaç duyduğu marka-ürün türü eşleşmeleri; markalar listesinde yoksa eklenir.
    public static IEnumerable<(string Brand, string Category)> BrandsNeeded => All.Select(x => (x.Brand, x.Category)).Distinct();

    public static async Task ApplyAsync(AppDbContext db)
    {
        var marker = await db.SiteSettingRecords.FirstOrDefaultAsync(x => x.Key == MarkerKey);
        if (marker?.Value == Version) return;
        if (marker is null) db.SiteSettingRecords.Add(marker = new SiteSettingRecord { Key = MarkerKey, Description = "Marka serileri eklendi" });
        marker.Value = Version;

        var known = (await db.Brands.AsNoTracking().Select(x => new { x.Name, x.Category }).ToListAsync()).Select(x => (x.Name, x.Category)).ToHashSet();
        var order = await db.Brands.Select(x => (int?)x.SortOrder).MaxAsync() ?? 0;
        foreach (var (name, category) in BrandsNeeded.Where(x => !known.Contains(x)))
            db.Brands.Add(new Brand { Name = name, Category = category, SortOrder = ++order });
        await db.SaveChangesAsync();

        var brands = await db.Brands.AsNoTracking().ToListAsync();
        var existing = (await db.ProfileSystems.AsNoTracking().Where(x => x.BrandId != null).Select(x => new { x.BrandId, x.Name }).ToListAsync())
            .Select(x => (x.BrandId!.Value, x.Name)).ToHashSet();
        foreach (var series in All)
        {
            var brand = brands.FirstOrDefault(x => x.Name == series.Brand && x.Category == series.Category);
            if (brand is null || existing.Contains((brand.Id, series.Name))) continue;
            db.ProfileSystems.Add(Create(brand.Id, series));
        }
        await db.SaveChangesAsync();
    }

    // Çizim ölçüleri ürün türünün örnek değerleridir (SampleSystemValues ile aynı); fiyatlar boş kalır.
    public static ProfileSystem Create(int brandId, Series series)
    {
        var s = new ProfileSystem
        {
            BrandId = brandId, Name = series.Name, Category = series.Category, Material = ProductCategories.Label(series.Category),
            SeriesKind = series.Kind, DepthText = series.Depth, ChambersText = series.Chambers, GasketsText = series.Gaskets,
            GlassText = series.Glass, ThermalText = series.Thermal, SourceUrl = series.Url,
            BarLengthMm = 6000, KerfMm = 4, WastePercent = 5, LaborPercent = 30, MarginPercent = 25, GlassClearanceMm = 5
        };
        switch (series.Category)
        {
            case ProductCategories.Pvc:
                (s.FrameWidthMm, s.SashWidthMm, s.MullionWidthMm, s.SashOverlapMm, s.WeldAllowanceMm, s.BarLengthMm) = (62, 78, 82, 8, 3, 6500);
                break;
            case ProductCategories.Aluminum:
                (s.FrameWidthMm, s.SashWidthMm, s.MullionWidthMm, s.SashOverlapMm, s.WeldAllowanceMm) = (55, 75, 80, 8, 0);
                break;
            case ProductCategories.Shutter:
                s.SettingsJson = WindowDrawings.Serialize(new ProductSettings { LamellaHeightMm = series.LamellaMm ?? 39, BoxHeightMm = series.BoxMm ?? 165, GuideDeductMm = 25 });
                break;
            case ProductCategories.Railing:
                s.SettingsJson = WindowDrawings.Serialize(new ProductSettings { PostWidthMm = 40, PostSpacingMm = 1200, RailHeightMm = 40, BarSpacingMm = 110 });
                break;
            case ProductCategories.GlassBalcony:
                s.SashWidthMm = 40;
                s.SettingsJson = WindowDrawings.Serialize(new ProductSettings { RailHeightMm = 40, PanelOverlapMm = 20 });
                break;
        }
        return s;
    }
}
