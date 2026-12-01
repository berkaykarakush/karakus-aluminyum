using System.ComponentModel.DataAnnotations;
using KarakusAluminyum.Web.Models.Drawing;

namespace KarakusAluminyum.Web.Models.Production;

// İş panosu: siparişin sahada ve atölyede yapılacak işleri (imalat ölçüsü, doğrama montajı, cam montajı, korkuluklar...).
// Kartlar duruma göre sütunlarda durur; plan (gün aralığı + personel/ekip) personel takvimine yazılır, rapor oradan çıkar.
public enum ProjectTaskStatus { Todo = 0, Planned = 1, InProgress = 2, Done = 3 }

public static class ProjectTaskLabels
{
    public static readonly ProjectTaskStatus[] Columns = { ProjectTaskStatus.Todo, ProjectTaskStatus.Planned, ProjectTaskStatus.InProgress, ProjectTaskStatus.Done };

    public static string Label(ProjectTaskStatus status) => status switch
    {
        ProjectTaskStatus.Planned => "Planlandı",
        ProjectTaskStatus.InProgress => "Devam ediyor",
        ProjectTaskStatus.Done => "Bitti",
        _ => "Yapılacak"
    };
}

// İş türü: panelden eklenir ve değiştirilir. Categories doluysa siparişin çizimlerinde bu ürün varsa iş önerilir.
public sealed class TaskType
{
    public int Id { get; set; }
    [Required(ErrorMessage = "İş türü adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    [StringLength(20)] public string Activity { get; set; } = WorkActivities.Installation; // takvimdeki faaliyet
    [StringLength(120)] public string? Categories { get; set; } // virgülle: aluminum,pvc,railing...; boşsa her siparişe önerilir
    [Range(0.25, 60, ErrorMessage = "Tahmini süre 0,25 ile 60 gün arasında olmalıdır.")] public decimal DefaultDays { get; set; } = 1; // planlarken önerilen gün sayısı
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public IReadOnlyList<string> CategoryList => (Categories ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public bool SuggestedFor(IReadOnlyCollection<string> orderCategories) => CategoryList.Count == 0 || CategoryList.Any(orderCategories.Contains);
}

public sealed class ProjectTask
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public ProductionOrder? ProductionOrder { get; set; }
    public int? TaskTypeId { get; set; } // boş: elle yazılmış iş
    public TaskType? TaskType { get; set; }
    [Required(ErrorMessage = "İş adı yazın."), StringLength(160)] public string Title { get; set; } = "";
    public ProjectTaskStatus Status { get; set; } = ProjectTaskStatus.Todo;
    public int SortOrder { get; set; } // sütun içindeki sıra
    [StringLength(20)] public string Activity { get; set; } = WorkActivities.Installation;
    public DateOnly? PlannedStart { get; set; }
    public DateOnly? PlannedEnd { get; set; }
    public DateOnly? StartedOn { get; set; } // "Devam ediyor"a ilk geçtiği gün
    public DateOnly? DoneOn { get; set; }
    [StringLength(1000)] public string? Note { get; set; }
    [StringLength(160)] public string? CreatedBy { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<WorkLog> WorkLogs { get; set; } = new();

    public bool IsLate(DateOnly today) => Status != ProjectTaskStatus.Done && PlannedEnd is DateOnly end && end < today;
    public int? PlannedDays => PlannedStart is DateOnly s && PlannedEnd is DateOnly e ? e.DayNumber - s.DayNumber + 1 : null;
    public int? ActualDays => StartedOn is DateOnly s && DoneOn is DateOnly d ? d.DayNumber - s.DayNumber + 1 : null;
    public int? DelayDays => PlannedEnd is DateOnly e && DoneOn is DateOnly d ? d.DayNumber - e.DayNumber : null; // + geç, - erken
}

public static class TaskTypeSeed
{
    public static readonly (string Name, string Activity, string? Categories, decimal Days)[] Defaults =
    {
        ("İmalat ölçüsü", WorkActivities.Survey, null, 0.5m),
        ("Doğramaların takılması", WorkActivities.Installation, $"{ProductCategories.Aluminum},{ProductCategories.Pvc}", 1),
        ("Camların takılması", WorkActivities.Installation, $"{ProductCategories.Aluminum},{ProductCategories.Pvc},{ProductCategories.GlassBalcony}", 1),
        ("Panjurların takılması", WorkActivities.Installation, ProductCategories.Shutter, 1),
        ("Cam balkon montajı", WorkActivities.Installation, ProductCategories.GlassBalcony, 1),
        ("Merdiven korkuluklarının yapılması", WorkActivities.Installation, ProductCategories.Railing, 1),
        ("Balkon korkuluklarının yapılması", WorkActivities.Installation, ProductCategories.Railing, 1),
        ("Korkuluk camlarının takılması", WorkActivities.Installation, ProductCategories.Railing, 0.5m)
    };
}

public sealed class ProjectTaskInputVm
{
    public int Id { get; set; }
    public int ProductionOrderId { get; set; }
    public int? TaskTypeId { get; set; }
    [StringLength(160)] public string? Title { get; set; }
    public ProjectTaskStatus Status { get; set; } = ProjectTaskStatus.Todo;
    [StringLength(1000)] public string? Note { get; set; }
    // Plan: doluysa her gün ve her kişi/ekip için takvime planlı kayıt düşer.
    public DateOnly? PlannedStart { get; set; }
    public DateOnly? PlannedEnd { get; set; }
    public List<int> EmployeeIds { get; set; } = new();
    public List<int> InstallerIds { get; set; } = new();
    public bool SkipSundays { get; set; } = true;
    public decimal Days { get; set; } = 1; // kişi başı günlük süre (takvim)
    public bool ApplyPlan { get; set; } = true; // düzenlemede plan yalnızca işaretliyse takvime yeniden yazılır
    public string? Back { get; set; }
}
