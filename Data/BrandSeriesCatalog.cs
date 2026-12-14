using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Models.Drawing;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Data;

// Markaların PVC serileri, üreticilerin kendi sitelerinden derlendi (Aralık 2026). Bilgi alanları sitede yazdığı gibidir;
// sitede yazmayan değer boş bırakıldı. Çizim ölçüleri (kasa/kanat görünür genişliği) sitelerde verilmediğinden
// 70 mm PVC örnek değerleri yazılır, fiyatlar boştur: üretime ve teklife geçmeden teknik katalog ve fiyat listesine göre girilmelidir.
// Yalnızca sürüm değişince eksik seriler eklenir; panelden silinen veya düzenlenen seriye dokunulmaz.
public static class BrandSeriesCatalog
{
    public const string MarkerKey = "BrandSeriesSeeded";
    public const string Version = "2026-12";

    public const string Window = "Açılır pencere ve kapı";
    public const string Sliding = "Sürme";
    public const string LiftSlide = "Kaldır-sür";

    public sealed record Series(string Brand, string Name, string Kind, string? Depth, string? Chambers, string? Gaskets, string? Glass, string? Thermal, string Url);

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
        new("Rehau", "Synego Kaldır-sür", LiftSlide, "Kasa 190 / Kanat 80 mm", null, null, null, "Uf en fazla 1,3 W/m²K", "https://window.rehau.com/tr-tr/bireysel-muesteriler/pencereler/synego-pencereler")
    };

    public static async Task ApplyAsync(AppDbContext db)
    {
        var marker = await db.SiteSettingRecords.FirstOrDefaultAsync(x => x.Key == MarkerKey);
        if (marker?.Value == Version) return;
        if (marker is null) db.SiteSettingRecords.Add(marker = new SiteSettingRecord { Key = MarkerKey, Description = "Marka serileri eklendi" });
        marker.Value = Version;

        var brands = await db.Brands.AsNoTracking().Where(x => x.Category == ProductCategories.Pvc).ToListAsync();
        var existing = (await db.ProfileSystems.AsNoTracking().Where(x => x.BrandId != null).Select(x => new { x.BrandId, x.Name }).ToListAsync())
            .Select(x => (x.BrandId!.Value, x.Name)).ToHashSet();
        foreach (var series in All)
        {
            var brand = brands.FirstOrDefault(x => x.Name == series.Brand);
            if (brand is null || existing.Contains((brand.Id, series.Name))) continue;
            db.ProfileSystems.Add(Create(brand.Id, series));
        }
        await db.SaveChangesAsync();
    }

    public static ProfileSystem Create(int brandId, Series series) => new()
    {
        BrandId = brandId, Name = series.Name, Category = ProductCategories.Pvc, Material = ProductCategories.Label(ProductCategories.Pvc),
        SeriesKind = series.Kind, DepthText = series.Depth, ChambersText = series.Chambers, GasketsText = series.Gaskets,
        GlassText = series.Glass, ThermalText = series.Thermal, SourceUrl = series.Url,
        FrameWidthMm = 62, SashWidthMm = 78, MullionWidthMm = 82, SashOverlapMm = 8, GlassClearanceMm = 5, WeldAllowanceMm = 3, BarLengthMm = 6500, KerfMm = 4,
        WastePercent = 5, LaborPercent = 30, MarginPercent = 25
    };
}
