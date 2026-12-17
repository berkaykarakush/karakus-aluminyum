using System.Net;
using System.Text;
using System.Text.Json;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Drawing;
using KarakusAluminyum.Web.Services.Drawing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KarakusAluminyum.Tests;

public sealed class WindowCalculatorTests
{
    private static readonly ProfileSystem System = new()
    {
        Name = "Test", FrameWidthMm = 70, SashWidthMm = 80, MullionWidthMm = 80, SashOverlapMm = 8, GlassClearanceMm = 5,
        MullionFitMm = 2, WeldAllowanceMm = 3, BarLengthMm = 6000, KerfMm = 4,
        FramePricePerM = 100, SashPricePerM = 120, MullionPricePerM = 110, BeadPricePerM = 10, PanelPricePerM2 = 200,
        HardwareOpenPrice = 300, HardwareTiltPrice = 500, HardwareSlidePrice = 700, HardwareDoorPrice = 900,
        WastePercent = 10, LaborPercent = 20, MarginPercent = 50
    };

    private static LayoutNode Leaf(string opening = WindowOpenings.Fixed, string fill = "glass")
        => new() { Opening = opening, Fill = fill };

    private static LayoutNode Split(string direction, decimal[] sizes, params LayoutNode[] children)
        => new() { Split = direction, Sizes = sizes.ToList(), Children = children.ToList() };

    private static WindowCalculation Calc(LayoutNode root, int width = 1000, int height = 1000, string shape = WindowShapes.Rect, int param = 0, int quantity = 1)
        => WindowCalculator.Calculate(new WindowInput(width, height, shape, param, quantity, root), System);

    private static CutPiece Cut(WindowCalculation c, string label) => Assert.Single(c.Cuts, x => x.Label == label);

    [Fact]
    public void FixedWindow_FrameCutsIncludeWeldAllowance_AndGlassUsesClearance()
    {
        var c = Calc(Leaf(), 1200, 1000);

        Assert.True(c.IsValid);
        Assert.Equal(1206m, Cut(c, "Kasa alt").LengthMm);
        Assert.Equal(1206m, Cut(c, "Kasa üst").LengthMm);
        Assert.Equal(1006m, Cut(c, "Kasa yan").LengthMm);
        Assert.Equal(2, Cut(c, "Kasa yan").Count);
        var glass = Assert.Single(c.Glass);
        Assert.Equal(1050m, glass.WidthMm); // 1200 - 2*70 - 2*5
        Assert.Equal(850m, glass.HeightMm);
        Assert.Empty(c.Hardware);
    }

    [Fact]
    public void OpeningLeaf_AddsSashCuts_GlassInsideSash_AndHardware()
    {
        var c = Calc(Leaf(WindowOpenings.TiltRight)); // açıklık 860 x 860

        Assert.Equal(882m, Cut(c, "Kanat yatay").LengthMm); // 860 + 2*8 + 2*3
        Assert.Equal(2, Cut(c, "Kanat dikey").Count);
        var glass = Assert.Single(c.Glass);
        Assert.Equal(706m, glass.WidthMm); // 876 - 2*80 - 2*5
        var hardware = Assert.Single(c.Hardware);
        Assert.Equal(500m, hardware.UnitPrice);
    }

    [Fact]
    public void Mullion_LengthUsesFit()
    {
        var c = Calc(Split("v", new[] { 390m, 390m }, Leaf(), Leaf())); // 860 = 390 + 80 + 390
        Assert.True(c.IsValid);
        Assert.Equal(864m, Cut(c, "Dikey kayıt").LengthMm); // 860 + 2*2
        Assert.Equal(2, Assert.Single(c.Glass).Count);

    }

    // Bölme ölçüleri dış ölçüdür: kayıt merkezi sınırdadır, kasa ve kayıt payı hesapta düşülür.
    [Fact]
    public void PartSizes_AreOuterSizes_AndMullionCentersOnBoundary()
    {
        var c = Calc(Split("v", new[] { 300m, 700m }, Leaf(), Leaf())); // kasa 70, kayıt 80
        Assert.True(c.IsValid);
        // sol açıklık 70..260 = 190, sağ açıklık 340..930 = 590; cam payı 2x5
        Assert.Equal(new[] { 180m, 580m }, c.Glass.Select(g => g.WidthMm).Order());

        // Yalnızca oran önemlidir: aynı oranda eski kayıt aynı sonucu verir.
        var scaled = Calc(Split("v", new[] { 3m, 7m }, Leaf(), Leaf()));
        Assert.Equal(c.Glass.Select(g => g.WidthMm).Order(), scaled.Glass.Select(g => g.WidthMm).Order());
    }

    [Fact]
    public void NestedPartSizes_UseTheirOwnOuterPart()
    {
        // Üstte 500'lük bölme kayıt altında yan yana ikiye ayrılır: iç kayıt 500 sınırındadır.
        var c = Calc(Split("h", new[] { 500m, 500m }, Leaf(), Split("v", new[] { 500m, 500m }, Leaf(), Leaf())));
        Assert.True(c.IsValid);
        Assert.Equal(860m + 2 * 2m, Cut(c, "Yatay kayıt").LengthMm);
        // alt bölme 540..930 = 390 yüksek; iç kayıt tüm bu yüksekliktedir
        Assert.Equal(390m + 2 * 2m, Cut(c, "Dikey kayıt").LengthMm);
    }

