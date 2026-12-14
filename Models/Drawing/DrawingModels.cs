using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using KarakusAluminyum.Web.Models.Crm;

namespace KarakusAluminyum.Web.Models.Drawing;

// Parametrik profil sistemi: tüm kesim düşümleri ve birim fiyatlar burada tanımlanır, koda gömülmez.
public sealed class ProfileSystem
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Sistem adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    [Required, StringLength(20)] public string Category { get; set; } = ProductCategories.Aluminum;
    [StringLength(20)] public string Material { get; set; } = "Alüminyum";
    // Markanın serisi (ör. Winsa Safir 76). Markasız sistem genel sistemdir ve her markayla seçilebilir.
    public int? BrandId { get; set; }
    public Brand? Brand { get; set; }
    // Üretici sitesindeki seri bilgileri; yalnızca bilgi içindir, çizim ve kesim hesabı aşağıdaki ölçülerle yapılır.
    [StringLength(30)] public string? SeriesKind { get; set; } // Açılır pencere, Sürme, Kaldır-sür
    [StringLength(60)] public string? DepthText { get; set; } // profil genişliği, ör. "76 mm" veya "Kasa 149 / Kanat 76 mm"
    [StringLength(60)] public string? ChambersText { get; set; }
    [StringLength(30)] public string? GasketsText { get; set; }
    [StringLength(80)] public string? GlassText { get; set; } // ör. "24, 30, 36, 44, 52 mm"
    [StringLength(80)] public string? ThermalText { get; set; } // ör. "Uf 0,92 W/m²K"
    [StringLength(300)] public string? SourceUrl { get; set; }
    public string SettingsJson { get; set; } = "{}"; // panjur, korkuluk ve cam balkon ayarları: ProductSettings
    public string MaterialsJson { get; set; } = "[]"; // seri kataloğu: hangi stok kartından ne kadar harcanır, List<MaterialRule>
    [StringLength(3)] public string PriceCurrency { get; set; } = "TRY"; // birim fiyatların para birimi (üretici fiyat listesi EUR/USD olabilir)
    [NotMapped] public decimal? RateToTry { get; set; } = 1; // okunurken güncel kur yazılır; null: kur girilmemiş

    [Column(TypeName = "numeric(10,2)"), Range(1, 500)] public decimal FrameWidthMm { get; set; } = 70;
    [Column(TypeName = "numeric(10,2)"), Range(1, 500)] public decimal SashWidthMm { get; set; } = 80;
    [Column(TypeName = "numeric(10,2)"), Range(1, 500)] public decimal MullionWidthMm { get; set; } = 80;
    [Column(TypeName = "numeric(10,2)"), Range(0, 100)] public decimal SashOverlapMm { get; set; } = 8;
    [Column(TypeName = "numeric(10,2)"), Range(0, 100)] public decimal GlassClearanceMm { get; set; } = 5;
    [Column(TypeName = "numeric(10,2)"), Range(-100, 100)] public decimal MullionFitMm { get; set; }
    [Column(TypeName = "numeric(10,2)"), Range(0, 50)] public decimal WeldAllowanceMm { get; set; }
    [Column(TypeName = "numeric(10,2)"), Range(500, 20000)] public decimal BarLengthMm { get; set; } = 6000;
    [Column(TypeName = "numeric(10,2)"), Range(0, 50)] public decimal KerfMm { get; set; } = 4;

    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal FramePricePerM { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal SashPricePerM { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal MullionPricePerM { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal BeadPricePerM { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal PanelPricePerM2 { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal HardwareOpenPrice { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal HardwareTiltPrice { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal HardwareSlidePrice { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal HardwareDoorPrice { get; set; }

    [Column(TypeName = "numeric(5,2)"), Range(0, 100)] public decimal WastePercent { get; set; }
    [Column(TypeName = "numeric(5,2)"), Range(0, 500)] public decimal LaborPercent { get; set; }
    [Column(TypeName = "numeric(5,2)"), Range(0, 500)] public decimal MarginPercent { get; set; }
    public bool IsActive { get; set; } = true;
}

// Seri kataloğu satırı: bir stok kartının (profil, aksesuar, conta...) çizimden nasıl metrajlanacağı.
// Miktar = hesap esasının değeri × katsayı. Örn. "Kasa" profilinin boy adedi × 1, pencere çevresi (m) × 0,1 tüp silikon.
public sealed class MaterialRule
{
    public int ProductId { get; set; }
    public string Basis { get; set; } = MaterialBases.ProfileBars;
    public string? Key { get; set; } // profil veya donanım adı; diğer esaslarda boş
    public decimal Factor { get; set; } = 1;
}

public static class MaterialBases
{
    public const string ProfileBars = "profileBars";       // kesim planındaki boy adedi
    public const string ProfileMetres = "profileMetres";   // kesilen profil metresi, fire dahil
    public const string Hardware = "hardware";             // donanım takımı adedi
    public const string Piece = "piece";                   // poz adedi
    public const string Perimeter = "perimeter";           // doğrama dış çevresi (m)
    public const string Area = "area";                     // doğrama alanı (m²)
    public const string GlassArea = "glassArea";           // cam alanı (m²)
    public const string GlassPerimeter = "glassPerimeter"; // cam çevresi (m): cam contası, fitil
    public static readonly string[] All = { ProfileBars, ProfileMetres, Hardware, Piece, Perimeter, Area, GlassArea, GlassPerimeter };

    public static bool NeedsKey(string basis) => basis is ProfileBars or ProfileMetres or Hardware;

    public static string Label(string basis) => basis switch
    {
        ProfileBars => "Profil boy adedi",
        ProfileMetres => "Profil metresi (fire dahil)",
        Hardware => "Donanım takımı",
        Piece => "Poz adedi",
        Perimeter => "Doğrama çevresi (m)",
        Area => "Doğrama alanı (m²)",
        GlassArea => "Cam alanı (m²)",
        GlassPerimeter => "Cam çevresi (m)",
        _ => basis
    };

    // Hesap motorlarının ürettiği profil ve donanım adları; kural ekranında öneri olarak çıkar.
    public static string[] Profiles(string category) => category switch
    {
        ProductCategories.Shutter => new[] { "Lamel", "Yan dikme", "Kutu" },
        ProductCategories.Railing => new[] { "Dikme", "Küpeşte", "Emniyet çubuğu" },
        ProductCategories.GlassBalcony => new[] { "Ray", "Kanat profili" },
        _ => new[] { "Kasa", "Kanat", "Kayıt", "Çıta" }
    };

    public static string[] HardwareNames(string category) => category switch
    {
        ProductCategories.Shutter => new[] { "Motor", "Manuel kayış / makara" },
        ProductCategories.Railing => Array.Empty<string>(),
        ProductCategories.GlassBalcony => new[] { "Sürme kanat donanımı", "Katlanır kanat donanımı" },
        _ => new[] { "Açılır kanat donanımı", "Açılır-devrilir / vasistas donanımı", "Sürme donanımı", "Kapı donanımı" }
    };
}

public sealed class GlassType
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Cam adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    [Column(TypeName = "numeric(18,2)"), Range(0, 1000000)] public decimal PricePerM2 { get; set; }
    public bool IsActive { get; set; } = true;
    // Plaka yerleşimi için: plaka ölçüsü ve kesim boşluğu
    [Column(TypeName = "numeric(10,2)"), Range(100, 20000)] public decimal SheetWidthMm { get; set; } = 3210;
    [Column(TypeName = "numeric(10,2)"), Range(100, 20000)] public decimal SheetHeightMm { get; set; } = 2250;
    [Column(TypeName = "numeric(10,2)"), Range(0, 50)] public decimal CutGapMm { get; set; } = 2;
}

// Her çizim bir listenin satırıdır; tek çizim de tek satırlık listedir.
public sealed class DrawingList
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Liste adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    [StringLength(40)] public string? PublicToken { get; set; } // QR koddaki doğrulama bağlantısı: /belge/cizim/{token}
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<WindowDesign> Items { get; set; } = new();
}

// Çizimin sağ üstünde görünen ürün markası (ör. Linea Rossa, Egepen).
public sealed class Brand
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Marka adı yazın."), StringLength(80)] public string Name { get; set; } = "";
    [StringLength(20)] public string Category { get; set; } = ProductCategories.Aluminum;
    [StringLength(500)] public string? LogoPath { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class WindowDesign
{
    public int Id { get; set; }
    public int DrawingListId { get; set; }
    public DrawingList? DrawingList { get; set; }
    public int SortOrder { get; set; }
    public int? BrandId { get; set; }
    public Brand? Brand { get; set; }
    [Required, StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ProfileSystemId { get; set; } // seçilmezse çizimde cam ölçüsü ve malzeme hesabı yoktur
    public ProfileSystem? ProfileSystem { get; set; }
    [StringLength(20)] public string Category { get; set; } = ProductCategories.Aluminum;
    [StringLength(7)] public string ColorHex { get; set; } = "#f4f5f5";
    public int WidthMm { get; set; }
    public int HeightMm { get; set; }
    [StringLength(10)] public string Shape { get; set; } = WindowShapes.Rect;
    public int ShapeParamMm { get; set; }
    public int Quantity { get; set; } = 1;
    public string LayoutJson { get; set; } = "{}";
    public string ParamsJson { get; set; } = "{}"; // panjur, korkuluk ve cam balkon seçimleri: ProductParams
    [StringLength(60)] public string? GlassSpec { get; set; } // çizimde cam ölçüsünün altında yazar, ör. 4+16+4
    [StringLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

// Çizim renkleri. Seçici ve çizim açıklaması aynı adları kullanır.
public static class ProductColors
{
    public static readonly (string Name, string Hex)[] All =
    {
        ("Beyaz", "#f4f5f5"), ("Antrasit", "#3a4046"), ("Siyah", "#1d2023"), ("Gümüş eloksal", "#c3c8cc"), ("Vizon", "#8c7f70"), ("Altın meşe", "#a9743f"), ("Ceviz", "#5e3d27")
    };

    public static string? NameOf(string? hex) => All.FirstOrDefault(c => string.Equals(c.Hex, hex, StringComparison.OrdinalIgnoreCase)).Name;
}

public static class ProductCategories
{
    public const string Aluminum = "aluminum";
    public const string Pvc = "pvc";
    public const string Shutter = "shutter";
    public const string Railing = "railing";
    public const string GlassBalcony = "balcony";
    public static readonly string[] All = { Aluminum, Pvc, Shutter, Railing, GlassBalcony };

    public static bool IsWindow(string category) => category is Aluminum or Pvc;

    public static string Label(string? category) => category switch
    {
        Pvc => "Plastik Doğrama",
        Shutter => "Panjur",
        Railing => "Korkuluk",
        GlassBalcony => "Cam Balkon",
        _ => "Alüminyum Doğrama"
    };
}

// Panjur, korkuluk ve cam balkon sistemi ayarları. Düşümler ve fiyatlar koda gömülmez.
public sealed class ProductSettings
{
    // Panjur
    [Range(1, 1000)] public decimal BoxHeightMm { get; set; } = 165;
    [Range(1, 500)] public decimal LamellaHeightMm { get; set; } = 39;
    [Range(0, 500)] public decimal GuideDeductMm { get; set; } = 25;
    [Range(0, 1000000)] public decimal LamellaPricePerM2 { get; set; }
    [Range(0, 1000000)] public decimal GuidePricePerM { get; set; }
    [Range(0, 1000000)] public decimal BoxPricePerM { get; set; }
    [Range(0, 1000000)] public decimal MotorPrice { get; set; }
    [Range(0, 1000000)] public decimal ManualPrice { get; set; }
    // Korkuluk
    [Range(1, 500)] public decimal PostWidthMm { get; set; } = 40;
    [Range(100, 10000)] public decimal PostSpacingMm { get; set; } = 1200;
    [Range(1, 500)] public decimal RailHeightMm { get; set; } = 40;
    [Range(20, 1000)] public decimal BarSpacingMm { get; set; } = 110;
    [Range(0, 1000000)] public decimal PostPricePerM { get; set; }
    [Range(0, 1000000)] public decimal RailPricePerM { get; set; }
    [Range(0, 1000000)] public decimal BarPricePerM { get; set; }
    // Cam balkon
    [Range(0, 500)] public decimal PanelOverlapMm { get; set; } = 20;
    [Range(0, 1000000)] public decimal PanelProfilePricePerM { get; set; }
    [Range(0, 1000000)] public decimal PanelHardwarePrice { get; set; }
}

// Tek bir panjur, korkuluk veya cam balkon çiziminin seçimleri.
public sealed class ProductParams
{
    public string Drive { get; set; } = "motor";    // panjur: motor | manual
    public string Infill { get; set; } = "glass";   // korkuluk: glass | bars
    public decimal PostSpacingMm { get; set; }      // korkuluk: 0 ise sistem değeri, sistem yoksa 120 cm
    public int PanelCount { get; set; } = 4;        // cam balkon
    public string OpenType { get; set; } = "sliding"; // cam balkon: sliding | folding
}

public static class WindowShapes
{
    public const string Rect = "rect";
    public const string Arch = "arch";       // ShapeParamMm: kemer yüksekliği
    public const string SlopeLeft = "slopeL"; // ShapeParamMm: alçak olan sol kenarın yüksekliği
    public const string SlopeRight = "slopeR"; // ShapeParamMm: alçak olan sağ kenarın yüksekliği
    public static readonly string[] All = { Rect, Arch, SlopeLeft, SlopeRight };
}

public static class WindowOpenings
{
    public const string Fixed = "fixed";
    public const string Left = "left";           // solda menteşeli
    public const string Right = "right";         // sağda menteşeli
    public const string Tilt = "tilt";           // vasistas
    public const string TiltLeft = "tiltLeft";   // açılır-devrilir, solda menteşeli
    public const string TiltRight = "tiltRight"; // açılır-devrilir, sağda menteşeli
    public const string SlideLeft = "slideLeft";
    public const string SlideRight = "slideRight";
    public const string DoorLeft = "doorLeft";
    public const string DoorRight = "doorRight";
    public static readonly string[] All = { Fixed, Left, Right, Tilt, TiltLeft, TiltRight, SlideLeft, SlideRight, DoorLeft, DoorRight };

    public static bool IsSlide(string opening) => opening is SlideLeft or SlideRight;
}

// Çizim ağacı: bir düğüm ya bölünür (Split) ya da cam/panel/kanat içeren yapraktır.
public sealed class LayoutNode
{
    public string? Id { get; set; }
    public string? Split { get; set; } // "v": dikey kayıtlar (yan yana), "h": yatay kayıtlar (üst üste), null: yaprak
    public bool Sliding { get; set; }  // sürme bölme: aralarında kayıt yoktur
    public List<decimal>? Sizes { get; set; } // çocukların dış ölçüleri (mm); toplamları üst bölümün ölçüsüne eşittir
    public List<LayoutNode>? Children { get; set; }
    public string Opening { get; set; } = WindowOpenings.Fixed;
    public string Fill { get; set; } = "glass"; // "glass" veya "panel"
}

public sealed class DesignInputVm
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Çizim adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    public string Category { get; set; } = ProductCategories.Aluminum;
    public int? ProfileSystemId { get; set; }
    public int? BrandId { get; set; }
    public int DrawingListId { get; set; }
    [RegularExpression("^#[0-9a-fA-F]{6}$")] public string ColorHex { get; set; } = "#f4f5f5";
    public int WidthMm { get; set; } = 1500;
    public int HeightMm { get; set; } = 1400;
    public string Shape { get; set; } = WindowShapes.Rect;
    public int ShapeParamMm { get; set; }
    [Range(1, 10000)] public int Quantity { get; set; } = 1;
    public string LayoutJson { get; set; } = "{}";
    public string ParamsJson { get; set; } = "{}";
    [StringLength(1000)] public string? Notes { get; set; }
}

public sealed class DrawingListInputVm
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Liste adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    [RegularExpression("^#[0-9a-fA-F]{6}$")] public string ColorHex { get; set; } = "#f4f5f5";
    public string ItemsJson { get; set; } = "[]";
}

public sealed class DrawingRowInput
{
    public int? Id { get; set; }
    public string Category { get; set; } = ProductCategories.Aluminum;
    public int? BrandId { get; set; }
    public int? ProfileSystemId { get; set; }
    public string? Name { get; set; }
    public int WidthMm { get; set; }
    public int HeightMm { get; set; }
    public int Quantity { get; set; } = 1;
    public string? ColorHex { get; set; }
    public string? Shape { get; set; }
    public int ShapeParamMm { get; set; }
    public string? LayoutJson { get; set; }
    public string? ParamsJson { get; set; }
    public string? GlassSpec { get; set; }
    public string? Notes { get; set; }
}

// Cam listesi: doğramalardan bağımsız cam siparişi. Her satır bir ölçüdür.
public sealed class GlassList
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Liste adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    public KarakusAluminyum.Web.Models.Crm.Customer? Customer { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<GlassListItem> Items { get; set; } = new();
}

public sealed class GlassListItem
{
    public int Id { get; set; }
    public int GlassListId { get; set; }
    public GlassList? GlassList { get; set; }
    public int GlassTypeId { get; set; }
    public GlassType? GlassType { get; set; }
    [StringLength(40)] public string? Position { get; set; }
    [Column(TypeName = "numeric(10,1)")] public decimal WidthMm { get; set; }
    [Column(TypeName = "numeric(10,1)")] public decimal HeightMm { get; set; }
    public int Quantity { get; set; } = 1;
    public bool Shaped { get; set; }
    [StringLength(200)] public string? Note { get; set; }
    public int SortOrder { get; set; }
}

public sealed class GlassListInputVm
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Liste adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public int? CustomerId { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public string ItemsJson { get; set; } = "[]";
}

public sealed class GlassRowInput
{
    public int GlassTypeId { get; set; }
    public string? Position { get; set; }
    public decimal WidthMm { get; set; }
    public decimal HeightMm { get; set; }
    public int Quantity { get; set; } = 1;
    public bool Shaped { get; set; }
    public string? Note { get; set; }
}
