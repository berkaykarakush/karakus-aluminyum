using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using KarakusAluminyum.Web.Models.Accounting;

namespace KarakusAluminyum.Web.Models.Production;

// Demirbaş ve araçlar: firma araçları, kesim/kaynak makineleri, el aletleri. Muayene, sigorta, kasko ve bakım tarihleri
// yaklaşınca panelde uyarı verir; bakım ve onarım geçmişi masraflarıyla tutulur.
public static class AssetLabels
{
    public static readonly string[] Kinds = { "Araç", "Kesim / işleme makinesi", "Kaynak / köşe presi", "El aleti", "Bilgisayar / yazıcı", "Mobilya / ofis", "Diğer" };
    public static readonly string[] LogKinds = { "Bakım", "Onarım", "Muayene", "Trafik sigortası", "Kasko", "Lastik", "Yakıt", "Diğer" };
    public const int WarnDays = 30; // bu kadar gün içinde dolan tarih uyarı verir

    // Yaklaşan veya geçmiş tarihli kontroller: (ad, tarih).
    public static IEnumerable<(string Name, DateOnly Date)> Dues(Asset a)
    {
        if (a.InspectionDue is DateOnly i) yield return ("Muayene", i);
        if (a.InsuranceDue is DateOnly s) yield return ("Trafik sigortası", s);
        if (a.CascoDue is DateOnly c) yield return ("Kasko", c);
        if (a.ServiceDue is DateOnly b) yield return ("Bakım", b);
    }

    public static bool NeedsAttention(Asset a, DateOnly today) => a.IsActive && Dues(a).Any(d => d.Date <= today.AddDays(WarnDays));
}

public sealed class Asset
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Ad yazın."), StringLength(160)] public string Name { get; set; } = "";
    [Required, StringLength(40)] public string Kind { get; set; } = "Araç";
    [StringLength(40)] public string? Code { get; set; } // plaka veya demirbaş no
    [StringLength(120)] public string? BrandModel { get; set; } // marka / model
    [StringLength(80)] public string? SerialNo { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1_000_000_000)] public decimal PurchaseCost { get; set; }
    public int? EmployeeId { get; set; } // zimmetli personel
    public Employee? Employee { get; set; }
    [StringLength(120)] public string? Location { get; set; }
    public DateOnly? InspectionDue { get; set; }
    public DateOnly? InsuranceDue { get; set; }
    public DateOnly? CascoDue { get; set; }
    public DateOnly? ServiceDue { get; set; }
    [Range(0, 10_000_000)] public int? Km { get; set; } // araçlarda son kilometre
    [StringLength(1000)] public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<AssetLog> Logs { get; set; } = new();
}

public sealed class AssetLog
{
    public int Id { get; set; }
    public int AssetId { get; set; }
    public Asset? Asset { get; set; }
    public DateOnly Date { get; set; }
    [Required, StringLength(40)] public string Kind { get; set; } = "Bakım";
    [Required(ErrorMessage = "Açıklama yazın."), StringLength(500)] public string Description { get; set; } = "";
    [Column(TypeName = "numeric(18,2)"), Range(0, 1_000_000_000)] public decimal Cost { get; set; }
    [Range(0, 10_000_000)] public int? Km { get; set; }
    public DateOnly? NextDue { get; set; } // girilirse ilgili sonraki tarih (muayene, sigorta, kasko, bakım) güncellenir
    [StringLength(160)] public string? CreatedBy { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
