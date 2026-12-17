using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KarakusAluminyum.Web.Models.Accounting;

// Personel izinleri. Yıllık izin hakkı İş Kanunu m.53'e göre hesaplanır: 1-5 yıl 14, 5-15 yıl 20, 15 yıl ve üstü 26 iş günü.
public static class LeaveLabels
{
    public const string Annual = "Yıllık izin";
    public static readonly string[] Kinds = { Annual, "Mazeret izni", "Raporlu (hastalık)", "Ücretsiz izin", "Resmi / idari izin", "Doğum / babalık izni" };

    // Bir hizmet yılı tamamlandığında kazanılan gün: tamamlanan yıl sayısına göre.
    public static int DaysForYear(int completedYears) => completedYears >= 15 ? 26 : completedYears > 5 ? 20 : 14;

    // İşe başlangıçtan bugüne kadar kazanılmış toplam yıllık izin günü.
    public static int Earned(DateOnly? start, DateOnly today)
    {
        if (start is not DateOnly s || s > today) return 0;
        var years = today.Year - s.Year - (today < s.AddYears(today.Year - s.Year) ? 1 : 0);
        var total = 0;
        for (var y = 1; y <= years; y++) total += DaysForYear(y);
        return total;
    }

    public static int CompletedYears(DateOnly? start, DateOnly today)
        => start is not DateOnly s || s > today ? 0 : today.Year - s.Year - (today < s.AddYears(today.Year - s.Year) ? 1 : 0);

    // İzinde geçen iş günü: pazar günleri sayılmaz (resmi tatiller elle düşülür).
    public static decimal WorkDays(DateOnly from, DateOnly to)
    {
        var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1)) if (d.DayOfWeek != DayOfWeek.Sunday) days++;
        return days;
    }
}

public sealed class EmployeeLeave
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    [Required, StringLength(40)] public string Kind { get; set; } = LeaveLabels.Annual;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    [Column(TypeName = "numeric(5,1)"), Range(0.5, 400)] public decimal Days { get; set; } // iş günü; boşsa tarihlerden hesaplanır
    [StringLength(500)] public string? Note { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

// Stok sayımı: açılışta her stok kartının o anki miktarı yazılır, sayılan miktar girilir, onaylanınca farklar
// "Düzeltme" stok hareketi olarak işlenir. Onaylanan sayım değiştirilemez.
public enum StockCountStatus { Draft = 0, Applied = 1 }

public sealed class StockCount
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    [StringLength(300)] public string? Note { get; set; }
    public StockCountStatus Status { get; set; }
    [StringLength(160)] public string? CreatedBy { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? AppliedUtc { get; set; }
    public List<StockCountLine> Lines { get; set; } = new();
}

public sealed class StockCountLine
{
    public int Id { get; set; }
    public int StockCountId { get; set; }
    public StockCount? StockCount { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    [Column(TypeName = "numeric(18,3)")] public decimal Expected { get; set; } // sayım açıldığındaki kayıtlı miktar
    [Column(TypeName = "numeric(18,3)")] public decimal? Counted { get; set; }
    [Column(TypeName = "numeric(18,3)")] public decimal? Applied { get; set; } // onayda işlenen fark
}