    [Fact]
    public void SameDirectionNesting_SplitsItsOwnPart_NotTheWholeWindow()
    {
        // sınırlar 500 ve 750: 70..460, 540..710, 790..930; cam payı 2x5
        var c = Calc(Split("v", new[] { 500m, 500m }, Leaf(), Split("v", new[] { 250m, 250m }, Leaf(), Leaf())));
        Assert.True(c.IsValid);
        Assert.Equal(new[] { 130m, 160m, 380m }, c.Glass.Select(g => g.WidthMm).Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositivePartSize_IsAnError(int size)
        => Assert.Contains(Calc(Split("v", new[] { (decimal)size, 500m }, Leaf(), Leaf())).Errors, e => e.Contains("tutarsız"));

    [Fact]
    public void SlidingSplit_HasNoMullion_AndRequiresSlidingOrFixedLeaves()
    {
        var root = Split("v", new[] { 430m, 430m }, Leaf(WindowOpenings.SlideRight), Leaf(WindowOpenings.SlideLeft));
        root.Sliding = true;
        var c = Calc(root);
        Assert.True(c.IsValid);
        Assert.DoesNotContain(c.Cuts, x => x.Profile == WindowCalculator.MullionProfile);
        Assert.Equal(2, Assert.Single(c.Hardware).Count);

        var invalid = Split("v", new[] { 430m, 430m }, Leaf(WindowOpenings.Left), Leaf());
        invalid.Sliding = true;
        Assert.False(Calc(invalid).IsValid);
    }

    [Fact]
    public void Cost_AppliesWasteLaborAndMargin()
    {
        var c = Calc(Leaf(WindowOpenings.Left), quantity: 3);
        // Kasa 4 x 1006 mm = 4,024 m x 100 = 402,40
        // Kanat 4 x 882 mm = 3,528 m x 120 = 423,36
        // Çıta cam yuvası boyunda: 4 x 716 mm (cam 706 + 2 x 5 cam payı) = 2,864 m x 10 = 28,64
        Assert.Equal(939.84m, c.ProfileCost); // 854,40 x 1,10
        Assert.Equal(300m, c.HardwareCost);
        Assert.Equal(247.97m, c.LaborCost);   // 1239,84 x 0,20
        Assert.Equal(1487.81m, c.UnitCost);
        Assert.Equal(2231.72m, c.UnitPrice);  // cam fiyatı dahil değildir
        Assert.Equal(6695.16m, c.TotalPrice);
        var bead = c.Cuts.Where(x => x.Profile == WindowCalculator.BeadProfile).ToList();
        Assert.All(bead, x => Assert.Equal(716m, x.LengthMm));
        Assert.Equal(706m, Assert.Single(c.Glass).WidthMm);
    }

    [Fact]
    public void GlassIsNotPriced_ButSizesAreReported_AndPanelIsPriced()
    {
        var c = Calc(Split("h", new[] { 390m, 390m }, Leaf(), Leaf(fill: "panel")));
        var glass = Assert.Single(c.Glass);
        Assert.Equal(850m, glass.WidthMm);
        var panel = Assert.Single(c.Panels);
        Assert.Equal(decimal.Round(panel.AreaM2 * 200, 2), c.PanelCost);
    }

    [Fact]
    public void ArchedWindow_ComputesArcLength_AndRejectsOpeningInArch()
    {
        // 1000 genişlik, 500 kemer: tam yarım daire, yay = pi * 500
        var c = Calc(Leaf(), 1000, 1500, WindowShapes.Arch, 500);
        Assert.True(c.IsValid);
        Assert.Equal(1570.8m + 6m, Cut(c, "Kasa kemer (bükme)").LengthMm);
        Assert.Equal(1006m, Cut(c, "Kasa yan").LengthMm);
        Assert.True(Assert.Single(c.Glass).Shaped);

        Assert.Contains(Calc(Leaf(WindowOpenings.Left), 1000, 1500, WindowShapes.Arch, 500).Errors, e => e.Contains("açılım kullanılamaz"));
    }

    [Fact]
    public void ArchedWindow_AllowsOpeningBelowTransom_ButNotTransomInsideArch()
    {
        // Açıklık 860 x 1360; yatay kayıt kemerin altına alınır: üst 600 + 80 + alt 680
        var valid = Calc(Split("h", new[] { 600m, 680m }, Leaf(), Leaf(WindowOpenings.Left)), 1000, 1500, WindowShapes.Arch, 500);
        Assert.True(valid.IsValid, string.Join(";", valid.Errors));

        var invalid = Calc(Split("h", new[] { 200m, 1080m }, Leaf(), Leaf()), 1000, 1500, WindowShapes.Arch, 500);
        Assert.Contains(invalid.Errors, e => e.Contains("Yatay kayıt"));
    }

    [Fact]
    public void SlopedWindow_TopLengthIsHypotenuse_AndMullionIsClipped()
    {
        var c = Calc(Split("v", new[] { 390m, 390m }, Leaf(), Leaf()), 1000, 1000, WindowShapes.SlopeLeft, 600);
        Assert.True(c.IsValid, string.Join(";", c.Errors));
        Assert.Equal(1077m + 6m, Math.Round(Cut(c, "Kasa eğik üst").LengthMm)); // kök(1000² + 400²) = 1077,03
        Assert.Equal(1006m, Cut(c, "Kasa uzun yan").LengthMm);
        Assert.Equal(606m, Cut(c, "Kasa kısa yan").LengthMm);
        // Merkez x=500'de üst sınır 200 + kasa 70 = 270; alt 930: 660 + 2*2
        Assert.Equal(664m, Cut(c, "Dikey kayıt (üst açılı)").LengthMm);
    }

    [Theory]
    [InlineData(100, 1000, WindowShapes.Rect, 0)]
    [InlineData(1000, 25000, WindowShapes.Rect, 0)]
    [InlineData(1000, 1500, WindowShapes.Arch, 600)]
    [InlineData(1000, 1500, WindowShapes.Arch, 0)]
    [InlineData(1000, 1000, WindowShapes.SlopeLeft, 1000)]
    [InlineData(1000, 1000, "yildiz", 0)]
    public void InvalidOuterDimensions_AreRejected(int width, int height, string shape, int param)
        => Assert.False(Calc(Leaf(), width, height, shape, param).IsValid);

    [Theory]
    [InlineData("yok", "glass")]
    [InlineData("fixed", "tahta")]
    public void InvalidLeafValues_AreRejected(string opening, string fill)
        => Assert.False(Calc(Leaf(opening, fill)).IsValid);

    [Fact]
    public void TooSmallOpeningLeaf_IsRejected()
        => Assert.Contains(Calc(Split("v", new[] { 100m, 680m }, Leaf(WindowOpenings.Left), Leaf())).Errors, e => e.Contains("çok küçük"));

    [Fact]
    public void PieceLongerThanBar_IsRejected()
        => Assert.Contains(Calc(Leaf(), 7000, 1000).Errors, e => e.Contains("boy profilinden uzun"));

    [Fact]
    public void ZeroPrices_ProduceWarnings()
    {
        var free = new ProfileSystem { Name = "Fiyatsız" };
        var c = WindowCalculator.Calculate(new WindowInput(1000, 1000, WindowShapes.Rect, 0, 1, Leaf(WindowOpenings.Left)), free);
        Assert.True(c.IsValid);
        Assert.Equal(0m, c.UnitPrice);
        Assert.Contains(c.Warnings, w => w.Contains("Kasa"));
        Assert.DoesNotContain(c.Warnings, w => w.Contains("cam"));
    }

    [Fact]
    public void BrokenLayoutJson_ParsesToNull()
    {
        Assert.Null(WindowLayout.Parse("{bozuk"));
        Assert.Null(WindowLayout.Parse(""));
        var nested = string.Concat(Enumerable.Repeat("{\"children\":[", 200)) + string.Concat(Enumerable.Repeat("]}", 200));
        Assert.Null(WindowLayout.Parse(nested));
    }
}

public sealed class BarOptimizerTests
{
    private static BarPiece P(decimal length) => new("Parça", length);

    [Fact]
    public void PlacesPiecesLongestFirst_CountingKerfBetweenPieces()
    {
        var plan = BarOptimizer.Optimize("Kasa", new[] { P(1000), P(4000), P(996), P(2000) }, 6000, 4);

        Assert.Equal(2, plan.Bars.Count);
        // 4000 + 4 + 2000 boyu aşar, 2000 ikinci boya geçer; 996 da ilk boya kerf ile sığmaz (6004).
        Assert.Equal(new[] { 4000m, 1000m }, plan.Bars[0].Pieces.Select(p => p.LengthMm));
        Assert.Equal(new[] { 2000m, 996m }, plan.Bars[1].Pieces.Select(p => p.LengthMm));
    }

    [Fact]
    public void ExactFitIncludingKerf_StaysOnOneBar_OneMillimetreMoreDoesNot()
    {
        Assert.Single(BarOptimizer.Optimize("K", new[] { P(3000), P(2996) }, 6000, 4).Bars);
        Assert.Equal(2, BarOptimizer.Optimize("K", new[] { P(3000), P(2997) }, 6000, 4).Bars.Count);
    }

    [Fact]
    public void WasteAndUtilisation_AreCalculated()
    {
        var plan = BarOptimizer.Optimize("K", new[] { P(3000), P(2000) }, 6000, 4);
        var bar = Assert.Single(plan.Bars);
        Assert.Equal(5004m, bar.UsedMm);
        Assert.Equal(996m, bar.WasteMm);
        Assert.Equal(83.3m, plan.UtilisationPercent);
    }

    [Fact]
    public void PieceLongerThanBar_Throws()
        => Assert.Throws<ArgumentException>(() => BarOptimizer.Optimize("K", new[] { P(6001) }, 6000, 4));

    [Fact]
    public void NoPieces_ProducesEmptyPlan()
        => Assert.Equal(0m, BarOptimizer.Optimize("K", Array.Empty<BarPiece>(), 6000, 4).UtilisationPercent);
}

public sealed class ProductCalculatorTests
{
    private static readonly ProfileSystem System = new() { Name = "Test", SashWidthMm = 30, GlassClearanceMm = 5, BarLengthMm = 6000, WastePercent = 10, LaborPercent = 20, MarginPercent = 50 };
    private static readonly ProductSettings Settings = new()
    {
        BoxHeightMm = 165, LamellaHeightMm = 39, GuideDeductMm = 25, LamellaPricePerM2 = 500, GuidePricePerM = 100, BoxPricePerM = 200, MotorPrice = 3000, ManualPrice = 400,
        PostWidthMm = 40, PostSpacingMm = 1000, RailHeightMm = 40, BarSpacingMm = 110, PostPricePerM = 150, RailPricePerM = 250, BarPricePerM = 50,
        PanelOverlapMm = 20, PanelProfilePricePerM = 120, PanelHardwarePrice = 80
    };

    private static WindowCalculation Calc(string category, int w, int h, ProductParams p, int quantity = 1) => ProductCalculator.Calculate(category, w, h, quantity, p, System, Settings);
    private static CutPiece Cut(WindowCalculation c, string label) => Assert.Single(c.Cuts, x => x.Label == label);

    [Fact]
    public void Shutter_CalculatesLamellasGuidesBoxAndMotor()
    {
        var c = Calc(ProductCategories.Shutter, 1000, 1365, new ProductParams { Drive = "motor" });
        Assert.True(c.IsValid, string.Join(";", c.Errors));
        Assert.Equal(950m, Cut(c, "Lamel").LengthMm);      // 1000 - 2*25
        Assert.Equal(31, Cut(c, "Lamel").Count);           // (1365-165)/39 = 30,77 -> 31
        Assert.Equal(1200m, Cut(c, "Yan dikme").LengthMm);
        Assert.Equal(2, Cut(c, "Yan dikme").Count);
        Assert.Equal(1000m, Cut(c, "Panjur kutusu").LengthMm);
        Assert.Equal("Motor", Assert.Single(c.Hardware).Name);
        Assert.Empty(c.Glass);
        // Lamel 0,95 x 1,2 x 500 = 570; dikme 2,4 x 100 = 240; kutu 1 x 200 = 200; toplam 1010 x 1,10 = 1111
        Assert.Equal(1111m, c.ProfileCost);
        Assert.Equal(3000m, c.HardwareCost);
    }

    [Fact]
    public void Shutter_ManualDrive_UsesManualPrice_AndRejectsTooSmall()
    {
        Assert.Equal(400m, Calc(ProductCategories.Shutter, 1000, 1000, new ProductParams { Drive = "manual" }).HardwareCost);
        Assert.False(Calc(ProductCategories.Shutter, 1000, 1000, new ProductParams { Drive = "x" }).IsValid);
        Assert.Contains(ProductCalculator.Calculate(ProductCategories.Shutter, 1000, 200, 1, new ProductParams { Drive = "motor" }, System, new ProductSettings { BoxHeightMm = 300 }).Errors, e => e.Contains("kutu"));
    }

    [Fact]
    public void GlassRailing_CalculatesPostsRailsAndReportsGlassWithoutPrice()
    {
        var c = Calc(ProductCategories.Railing, 4000, 1100, new ProductParams { Infill = "glass" });
        Assert.True(c.IsValid, string.Join(";", c.Errors));
        Assert.Equal(5, Cut(c, "Dikme").Count);             // 4 bölme + 1
        Assert.Equal(1100m, Cut(c, "Dikme").LengthMm);
        Assert.Equal(4000m, Cut(c, "Küpeşte").LengthMm);
        var glass = Assert.Single(c.Glass);
        // Bölme (4000 - 5*40)/4 = 950; cam 950 - 2*5 = 940 x (1100 - 2*40 - 2*5) = 1010
        Assert.Equal(940m, glass.WidthMm);
        Assert.Equal(1010m, glass.HeightMm);
        Assert.Equal(4, glass.Count);
        Assert.Equal(0m, c.PanelCost);
    }

    [Fact]
    public void BarRailing_HasBarsAndNoGlass()
    {
        var c = Calc(ProductCategories.Railing, 2000, 1000, new ProductParams { Infill = "bars" });
        Assert.Empty(c.Glass);
        // 2 bölme, bölme genişliği (2000-3*40)/2 = 940; 940/110 = 8 çubuk; 16 adet, 1000-80 = 920 mm
        Assert.Equal(16, Cut(c, "Emniyet çubuğu").Count);
        Assert.Equal(920m, Cut(c, "Emniyet çubuğu").LengthMm);
    }

    [Fact]
    public void LongRail_IsSplitIntoBars_WithWarning()
    {
        var c = Calc(ProductCategories.Railing, 7000, 1100, new ProductParams { Infill = "bars" });
        Assert.True(c.IsValid, string.Join(";", c.Errors));
        Assert.Contains(c.Cuts, x => x.Label == "Küpeşte" && x.LengthMm == 6000m);
        Assert.Contains(c.Cuts, x => x.Label == "Küpeşte" && x.LengthMm == 1000m);
        Assert.Contains(c.Warnings, w => w.Contains("ek yeri"));
    }

    [Fact]
    public void SlidingBalcony_UsesOverlap_AndReportsGlass()
    {
        var c = Calc(ProductCategories.GlassBalcony, 4000, 2000, new ProductParams { OpenType = "sliding", PanelCount = 4 });
        Assert.True(c.IsValid, string.Join(";", c.Errors));
        // Panel (4000 + 3*20)/4 = 1015; yükseklik 2000-80 = 1920
        Assert.Equal(1015m, Cut(c, "Kanat yatay").LengthMm);
        Assert.Equal(8, Cut(c, "Kanat yatay").Count);
        Assert.Equal(1920m, Cut(c, "Kanat dikey").LengthMm);
        var glass = Assert.Single(c.Glass);
        Assert.Equal(4, glass.Count);
        Assert.Equal(945m, glass.WidthMm);   // 1015 - 2*30 - 2*5
        Assert.Equal(1850m, glass.HeightMm);
        Assert.Equal(320m, c.HardwareCost);
    }

    [Fact]
    public void FoldingBalcony_HasNoOverlap()
        => Assert.Equal(1000m, Cut(Calc(ProductCategories.GlassBalcony, 4000, 2000, new ProductParams { OpenType = "folding", PanelCount = 4 }), "Kanat yatay").LengthMm);

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    public void Balcony_RejectsInvalidPanelCount(int count)
        => Assert.False(Calc(ProductCategories.GlassBalcony, 4000, 2000, new ProductParams { PanelCount = count }).IsValid);

    [Theory]
    [InlineData("yok", 1000, 1000)]
    [InlineData("shutter", 100, 1000)]
    [InlineData("railing", 1000, 100)]
    public void InvalidInput_IsRejected(string category, int w, int h)
        => Assert.False(Calc(category, w, h, new ProductParams()).IsValid);
}

public sealed class GlassPlateOptimizerTests
{
    private static (string, decimal, decimal) P(decimal w, decimal h) => ("Cam", w, h);

    [Fact]
    public void PiecesFitOnOnePlate_WithoutOverlap()
    {
        var plan = GlassPlateOptimizer.Optimize(new[] { P(1000, 1000), P(1000, 1000), P(1000, 1000), P(500, 500) }, 3210, 2250, 2);
        var plate = Assert.Single(plan.Plates);
        Assert.Equal(4, plate.Pieces.Count);
        foreach (var a in plate.Pieces)
        {
            Assert.True(a.X + a.WidthMm <= 3210 && a.Y + a.HeightMm <= 2250);
            foreach (var b in plate.Pieces.Where(x => x != a))
                Assert.False(a.X < b.X + b.WidthMm && b.X < a.X + a.WidthMm && a.Y < b.Y + b.HeightMm && b.Y < a.Y + a.HeightMm);
        }
    }

    [Fact]
    public void Overflow_OpensNewPlate_AndKeepsEveryPiece()
    {
        var pieces = Enumerable.Range(0, 20).Select(_ => P(1500, 1000)).ToList();
        var plan = GlassPlateOptimizer.Optimize(pieces, 3210, 2250, 2);
        Assert.Equal(20, plan.Plates.Sum(p => p.Pieces.Count));
        Assert.True(plan.Plates.Count > 1);
        Assert.Empty(plan.TooLarge);
    }

    [Fact]
    public void TallPiece_IsRotatedToFit()
    {
        var plan = GlassPlateOptimizer.Optimize(new[] { P(1000, 3000) }, 3210, 2250, 2);
        var piece = Assert.Single(Assert.Single(plan.Plates).Pieces);
        Assert.True(piece.Rotated);
        Assert.Equal(3000m, piece.WidthMm);
        Assert.Equal(1000m, piece.HeightMm);
    }

    [Fact]
    public void TooLargePiece_IsReported_NotDropped()
    {
        var plan = GlassPlateOptimizer.Optimize(new[] { P(4000, 3000), P(500, 500) }, 3210, 2250, 2);
        Assert.Single(plan.TooLarge);
        Assert.Single(Assert.Single(plan.Plates).Pieces);
    }

    [Fact]
    public void Gap_IsRespectedBetweenPieces()
    {
        var plan = GlassPlateOptimizer.Optimize(new[] { P(1000, 500), P(1000, 500) }, 2001, 500, 2);
        Assert.Equal(2, plan.Plates.Count); // 1000 + 2 + 1000 = 2002 > 2001
        Assert.Single(GlassPlateOptimizer.Optimize(new[] { P(1000, 500), P(1000, 500) }, 2002, 500, 2).Plates);
    }

    [Fact]
    public void Utilisation_IsCalculated()
        => Assert.Equal(50m, GlassPlateOptimizer.Optimize(new[] { P(1000, 1000) }, 2000, 1000, 0).UtilisationPercent);
}

public sealed class GlassPlateGapTests
{
    [Fact]
    public void Gap_IsAppliedAfterEveryPieceOnShelf()
    {
        // 3 x 1000 + 2 boşluk x 2 = 3004 > 3003: üçüncü parça aynı rafa sığmaz.
        var pieces = Enumerable.Range(0, 3).Select(_ => ("Cam", 1000m, 500m)).ToList();
        var tight = GlassPlateOptimizer.Optimize(pieces, 3003, 2250, 2);
        Assert.Contains(Assert.Single(tight.Plates).Pieces, p => p.Y > 0);
        var fits = GlassPlateOptimizer.Optimize(pieces, 3004, 2250, 2);
        Assert.All(Assert.Single(fits.Plates).Pieces, p => Assert.Equal(0m, p.Y));
    }
}

public sealed class WindowDrawingsTests
{
    private const string Leaf = "{\"opening\":\"fixed\"}";

    private static List<string> Window(int width, int height, string layout, string shape = "rect", int param = 0)
        => WindowDrawings.Validate(ProductCategories.Aluminum, width, height, shape, param, 1, layout, null);

    private static List<string> Product(string category, string json)
        => WindowDrawings.Validate(category, 1500, 1400, "rect", 0, 1, null, json);

    [Fact]
    public void Parts_MustAddUpToOuterSize()
    {
        Assert.Empty(Window(1800, 1400, $"{{\"split\":\"v\",\"sizes\":[900,900],\"children\":[{Leaf},{Leaf}]}}"));
        Assert.Contains(Window(1800, 1400, $"{{\"split\":\"v\",\"sizes\":[900,800],\"children\":[{Leaf},{Leaf}]}}"), e => e.Contains("toplamı"));
        Assert.Contains(Window(1800, 1400, $"{{\"split\":\"h\",\"sizes\":[900,900],\"children\":[{Leaf},{Leaf}]}}"), e => e.Contains("toplamı"));
    }

    [Fact]
    public void NestedParts_AreCheckedAgainstTheirOwnPart()
    {
        var inner = $"{{\"split\":\"h\",\"sizes\":[400,1000],\"children\":[{Leaf},{Leaf}]}}";
        Assert.Empty(Window(1800, 1400, $"{{\"split\":\"v\",\"sizes\":[900,900],\"children\":[{inner},{Leaf}]}}"));
        var wide = $"{{\"split\":\"v\",\"sizes\":[900,900],\"children\":[{Leaf},{Leaf}]}}";
        Assert.Contains(Window(1800, 1400, $"{{\"split\":\"v\",\"sizes\":[900,900],\"children\":[{wide},{Leaf}]}}"), e => e.Contains("toplamı"));
    }

    [Theory]
    [InlineData("{bozuk")]
    [InlineData("{\"split\":\"x\",\"sizes\":[750,750],\"children\":[{},{}]}")]
    [InlineData("{\"split\":\"v\",\"sizes\":[1500],\"children\":[{}]}")]
    [InlineData("{\"split\":\"v\",\"sizes\":[-100,1600],\"children\":[{},{}]}")]
    [InlineData("{\"split\":\"v\",\"sizes\":[70000000000000000000000000000,70000000000000000000000000000],\"children\":[{},{}]}")]
    [InlineData("{\"opening\":\"ucan\"}")]
    [InlineData("{\"fill\":\"tahta\"}")]
    public void BrokenLayouts_AreRejected(string layout) => Assert.NotEmpty(Window(1500, 1400, layout));

    [Theory]
    [InlineData(100, 1400)]
    [InlineData(1500, 100)]
    [InlineData(100001, 1400)]
    [InlineData(1500, 20001)]
    public void OuterSizes_MustBeDrawable(int width, int height) => Assert.NotEmpty(Window(width, height, Leaf));

    [Theory]
    [InlineData("arch", 400, true)]
    [InlineData("arch", 0, false)]
    [InlineData("arch", 751, false)]
    [InlineData("slopeL", 1000, true)]
    [InlineData("slopeR", 1400, false)]
    [InlineData("oval", 100, false)]
    public void ShapeSizes_AreChecked(string shape, int param, bool valid)
        => Assert.Equal(valid, Window(1500, 1400, Leaf, shape, param).Count == 0);

    [Theory]
    [InlineData("shutter", "{\"drive\":\"manual\"}", true)]
    [InlineData("shutter", "{\"drive\":\"uçan\"}", false)]
    [InlineData("railing", "{\"infill\":\"bars\",\"postSpacingMm\":0}", true)]
    [InlineData("railing", "{\"infill\":\"tahta\"}", false)]
    [InlineData("railing", "{\"postSpacingMm\":50}", false)]
    [InlineData("balcony", "{\"openType\":\"folding\",\"panelCount\":6}", true)]
    [InlineData("balcony", "{\"panelCount\":31}", false)]
    [InlineData("balcony", "{\"openType\":\"uçan\"}", false)]
    [InlineData("shutter", "{bozuk", false)]
    public void ProductOptions_AreChecked(string category, string json, bool valid)
        => Assert.Equal(valid, Product(category, json).Count == 0);

    [Fact]
    public void UnknownCategory_IsRejected()
        => Assert.NotEmpty(WindowDrawings.Validate("masa", 1500, 1400, "rect", 0, 1, Leaf, "{}"));

    // Adı verilmemiş pozun başlığında Ercom'daki gibi tipi yazar.
    [Theory]
    [InlineData("{\"opening\":\"fixed\"}", "Sabit")]
    [InlineData("{\"opening\":\"tilt\"}", "Vasistas")]
    [InlineData("{\"split\":\"v\",\"sizes\":[500,500],\"children\":[{\"opening\":\"fixed\"},{\"opening\":\"tiltRight\"}]}", "Açılır")]
    [InlineData("{\"split\":\"v\",\"sliding\":true,\"sizes\":[500,500],\"children\":[{\"opening\":\"slideRight\"},{\"opening\":\"slideLeft\"}]}", "Sürme")]
    [InlineData("{\"split\":\"h\",\"sizes\":[300,700],\"children\":[{\"opening\":\"tilt\"},{\"opening\":\"doorLeft\"}]}", "Kapı")]
    public void PozTitle_UsesTypeForAutoNames_AndNameOtherwise(string layout, string type)
    {
        var design = new WindowDesign { Name = "Poz 3", Quantity = 8, WidthMm = 1000, HeightMm = 1000, LayoutJson = layout, ColorHex = "#3a4046", GlassSpec = "4+16+4" };
        var poz = PozSheet.Build(design, 3);
        Assert.Equal($"Poz : 3 / Ad : 8 - {type}", poz.Title);
        Assert.Contains("4+16+4 cam", poz.Lines);
        Assert.Contains("Antrasit", poz.Lines);
        design.Name = "Salon";
        Assert.Equal("Poz : 3 / Ad : 8 - Salon", PozSheet.Build(design, 3).Title);
    }

    [Fact]
    public void Drawing_CarriesOnlyTheShape()
    {
        var json = JsonSerializer.Serialize(WindowDrawings.Drawing(new WindowDesign { WidthMm = 1500, HeightMm = 1400, LayoutJson = Leaf }), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"root\":{", json);
        Assert.Contains("\"widthMm\":1500", json);
        Assert.Contains("\"profile\":null", json); // sistemsiz çizimde profil genişliği yok
        foreach (var removed in new[] { "cut", "price", "cost", "frameWidth" })
            Assert.DoesNotContain(removed, json, StringComparison.OrdinalIgnoreCase);

        // Sistemli doğramada yalnızca çizim için profil genişlikleri gider; fiyatlar gitmez.
        var system = new ProfileSystem { FrameWidthMm = 58, SashWidthMm = 78, MullionWidthMm = 76, SashOverlapMm = 8, GlassClearanceMm = 5, FramePricePerM = 999 };
        var withSystem = JsonSerializer.Serialize(WindowDrawings.Drawing(new WindowDesign { WidthMm = 1500, HeightMm = 1400, LayoutJson = Leaf, ProfileSystem = system, GlassSpec = "4+16+4" }), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"profile\":{\"frame\":58,\"sash\":78,\"mullion\":76,\"overlap\":8,\"clearance\":5}", withSystem);
        Assert.DoesNotContain("999", withSystem);
    }
}

internal static class DrawingLists
{
    public const string Layout = "{\"id\":\"root\",\"opening\":\"tiltRight\",\"fill\":\"glass\"}";
    public const string Url = "/yonetim/cizim/ekle";

    public static object Row(string? name, int width = 1000, int height = 1000, int quantity = 2, string layout = Layout, string category = "aluminum", int? system = null, int? brand = null, int? id = null)
        => new { id, category, name, widthMm = width, heightMm = height, quantity, layoutJson = layout, profileSystemId = system, brandId = brand };

    public static object Product(string? name, string category, string options, int width = 1000, int height = 1400, int? brand = null, int? id = null)
        => new { id, category, name, widthMm = width, heightMm = height, quantity = 1, paramsJson = options, brandId = brand };

    public static string Rows(params object[] rows) => JsonSerializer.Serialize(rows);

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string token, string listName, string rows, params (string, string)[] extra)
        => PostToAsync(client, token, Url, listName, rows, extra);

    public static Task<HttpResponseMessage> PostToAsync(HttpClient client, string token, string url, string listName, string rows, params (string, string)[] extra)
        => client.PostFormAsync(url, token, new[] { ("Name", listName), ("ColorHex", "#3a4046"), ("ItemsJson", rows) }.Concat(extra).ToArray());

    public static Task<int> ListIdAsync(AppFactory app, string name)
        => app.WithDbAsync(db => db.DrawingLists.Where(l => l.Name == name).Select(l => l.Id).SingleAsync());

    public static Task<int> DesignIdAsync(AppFactory app, string name)
        => app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == name).Select(d => d.Id).SingleAsync());
}

