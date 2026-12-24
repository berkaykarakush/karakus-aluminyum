using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services.Accounting;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed record QuickRecent(DateOnly Date, string Kind, string Account, string? Party, string? Description, decimal Amount, bool IsIn, int AccountId);
public sealed record QuickDue(int Id, DateOnly DueDate, string Description, string? Party, decimal Amount, bool IsIn);
public sealed record QuickEmployee(int Id, string Name, decimal NetSalary);

public sealed class QuickEntryVm
{
    // gelen: para geldi, giden: para ödedim, gider: masraf, personel: ücret / hakediş, virman: hesaplar arası aktarım
    public static readonly string[] Modes = ["gelen", "giden", "gider", "personel", "virman"];

    public string Mode { get; set; } = "gelen";
    public DateOnly Date { get; set; }                    // vadelide bu alan vade (ödeneceği / tahsil edileceği gün) olur
    public decimal? Amount { get; set; }                  // giderde KDV dahil tutar
    public int? AccountId { get; set; }
    public int? ToAccountId { get; set; }
    public int? CustomerId { get; set; }
    public int? EmployeeId { get; set; }
    public int? CategoryId { get; set; }
    public decimal VatRate { get; set; } = 20m;
    public bool Later { get; set; }                       // saat düğmesi: vadeli, kasaya şimdi işlenmez
    public DateOnly? DueDate { get; set; }                // eski formlarla uyum: gönderilirse vade bu olur
    public Recurrence Repeat { get; set; }
    public int Count { get; set; } = 4;
    public string? Description { get; set; }
    public string? DocumentNumber { get; set; }

    public bool CanBeLater => Mode != "virman";
}

// Ön muhasebe "İşlem ekle": para geldi, para ödedim, masraf, personel ücreti ve virman tek kısa formda.
// Tarihin yanındaki saat düğmesi işlemi vadeli yapar: kasaya işlenmez, Vadeli işlemlere borç/alacak olarak yazılır.
// Hesap son seçilen olarak hatırlanır, tarih bugündür; kaydettikten sonra form aynı türde boş açılır.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/hizli")]
public sealed class QuickEntryController : Controller
{
    private const string AccountCookie = "ka_quick_account";
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    public QuickEntryController(AppDbContext db, AccountingService accounting) { _db = db; _accounting = accounting; }

    private static DateOnly Today => PrintDates.Today;

    [HttpGet("")]
    public async Task<IActionResult> Index(string tur = "gelen", bool vadeli = false, int? cari = null, int? personel = null, decimal? tutar = null)
    {
        var mode = QuickEntryVm.Modes.Contains(tur) ? tur : "gelen";
        var remembered = int.TryParse(Request.Cookies[AccountCookie], out var id) ? id : (int?)null;
        await LoadAsync();
        var input = new QuickEntryVm { Mode = mode, Date = Today, AccountId = remembered, CustomerId = cari, EmployeeId = personel, Amount = tutar is > 0 ? tutar : null };
        input.Later = vadeli && input.CanBeLater;
        if (input.Later) input.Date = Today.AddDays(mode == "personel" ? 7 : 30);
        return View(input);
    }

    [HttpPost(""), ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(QuickEntryVm input)
    {
        ModelState.Clear();
        try
        {
            if (!QuickEntryVm.Modes.Contains(input.Mode)) return NotFound();
            if (!input.CanBeLater) input.Later = false;
            if (input.Amount is not > 0) throw new AccountingException("Tutarı yazın.");
            var amount = InvoiceRules.Money(input.Amount.Value);
            var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            if (!input.Later && input.AccountId is null)
                throw new AccountingException(input.Mode == "gelen" ? "Paranın girdiği kasa veya bankayı seçin." : input.Mode == "virman" ? "Kaynak hesabı seçin." : "Paranın çıktığı kasa veya bankayı seçin.");
            var notice = input.Later ? await SaveLaterAsync(input, amount, description) : await SaveNowAsync(input, amount, description);
            if (input.AccountId is { } account && !input.Later) Response.Cookies.Append(AccountCookie, account.ToString(), new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, Expires = DateTimeOffset.UtcNow.AddYears(1), Path = "/yonetim/muhasebe" });
            TempData["Notice"] = notice;
            return Redirect($"/yonetim/muhasebe/hizli?tur={input.Mode}{(input.Later ? "&vadeli=true" : "")}");
        }
        catch (AccountingException error)
        {
            ModelState.AddModelError(string.Empty, error.Message);
            await LoadAsync();
            return View(input);
        }
    }

    private async Task<string> SaveNowAsync(QuickEntryVm input, decimal amount, string? description)
    {
        var accountId = input.AccountId!.Value;
        switch (input.Mode)
        {
            case "gider":
                await AddExpenseAsync(input, amount, description, input.Date, input.Date);
                return $"Masraf kaydedildi: {TurkishNumbers.Money(amount)}.";
            case "personel":
                if (input.EmployeeId is not { } employee) throw new AccountingException("Personeli seçin.");
                await _accounting.SalaryAsync(employee, accountId, input.Date, amount, 1m, description);
                return $"Personel ödemesi kaydedildi: {TurkishNumbers.Money(amount)}.";
            case "virman":
                if (input.ToAccountId is not { } target) throw new AccountingException("Paranın gittiği hesabı seçin.");
                await _accounting.TransferAsync(accountId, target, input.Date, amount, 1m, description);
                return $"Hesaplar arası aktarım kaydedildi: {TurkishNumbers.Money(amount)}.";
            default:
                var isIn = input.Mode == "gelen";
                // Cari seçildiyse tahsilat/ödeme olarak cari bakiyesinden ve açık faturalardan düşülür; seçilmediyse diğer giriş/çıkıştır.
                if (input.CustomerId is { } customer) await _accounting.RecordPaymentAsync(isIn, customer, accountId, input.Date, amount, 1m, null, description, null);
                else
                {
                    if (description is null) throw new AccountingException("Cari seçmediyseniz ne için olduğunu açıklamaya yazın.");
                    await _accounting.RecordOtherAsync(isIn, accountId, input.Date, amount, 1m, description);
                }
                return $"{(isIn ? "Gelen" : "Çıkan")} para kaydedildi: {TurkishNumbers.Money(amount)}.";
        }
    }

