using System.ComponentModel.DataAnnotations;

namespace KarakusAluminyum.Web.Models;

// Silinen kayıt, bağlı alt kayıtlarıyla birlikte 30 gün burada saklanır; geri yüklenebilir veya kalıcı silinir.
public sealed class TrashItem
{
    public int Id { get; set; }
    [MaxLength(80)] public string Kind { get; set; } = "";
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(200)] public string EntityType { get; set; } = "";
    public int EntityId { get; set; }
    // Geri yüklenince açılacak adres; {id} kaydın numarasıyla değiştirilir.
    [MaxLength(200)] public string? Url { get; set; }
    // Kaydı görebilecek ve geri yükleyebilecek roller (virgülle ayrılmış).
    [MaxLength(80)] public string Roles { get; set; } = "Admin,Editor";
    public string DataJson { get; set; } = "";
    public DateTime DeletedUtc { get; set; }
    [MaxLength(120)] public string? DeletedBy { get; set; }
}
