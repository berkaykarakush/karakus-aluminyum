using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Documents;

namespace KarakusAluminyum.Web.Models.Accounting;

public enum PartyType { Customer = 0, Supplier = 1, Both = 2 }
public enum ProductKind { Stock = 0, Service = 1 }
public enum InvoiceKind { Sale = 0, Purchase = 1, SaleReturn = 2, PurchaseReturn = 3 }
public enum InvoiceStatus { Draft = 0, Approved = 1, Cancelled = 2 }
public enum StockMovementKind { Opening = 0, Invoice = 1, InvoiceCancel = 2, Adjustment = 3, Production = 4, ProductionReturn = 5, ServiceUse = 6, ServiceReturn = 7 }
public enum FinanceAccountKind { Cash = 0, Bank = 1, Pos = 2, CreditCard = 3 }
public enum CashKind { Collection = 0, Payment = 1, Expense = 2, Salary = 3, Transfer = 4, ChequeCollected = 5, ChequePaid = 6, OtherIn = 7, OtherOut = 8, DuePayment = 9, DueCollection = 10 }
// Vadeli kayıt: şimdi yazılıp sonra ödenen / tahsil edilen borç veya alacak (personel hakedişi, cari borcu, gider, vergi/SGK, kredi taksiti...).
public enum ObligationDirection { Payable = 0, Receivable = 1 }
public enum ObligationKind { Employee = 0, Party = 1, Expense = 2, Other = 3 }
public enum ObligationState { Open = 0, Partial = 1, Late = 2, Paid = 3, Cancelled = 4 }
public enum Recurrence { None = 0, Weekly = 1, Monthly = 2 }
public enum ChequeKind { Cheque = 0, PromissoryNote = 1 }
public enum ChequeDirection { Received = 0, Given = 1 }
public enum ChequeStatus { Portfolio = 0, Deposited = 1, Collected = 2, Endorsed = 3, Bounced = 4, Paid = 5, Cancelled = 6 }
public enum CostProjectStatus { Active = 0, Completed = 1, Cancelled = 2 }
public enum ProjectCostKind { Material = 0, Labor = 1, Transport = 2, Installation = 3, Subcontract = 4, Other = 5 }