[Collection("postgres")]
public sealed class DrawingPageTests(PostgresFixture postgres)
{
    // Ercom'daki toplu resim listesi: tüm pozlar tek listede, sırasıyla ve "Poz : n / Ad : adet - tip" başlığıyla.
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(19)]
    public async Task DrawingList_PrintsEveryPozInOneOrderedList(int count)
    {
        await using var app = postgres.CreateApp($"drawing_pages_{count}");
        var (client, token) = await AdminAsync(app);
        var list = "Liste" + count;
        var rows = Enumerable.Range(1, count).Select(i => DrawingLists.Row(i == 1 ? "Salon" : null, width: i % 2 == 0 ? 3000 : 800, height: i % 2 == 0 ? 900 : 2400, quantity: i)).ToArray();
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(rows));
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, list)}"));

        var lists = html.Split("data-poz-list").Skip(1).ToList();
        var pozlar = Assert.Single(lists).Split("<figure class=\"poz\">").Skip(1).ToList();
        Assert.Equal(count, pozlar.Count);
        Assert.Contains("Poz : 1 / Ad : 1 - Salon", pozlar[0]); // adı verilmiş poz adıyla
        for (var i = 1; i < count; i++) Assert.Contains($"Poz : {i + 1} / Ad : {i + 1} - Açılır", pozlar[i]); // adsız pozda tip yazar
        Assert.All(pozlar, poz => Assert.Contains("data-poz=", poz));
        Assert.Contains("poz-list.js", html);
        Assert.DoesNotContain("wd-pos", html);
    }

    [Fact]
    public async Task DrawingList_KeepsNotesInSeparateSection()
    {
        await using var app = postgres.CreateApp("drawing_notes");
        var (client, token) = await AdminAsync(app);
        await DrawingLists.PostAsync(client, token, "Notlu", DrawingLists.Rows(DrawingLists.Row("Poz")), ("Notes", "Liste notu burada"));
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, "Notlu")}"));
        Assert.Contains("Liste notu burada", html[html.IndexOf("wd-page-notes", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task MeasurementList_ShowsOnlySizes_InListOrder()
    {
        await using var app = postgres.CreateApp("drawing_measurements");
        var (client, token) = await AdminAsync(app);
        await DrawingLists.PostAsync(client, token, "Ölçülü", DrawingLists.Rows(
            DrawingLists.Row("Salon", width: 1500, height: 1200, quantity: 3),
            DrawingLists.Row("Mutfak", width: 800, height: 600, quantity: 2),
            DrawingLists.Row("Banyo", width: 500, height: 700, quantity: 1)), ("Notes", "Liste notu burada"));
        var id = await DrawingLists.ListIdAsync(app, "Ölçülü");
        await app.WithDbAsync(async db =>
        {
            await db.WindowDesigns.Where(d => d.Name == "Mutfak").ExecuteUpdateAsync(s => s.SetProperty(d => d.Shape, WindowShapes.Arch).SetProperty(d => d.ShapeParamMm, 200));
            return 0;
        });

        Assert.Contains($"/yonetim/cizim/olcu-listesi/{id}", await client.GetStringAsync($"/yonetim/cizim/detay/{id}"));
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/olcu-listesi/{id}"));

        Assert.Contains("3 çizim · 6 adet", html);
        Assert.Contains("1500 × 1200", html);
        Assert.Contains("Kemer yüksekliği 200 mm", html);
        Assert.True(html.IndexOf("Salon", StringComparison.Ordinal) < html.IndexOf("Mutfak", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Mutfak", StringComparison.Ordinal) < html.IndexOf("Banyo", StringComparison.Ordinal));
        Assert.DoesNotContain("Liste notu burada", html);
        // Montaj listesi: çizimli/çizimsiz basılır, fiyat ve maliyet yazmaz.
        Assert.Contains("data-print-default data-print-parts=\"\"", html);
        Assert.Contains("data-print-parts=\"drawings\"", html);
        Assert.Contains("data-part=\"drawings\"", html);
        Assert.Contains("data-poz=", html);
        Assert.Contains("<th>Not</th>", html);
        var start = html.IndexOf("class=\"wd-sheet\"", StringComparison.Ordinal);
        var sheet = html[start..html.IndexOf("</table>", start, StringComparison.Ordinal)];
        Assert.DoesNotContain("₺", sheet);
        Assert.DoesNotContain("Maliyet", sheet);
    }

    [Fact]
    public async Task MeasurementList_ReturnsNotFound_ForMissingList()
    {
        var (client, _) = await AdminAsync(postgres.Shared);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/yonetim/cizim/olcu-listesi/999999")).StatusCode);
    }

    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync(DrawingLists.Url));
    }

    private static string Name() => "Çizim " + Guid.NewGuid().ToString("N")[..8];

    private static Task<int> NewQuoteAsync(AppFactory app, QuoteStatus status) => app.WithDbAsync(async db =>
    {
        var customer = new Customer { Name = "Çizim müşteri " + Guid.NewGuid().ToString("N")[..6] };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var quote = new Quote { QuoteNumber = "C-" + Guid.NewGuid().ToString("N")[..10], Title = "Test", CustomerId = customer.Id, Status = status, TaxRate = 20 };
        db.Quotes.Add(quote);
        await db.SaveChangesAsync();
        return quote.Id;
    });

    [Fact]
    public async Task Seed_CreatesEstimatedExamples_AndBrandLogosWhereFound()
    {
        var app = postgres.Shared;
        app.NewClient();
        Assert.Equal(1400m, (await app.WithDbAsync(db => db.GlassTypes.SingleAsync(g => g.Name == "Isıcam 4+16+4 (tahmini fiyat)"))).PricePerM2);
        var systems = await app.WithDbAsync(db => db.ProfileSystems.Where(p => p.Name.EndsWith("(tahmini değerler)")).ToListAsync());
        Assert.All(ProductCategories.All, category => Assert.Contains(systems, p => p.Category == category));
        Assert.False(await app.WithDbAsync(db => db.ProfileSystems.AnyAsync(p => p.Name.StartsWith("Örnek"))));
        var aluminum = Assert.Single(systems, p => p.Category == ProductCategories.Aluminum);
        Assert.Equal((325m, 6000m, 0m), (aluminum.FramePricePerM, aluminum.BarLengthMm, aluminum.WeldAllowanceMm));
        var pvc = Assert.Single(systems, p => p.Category == ProductCategories.Pvc);
        Assert.Equal((6500m, 3m), (pvc.BarLengthMm, pvc.WeldAllowanceMm));
        Assert.Equal(3650m, WindowDrawings.ParseSettings(Assert.Single(systems, p => p.Category == ProductCategories.Shutter).SettingsJson).LamellaPricePerM2);

        var brands = await app.WithDbAsync(db => db.Brands.AsNoTracking().ToListAsync());
        Assert.Equal(ProductCategories.Aluminum, Assert.Single(brands, b => b.Name == "Linea Rossa").Category);
        // Winsa ve Egepen seri kataloğuyla panjur / cam balkon markası olarak da eklenir; PVC kaydı her birinde tektir.
        foreach (var name in new[] { "Winer", "Egepen", "Winsa" }) Assert.Single(brands, b => b.Name == name && b.Category == ProductCategories.Pvc);
        foreach (var name in new[] { "Linea Rossa", "Winer", "Winsa" }) Assert.All(brands.Where(b => b.Name == name), b => Assert.Null(b.LogoPath)); // logosu bulunamayan marka adıyla basılır
        Assert.All(brands.Where(b => b.Name == "Egepen"), b => Assert.Equal("/images/brands/egepen.svg", b.LogoPath));
    }

    [Fact]
    public async Task SampleValues_UpdateOnlyUntouchedExamples_Once()
    {
        await using var app = postgres.CreateApp("sample_values");
        app.NewClient();
        var (untouched, edited) = await app.WithDbAsync(async db =>
        {
            var a = new ProfileSystem { Name = SampleSystemValues.LegacyName(ProductCategories.Pvc), Category = ProductCategories.Pvc };
            var b = new ProfileSystem { Name = "Kendi PVC sistemim", Category = ProductCategories.Pvc, FramePricePerM = 999 };
            db.ProfileSystems.AddRange(a, b);
            await db.SiteSettingRecords.Where(x => x.Key == SampleSystemValues.MarkerKey).ExecuteDeleteAsync(); // önceki sürüm: işaret yok
            await db.SaveChangesAsync();
            await SampleSystemValues.ApplyAsync(db);
            return (a.Id, b.Id);
        });

        var rows = await app.WithDbAsync(db => db.ProfileSystems.AsNoTracking().Where(x => x.Id == untouched || x.Id == edited).ToDictionaryAsync(x => x.Id));
        Assert.Equal("PVC 70 mm 5 odacıklı (tahmini değerler)", rows[untouched].Name);
        Assert.Equal(150m, rows[untouched].FramePricePerM);
        Assert.Equal(("Kendi PVC sistemim", 999m), (rows[edited].Name, rows[edited].FramePricePerM));

        // Aynı sürüm ikinci kez uygulanmaz: sonradan örnek adıyla eklenen kayıt olduğu gibi kalır.
        var later = await app.WithDbAsync(async db =>
        {
            var c = new ProfileSystem { Name = SampleSystemValues.LegacyName(ProductCategories.Pvc), Category = ProductCategories.Pvc };
            db.ProfileSystems.Add(c);
            await db.SaveChangesAsync();
            await SampleSystemValues.ApplyAsync(db);
            return c.Id;
        });
        Assert.Equal(0m, await app.WithDbAsync(db => db.ProfileSystems.Where(x => x.Id == later).Select(x => x.FramePricePerM).SingleAsync()));
    }

    [Fact]
    public async Task NewDrawing_IsAlwaysAList_ThereIsNoSingleDrawingPage()
    {
        var (client, _) = await AdminAsync(postgres.Shared);
        var editor = await client.GetStringAsync(DrawingLists.Url);
        Assert.Contains("id=\"dl-rows\"", editor);
        Assert.Contains("drawing-list.js", editor);
        Assert.Contains("id=\"wd-canvas\"", editor); // poz çizimi listenin içinde düzenlenir
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/yonetim/cizim/toplu-ekle")).StatusCode);
    }

    [Fact]
    public async Task SingleDrawing_IsSavedAsOneRowList_AndShownWithMaterialsAndCost()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Name();

        var system = await app.WithDbAsync(db => db.ProfileSystems.Where(p => p.Category == ProductCategories.Aluminum && p.Name.EndsWith("(tahmini değerler)")).Select(p => p.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name, system: system)))).StatusCode);
        var listId = await DrawingLists.ListIdAsync(app, name);
        Assert.Equal(1, await app.WithDbAsync(db => db.WindowDesigns.CountAsync(d => d.DrawingListId == listId)));

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{listId}"));
        Assert.Contains("data-poz=", page);
        Assert.Contains("\"opening\":\"tiltRight\"", page);
        Assert.Contains("Poz : 1 / Ad : 2 - ", page);
        Assert.Contains("Malzeme listesi", page);
        Assert.Contains("Maliyet (camlar hariç)", page);
        Assert.Contains("data-print-parts=\"costs\"", page);
        // Malzeme çıktısında fiyat yoktur; maliyet ayrı bölümdedir.
        var materialsHtml = page[page.IndexOf("class=\"wd-materials\"", StringComparison.Ordinal)..page.IndexOf("class=\"wd-costs\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("₺", materialsHtml);
        Assert.Contains(name, WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cizim")));

        var designId = await DrawingLists.DesignIdAsync(app, name);
        // Eski tek çizim adresi pozun listesinde, poz seçili açılır; tek başına çizim sayfası yoktur.
        var old = await client.GetAsync($"/yonetim/cizim/poz/{designId}");
        Assert.Equal(HttpStatusCode.Redirect, old.StatusCode);
        Assert.Equal($"/yonetim/cizim/duzenle/{listId}?poz={designId}", old.Headers.Location!.ToString());
        var editor = await client.GetStringAsync($"/yonetim/cizim/duzenle/{listId}?poz={designId}");
        Assert.Contains("id=\"wd-canvas\"", editor);
        Assert.Contains($"data-selected-poz=\"{designId}\"", editor);
        var saved = await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, DrawingLists.Rows(DrawingLists.Row(name, width: 1500, id: designId)));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(1500, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == designId).Select(d => d.WidthMm).SingleAsync()));
    }

    [Fact]
    public async Task QuoteFromList_PricesFromDrawingCost_KeepsManualPrices_AndHidesCostOnPrint()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var system = await app.WithDbAsync(db => db.ProfileSystems.Where(p => p.Category == ProductCategories.Aluminum && p.Name.EndsWith("(tahmini değerler)")).Select(p => p.Id).SingleAsync());
        var glass = await app.WithDbAsync(db => db.GlassTypes.SingleAsync(g => g.Name == "Isıcam 4+16+4 (tahmini fiyat)"));
        var list = Name();
        string[] names = [Name(), Name()];
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(DrawingLists.Row(names[0], system: system), DrawingLists.Row(names[1])));
        var listId = await DrawingLists.ListIdAsync(app, list);
        var first = await DrawingLists.DesignIdAsync(app, names[0]);
        var second = await DrawingLists.DesignIdAsync(app, names[1]);

        var editor = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/ekle?liste={listId}"));
        Assert.Contains($"\"designId\":{first}", editor);
        Assert.Contains("Fiyatlandırma", editor);
        Assert.Contains($"value=\"{listId}\"", editor);

        async Task<decimal> CostAsync(int id) => KarakusAluminyum.Web.Services.Documents.QuotePricing.Cost(
            await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.ProfileSystem).SingleAsync(d => d.Id == id))).UnitCost(glass.PricePerM2);
        var expectedCost = await CostAsync(first);
        var secondCost = await CostAsync(second);
        Assert.True(expectedCost > 0);

        var customer = await app.WithDbAsync(async db => { var c = new Customer { Name = "Teklif müşteri " + Guid.NewGuid().ToString("N")[..6] }; db.Customers.Add(c); await db.SaveChangesAsync(); return c.Id; });
        var title = Name();
        var json = JsonSerializer.Serialize(new
        {
            designIds = new[] { first, second },
            blocks = new[] { new { name = "", items = new object[]
            {
                new { description = "Poz 1", quantity = 2, unit = "Adet", designId = (int?)first, unitCost = 1m, unitPrice = 1m, manualPrice = false }, // tarayıcıdan gelen maliyet yok sayılır
                new { description = "Poz 2", quantity = 2, unit = "Adet", designId = (int?)second, unitCost = 500m, unitPrice = 900m, manualPrice = true }, // elle yazılan fiyat korunur, maliyet yine çizimden
                new { description = "Montaj ve nakliye", quantity = 1, unit = "Adet", designId = (int?)null, unitCost = 100m, unitPrice = 150m, manualPrice = true }
            } } }
        });
        await client.PostFormAsync("/yonetim/crm/teklifler/ekle", token, ("CustomerId", customer.ToString()), ("Title", title), ("DocumentDate", "2026-11-03"), ("VatMode", "Added"), ("TaxRate", "20"),
            ("DiscountRate", "10"), ("MarginPercent", "25"), ("GlassTypeId", glass.Id.ToString()), ("DrawingListId", listId.ToString()), ("DocumentJson", json));

        var quote = await app.WithDbAsync(db => db.Quotes.AsNoTracking().Include(q => q.Items).SingleAsync(q => q.Title == title));
        var items = quote.Items.OrderBy(i => i.SortOrder).ToList();
        Assert.Equal((listId, glass.Id, 25m), (quote.DrawingListId!.Value, quote.GlassTypeId!.Value, quote.MarginPercent));
        Assert.Equal((first, expectedCost, QuoteRules.PriceFromCost(expectedCost, 25m)), (items[0].WindowDesignId!.Value, items[0].UnitCost, items[0].UnitPrice));
        Assert.Equal((second, secondCost, 900m), (items[1].WindowDesignId!.Value, items[1].UnitCost, items[1].UnitPrice));
        Assert.Equal((null, 100m, 150m), (items[2].WindowDesignId, items[2].UnitCost, items[2].UnitPrice));
        Assert.Equal(expectedCost * 2 + secondCost * 2 + 100m, quote.CostTotal);
        Assert.Equal(decimal.Round(quote.Subtotal * 0.1m, 2, MidpointRounding.AwayFromZero), quote.DiscountAmount);
        Assert.Equal(quote.Subtotal - quote.DiscountAmount - quote.CostTotal, QuoteRules.Profit(quote).Profit);

        var print = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/yazdir/{quote.Id}"));
        Assert.Contains("İskonto (%10)", print);
        Assert.Contains(names[0], print); // çizim eki
        Assert.Contains("Montaj ve nakliye", print); // proforma: kalemler basılır
        Assert.DoesNotContain("maliyet", print, StringComparison.OrdinalIgnoreCase); // maliyet ve marj basılmaz
        Assert.DoesNotContain("Marj", print);

        var details = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/detay/{quote.Id}"));
        Assert.Contains("İç fiyatlandırma", details);
        Assert.Contains(quote.QuoteNumber, WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{listId}")));

        // Düzenlemede elle yazılan fiyat korunur, marj fiyatı yalnızca elle yazılmamış kalemde değiştirir.
        var edit = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/duzenle/{quote.Id}"));
        Assert.Contains("\"manualPrice\":true", edit);
    }

    [Fact]
    public async Task QuoteFromList_SubcontractedParts_UseManualCost_OthersStayCalculated()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var system = await app.WithDbAsync(db => db.ProfileSystems.Where(p => p.Category == ProductCategories.Aluminum && p.Name.EndsWith("(tahmini değerler)")).Select(p => p.Id).SingleAsync());
        var glass = await app.WithDbAsync(db => db.GlassTypes.SingleAsync(g => g.Name == "Isıcam 4+16+4 (tahmini fiyat)"));
        var list = Name();
        string[] names = [Name(), Name(), Name()];
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(names.Select(n => DrawingLists.Row(n, system: system)).ToArray()));
        var listId = await DrawingLists.ListIdAsync(app, list);
        var ids = new List<int>();
        foreach (var n in names) ids.Add(await DrawingLists.DesignIdAsync(app, n));
        var cost = KarakusAluminyum.Web.Services.Documents.QuotePricing.Cost(
            await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.ProfileSystem).SingleAsync(d => d.Id == ids[0])));
        var glassCost = cost.GlassAreaM2 * glass.PricePerM2;
        Assert.True(glassCost > 0);

        var customer = await app.WithDbAsync(async db => { var c = new Customer { Name = "Taşeron müşteri " + Guid.NewGuid().ToString("N")[..6] }; db.Customers.Add(c); await db.SaveChangesAsync(); return c.Id; });
        var title = Name();
        var json = JsonSerializer.Serialize(new
        {
            blocks = new[] { new { name = "", items = new object[]
            {
                new { description = "Doğrama taşeron", quantity = 1, unit = "Adet", designId = ids[0], unitCost = 0m, unitPrice = 0m, manualBaseCost = (decimal?)3000m, manualGlassCost = (decimal?)null },
                new { description = "Cam taşeron", quantity = 1, unit = "Adet", designId = ids[1], unitCost = 0m, unitPrice = 0m, manualBaseCost = (decimal?)null, manualGlassCost = (decimal?)450m },
                new { description = "Hepsi taşeron", quantity = 1, unit = "Adet", designId = ids[2], unitCost = 0m, unitPrice = 0m, manualBaseCost = (decimal?)2000m, manualGlassCost = (decimal?)-1m }
            } } }
        });
        (string, string)[] form = [("CustomerId", customer.ToString()), ("Title", title), ("DocumentDate", "2026-11-03"), ("VatMode", "Added"), ("TaxRate", "20"), ("DiscountRate", "0"),
            ("MarginPercent", "20"), ("GlassTypeId", glass.Id.ToString()), ("DrawingListId", listId.ToString()), ("DocumentJson", json)];
        await client.PostFormAsync("/yonetim/crm/teklifler/ekle", token, form);
        Assert.False(await app.WithDbAsync(db => db.Quotes.AnyAsync(q => q.Title == title))); // eksi maliyet reddedilir

        await client.PostFormAsync("/yonetim/crm/teklifler/ekle", token, form.Select(f => f.Item1 == "DocumentJson" ? (f.Item1, f.Item2.Replace("-1", "700")) : f).ToArray());
        var items = (await app.WithDbAsync(db => db.Quotes.AsNoTracking().Include(q => q.Items).SingleAsync(q => q.Title == title))).Items.OrderBy(i => i.SortOrder).ToList();
        var round = (decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(round(3000m + glassCost), items[0].UnitCost);   // imalat taşeron, cam sistemden
        Assert.Equal(round(cost.BaseCost + 450m), items[1].UnitCost); // imalat sistemden, cam taşeron
        Assert.Equal(2700m, items[2].UnitCost);
        Assert.Equal(QuoteRules.PriceFromCost(2700m, 20m), items[2].UnitPrice);
        Assert.Equal((3000m, (decimal?)null), (items[0].ManualBaseCost!.Value, items[0].ManualGlassCost));

        // Düzenlemede taşeron tutarları korunur.
        var quoteId = items[0].QuoteId;
        Assert.Contains("\"manualGlassCost\":450", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/duzenle/{quoteId}")));
        Assert.Contains("taşeron: imalat, cam", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/crm/teklifler/detay/{quoteId}")));
    }

    [Fact]
    public async Task CopyAndDelete_WorkOnTheWholeList()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var list = Name();
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(DrawingLists.Row(Name()), DrawingLists.Row(Name())));
        var id = await DrawingLists.ListIdAsync(app, list);

        await client.PostFormAsync($"/yonetim/cizim/kopyala/{id}", token);
        Assert.Equal(2, await app.WithDbAsync(db => db.WindowDesigns.CountAsync(d => d.DrawingList!.Name == list + " (kopya)")));

        await client.PostFormAsync($"/yonetim/cizim/sil/{id}", token);
        Assert.False(await app.WithDbAsync(db => db.DrawingLists.AnyAsync(l => l.Id == id)));
        Assert.False(await app.WithDbAsync(db => db.WindowDesigns.AnyAsync(d => d.DrawingListId == id)));
        Assert.Equal(2, await app.WithDbAsync(db => db.WindowDesigns.CountAsync(d => d.DrawingList!.Name == list + " (kopya)")));
    }

    [Fact]
    public async Task ExistingDatabaseWithoutDrawingTables_IsUpgradedOnStart()
    {
        await using (var first = postgres.CreateApp("drawing_upgrade"))
        {
            first.NewClient();
            await first.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE IF EXISTS \"WorkLogs\" DROP COLUMN IF EXISTS \"ProjectTaskId\"; DROP TABLE IF EXISTS \"ProjectTasks\", \"TaskTypes\"; ALTER TABLE \"StockMovements\" DROP COLUMN IF EXISTS \"ProductionOrderId\", DROP COLUMN IF EXISTS \"ServiceVisitId\"; DROP TABLE IF EXISTS \"OrderInstallments\"; ALTER TABLE IF EXISTS \"CashTransactions\" DROP COLUMN IF EXISTS \"ProductionOrderId\"; ALTER TABLE \"NotificationJobs\" DROP COLUMN IF EXISTS \"SiteSurveyId\"; DROP TABLE IF EXISTS \"SurveyLines\", \"SiteSurveys\"; ALTER TABLE \"NotificationJobs\" DROP COLUMN IF EXISTS \"ProductionOrderId\", DROP COLUMN IF EXISTS \"ServiceRequestId\"; DROP TABLE IF EXISTS \"PunchItems\", \"WorkLogs\", \"ServiceParts\", \"ServiceVisitPhotos\", \"ServiceVisits\", \"ServiceRequests\", \"ProductionScans\", \"DeliveryNoteLines\", \"DeliveryNotes\", \"OrderEvents\", \"ProductionOrders\", \"Installers\"; ALTER TABLE \"Quotes\" DROP COLUMN \"DrawingListId\", DROP COLUMN \"GlassTypeId\"; DROP TABLE \"WindowDesigns\"; DROP TABLE \"DrawingLists\"; ALTER TABLE \"ProfileSystems\" DROP COLUMN IF EXISTS \"BrandId\"; DROP TABLE \"Brands\"; DROP TABLE \"GlassListItems\"; DROP TABLE \"GlassLists\"; DROP TABLE \"GlassTypes\""));
        }

        await using var second = postgres.CreateApp("drawing_upgrade", schemaMode: "existing");
        second.NewClient();
        Assert.Equal(0, await second.WithDbAsync(db => db.WindowDesigns.CountAsync()));
        Assert.Equal(0, await second.WithDbAsync(db => db.DrawingLists.CountAsync()));
    }

    // Liste öncesi veritabanı: her çizim kendi listesine taşınır, hiçbir veri silinmez.
    [Fact]
    public async Task OldDatabase_MovesEachDrawingToItsOwnList_AndKeepsEverything()
    {
        const string sizes = "{\"split\":\"v\",\"sizes\":[1,1],\"children\":[{},{}]}";
        int systemId, designId, customerId;
        await using (var first = postgres.CreateApp("shape_upgrade"))
        {
            first.NewClient();
            (systemId, designId, customerId) = await first.WithDbAsync(async db =>
            {
                var system = new ProfileSystem { Name = "Eski sistem", Category = ProductCategories.Aluminum };
                var customer = new Customer { Name = "Eski müşteri" };
                db.AddRange(system, customer);
                await db.SaveChangesAsync();
                var design = new WindowDesign { DrawingList = new DrawingList { Name = "x" }, Name = "Eski çizim", CustomerId = customer.Id, ProfileSystemId = system.Id, WidthMm = 1500, HeightMm = 1400, LayoutJson = sizes };
                db.WindowDesigns.Add(design);
                db.WindowDesigns.Add(new WindowDesign { DrawingList = new DrawingList { Name = "y" }, Name = "İkinci eski", WidthMm = 1000, HeightMm = 1000, LayoutJson = "{}" });
                db.GlassTypes.Add(new GlassType { Name = "Eski cam", SheetWidthMm = 3000 });
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync("""
                    ALTER TABLE "WindowDesigns" ALTER COLUMN "ProfileSystemId" DROP NOT NULL;
                    ALTER TABLE "WindowDesigns" DROP COLUMN "DrawingListId", DROP COLUMN "BrandId", DROP COLUMN "SortOrder";
                    ALTER TABLE "Quotes" DROP COLUMN "DrawingListId";
                    ALTER TABLE IF EXISTS "WorkLogs" DROP COLUMN IF EXISTS "ProjectTaskId"; DROP TABLE IF EXISTS "ProjectTasks", "TaskTypes"; ALTER TABLE "StockMovements" DROP COLUMN IF EXISTS "ProductionOrderId", DROP COLUMN IF EXISTS "ServiceVisitId"; DROP TABLE IF EXISTS "OrderInstallments"; ALTER TABLE IF EXISTS "CashTransactions" DROP COLUMN IF EXISTS "ProductionOrderId"; ALTER TABLE "NotificationJobs" DROP COLUMN IF EXISTS "SiteSurveyId"; DROP TABLE IF EXISTS "SurveyLines", "SiteSurveys"; ALTER TABLE "NotificationJobs" DROP COLUMN IF EXISTS "ProductionOrderId", DROP COLUMN IF EXISTS "ServiceRequestId"; DROP TABLE IF EXISTS "PunchItems", "WorkLogs", "ServiceParts", "ServiceVisitPhotos", "ServiceVisits", "ServiceRequests", "ProductionScans", "DeliveryNoteLines", "DeliveryNotes", "OrderEvents", "ProductionOrders", "Installers";
                    DROP TABLE "DrawingLists"; ALTER TABLE "ProfileSystems" DROP COLUMN IF EXISTS "BrandId"; DROP TABLE "Brands";
                    """);
                return (system.Id, design.Id, customer.Id);
            });
        }

        await using var second = postgres.CreateApp("shape_upgrade", schemaMode: "existing");
        var (client, _) = await AdminAsync(second);
        var row = await second.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.DrawingList).SingleAsync(d => d.Id == designId));
        Assert.Equal(systemId, row.ProfileSystemId);
        Assert.Equal(sizes, row.LayoutJson);
        Assert.Equal("Eski çizim", row.DrawingList!.Name);
        Assert.Equal(customerId, row.DrawingList.CustomerId);
        Assert.Equal(2, await second.WithDbAsync(db => db.DrawingLists.CountAsync()));
        Assert.Equal(3000m, await second.WithDbAsync(db => db.GlassTypes.Where(g => g.Name == "Eski cam").Select(g => g.SheetWidthMm).SingleAsync()));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/yonetim/cizim/detay/{row.DrawingListId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/yonetim/cizim/duzenle/{row.DrawingListId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync($"/yonetim/cizim/poz/{designId}")).StatusCode);

        // İkinci açılışta yeniden taşıma yapılmaz.
        await using var third = postgres.CreateApp("shape_upgrade", schemaMode: "existing");
        third.NewClient();
        Assert.Equal(2, await third.WithDbAsync(db => db.DrawingLists.CountAsync()));
    }

    // Şekil sürümünde (e565411) silinen kolonlar geri gelir; çizimler sistemsiz kalır.
    [Fact]
    public async Task DatabaseWithoutSystemLink_IsRepaired()
    {
        await using (var first = postgres.CreateApp("shape_repair"))
        {
            first.NewClient();
            await first.WithDbAsync(async db =>
            {
                await db.Database.ExecuteSqlRawAsync("""
                    ALTER TABLE "WindowDesigns" DROP COLUMN "ProfileSystemId", DROP COLUMN "DrawingListId", DROP COLUMN "BrandId", DROP COLUMN "SortOrder";
                    ALTER TABLE "GlassTypes" DROP COLUMN "SheetWidthMm", DROP COLUMN "SheetHeightMm", DROP COLUMN "CutGapMm";
                    INSERT INTO "WindowDesigns" ("Name","Category","ColorHex","WidthMm","HeightMm","Shape","ShapeParamMm","Quantity","LayoutJson","ParamsJson","CreatedUtc","UpdatedUtc")
                    VALUES ('Şekil çizimi','aluminum','#ffffff',1500,1400,'rect',0,1,'{{}}','{{}}',now(),now());
                    """);
                return 0;
            });
        }

        await using var second = postgres.CreateApp("shape_repair", schemaMode: "existing");
        second.NewClient();
        Assert.Null(await second.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == "Şekil çizimi").Select(d => d.ProfileSystemId).SingleAsync()));
        Assert.Equal(3210m, await second.WithDbAsync(db => db.GlassTypes.Select(g => g.SheetWidthMm).FirstAsync()));
    }
}

