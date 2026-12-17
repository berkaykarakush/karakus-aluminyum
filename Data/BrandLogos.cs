using KarakusAluminyum.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Data;

// Markaların resmî sitelerinden alınan logolar (wwwroot/images/brands). Yalnızca logosu boş markaya yazılır;
// panelden yüklenmiş veya kaldırılmış logo yeniden değiştirilmez (sürüm işareti bir kez çalışır).
// Logosu olmayan markada çizim ve belgelerde marka adı yazı olarak basılır.
public static class BrandLogos
{
    public const string MarkerKey = "BrandLogosSeeded";
    public const string Version = "2026-12b";

    // Marka adı → logo dosyası. Winsa, Pimapen, Rehau siteleri otomatik indirmeyi engelliyor; Gealan, Reynaers ve
    // Çuhadaroğlu sitelerinde yalnızca koyu zemin için beyaz logo var. Bunlar panelden (Markalar) yüklenebilir.
    public static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Adopen"] = "/images/brands/adopen.png",
        ["Albert Genau"] = "/images/brands/albertgenau.png",
        ["Alumil"] = "/images/brands/alumil.svg",
        ["Egepen"] = "/images/brands/egepen.svg",
        ["Fıratpen"] = "/images/brands/firatpen.png",
        ["Kompen"] = "/images/brands/kompen.png",
        ["Schüco"] = "/images/brands/schuco.svg",
        ["Veka"] = "/images/brands/veka.png"
    };

    public static async Task ApplyAsync(AppDbContext db)
    {
        var marker = await db.SiteSettingRecords.FirstOrDefaultAsync(x => x.Key == MarkerKey);
        if (marker?.Value == Version) return;
        if (marker is null) db.SiteSettingRecords.Add(marker = new SiteSettingRecord { Key = MarkerKey, Description = "Marka logoları eklendi" });
        marker.Value = Version;
        foreach (var brand in await db.Brands.Where(x => x.LogoPath == null || x.LogoPath == "").ToListAsync())
            if (Files.TryGetValue(brand.Name.Trim(), out var path)) brand.LogoPath = path;
        await db.SaveChangesAsync();
    }
}