public sealed class Product
{
    public int Id { get; set; }
    [StringLength(60)] public string? Code { get; set; }
    [Required(ErrorMessage = "Ürün adı yazın."), StringLength(200)] public string Name { get; set; } = "";
    public ProductKind Kind { get; set; } = ProductKind.Stock;
    [StringLength(20)] public string Unit { get; set; } = "Adet";
    [Column(TypeName = "numeric(18,2)"), Range(0, 1_000_000_000)] public decimal SalePrice { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 1_000_000_000)] public decimal PurchasePrice { get; set; }
    [StringLength(3)] public string PriceCurrency { get; set; } = "TRY"; // alış fiyatının (fiyat listesinin) para birimi
    [Column(TypeName = "numeric(5,2)"), Range(0, 100)] public decimal VatRate { get; set; } = 20m;
    [Column(TypeName = "numeric(18,3)"), Range(0, 1_000_000_000)] public decimal CriticalStock { get; set; }
    [Column(TypeName = "numeric(18,3)"), Range(0, 1_000_000_000)] public decimal TargetStock { get; set; } // sipariş önerisi bu seviyeye tamamlar; 0 ise kritik seviyenin iki katı
    public bool IsActive { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

// Döviz kuru: fiyat listeleri ve metraj maliyeti için. Elle girilir veya TCMB'den alınır (döviz satış).
public sealed class ExchangeRate
{
    public int Id { get; set; }
    [Required, StringLength(3)] public string Currency { get; set; } = "EUR";
    [Column(TypeName = "numeric(18,6)"), Range(0.000001, 1_000_000)] public decimal Rate { get; set; }
    public DateOnly Date { get; set; }
    [StringLength(20)] public string Source { get; set; } = "Elle";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class StockMovement
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public DateOnly Date { get; set; }
    public StockMovementKind Kind { get; set; }
    [Column(TypeName = "numeric(18,3)")] public decimal Quantity { get; set; } // giriş artı, çıkış eksi
    public int? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int? ProductionOrderId { get; set; } // üretim siparişinin metrajından düşülen / geri alınan
    public int? ServiceVisitId { get; set; } // servis formunda kullanılan parça
    [StringLength(300)] public string? Note { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class Invoice
{
    public int Id { get; set; }
    public InvoiceKind Kind { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    [StringLength(40)] public string? Number { get; set; } // satışta onayda verilir, alışta tedarikçinin numarasıdır
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly DueDate { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "TRY";
    [Column(TypeName = "numeric(18,6)")] public decimal ExchangeRate { get; set; } = 1m;
    [Column(TypeName = "numeric(18,2)")] public decimal Net { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal DiscountTotal { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal VatTotal { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal WithholdingTotal { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal GrandTotal { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Payable { get; set; } // tevkifat düşülmüş tutar
    [Column(TypeName = "numeric(18,2)")] public decimal PayableTry { get; set; }
    [StringLength(60)] public string? EDocumentNumber { get; set; } // e-Fatura / e-Arşiv numarası: resmi belge entegratörde kesilir
    [StringLength(36)] public string? Ettn { get; set; } // e-Fatura evrensel tekil numarası (UUID): aynı dosyanın iki kez aktarılmasını önler
    public int? QuoteId { get; set; }
    public Quote? Quote { get; set; }
    public int? ContractId { get; set; }
    public int? ProjectId { get; set; } // yalnızca analiz içindir; onaylı faturada da değiştirilebilir
    public CostProject? Project { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    [StringLength(500)] public string? CancelReason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<InvoiceLine> Lines { get; set; } = new();
    public List<PaymentAllocation> Allocations { get; set; } = new();
    public List<InvoiceFile> Files { get; set; } = new();
}

// Faturanın yüklenen asıl dosyası (e-Fatura XML veya PDF). Fatura bağlanana kadar InvoiceId boştur (önizlemede bekler).
public sealed class InvoiceFile
{
    public int Id { get; set; }
    public int? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    [Required, StringLength(260)] public string FileName { get; set; } = "";
    [Required, StringLength(100)] public string ContentType { get; set; } = "application/octet-stream";
    [StringLength(64)] public string Sha256 { get; set; } = "";
    public byte[] Data { get; set; } = Array.Empty<byte>();
    [StringLength(180)] public string? UploadedBy { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int SortOrder { get; set; }
    public int? ProductId { get; set; }
    public Product? Product { get; set; }
    [Required, StringLength(300)] public string Description { get; set; } = "";
    [Column(TypeName = "numeric(18,3)")] public decimal Quantity { get; set; } = 1;
    [StringLength(20)] public string Unit { get; set; } = "Adet";
    [Column(TypeName = "numeric(18,4)")] public decimal UnitPrice { get; set; }
    [Column(TypeName = "numeric(5,2)")] public decimal DiscountRate { get; set; }
    [Column(TypeName = "numeric(5,2)")] public decimal VatRate { get; set; } = 20m;
    [Column(TypeName = "numeric(5,2)")] public decimal WithholdingRate { get; set; } // KDV'nin yüzdesi: 2/10 tevkifat = 20
    [Column(TypeName = "numeric(18,2)")] public decimal Discount { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Net { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Vat { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Withholding { get; set; }
}

public sealed class FinanceAccount
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Hesap adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    public FinanceAccountKind Kind { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "TRY";
    [StringLength(40)] public string? Iban { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal OpeningBalance { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CashTransaction
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public FinanceAccount? Account { get; set; }
    public DateOnly Date { get; set; }
    public CashKind Kind { get; set; }
    public bool IsIn { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Amount { get; set; } // hesabın para biriminde, her zaman artı
    [Column(TypeName = "numeric(18,6)")] public decimal ExchangeRate { get; set; } = 1m;
    [Column(TypeName = "numeric(18,2)")] public decimal AmountTry { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ExpenseId { get; set; }
    public int? ChequeId { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public Guid? TransferGroup { get; set; }
    public int? ProductionOrderId { get; set; } // tahsilatın ait olduğu sipariş: ödeme planında düşülür (README 7.19)
    public int? ObligationId { get; set; } // kapattığı vadeli kayıt (kısmi ödemeler aynı kayda bağlanır)
    public Obligation? Obligation { get; set; }
    [StringLength(500)] public string? Description { get; set; }
    public bool IsCancelled { get; set; }
    [StringLength(500)] public string? CancelReason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

// Tahsilat, ödeme veya çekin hangi faturayı kapattığı. Tutar TL'dir.
public sealed class PaymentAllocation
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public int? CashTransactionId { get; set; }
    public CashTransaction? CashTransaction { get; set; }
    public int? ChequeId { get; set; }
    public Cheque? Cheque { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Amount { get; set; }
}

public sealed class Cheque
{
    public int Id { get; set; }
    public ChequeKind Kind { get; set; }
    public ChequeDirection Direction { get; set; }
    public ChequeStatus Status { get; set; } = ChequeStatus.Portfolio;
    [Required(ErrorMessage = "Belge numarası yazın."), StringLength(60)] public string Number { get; set; } = "";
    [StringLength(120)] public string? BankName { get; set; }
    [StringLength(160)] public string? Drawer { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? EndorsedToCustomerId { get; set; }
    public Customer? EndorsedToCustomer { get; set; }
    public int? AccountId { get; set; } // tahsil için verilen veya ödenecek banka
    public FinanceAccount? Account { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly? StatusDate { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Amount { get; set; } // TL
    [StringLength(500)] public string? Notes { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ExpenseCategory
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Kategori adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class Expense
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly DueDate { get; set; }
    [Required(ErrorMessage = "Açıklama yazın."), StringLength(300)] public string Description { get; set; } = "";
    [StringLength(60)] public string? DocumentNumber { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Net { get; set; }
    [Column(TypeName = "numeric(5,2)")] public decimal VatRate { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Vat { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Total { get; set; }
    public int? CustomerId { get; set; } // veresiye gider: tedarikçi carisine yazılır
    public Customer? Customer { get; set; }
    public int? AccountId { get; set; } // peşin gider: bu hesaptan çıkar
    public FinanceAccount? Account { get; set; }
    public int? ProjectId { get; set; }
    public CostProject? Project { get; set; }
    public bool IsCancelled { get; set; }
    [StringLength(500)] public string? CancelReason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class Employee
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Ad yazın."), StringLength(160)] public string Name { get; set; } = "";
    [StringLength(120)] public string? Position { get; set; }
    [StringLength(40)] public string? Phone { get; set; }
    [StringLength(40)] public string? Iban { get; set; }
    [Column(TypeName = "numeric(18,2)"), Range(0, 100_000_000)] public decimal NetSalary { get; set; }
    // Takvimdeki adam-gün maliyeti (SGK ve yan haklar dahil gerçek maliyet). 0 ise net maaş ÷ 26 iş günü ile tahmin edilir.
    [Column(TypeName = "numeric(18,2)"), Range(0, 10_000_000)] public decimal DailyCost { get; set; }
    public DateOnly? StartDate { get; set; }
    public bool IsActive { get; set; } = true;
}

// Aylık sabit gider (kira, elektrik, muhasebeci, araç, sigorta...): aylık maliyet raporunda her aya yazılır.
// Gider kategorisi seçilirse o ay bu kategoride gider kaydı varsa gerçekleşen tutar kullanılır (çift sayılmaz), yoksa bu tutar.
public sealed class FixedCost
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Gider adı yazın."), StringLength(120)] public string Name { get; set; } = "";
    [Column(TypeName = "numeric(18,2)"), Range(0, 1_000_000_000, ErrorMessage = "Tutar sıfır veya daha büyük olmalıdır.")] public decimal MonthlyAmount { get; set; } // KDV hariç
    public int? CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public DateOnly StartMonth { get; set; } // ayın ilk günü
    public DateOnly? EndMonth { get; set; } // dahil; boşsa devam ediyor
    [StringLength(300)] public string? Note { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public bool AppliesTo(DateOnly month) => StartMonth <= month && (EndMonth is null || EndMonth >= month);
}

// Açılış bakiyesi ve düzeltme: artı müşteri bize borçlu, eksi biz borçluyuz.
public sealed class CariAdjustment
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateOnly Date { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Amount { get; set; }
    [StringLength(300)] public string? Description { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

// Maliyet takibi yapılan iş. Sitedeki referans projelerden (PortfolioProject) bağımsızdır.
public sealed class CostProject
{
    public int Id { get; set; }
    [Required(ErrorMessage = "Proje adı yazın."), StringLength(160)] public string Name { get; set; } = "";
    public CostProjectStatus Status { get; set; } = CostProjectStatus.Active;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? QuoteId { get; set; }
    public Quote? Quote { get; set; }
    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }
    [Column(TypeName = "numeric(5,2)"), Range(0, 95, ErrorMessage = "Hedef kâr marjı 0-95 arasında olmalıdır.")] public decimal TargetMargin { get; set; } = 20m; // satış fiyatının yüzdesi
    [Column(TypeName = "numeric(5,2)"), Range(0, 100, ErrorMessage = "KDV oranı 0-100 arasında olmalıdır.")] public decimal VatRate { get; set; } = 20m;
    [StringLength(2000)] public string? Notes { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<ProjectCostItem> Items { get; set; } = new();
}

// Faturası veya gider kaydı olmayan maliyet: işçilik, depodan kullanılan malzeme gibi. Kasa ve cariyi etkilemez.
public sealed class ProjectCostItem
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public CostProject? Project { get; set; }
    public DateOnly Date { get; set; }
    public ProjectCostKind Kind { get; set; }
    [Required, StringLength(300)] public string Description { get; set; } = "";
    [Column(TypeName = "numeric(18,3)")] public decimal Quantity { get; set; } = 1;
    [StringLength(20)] public string Unit { get; set; } = "Adet";
    [Column(TypeName = "numeric(18,4)")] public decimal UnitCost { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Total { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

// Vadeli kayıt. Tutar TL'dir. Kalan tutar saklanmaz: bağlı, iptal edilmemiş ödemelerden hesaplanır.
// Personel: hakediş (biz borçluyuz), ödemesi maaş/avans hareketi olur. Cari: cari bakiyesine borç/alacak yazar, ödemesi tahsilat/ödeme olur.
// Gider: vadeli giderin ödeme takibidir (gider kâr-zarara gider kaydından girer). Diğer: vergi, SGK, kredi taksiti gibi.
public sealed class Obligation
{
    public int Id { get; set; }
    public ObligationDirection Direction { get; set; }
    public ObligationKind Kind { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly DueDate { get; set; }
    [Column(TypeName = "numeric(18,2)")] public decimal Amount { get; set; }
    [Required(ErrorMessage = "Açıklama yazın."), StringLength(300)] public string Description { get; set; } = "";
    [StringLength(60)] public string? DocumentNumber { get; set; }
    public Guid? SeriesId { get; set; } // tekrarlı girilen kayıtlar (ör. 4 haftalık hakediş)
    public bool IsCancelled { get; set; }
    [StringLength(500)] public string? CancelReason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<CashTransaction> Payments { get; set; } = new();
}

public sealed class ObligationInputVm
{
    public int Id { get; set; }
    public ObligationDirection Direction { get; set; }
    public ObligationKind Kind { get; set; } = ObligationKind.Employee;
    public int? EmployeeId { get; set; }
    public int? CustomerId { get; set; }
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
    public DateOnly DueDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
    public decimal Amount { get; set; }
    [StringLength(300)] public string? Description { get; set; }
    [StringLength(60)] public string? DocumentNumber { get; set; }
    public Recurrence Repeat { get; set; }
    public int Count { get; set; } = 1;
}

public sealed class AccountingSequence
{
    [Key, StringLength(40)] public string Key { get; set; } = "";
    public int Next { get; set; }
}

public sealed class InvoiceInputVm
{
    public int Id { get; set; }
    public InvoiceKind Kind { get; set; }
    public int CustomerId { get; set; }
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
    public DateOnly DueDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
    [StringLength(3)] public string Currency { get; set; } = "TRY";
    public decimal ExchangeRate { get; set; } = 1m;
    [StringLength(40)] public string? Number { get; set; }
    [StringLength(60)] public string? EDocumentNumber { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public int? QuoteId { get; set; }
    public int? ContractId { get; set; }
    public int? ProjectId { get; set; }
    public string LinesJson { get; set; } = "[]";
}

public sealed class InvoiceLineInput
{
    public int? ProductId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    public string Unit { get; set; } = "Adet";
    public decimal UnitPrice { get; set; }
    public decimal DiscountRate { get; set; }
    public decimal VatRate { get; set; } = 20m;
    public decimal WithholdingRate { get; set; }
}

public static class AccountingLabels
{
    public static readonly string[] Currencies = { "TRY", "USD", "EUR" };
    public static readonly decimal[] VatRates = { 0m, 1m, 10m, 20m };
    public static string Label(InvoiceKind kind) => kind switch { InvoiceKind.Sale => "Satış faturası", InvoiceKind.Purchase => "Alış faturası", InvoiceKind.SaleReturn => "Satış iadesi", _ => "Alış iadesi" };
    public static string Label(InvoiceStatus status) => status switch { InvoiceStatus.Draft => "Taslak", InvoiceStatus.Approved => "Onaylı", _ => "İptal" };
    public static string Label(FinanceAccountKind kind) => kind switch { FinanceAccountKind.Cash => "Kasa", FinanceAccountKind.Bank => "Banka", FinanceAccountKind.Pos => "POS", _ => "Kredi kartı" };
    public static string Label(CashKind kind) => kind switch
    {
        CashKind.Collection => "Tahsilat", CashKind.Payment => "Ödeme", CashKind.Expense => "Gider", CashKind.Salary => "Maaş / avans", CashKind.Transfer => "Virman",
        CashKind.ChequeCollected => "Çek/senet tahsili", CashKind.ChequePaid => "Çek/senet ödemesi", CashKind.OtherIn => "Diğer giriş", CashKind.OtherOut => "Diğer çıkış",
        CashKind.DuePayment => "Vadeli ödeme", _ => "Vadeli tahsilat"
    };
    public static string Label(ObligationKind kind) => kind switch { ObligationKind.Employee => "Personel", ObligationKind.Party => "Cari", ObligationKind.Expense => "Gider", _ => "Diğer" };
    public static string Label(ObligationDirection direction) => direction == ObligationDirection.Payable ? "Ödenecek" : "Tahsil edilecek";
    public static string Label(ObligationState state) => state switch
    {
        ObligationState.Open => "Bekliyor", ObligationState.Partial => "Kısmen ödendi", ObligationState.Late => "Vadesi geçti", ObligationState.Paid => "Kapandı", _ => "İptal"
    };
    public static string Label(Recurrence repeat) => repeat switch { Recurrence.None => "Tek sefer", Recurrence.Weekly => "Her hafta", _ => "Her ay" };
    public static string Label(ChequeKind kind) => kind == ChequeKind.Cheque ? "Çek" : "Senet";
    public static string Label(ChequeStatus status) => status switch
    {
        ChequeStatus.Portfolio => "Portföyde", ChequeStatus.Deposited => "Tahsile verildi", ChequeStatus.Collected => "Tahsil edildi", ChequeStatus.Endorsed => "Ciro edildi",
        ChequeStatus.Bounced => "Karşılıksız", ChequeStatus.Paid => "Ödendi", _ => "İptal"
    };
    public static string Label(CostProjectStatus status) => status switch { CostProjectStatus.Active => "Devam ediyor", CostProjectStatus.Completed => "Tamamlandı", _ => "İptal" };
    public static string Label(ProjectCostKind kind) => kind switch
    {
        ProjectCostKind.Material => "Malzeme", ProjectCostKind.Labor => "İşçilik", ProjectCostKind.Transport => "Nakliye", ProjectCostKind.Installation => "Montaj", ProjectCostKind.Subcontract => "Dış hizmet", _ => "Diğer"
    };
    public static string Label(PartyType type) => type switch { PartyType.Customer => "Müşteri", PartyType.Supplier => "Tedarikçi", _ => "Müşteri ve tedarikçi" };
    // İade faturası cariyi ana türün tersine çalıştırır.
    public static bool IsSaleSide(InvoiceKind kind) => kind is InvoiceKind.Sale or InvoiceKind.SaleReturn;
    public static int CariSign(InvoiceKind kind) => kind is InvoiceKind.Sale or InvoiceKind.PurchaseReturn ? 1 : -1;
    public static int StockSign(InvoiceKind kind) => kind is InvoiceKind.Purchase or InvoiceKind.SaleReturn ? 1 : -1;
}