[Collection("postgres")]
public sealed class GlassListTests(PostgresFixture postgres)
{
    private static string Name() => "Cam Liste " + Guid.NewGuid().ToString("N")[..8];

    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync("/yonetim/camlar/ekle"));
    }

    private static Task<int> NewTypeAsync(AppFactory app, decimal price = 500) => app.WithDbAsync(async db =>
    {
        var type = new GlassType { Name = "Tip " + Guid.NewGuid().ToString("N")[..6], PricePerM2 = price };
        db.GlassTypes.Add(type);
        await db.SaveChangesAsync();
        return type.Id;
    });

    private static string Rows(params object[] rows) => JsonSerializer.Serialize(rows);

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, string token, string url, string name, string rows)
        => client.PostFormAsync(url, token, ("Name", name), ("ItemsJson", rows));

    [Fact]
    public async Task List_StoresMultipleSizes_AndCalculatesAreaAndPrice()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var a = await NewTypeAsync(app, 500);
        var b = await NewTypeAsync(app, 1000);
        var name = Name();

        var saved = await SaveAsync(client, token, "/yonetim/camlar/ekle", name, Rows(
            new { glassTypeId = a, position = "P1", widthMm = 1000, heightMm = 1000, quantity = 3 },
            new { glassTypeId = a, position = "P2", widthMm = 500, heightMm = 800, quantity = 5 },
            new { glassTypeId = b, position = "P3", widthMm = 1000, heightMm = 500, quantity = 2 }));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        var id = await app.WithDbAsync(db => db.GlassLists.Where(g => g.Name == name).Select(g => g.Id).SingleAsync());
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/camlar/detay/{id}"));
        Assert.Contains("P1", html);
        Assert.Contains("1000 × 1000", html); // ölçüler hep mm
        Assert.Contains("Plaka yerleşimi", html);
        // Fiyatlı/fiyatsız ve çizimli/çizimsiz basılır; fiyatsız çıktı camcıya gider.
        foreach (var parts in new[] { "prices drawings", "prices", "drawings", "" }) Assert.Contains($"data-print-parts=\"{parts}\"", html);
        Assert.Contains("<th data-part=\"prices\">Tutar</th>", html);
        // 3 m² + 2 m² = 5 m² x 500 = 2500; 1 m² x 1000 = 1000; toplam 3500
        var list = await app.WithDbAsync(db => db.GlassLists.AsNoTracking().Include(g => g.Items).ThenInclude(i => i.GlassType).SingleAsync(g => g.Id == id));
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(3500m, KarakusAluminyum.Web.Areas.Admin.Controllers.GlassListsController.ListTotal(list));
    }

    [Fact]
    public async Task Amounts_UseTurkishNumberFormat()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var type = await NewTypeAsync(app, 1000);
        var name = Name();
        await SaveAsync(client, token, "/yonetim/camlar/ekle", name, Rows(new { glassTypeId = type, widthMm = 2000, heightMm = 2000, quantity = 1 }));
        var id = await app.WithDbAsync(db => db.GlassLists.Where(g => g.Name == name).Select(g => g.Id).SingleAsync());
        Assert.Contains("4.000,00 ₺", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/camlar/detay/{id}")));
    }

    [Theory]
    [InlineData("{bozuk")]
    [InlineData("[]")]
    public async Task List_RejectsBrokenOrEmptyRows(string rows)
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Name();
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, token, "/yonetim/camlar/ekle", name, rows)).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.GlassLists.AnyAsync(g => g.Name == name)));
    }

    [Fact]
    public async Task List_RejectsInvalidRowValues()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var type = await NewTypeAsync(app);
        foreach (var row in new object[]
        {
            new { glassTypeId = type, widthMm = 0, heightMm = 100, quantity = 1 },
            new { glassTypeId = type, widthMm = 100, heightMm = 25000, quantity = 1 },
            new { glassTypeId = type, widthMm = 100, heightMm = 100, quantity = 0 },
            new { glassTypeId = 999999, widthMm = 100, heightMm = 100, quantity = 1 }
        })
        {
            var name = Name();
            Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, token, "/yonetim/camlar/ekle", name, Rows(row))).StatusCode);
            Assert.False(await app.WithDbAsync(db => db.GlassLists.AnyAsync(g => g.Name == name)));
        }
    }

    [Fact]
    public async Task Edit_ReplacesRows_AndDeleteAndCopyWork()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var type = await NewTypeAsync(app);
        var name = Name();
        await SaveAsync(client, token, "/yonetim/camlar/ekle", name, Rows(new { glassTypeId = type, widthMm = 100, heightMm = 100, quantity = 1 }));
        var id = await app.WithDbAsync(db => db.GlassLists.Where(g => g.Name == name).Select(g => g.Id).SingleAsync());

        await SaveAsync(client, token, $"/yonetim/camlar/duzenle/{id}", name, Rows(new { glassTypeId = type, widthMm = 200, heightMm = 300, quantity = 4 }, new { glassTypeId = type, widthMm = 250, heightMm = 300, quantity = 1 }));
        Assert.Equal(2, await app.WithDbAsync(db => db.GlassListItems.CountAsync(i => i.GlassListId == id)));
        Assert.Contains("\"widthMm\":200", await client.GetStringAsync($"/yonetim/camlar/duzenle/{id}").ContinueWith(t => WebUtility.HtmlDecode(t.Result)));

        await client.PostFormAsync($"/yonetim/camlar/kopyala/{id}", token);
        Assert.Equal(2, await app.WithDbAsync(db => db.GlassListItems.CountAsync(i => i.GlassList!.Name == name + " (kopya)")));

        await client.PostFormAsync($"/yonetim/camlar/sil/{id}", token);
        Assert.False(await app.WithDbAsync(db => db.GlassListItems.AnyAsync(i => i.GlassListId == id)));
    }

    [Fact]
    public async Task UsedGlassType_CannotBeDeleted_UnusedCan()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var used = await NewTypeAsync(app);
        var free = await NewTypeAsync(app);
        await SaveAsync(client, token, "/yonetim/camlar/ekle", Name(), Rows(new { glassTypeId = used, widthMm = 100, heightMm = 100, quantity = 1 }));

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/yonetim/camlar/tipler/sil/{used}", token)).StatusCode);
        Assert.True(await app.WithDbAsync(db => db.GlassTypes.AnyAsync(g => g.Id == used)));
        await client.PostFormAsync($"/yonetim/camlar/tipler/sil/{free}", token);
        Assert.False(await app.WithDbAsync(db => db.GlassTypes.AnyAsync(g => g.Id == free)));
    }

    [Fact]
    public async Task List_AddsToDraftQuote_OnlyWithPrice()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var type = await NewTypeAsync(app, 1000);
        var free = await NewTypeAsync(app, 0);
        var name = Name();
        var freeName = Name();
        await SaveAsync(client, token, "/yonetim/camlar/ekle", name, Rows(new { glassTypeId = type, widthMm = 1000, heightMm = 1000, quantity = 2 }));
        await SaveAsync(client, token, "/yonetim/camlar/ekle", freeName, Rows(new { glassTypeId = free, widthMm = 1000, heightMm = 1000, quantity = 2 }));
        var ids = await app.WithDbAsync(db => db.GlassLists.Where(g => g.Name == name || g.Name == freeName).ToDictionaryAsync(g => g.Name, g => g.Id));
        var quoteId = await app.WithDbAsync(async db =>
        {
            var customer = new Customer { Name = "Cam müşteri " + Guid.NewGuid().ToString("N")[..6] };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            var quote = new Quote { QuoteNumber = "G-" + Guid.NewGuid().ToString("N")[..10], Title = "Cam", CustomerId = customer.Id, VatMode = VatMode.None };
            db.Quotes.Add(quote);
            await db.SaveChangesAsync();
            return quote.Id;
        });

        await client.PostFormAsync($"/yonetim/camlar/teklife-ekle/{ids[freeName]}", token, ("quoteId", quoteId.ToString()));
        Assert.False(await app.WithDbAsync(db => db.QuoteItems.AnyAsync(i => i.QuoteId == quoteId)));

        await client.PostFormAsync($"/yonetim/camlar/teklife-ekle/{ids[name]}", token, ("quoteId", quoteId.ToString()));
        Assert.Equal(2000m, await app.WithDbAsync(db => db.Quotes.Where(q => q.Id == quoteId).Select(q => q.GrandTotal).SingleAsync()));
    }
}