    // Vadeli: tarih alanı vade günüdür; kayıt tarihi bugün (vade geçmişteyse vade günü).
    private async Task<string> SaveLaterAsync(QuickEntryVm input, decimal amount, string? description)
    {
        var due = input.DueDate ?? input.Date;
        var recorded = due < Today ? due : Today;
        var when = due.ToString("dd.MM.yyyy");
        if (input.Mode == "gider")
        {
            await AddExpenseAsync(input, amount, description, recorded, due);
            return $"Masraf vadeli yazıldı ({TurkishNumbers.Money(amount)}, vade {when}); ödenince Vadeli işlemlerden düşün.";
        }
        var obligation = new ObligationInputVm { Date = recorded, DueDate = due, Amount = amount, Description = description, Repeat = input.Repeat, Count = input.Repeat == Recurrence.None ? 1 : input.Count };
        switch (input.Mode)
        {
            case "personel":
                if (input.EmployeeId is null) throw new AccountingException("Personeli seçin.");
                (obligation.Kind, obligation.EmployeeId, obligation.Direction) = (ObligationKind.Employee, input.EmployeeId, ObligationDirection.Payable);
                break;
            default:
                obligation.Direction = input.Mode == "gelen" ? ObligationDirection.Receivable : ObligationDirection.Payable;
                if (input.CustomerId is { } customer) (obligation.Kind, obligation.CustomerId) = (ObligationKind.Party, customer);
                else
                {
                    if (description is null) throw new AccountingException("Cari seçmediyseniz ne için olduğunu açıklamaya yazın.");
                    obligation.Kind = ObligationKind.Other;
                }
                obligation.Description ??= input.Mode == "gelen" ? "Vadeli tahsilat" : "Vadeli ödeme";
                break;
        }
        var rows = await _accounting.AddObligationsAsync(obligation);
        var verb = input.Mode == "gelen" ? "tahsil edilecek" : "ödenecek";
        return rows.Count > 1
            ? $"{rows.Count} vadeli kayıt açıldı ({rows[0].DueDate:dd.MM.yyyy} - {rows[^1].DueDate:dd.MM.yyyy}), her biri {TurkishNumbers.Money(amount)} {verb}."
            : $"Vadeli kaydedildi: {TurkishNumbers.Money(amount)}, {when} tarihinde {verb}.";
    }

    private async Task AddExpenseAsync(QuickEntryVm input, decimal amount, string? description, DateOnly date, DateOnly due)
    {
        if (input.CategoryId is null) throw new AccountingException("Masrafın türünü (kategori) seçin.");
        // Tutar KDV dahil girilir; KDV hariç tutar ondan hesaplanır.
        var net = InvoiceRules.Money(amount / (1 + input.VatRate / 100m));
        var category = await _db.ExpenseCategories.Where(x => x.Id == input.CategoryId).Select(x => x.Name).FirstOrDefaultAsync();
        await _accounting.AddExpenseAsync(new Expense
        {
            CategoryId = input.CategoryId.Value, Date = date, DueDate = due, Net = net, VatRate = input.VatRate,
            Description = description ?? category ?? "Gider", DocumentNumber = string.IsNullOrWhiteSpace(input.DocumentNumber) ? null : input.DocumentNumber.Trim(),
            AccountId = input.Later ? null : input.AccountId
        }, input.Later);
    }

    private async Task LoadAsync()
    {
        var today = Today;
        // Hızlı kayıt TL hesaplarla yapılır; dövizli işlem Kasa ve banka ekranından girilir.
        ViewBag.Accounts = await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive && x.Currency == "TRY").OrderBy(x => x.Kind).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Customers = await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Employees = await _db.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new QuickEmployee(x.Id, x.Name, x.NetSalary)).ToListAsync();
        ViewBag.Categories = await _db.ExpenseCategories.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Recent = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled).OrderByDescending(x => x.Id).Take(8)
            .Select(x => new QuickRecent(x.Date, AccountingLabels.Label(x.Kind), x.Account!.Name, x.Customer != null ? x.Customer.Name : x.Employee != null ? x.Employee.Name : null, x.Description, x.Amount, x.IsIn, x.AccountId)).ToListAsync();
        // Vadesi en yakın açık vadeli kayıtlar: ödenen kısım ödemelerden hesaplanır.
        var dues = await _db.Obligations.AsNoTracking().Where(x => !x.IsCancelled).OrderBy(x => x.DueDate).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.DueDate, x.Description, Party = x.Employee != null ? x.Employee.Name : x.Customer != null ? x.Customer.Name : null, x.Amount, x.Direction,
                Paid = x.Payments.Where(p => !p.IsCancelled).Sum(p => p.AmountTry) })
            .Where(x => x.Paid < x.Amount).Take(6).ToListAsync();
        ViewBag.Dues = dues.Select(x => new QuickDue(x.Id, x.DueDate, x.Description, x.Party, x.Amount - x.Paid, x.Direction == ObligationDirection.Receivable)).ToList();
        ViewBag.Today = today;
    }
}