[Collection("postgres")]
public sealed class CategoryPageTests(PostgresFixture postgres)
{
    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync(DrawingLists.Url));
    }

    [Theory]
    [InlineData("aluminum")]
    [InlineData("shutter")]
    [InlineData("railing")]
    public async Task NewList_PreselectsCategoryFromTheTab(string category)
    {
        var (client, _) = await AdminAsync(postgres.Shared);
        Assert.Contains($"{DrawingLists.Url}?tur={category}", await client.GetStringAsync($"/yonetim/cizim?tur={category}"));
        Assert.Matches($"<option[^>]*value=\"{category}\"[^>]*selected|<option[^>]*selected[^>]*value=\"{category}\"", await client.GetStringAsync($"{DrawingLists.Url}?tur={category}"));
    }

    [Theory]
    [InlineData("aluminum", true)]
    [InlineData("pvc", true)]
    [InlineData("shutter", false)]
    [InlineData("railing", false)]
    [InlineData("balcony", false)]
    public async Task EachCategory_IsEditedInTheListEditor(string category, bool isWindow)
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = "Tür " + Guid.NewGuid().ToString("N")[..8];
        var row = isWindow ? DrawingLists.Row(name, category: category) : DrawingLists.Product(name, category, "{}");
        await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(row));
        var editor = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/duzenle/{await DrawingLists.ListIdAsync(app, name)}"));
        Assert.Contains("id=\"wd-canvas\"", editor);
        Assert.Contains($"\"category\":\"{category}\"", editor);
        Assert.Contains($"data-for=\"{(isWindow ? "window" : category)}\"", editor);
    }

    [Fact]
    public async Task MixedList_SavesEveryCategory_AndTabsFilterLists()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = "Karışık " + Guid.NewGuid().ToString("N")[..8];

        var saved = await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name + " pencere"), DrawingLists.Product(name + " panjur", "shutter", "{\"drive\":\"manual\"}")));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var shutter = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().SingleAsync(d => d.Name == name + " panjur"));
        Assert.Equal(ProductCategories.Shutter, shutter.Category);
        Assert.Contains("manual", shutter.ParamsJson);

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{shutter.DrawingListId}"));
        Assert.Contains("\"category\":\"shutter\"", page);
        Assert.Contains("\"drive\":\"manual\"", page);
        Assert.Contains("\"category\":\"aluminum\"", page);

        Assert.Contains(name, WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cizim?tur=shutter")));
        Assert.Contains(name, WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cizim?tur=aluminum")));
        Assert.DoesNotContain(name, WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cizim?tur=railing")));
    }
}

public sealed class LengthUnitTests
{
    [Theory]
    [InlineData(1500, "1500")]
    [InlineData(1234.5, "1234,5")]
    [InlineData(12345, "12345")]
    public void Format_WritesMillimetres(decimal mm, string expected)
    {
        var units = new KarakusAluminyum.Web.Services.LengthUnits();
        Assert.Equal(expected, units.Format(mm));
        Assert.Equal("mm", units.Code);
        Assert.Equal($"{expected} mm", units.WithLabel(mm));
    }
}

[Collection("postgres")]
public sealed class LengthUnitPageTests(PostgresFixture postgres)
{
    private async Task<(AppFactory App, HttpClient Client, int DesignId)> SetupAsync()
    {
        var app = postgres.Shared;
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        var id = await app.WithDbAsync(async db =>
        {
            var design = new WindowDesign { DrawingList = new DrawingList { Name = "Birim" }, Name = "Birim " + Guid.NewGuid().ToString("N")[..8], WidthMm = 1500, HeightMm = 1400, LayoutJson = "{\"opening\":\"fixed\"}" };
            db.WindowDesigns.Add(design);
            await db.SaveChangesAsync();
            return design.DrawingListId;
        });
        return (app, client, id);
    }

    private static async Task<string> GetWithUnitAsync(HttpClient client, string url, string unit)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cookie", $"length_unit={unit}");
        return WebUtility.HtmlDecode(await (await client.SendAsync(request)).Content.ReadAsStringAsync());
    }

    // Tüm ölçüler mm yazılır; eski birim çerezi (cm, m) yok sayılır.
    [Theory]
    [InlineData(null)]
    [InlineData("cm")]
    [InlineData("m")]
    public async Task Sizes_AreAlwaysMillimetres_EvenWithOldUnitCookie(string? unit)
    {
        var (_, client, id) = await SetupAsync();
        var html = unit is null ? WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/olcu-listesi/{id}")) : await GetWithUnitAsync(client, $"/yonetim/cizim/olcu-listesi/{id}", unit);
        Assert.Contains("G × Y (mm)", html);
        Assert.Contains("1500 × 1400", html);
        Assert.DoesNotContain("id=\"unit-global\"", html);
    }

    [Fact]
    public async Task StoredValues_StayInMillimetres()
    {
        var (app, _, id) = await SetupAsync();
        Assert.Equal(1500, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.DrawingListId == id).Select(d => d.WidthMm).SingleAsync()));
    }

    [Fact]
    public async Task AdminLayout_HasNoUnitSelector_ButMarksSizeFieldsAsMm()
    {
        var (_, client, _) = await SetupAsync();
        var html = await client.GetStringAsync("/yonetim/cizim");
        Assert.DoesNotContain("unit-global", html);
        Assert.Contains("/js/units.js", html); // ölçü alanlarının yanına "mm" yazar
        Assert.Contains("unit-suffix", await client.GetStringAsync("/js/units.js"));
    }
}

[Collection("postgres")]
public sealed class DrawingGuardTests(PostgresFixture postgres)
{
    [Fact]
    public async Task GlassList_CannotBeAddedToNonDraftQuote()
    {
        var app = postgres.Shared;
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        var token = await client.GetTokenAsync("/yonetim/camlar/ekle");
        var (listId, quoteId) = await app.WithDbAsync(async db =>
        {
            var type = new GlassType { Name = "Koruma " + Guid.NewGuid().ToString("N")[..6], PricePerM2 = 1000 };
            var customer = new Customer { Name = "Koruma " + Guid.NewGuid().ToString("N")[..6] };
            var list = new GlassList { Name = "Koruma listesi", Items = { new GlassListItem { GlassType = type, WidthMm = 1000, HeightMm = 1000 } } };
            db.GlassLists.Add(list);
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            var quote = new Quote { QuoteNumber = "K-" + Guid.NewGuid().ToString("N")[..10], Title = "Gönderilmiş", CustomerId = customer.Id, Status = QuoteStatus.Sent };
            db.Quotes.Add(quote);
            await db.SaveChangesAsync();
            return (list.Id, quote.Id);
        });

        await client.PostFormAsync($"/yonetim/camlar/teklife-ekle/{listId}", token, ("quoteId", quoteId.ToString()));
        Assert.False(await app.WithDbAsync(db => db.QuoteItems.AnyAsync(i => i.QuoteId == quoteId)));
    }

    // Gönderilen alanlar diğer türe göre de geçerlidir: kayıt reddedildiği için değil, tür korunduğu için geçer.
    [Fact]
    public async Task EditingDesign_CannotChangeItsCategory()
    {
        var app = postgres.Shared;
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        var token = await client.GetTokenAsync(DrawingLists.Url);
        var id = await app.WithDbAsync(async db =>
        {
            var design = new WindowDesign { DrawingList = new DrawingList { Name = "Tür" }, Name = "Tür " + Guid.NewGuid().ToString("N")[..6], WidthMm = 1000, HeightMm = 1000, LayoutJson = "{\"opening\":\"fixed\"}" };
            db.WindowDesigns.Add(design);
            await db.SaveChangesAsync();
            return design.Id;
        });

        var name = "Değişti " + Guid.NewGuid().ToString("N")[..6];
        var listId = await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.DrawingListId).SingleAsync());
        var rows = JsonSerializer.Serialize(new[] { new { id, category = "shutter", name, widthMm = 1000, heightMm = 1000, quantity = 1, shape = "rect", layoutJson = "{\"opening\":\"fixed\"}", paramsJson = "{\"drive\":\"manual\"}" } });
        await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", "Tür", rows);
        var row = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().SingleAsync(d => d.Id == id));
        Assert.Equal(name, row.Name);
        Assert.Equal(ProductCategories.Aluminum, row.Category);
    }
}

[Collection("postgres")]
public sealed class ProductionDetailsTests(PostgresFixture postgres)
{
    private const string Layout = DrawingLists.Layout;

    private static string Name() => "Üretim " + Guid.NewGuid().ToString("N")[..8];

    private async Task<(AppFactory App, HttpClient Client, string Token)> OpenAsync(string database)
    {
        var app = postgres.CreateApp(database);
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (app, client, await client.GetTokenAsync(DrawingLists.Url));
    }

    private static Task<int> SystemAsync(AppFactory app, string category = "aluminum") => app.WithDbAsync(async db =>
    {
        var system = new ProfileSystem { Name = Name(), Category = category, FramePricePerM = 100, SashPricePerM = 100, MullionPricePerM = 100, BeadPricePerM = 10, HardwareTiltPrice = 500, MarginPercent = 10 };
        db.ProfileSystems.Add(system);
        await db.SaveChangesAsync();
        return system.Id;
    });

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, string token, string name, int? system)
        => DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name, system: system)));

    // Pozun listesini kaydeder; sistem 0 gönderilince poz sistemsiz kalır (editördeki "Seçilmedi").
    private static async Task<HttpResponseMessage> SaveDrawingAsync(AppFactory app, HttpClient client, string token, int id, string name, int? system)
    {
        var listId = await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.DrawingListId).SingleAsync());
        return await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, DrawingLists.Rows(DrawingLists.Row(name, system: system ?? 0, id: id)));
    }

    private static Task<int> IdAsync(AppFactory app, string name)
        => app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == name).Select(d => d.Id).SingleAsync());

    [Fact]
    public async Task ProductionPages_AreAlwaysOpen_AndTheSettingIsGone()
    {
        var (app, client, token) = await OpenAsync("prod_open");
        await using var _ = app;
        Assert.Contains("Doğrama sistemi fiyatları", WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim"))); // fiyatlı sistem yokken eksik görünür
        var system = await SystemAsync(app);
        var name = Name();
        await SaveAsync(client, token, name, system);
        var id = await IdAsync(app, name);
        var listId = await DrawingLists.ListIdAsync(app, name);

        foreach (var page in new[] { "/yonetim/cizim/sistemler", $"/yonetim/cizim/optimizasyon?ids={id}" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(page)).StatusCode);
        var list = await client.GetStringAsync($"/yonetim/cizim/detay/{listId}");
        Assert.DoesNotContain("/yonetim/cizim/imalat/", list); // tek poz föyü yoktur
        Assert.Contains($"/yonetim/cizim/optimizasyon?ids={id}", list);
        Assert.Contains("/yonetim/cizim/sistemler", await client.GetStringAsync("/yonetim/cizim"));
        var designer = await client.GetStringAsync($"/yonetim/cizim/duzenle/{listId}");
        Assert.Contains("/yonetim/cizim/hesapla", await client.GetStringAsync("/js/drawing-list.js"));
        Assert.Contains("id=\"pz-system\"", designer);
        Assert.DoesNotContain("ProductionDetailsEnabled", await client.GetStringAsync("/yonetim/ayarlar"));
    }

    [Fact]
    public async Task ListDetails_OffersThreePrintOptions_AndTotalsMaterials()
    {
        var (app, client, token) = await OpenAsync("prod_materials");
        await using var _ = app;
        var system = await SystemAsync(app);
        var list = Name();
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(
            DrawingLists.Row("Salon", width: 1000, height: 1000, quantity: 2, system: system),
            DrawingLists.Row("Mutfak", width: 1000, height: 1000, quantity: 3, system: system)));
        var designs = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.ProfileSystem).Where(d => d.DrawingList!.Name == list).OrderBy(d => d.SortOrder).ToListAsync());
        var expected = DrawingMaterials.Build(designs);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{designs[0].DrawingListId}"));

        foreach (var text in new[] { "data-print-parts=\"drawings\"", "data-print-parts=\"materials\"", "data-print-parts=\"cutplan\"", "data-print-parts=\"drawings materials cutplan\"", "data-print-parts=\"costs\"", ">Çizimler<", ">Malzemeler<", ">Kesim planı<", ">Çizimler ve malzemeler<", ">Maliyet<", "profil ihtiyacı", "kesim planı" })
            Assert.Contains(text, html);
        var plans = Assert.Single(expected.Systems).Plans;
        Assert.Contains($"<strong>{plans.Sum(p => p.Bars.Count)}</strong>", html);

        // İki çizim aynı ölçüde: cam tek satırda toplanır, adetler çarpılır.
        var single = DrawingCalculation.Calculate(designs[0], designs[0].ProfileSystem!)!;
        var glass = Assert.Single(expected.Glass);
        Assert.Equal(single.Glass.Sum(g => g.Count) * 5, glass.Count);
        Assert.Equal(single.Glass.Sum(g => g.AreaM2) * 5, glass.AreaM2);
        Assert.Equal(single.Hardware.Sum(h => h.Count) * 5, expected.Hardware.Sum(h => h.Count));
        var pieces = single.Cuts.Sum(c => c.Count) * 5;
        Assert.Equal(pieces, plans.Sum(p => p.Bars.Sum(b => b.Pieces.Count)));

        // Maliyet adetlerle çarpılır; camlar dahil değildir.
        Assert.Equal(single.UnitPrice * 5, expected.Cost.Price);
        Assert.Equal(single.ProfileCost * 5, expected.Cost.Profile);
        Assert.Contains("Maliyet (camlar hariç)", html);
        Assert.Contains(expected.Cost.Price.ToString("N2", KarakusAluminyum.Web.Services.Documents.TurkishNumbers.Culture) + " ₺", html);
    }

    [Fact]
    public async Task CutPlan_GroupsBarsCutTheSameWay()
    {
        var (app, client, token) = await OpenAsync("prod_cut_groups");
        await using var _ = app;
        var system = await SystemAsync(app);
        var list = Name();
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(DrawingLists.Row("Salon", width: 1000, height: 1000, quantity: 6, system: system)));
        var designs = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.ProfileSystem).Where(d => d.DrawingList!.Name == list).ToListAsync());
        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{designs[0].DrawingListId}"));

        foreach (var plan in DrawingMaterials.Build(designs).Systems.Single().Plans)
        {
            var lengths = (CutBar bar) => string.Join("|", bar.Pieces.Select(p => p.LengthMm));
            var same = plan.Bars.TakeWhile(b => lengths(b) == lengths(plan.Bars[0])).Count();
            Assert.Contains(same == 1 ? "Boy 1: fire" : $"Boy 1–{same} ({same} boy): her boyda fire", html);
            if (same > 1) Assert.DoesNotContain("Boy 2: fire", html);
        }
    }

    [Fact]
    public async Task LegacyDrawings_GetFirstActiveSystemOnce()
    {
        const string database = "legacy_systems";
        int fits, breaks;
        await using (var first = postgres.CreateApp(database))
        {
            first.NewClient();
            (fits, breaks) = await first.WithDbAsync(async db =>
            {
                var list = new DrawingList { Name = Name(), Items =
                {
                    new WindowDesign { Name = "Eski poz", WidthMm = 1000, HeightMm = 1000, LayoutJson = Layout },
                    new WindowDesign { Name = "Kurala uymayan", WidthMm = 9000, HeightMm = 1000, LayoutJson = Layout } // boy profilinden uzun
                } };
                db.DrawingLists.Add(list);
                await db.SiteSettingRecords.Where(x => x.Key == LegacyDrawingSystems.MarkerKey).ExecuteDeleteAsync(); // eski kurulum: işaret yok
                await db.SaveChangesAsync();
                return (list.Items[0].Id, list.Items[1].Id);
            });
        }

        int? SystemOf(AppDbContext db, int id) => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.ProfileSystemId).Single();
        await using (var second = postgres.CreateApp(database, schemaMode: "existing"))
        {
            second.NewClient();
            var expected = await second.WithDbAsync(db => db.ProfileSystems.Where(x => x.IsActive && x.Category == "aluminum").OrderBy(x => x.Name).Select(x => x.Id).FirstAsync());
            Assert.Equal(expected, await second.WithDbAsync(db => Task.FromResult(SystemOf(db, fits))));
            Assert.Null(await second.WithDbAsync(db => Task.FromResult(SystemOf(db, breaks))));
            // Sonradan bilerek "Seçilmedi" bırakılan çizim sonraki açılışta değişmez.
            await second.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == fits).ExecuteUpdateAsync(x => x.SetProperty(d => d.ProfileSystemId, (int?)null)));
        }

        await using var third = postgres.CreateApp(database, schemaMode: "existing");
        third.NewClient();
        Assert.Null(await third.WithDbAsync(db => Task.FromResult(SystemOf(db, fits))));
    }

    [Fact]
    public async Task Materials_ReportDrawingsTheyCannotCount()
    {
        var (app, client, _) = await OpenAsync("prod_material_gaps");
        await using var __ = app;
        var name = Name();
        var system = await SystemAsync(app);
        var listId = await app.WithDbAsync(async db =>
        {
            var list = new DrawingList { Name = name, Items =
            {
                new WindowDesign { Name = "Sistemsiz poz", WidthMm = 1000, HeightMm = 1000, LayoutJson = Layout },
                new WindowDesign { Name = "Uzun poz", ProfileSystemId = system, WidthMm = 9000, HeightMm = 1000, LayoutJson = Layout } // boy profilinden uzun
            } };
            db.DrawingLists.Add(list);
            await db.SaveChangesAsync();
            return list.Id;
        });

        var response = await client.GetAsync($"/yonetim/cizim/detay/{listId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("Bu çizimler malzeme hesabına dahil değildir: Sistemsiz poz", html);
        Assert.Contains("Hesaplanamayan çizimler", html);
        Assert.Contains("boy profilinden uzun", html);
    }

    [Fact]
    public async Task OldManufacturingLink_OpensTheList_WithCutsAndPrice()
    {
        var (app, client, token) = await OpenAsync("prod_sheet");
        await using var _ = app;
        var system = await SystemAsync(app);
        var name = Name();

        Assert.Equal(HttpStatusCode.Redirect, (await SaveAsync(client, token, name, system)).StatusCode);
        var id = await IdAsync(app, name);
        // Tek poz föyü yoktur: eski bağlantı pozun listesini açar, kesim listesi toplu optimizasyondadır.
        var old = await client.GetAsync($"/yonetim/cizim/imalat/{id}");
        Assert.Equal(HttpStatusCode.Redirect, old.StatusCode);
        Assert.Equal($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, name)}", old.Headers.Location!.ToString());
        Assert.Contains("Kasa", WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/optimizasyon?ids={id}")));

        var design = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Include(d => d.ProfileSystem).SingleAsync(d => d.Id == id));
        var price = DrawingCalculation.Calculate(design, design.ProfileSystem!)!.UnitPrice;
        Assert.True(price > 0);
        // Fiyat artık çizim sayfasında değil, listeden hazırlanan teklifte marjla hesaplanır.
        var listId = await DrawingLists.ListIdAsync(app, name);
        Assert.Contains($"/yonetim/crm/teklifler/ekle?liste={listId}", await client.GetStringAsync($"/yonetim/cizim/detay/{listId}"));
    }

    [Fact]
    public async Task DesignWithoutSystem_IsSaved_WithoutMaterials()
    {
        var (app, client, token) = await OpenAsync("prod_nosystem");
        await using var _ = app;
        var name = Name();
        await SaveAsync(client, token, name, null);
        var id = await IdAsync(app, name);
        Assert.Equal(HttpStatusCode.Redirect, (await SaveDrawingAsync(app, client, token, id, name, null)).StatusCode);
        Assert.Null(await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.ProfileSystemId).SingleAsync()));

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, name)}"));
        Assert.DoesNotContain("/yonetim/cizim/optimizasyon", page);
        Assert.Contains("Seri seçilmemiş pozlar", page);
        Assert.DoesNotContain("/yonetim/camlar/cizim-listesinden/", page); // seri yoksa cam ölçüsü de yoktur
    }

    [Fact]
    public async Task SystemRules_ApplyOnlyWhileEnabled_AndSelectionSurvivesOffEdits()
    {
        var (app, client, token) = await OpenAsync("prod_rules");
        await using var _ = app;
        var aluminum = await SystemAsync(app);
        var shutter = await SystemAsync(app, "shutter");

        var wrong = Name();
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(client, token, wrong, shutter)).StatusCode); // başka türün sistemi
        Assert.False(await app.WithDbAsync(db => db.WindowDesigns.AnyAsync(d => d.Name == wrong)));

        var name = Name();
        await SaveAsync(client, token, name, aluminum);
        var id = await IdAsync(app, name);
        var listId = await DrawingLists.ListIdAsync(app, name);

        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, DrawingLists.Rows(DrawingLists.Row(name, id: id)))).StatusCode);
        Assert.Equal(aluminum, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.ProfileSystemId).SingleAsync()));
    }

    [Fact]
    public async Task Calculate_RequiresAntiforgery()
    {
        var (app, client, token) = await OpenAsync("prod_calc");
        await using var _ = app;
        var system = await SystemAsync(app);
        var body = JsonSerializer.Serialize(new { category = "aluminum", profileSystemId = system, widthMm = 1000, heightMm = 1000, shape = "rect", shapeParamMm = 0, quantity = 1, layoutJson = Layout, name = "x" });
        HttpRequestMessage Request()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/yonetim/cizim/hesapla") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add("RequestVerificationToken", token);
            return request;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/yonetim/cizim/hesapla", new StringContent(body, Encoding.UTF8, "application/json"))).StatusCode);
        var response = await client.SendAsync(Request());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("unitPrice").GetDecimal() > 0);
        Assert.NotEqual(0, json.RootElement.GetProperty("cuts").GetArrayLength());
    }

    [Fact]
    public async Task Optimization_CombinesSelected_AndSkipsDesignsWithoutSystem()
    {
        var (app, client, token) = await OpenAsync("prod_opt");
        await using var _ = app;
        var system = await SystemAsync(app);
        string[] names = [Name(), Name()];
        foreach (var name in names) await SaveAsync(client, token, name, system);
        var without = Name();
        await SaveAsync(client, token, without, null);
        await SaveDrawingAsync(app, client, token, await IdAsync(app, without), without, null);
        var ids = await app.WithDbAsync(db => db.WindowDesigns.Where(d => names.Contains(d.Name) || d.Name == without).Select(d => d.Id).ToListAsync());

        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/cizim/optimizasyon?" + string.Join("&", ids.Select(i => $"ids={i}"))));
        Assert.Contains(names[0], html);
        Assert.Contains(names[1], html);
        Assert.Contains("verim", html);
        Assert.DoesNotContain(without, html);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/yonetim/cizim/optimizasyon")).StatusCode);
    }

    [Fact]
    public async Task GlassPlates_ShowInList_AndSheetValuesAreEditable()
    {
        var (app, client, token) = await OpenAsync("prod_glass");
        await using var _ = app;
        var (typeId, listId) = await app.WithDbAsync(async db =>
        {
            var type = new GlassType { Name = "Plakalı", SheetWidthMm = 3000, SheetHeightMm = 2000, CutGapMm = 3 };
            var list = new GlassList { Name = "Liste", Items = { new GlassListItem { GlassType = type, WidthMm = 500, HeightMm = 500, Quantity = 2 }, new GlassListItem { GlassType = type, WidthMm = 600, HeightMm = 500 } } };
            db.GlassLists.Add(list);
            await db.SaveChangesAsync();
            return (type.Id, list.Id);
        });

        // Regresyon: aynı cam tipindeki satırlar tek planda birleşmeli.
        var html = await client.GetStringAsync($"/yonetim/camlar/detay/{listId}");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "class=\"gl-plate\""));
        Assert.Contains("name=\"SheetWidthMm\"", await client.GetStringAsync($"/yonetim/camlar/tipler/duzenle/{typeId}"));
        await client.PostFormAsync($"/yonetim/camlar/tipler/duzenle/{typeId}", token, ("Name", "Plakalı"), ("SheetWidthMm", "2800"), ("SheetHeightMm", "2000"), ("CutGapMm", "3"), ("IsActive", "true"));
        Assert.Equal(2800m, await app.WithDbAsync(db => db.GlassTypes.Where(g => g.Id == typeId).Select(g => g.SheetWidthMm).SingleAsync()));
    }

    [Fact]
    public async Task DesignGlass_IsTransferredAsSizes()
    {
        var (app, client, token) = await OpenAsync("prod_transfer");
        await using var _ = app;
        var name = Name();
        var designId = await app.WithDbAsync(async db =>
        {
            var system = new ProfileSystem { Name = name, FrameWidthMm = 70, GlassClearanceMm = 5, FramePricePerM = 100 };
            db.GlassTypes.Add(new GlassType { Name = "Aktarım camı" });
            var design = new WindowDesign { DrawingList = new DrawingList { Name = name }, Name = name, ProfileSystem = system, WidthMm = 1000, HeightMm = 1000, Quantity = 3, LayoutJson = "{\"opening\":\"fixed\"}" };
            db.WindowDesigns.Add(design);
            await db.SaveChangesAsync();
            return design.Id;
        });

        var listId = await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == designId).Select(d => d.DrawingListId).SingleAsync());
        Assert.Contains($"/yonetim/camlar/cizim-listesinden/{listId}", await client.GetStringAsync($"/yonetim/cizim/detay/{listId}"));

        await client.PostFormAsync($"/yonetim/camlar/cizim-listesinden/{listId}", token);
        var item = await app.WithDbAsync(db => db.GlassListItems.AsNoTracking().SingleAsync(i => i.GlassList!.Name == name + " camları"));
        Assert.Equal((850m, 850m, 3, "Poz 1"), (item.WidthMm, item.HeightMm, item.Quantity, item.Position));
    }
}

[Collection("postgres")]
public sealed class DrawingListTests(PostgresFixture postgres)
{
    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync(DrawingLists.Url));
    }

    private static string Tag() => "T" + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task AllRows_AreSaved_WithSharedCustomerColorOrderAndAutomaticNames()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var tag = Tag();
        var customer = await app.WithDbAsync(async db =>
        {
            var row = new Customer { Name = "Liste " + tag };
            db.Customers.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });
        var split = "{\"split\":\"v\",\"sizes\":[900,900],\"children\":[{},{}]}";
        var rows = DrawingLists.Rows(DrawingLists.Row(tag + " salon", 1800, 1400, 2, split), DrawingLists.Row("Poz 1"),
            DrawingLists.Product(tag + " panjur", "shutter", "{\"drive\":\"manual\"}"),
            DrawingLists.Product("", "balcony", "{\"openType\":\"folding\",\"panelCount\":4}", 3000, 2200));

        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostAsync(client, token, tag, rows, ("CustomerId", customer.ToString()))).StatusCode);

        var list = await app.WithDbAsync(db => db.DrawingLists.AsNoTracking().Include(l => l.Items).SingleAsync(l => l.Name == tag));
        Assert.Equal(customer, list.CustomerId);
        var saved = list.Items.OrderBy(d => d.SortOrder).ToList();
        Assert.Equal(new[] { 0, 1, 2, 3 }, saved.Select(d => d.SortOrder));
        Assert.All(saved, d => Assert.Equal("#3a4046", d.ColorHex));
        Assert.All(saved, d => Assert.Equal(customer, d.CustomerId));
        Assert.All(saved, d => Assert.Null(d.ProfileSystemId)); // seri kendiliğinden seçilmez
        Assert.Equal((1800, 2), (saved[0].WidthMm, saved[0].Quantity));
        Assert.Contains("\"split\":\"v\"", saved[0].LayoutJson);
        Assert.Contains("manual", saved[2].ParamsJson);
        Assert.Equal("Poz 2", saved[3].Name); // "Poz 1" kullanıldığı için atlanır
    }

    [Fact]
    public async Task OneBadRow_SavesNothing_NamesTheRow_AndKeepsTheInput()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var list = Tag();
        var good = Tag();
        var rows = DrawingLists.Rows(DrawingLists.Row(good), DrawingLists.Row(Tag(), width: 50), DrawingLists.Row(Tag(), category: "masa"),
            DrawingLists.Row(Tag(), layout: "{\"split\":\"v\",\"sizes\":[100,100],\"children\":[{},{}]}"), DrawingLists.Row(Tag(), quantity: 0));

        var response = await DrawingLists.PostAsync(client, token, list, rows);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        foreach (var row in new[] { "Poz 2:", "Poz 3:", "Poz 4:", "Poz 5:" }) Assert.Contains(row, html);
        Assert.DoesNotContain("Poz 1:", html);
        Assert.Contains(good, html);
        Assert.False(await app.WithDbAsync(db => db.DrawingLists.AnyAsync(l => l.Name == list)));
        Assert.False(await app.WithDbAsync(db => db.WindowDesigns.AnyAsync(d => d.Name == good)));
    }

    [Fact]
    public async Task BrokenEmptyOrTooManyRows_AndUnknownCustomer_AreRejected()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var many = DrawingLists.Rows(Enumerable.Range(0, 201).Select(_ => DrawingLists.Row(null)).ToArray());
        foreach (var rows in new[] { "{bozuk", "[]", many })
        {
            var name = Tag();
            Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostAsync(client, token, name, rows)).StatusCode);
            Assert.False(await app.WithDbAsync(db => db.DrawingLists.AnyAsync(l => l.Name == name)));
        }

        var unknown = Tag();
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostAsync(client, token, unknown, DrawingLists.Rows(DrawingLists.Row(null)), ("CustomerId", "999999"))).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.DrawingLists.AnyAsync(l => l.Name == unknown)));
    }

    [Fact]
    public async Task EditingList_UpdatesKeepsAddsAndRemovesRows()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var list = Tag();
        string[] names = [Tag(), Tag(), Tag()];
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(names.Select(n => DrawingLists.Row(n)).ToArray()));
        var listId = await DrawingLists.ListIdAsync(app, list);
        var keep = await DrawingLists.DesignIdAsync(app, names[0]);
        var drop = await DrawingLists.DesignIdAsync(app, names[1]);
        var moved = await DrawingLists.DesignIdAsync(app, names[2]);

        // Editör satırların kayıtlı kimliklerini ve ölçülerini sayfaya koyar.
        var editor = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/duzenle/{listId}"));
        Assert.Contains($"\"id\":{keep}", editor);

        var added = Tag();
        var response = await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", list + " yeni", DrawingLists.Rows(
            DrawingLists.Row(names[2], id: moved), DrawingLists.Row(names[0], 1200, id: keep), DrawingLists.Row(added)));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var rows = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().Where(d => d.DrawingListId == listId).OrderBy(d => d.SortOrder).ToListAsync());
        Assert.Equal(new[] { names[2], names[0], added }, rows.Select(d => d.Name));
        Assert.Equal(moved, rows[0].Id);
        Assert.Equal((keep, 1200), (rows[1].Id, rows[1].WidthMm));
        Assert.False(await app.WithDbAsync(db => db.WindowDesigns.AnyAsync(d => d.Id == drop)));
        Assert.Equal(list + " yeni", await app.WithDbAsync(db => db.DrawingLists.Where(l => l.Id == listId).Select(l => l.Name).SingleAsync()));
    }

    [Fact]
    public async Task EditingList_KeepsCategoryShapeAndEditorDetailsOfSavedRows()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        var (listId, id) = await app.WithDbAsync(async db =>
        {
            var design = new WindowDesign { DrawingList = new DrawingList { Name = name }, Name = name, WidthMm = 1500, HeightMm = 1400, Shape = "arch", ShapeParamMm = 400, ColorHex = "#111111", LayoutJson = "{\"opening\":\"tiltLeft\"}" };
            db.WindowDesigns.Add(design);
            await db.SaveChangesAsync();
            return (design.DrawingListId, design.Id);
        });

        // Şekil gönderilmezse (toplu ekleme, eski istemci) kayıtlı şekil korunur, kemer kuralı yine uygulanır.
        var rows = JsonSerializer.Serialize(new[] { new { id, category = "shutter", name, widthMm = 1500, heightMm = 1400, quantity = 3, layoutJson = "{\"opening\":\"tiltLeft\"}", paramsJson = "{\"drive\":\"manual\"}" } });
        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, rows)).StatusCode);
        var row = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().SingleAsync(d => d.Id == id));
        Assert.Equal((ProductCategories.Aluminum, "arch", 400, 3, "#3a4046".Length), (row.Category, row.Shape, row.ShapeParamMm, row.Quantity, row.ColorHex.Length));
        Assert.Contains("tiltLeft", row.LayoutJson);
        Assert.Equal("{}", row.ParamsJson); // pencere satırına ürün seçimi yazılmaz
        Assert.Null(row.ProfileSystemId); // kemerde açılım imalat kuralına uymaz: eski çizim kaydedilir, sistemsiz kalır

        var narrow = JsonSerializer.Serialize(new[] { new { id, name, widthMm = 700, heightMm = 1400, quantity = 3, layoutJson = "{\"opening\":\"fixed\"}" } });
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, narrow)).StatusCode);
        Assert.Equal(1500, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.WidthMm).SingleAsync()));
    }

    // Editör pozun şeklini, camını ve notunu listeyle birlikte kaydeder; poz listesi bunları çizimin altında yazar.
    [Fact]
    public async Task EditingList_SavesShapeGlassAndNotes_AndShowsThemUnderTheDrawing()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(null)));
        var listId = await DrawingLists.ListIdAsync(app, name);
        var id = await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.DrawingListId == listId).Select(d => d.Id).SingleAsync());

        var rows = JsonSerializer.Serialize(new[] { new { id, category = "aluminum", name = "", widthMm = 1500, heightMm = 1400, quantity = 4, shape = "arch", shapeParamMm = 300, colorHex = "#3a4046",
            layoutJson = "{\"opening\":\"fixed\"}", glassSpec = " 4+16+4 Low-E ", notes = "Montajda dikkat", profileSystemId = 0 } });
        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, rows)).StatusCode);
        var row = await app.WithDbAsync(db => db.WindowDesigns.AsNoTracking().SingleAsync(d => d.Id == id));
        Assert.Equal(("arch", 300, "4+16+4 Low-E", "Montajda dikkat"), (row.Shape, row.ShapeParamMm, row.GlassSpec, row.Notes));
        Assert.Null(row.ProfileSystemId);

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{listId}"));
        Assert.Contains("Poz : 1 / Ad : 4 - Sabit", html);
        Assert.Contains("<div>4+16+4 Low-E cam</div>", html);
        Assert.Contains("<div>Antrasit</div>", html);
        Assert.Contains("<div>Montajda dikkat</div>", html);
        Assert.Contains("\"glass\":\"4\\u002B16\\u002B4 Low-E\"", html); // JSON '+' işaretini kaçışlı yazar

        var tooLong = JsonSerializer.Serialize(new[] { new { id, category = "aluminum", name = "", widthMm = 1500, heightMm = 1400, quantity = 4, layoutJson = "{\"opening\":\"fixed\"}", glassSpec = new string('x', 61) } });
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, tooLong)).StatusCode);
    }

    [Fact]
    public async Task RowOfAnotherList_IsRejected()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        string[] lists = [Tag(), Tag()];
        foreach (var list in lists) await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(DrawingLists.Row(list)));
        var stolen = await DrawingLists.DesignIdAsync(app, lists[1]);

        var response = await DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{await DrawingLists.ListIdAsync(app, lists[0])}", lists[0], DrawingLists.Rows(DrawingLists.Row("Çalındı", 1200, id: stolen)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((lists[1], 1000), await app.WithDbAsync(async db =>
        {
            var row = await db.WindowDesigns.AsNoTracking().SingleAsync(d => d.Id == stolen);
            return (row.Name, row.WidthMm);
        }));
    }

    [Fact]
    public async Task NewRowsGetNoSeries_AndAChosenSeriesAppliesItsRules()
    {
        await using var app = postgres.CreateApp("list_production");
        var (client, token) = await AdminAsync(app);
        var system = await app.WithDbAsync(db => db.ProfileSystems.Where(p => p.IsActive && p.Category == "aluminum").OrderBy(p => p.Name).Select(p => p.Id).FirstAsync());

        var tag = Tag();
        await DrawingLists.PostAsync(client, token, tag, DrawingLists.Rows(DrawingLists.Row(tag)));
        Assert.Null(await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == tag).Select(d => d.ProfileSystemId).SingleAsync()));

        await app.WithDbAsync(async db =>
        {
            (await db.ProfileSystems.SingleAsync(p => p.Id == system)).FrameWidthMm = 200;
            return await db.SaveChangesAsync();
        });
        var bad = Tag(); // şekil geçerli, kasa payından küçük açıklığı imalat kuralı reddeder
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostAsync(client, token, bad, DrawingLists.Rows(DrawingLists.Row(bad, 300, 300, system: system)))).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.WindowDesigns.AnyAsync(d => d.Name == bad)));
    }
}

[Collection("postgres")]
public sealed class BrandTests(PostgresFixture postgres)
{
    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync("/yonetim/markalar/ekle"));
    }

    private static string Tag() => "M" + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task Seed_CoversEveryCategory_AndAddsMissingBrandsOnceToOldDatabases()
    {
        await using (var first = postgres.CreateApp("brand_seed"))
        {
            first.NewClient();
            var brands = await first.WithDbAsync(db => db.Brands.AsNoTracking().ToListAsync());
            Assert.All(ProductCategories.All, category => Assert.Contains(brands, b => b.Category == category));
            Assert.Equal(brands.Count, brands.Select(b => (b.Name, b.Category)).Distinct().Count());
            foreach (var (name, category) in new[] { ("Linea Rossa", "aluminum"), ("Winer", "pvc"), ("Egepen", "pvc"), ("Winsa", "pvc") })
                Assert.Contains(brands, b => b.Name == name && b.Category == category);

            // Eski kurulum: yalnızca ilk dört marka var, biri düzenlenmiş.
            await first.WithDbAsync(async db =>
            {
                db.Brands.RemoveRange(db.Brands.Where(b => !new[] { "Linea Rossa", "Winer", "Egepen", "Winsa" }.Contains(b.Name)));
                (await db.Brands.SingleAsync(b => b.Name == "Egepen" && b.Category == ProductCategories.Pvc)).LogoPath = "/uploads/images/egepen.png";
                (await db.SiteSettingRecords.SingleAsync(r => r.Key == "BrandsSeeded")).Value = "true";
                return await db.SaveChangesAsync();
            });
        }

        int total;
        await using (var second = postgres.CreateApp("brand_seed"))
        {
            second.NewClient();
            var brands = await second.WithDbAsync(db => db.Brands.AsNoTracking().ToListAsync());
            total = brands.Count;
            Assert.Contains(brands, b => b.Name == "Fıratpen");
            Assert.Equal("/uploads/images/egepen.png", Assert.Single(brands, b => b.Name == "Egepen" && b.Category == ProductCategories.Pvc).LogoPath); // tekrar eklenmez, logo korunur

            await second.WithDbAsync(async db =>
            {
                db.Brands.Remove(await db.Brands.SingleAsync(b => b.Name == "Fıratpen"));
                return await db.SaveChangesAsync();
            });
        }

        await using var third = postgres.CreateApp("brand_seed");
        third.NewClient();
        Assert.Equal(total - 1, await third.WithDbAsync(db => db.Brands.CountAsync())); // silinen marka geri gelmez
    }

    private static Task<int> NewBrandAsync(AppFactory app, string name, string category = "aluminum", string? logo = null, bool active = true) => app.WithDbAsync(async db =>
    {
        var brand = new Brand { Name = name, Category = category, LogoPath = logo, IsActive = active };
        db.Brands.Add(brand);
        await db.SaveChangesAsync();
        return brand.Id;
    });

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string token, string url, string name, string category, string fileName, params (string, string)[] extra)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" }, { new StringContent(name), "Name" }, { new StringContent(category), "Category" }, { new StringContent("true"), "IsActive" },
            { new ByteArrayContent(TestImages.Png(40, 30)), "logoFile", fileName }
        };
        foreach (var (key, value) in extra) form.Add(new StringContent(value), key);
        return client.PostAsync(url, form);
    }

    [Fact]
    public async Task Brand_IsSavedWithLogo_AndLogoCanBeReplacedOrRemoved()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();

        Assert.Equal(HttpStatusCode.Redirect, (await UploadAsync(client, token, "/yonetim/markalar/ekle", name, "pvc", "logo.png")).StatusCode);
        var brand = await app.WithDbAsync(db => db.Brands.AsNoTracking().SingleAsync(b => b.Name == name));
        Assert.Equal(ProductCategories.Pvc, brand.Category);
        Assert.StartsWith("/uploads/images/", brand.LogoPath);
        Assert.Contains(brand.LogoPath!, await client.GetStringAsync("/yonetim/markalar"));

        await client.PostFormAsync($"/yonetim/markalar/duzenle/{brand.Id}", token, ("Name", name), ("Category", "pvc"), ("IsActive", "true"));
        Assert.Equal(brand.LogoPath, await app.WithDbAsync(db => db.Brands.Where(b => b.Id == brand.Id).Select(b => b.LogoPath).SingleAsync())); // dosya seçilmezse korunur

        await client.PostFormAsync($"/yonetim/markalar/duzenle/{brand.Id}", token, ("Name", name), ("Category", "pvc"), ("IsActive", "true"), ("removeLogo", "true"));
        Assert.Null(await app.WithDbAsync(db => db.Brands.Where(b => b.Id == brand.Id).Select(b => b.LogoPath).SingleAsync()));
    }

    [Theory]
    [InlineData("logo.svg")]
    [InlineData("logo.exe")]
    public async Task UnsafeLogoFile_IsRejected(string fileName)
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(client, token, "/yonetim/markalar/ekle", name, "pvc", fileName)).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.Brands.AnyAsync(b => b.Name == name)));
    }

    [Fact]
    public async Task UsedBrand_CannotBeDeletedOrMoved_UnusedCan()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        var used = await NewBrandAsync(app, name);
        var free = await NewBrandAsync(app, Tag());
        var row = Tag();
        await DrawingLists.PostAsync(client, token, row, DrawingLists.Rows(DrawingLists.Row(row, brand: used)));

        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/yonetim/markalar/sil/{used}", token)).StatusCode);
        Assert.True(await app.WithDbAsync(db => db.Brands.AnyAsync(b => b.Id == used)));
        Assert.Equal(HttpStatusCode.OK, (await client.PostFormAsync($"/yonetim/markalar/duzenle/{used}", token, ("Name", name), ("Category", "pvc"))).StatusCode);
        Assert.Equal(ProductCategories.Aluminum, await app.WithDbAsync(db => db.Brands.Where(b => b.Id == used).Select(b => b.Category).SingleAsync()));

        await client.PostFormAsync($"/yonetim/markalar/sil/{free}", token);
        Assert.False(await app.WithDbAsync(db => db.Brands.AnyAsync(b => b.Id == free)));
    }

    [Fact]
    public async Task BrandOfAnotherCategory_IsRejected_InListAndEditor()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var pvc = await NewBrandAsync(app, Tag(), "pvc");
        var aluminum = await NewBrandAsync(app, Tag());
        var bad = Tag();
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostAsync(client, token, bad, DrawingLists.Rows(DrawingLists.Row(bad, brand: pvc)))).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.DrawingLists.AnyAsync(l => l.Name == bad)));
        var missing = Tag();
        Assert.Equal(HttpStatusCode.OK, (await DrawingLists.PostAsync(client, token, missing, DrawingLists.Rows(DrawingLists.Row(missing, brand: 999999)))).StatusCode);

        var name = Tag();
        await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name, brand: aluminum)));
        var id = await DrawingLists.DesignIdAsync(app, name);
        var listId = await DrawingLists.ListIdAsync(app, name);
        Task<HttpResponseMessage> Post(int brand) => DrawingLists.PostToAsync(client, token, $"/yonetim/cizim/duzenle/{listId}", name, DrawingLists.Rows(DrawingLists.Row(name, brand: brand, id: id)));
        Assert.Equal(HttpStatusCode.OK, (await Post(pvc)).StatusCode);
        var other = await NewBrandAsync(app, Tag());
        Assert.Equal(HttpStatusCode.Redirect, (await Post(other)).StatusCode);
        Assert.Equal(other, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.BrandId).SingleAsync()));
        Assert.Equal(HttpStatusCode.Redirect, (await Post(aluminum)).StatusCode);
        Assert.Equal(aluminum, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Id == id).Select(d => d.BrandId).SingleAsync()));
    }

    [Fact]
    public async Task Brands_ArePrintedOnlyTopRight_NeverAbovePozlar()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        const string logo = "/uploads/images/test-logo.png";
        var withLogo = await NewBrandAsync(app, Tag(), logo: logo);
        var textName = Tag();
        var withoutLogo = await NewBrandAsync(app, textName, "pvc");
        var plain = Tag();
        var list = Tag();
        var first = Tag();
        await DrawingLists.PostAsync(client, token, list, DrawingLists.Rows(DrawingLists.Row(first, brand: withLogo), DrawingLists.Row(Tag(), category: "pvc", brand: withoutLogo), DrawingLists.Row(plain)));
        var listId = await DrawingLists.ListIdAsync(app, list);

        var page = await client.GetStringAsync($"/yonetim/cizim/detay/{listId}");
        Assert.Contains($"<img src=\"{logo}\"", page);
        Assert.Contains(textName, page);
        Assert.DoesNotContain("poz__brand", page); // marka logosu yalnızca sağ üstteki başlıkta
        Assert.Single(page.Split("class=\"poz-sheet__brands\"").Skip(1));
        Assert.Contains(textName, WebUtility.HtmlDecode(page.Split("<figure class=\"poz\">")[2])); // pozun açıklamasında marka yazar

        var editor = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/duzenle/{listId}"));
        Assert.DoesNotContain("wd-brand-mark", editor); // poz çiziminin üstünde marka yok
        Assert.Contains($"\"logo\":\"{logo}\"", editor);

        var design = await DrawingLists.DesignIdAsync(app, first);
        var attachments = await KarakusAluminyum.Web.Services.Documents.DocumentViews.LoadAttachmentsAsync(await Task.FromResult(app.Services.CreateScope().ServiceProvider.GetRequiredService<KarakusAluminyum.Web.Data.AppDbContext>()), new[] { design });
        Assert.Equal(logo, Assert.Single(attachments.Items).Design.Brand!.LogoPath);
    }

    [Fact]
    public async Task InactiveBrand_IsHiddenForNewRows_ButKeptOnItsDrawing()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        var brand = await NewBrandAsync(app, name, active: false);
        Assert.Contains($"\"active\":false", await client.GetStringAsync(DrawingLists.Url));
        var row = Tag();
        await DrawingLists.PostAsync(client, token, row, DrawingLists.Rows(DrawingLists.Row(row, brand: brand)));
        // Pasif marka seçim listesine yalnızca onu kullanan pozda gelir (drawing-list.js: b.active || b.id === r.brandId).
        Assert.Equal(brand, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == row).Select(d => d.BrandId).SingleAsync()));
        Assert.Contains(name, WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, row)}")));
        Assert.Contains("b.active || b.id === r.brandId", await client.GetStringAsync("/js/drawing-list.js"));
    }
}

// Markaya göre seriler: hazır katalog üretici sitelerinden gelir, poz önce marka sonra seri seçer.
[Collection("postgres")]
public sealed class BrandSeriesTests(PostgresFixture postgres)
{
    private static async Task<(HttpClient Client, string Token)> AdminAsync(AppFactory app)
    {
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        return (client, await client.GetTokenAsync(DrawingLists.Url));
    }

    private static string Tag() => "S" + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task Logos_AreSetForKnownBrands_AndOthersShowTheirName()
    {
        var app = postgres.Shared;
        var brands = await app.WithDbAsync(db => db.Brands.AsNoTracking().ToListAsync());
        Assert.Equal("/images/brands/egepen.svg", brands.First(b => b.Name == "Egepen").LogoPath);
        Assert.Equal("/images/brands/firatpen.png", brands.First(b => b.Name == "Fıratpen").LogoPath);
        Assert.Null(brands.First(b => b.Name == "Winsa").LogoPath);
        var root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "wwwroot");
        foreach (var file in BrandLogos.Files.Values) Assert.True(File.Exists(Path.Combine(root, file.TrimStart('/'))), file);

        var (client, _) = await AdminAsync(app);
        var html = await client.GetStringAsync("/yonetim/markalar");
        Assert.Contains("src=\"/images/brands/egepen.svg\"", html);
        Assert.Contains(">Winsa<", WebUtility.HtmlDecode(html)); // logosu yok: adı yazar
    }

    [Fact]
    public async Task Logos_DoNotOverwriteAnUploadedLogo()
    {
        var app = postgres.Shared;
        var name = "Egepen";
        await app.WithDbAsync(async db =>
        {
            await db.SiteSettingRecords.Where(x => x.Key == BrandLogos.MarkerKey).ExecuteDeleteAsync();
            return await db.Brands.Where(x => x.Name == name).ExecuteUpdateAsync(x => x.SetProperty(b => b.LogoPath, "/uploads/images/kendi.png"));
        });
        await app.WithDbAsync(async db => { await BrandLogos.ApplyAsync(db); return 0; });
        Assert.Equal("/uploads/images/kendi.png", await app.WithDbAsync(db => db.Brands.Where(x => x.Name == name).Select(x => x.LogoPath).FirstAsync()));
        await app.WithDbAsync(db => db.Brands.Where(x => x.Name == name).ExecuteUpdateAsync(x => x.SetProperty(b => b.LogoPath, "/images/brands/egepen.svg")));
    }

    [Fact]
    public async Task Catalog_SeedsEachBrandsSeries_FromManufacturerSites()
    {
        var app = postgres.Shared;
        var safir = await app.WithDbAsync(db => db.ProfileSystems.AsNoTracking().Include(p => p.Brand).SingleAsync(p => p.Name == "Safir 76"));
        Assert.Equal(("Winsa", ProductCategories.Pvc), (safir.Brand!.Name, safir.Category));
        Assert.Equal(("76 mm", "5", "2"), (safir.DepthText, safir.ChambersText, safir.GasketsText));
        Assert.StartsWith("https://www.winsa.com.tr/", safir.SourceUrl);
        Assert.Equal(0, safir.FramePricePerM); // fiyat uydurulmaz, kullanıcı girer
        var seeded = await app.WithDbAsync(db => db.ProfileSystems.CountAsync(p => p.BrandId != null));
        Assert.True(seeded >= BrandSeriesCatalog.All.Length);
        // Katalog beş ürün türünü de kapsar; seri, markasıyla aynı ürün türündedir.
        foreach (var category in ProductCategories.All)
            Assert.True(await app.WithDbAsync(db => db.ProfileSystems.AnyAsync(p => p.BrandId != null && p.Category == category && p.Brand!.Category == category)), category);
        var winstor = await app.WithDbAsync(db => db.ProfileSystems.AsNoTracking().SingleAsync(p => p.Name == "Winstor"));
        Assert.Equal(37m, WindowDrawings.ParseSettings(winstor.SettingsJson).LamellaHeightMm);

        var (client, _) = await AdminAsync(app);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/sistemler?marka={safir.BrandId}"));
        Assert.Contains("Winsa serileri", page);
        Assert.Contains("Safir 76", page);
        Assert.DoesNotContain("Legend Art", page); // başka markanın serisi listelenmez
        Assert.Contains($"/yonetim/cizim/sistemler/ekle?marka={safir.BrandId}", WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/markalar")));
    }

    [Fact]
    public async Task ChoosingASeries_SetsItsBrand_AndPrintsBrandWithSeries()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var safir = await app.WithDbAsync(db => db.ProfileSystems.AsNoTracking().SingleAsync(p => p.Name == "Safir 76"));
        var other = await app.WithDbAsync(db => db.Brands.Where(b => b.Name == "Egepen" && b.Category == ProductCategories.Pvc).Select(b => b.Id).SingleAsync());
        var name = Tag();
        Assert.Equal(HttpStatusCode.Redirect, (await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name, category: "pvc", system: safir.Id, brand: other)))).StatusCode);
        Assert.Equal(safir.BrandId, await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.Name == name).Select(d => d.BrandId).SingleAsync()));

        var page = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/detay/{await DrawingLists.ListIdAsync(app, name)}"));
        Assert.Contains("Winsa Safir 76", page);
        var editor = WebUtility.HtmlDecode(await client.GetStringAsync($"/yonetim/cizim/duzenle/{await DrawingLists.ListIdAsync(app, name)}"));
        Assert.Contains($"\"brandId\":{safir.BrandId}", editor);
        Assert.Contains("Seri seçilmezse çizimde cam ölçüsü", editor);
    }

    [Fact]
    public async Task GlassSizes_AreDrawnOnlyForPozlarWithASeries()
    {
        var app = postgres.Shared;
        var (client, _) = await AdminAsync(app);
        Assert.Contains("show.glass && d.profile", await client.GetStringAsync("/js/window-drawing.js"));
        Assert.DoesNotContain("firstSystem", await client.GetStringAsync("/js/drawing-list.js"));
    }

    [Fact]
    public async Task NewSeries_IsAddedUnderItsBrand_AndBrandOfAnotherCategoryIsRejected()
    {
        var app = postgres.Shared;
        var (client, _) = await AdminAsync(app);
        var token = await client.GetTokenAsync("/yonetim/cizim/sistemler/ekle?tur=pvc");
        var winsa = await app.WithDbAsync(db => db.Brands.Where(b => b.Name == "Winsa" && b.Category == ProductCategories.Pvc).Select(b => b.Id).SingleAsync());
        var aluminum = await app.WithDbAsync(db => db.Brands.Where(b => b.Category == ProductCategories.Aluminum).Select(b => b.Id).FirstAsync());
        Assert.Contains($"value=\"{winsa}\" selected", await client.GetStringAsync($"/yonetim/cizim/sistemler/ekle?marka={winsa}"));

        var name = Tag();
        (string, string)[] Form(int brand) => new[] { ("Name", name), ("Category", "pvc"), ("BrandId", brand.ToString()), ("DepthText", "70 mm"), ("PriceCurrency", "TRY"), ("BarLengthMm", "6500"), ("FrameWidthMm", "62"), ("SashWidthMm", "78"), ("MullionWidthMm", "82"), ("IsActive", "true") };
        Assert.Equal(HttpStatusCode.OK, (await client.PostFormAsync("/yonetim/cizim/sistemler/ekle", token, Form(aluminum))).StatusCode);
        Assert.False(await app.WithDbAsync(db => db.ProfileSystems.AnyAsync(p => p.Name == name)));
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/yonetim/cizim/sistemler/ekle", token, Form(winsa))).StatusCode);
        Assert.Equal((winsa, "70 mm"), await app.WithDbAsync(async db => { var p = await db.ProfileSystems.SingleAsync(x => x.Name == name); return (p.BrandId!.Value, p.DepthText); }));
    }

    [Fact]
    public async Task QuoteEditor_OffersWholeDrawingLists_NotSingleDrawings()
    {
        var app = postgres.Shared;
        var (client, token) = await AdminAsync(app);
        var name = Tag();
        await DrawingLists.PostAsync(client, token, name, DrawingLists.Rows(DrawingLists.Row(name + "a"), DrawingLists.Row(name + "b")));
        var ids = await app.WithDbAsync(db => db.WindowDesigns.Where(d => d.DrawingList!.Name == name).OrderBy(d => d.SortOrder).Select(d => d.Id).ToListAsync());
        var editor = WebUtility.HtmlDecode(await client.GetStringAsync("/yonetim/crm/teklifler/ekle"));
        Assert.Contains($"\"listName\":\"{name}\"", editor);
        Assert.Contains($"\"ids\":[{ids[0]},{ids[1]}]", editor);
        Assert.DoesNotContain($"\"name\":\"{name}a\"", editor);
    }
}
