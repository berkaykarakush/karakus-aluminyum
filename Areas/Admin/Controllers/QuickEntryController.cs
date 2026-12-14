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

public sealed class QuickEntryVm
{
    public string Mode { get; set; } = "gelen";          // gelen: para geldi, gider: masraf, giden: para çıktı
    public DateOnly Date { get; set; }
    public decimal? Amount { get; set; }                  // giderde KDV dahil tutar
    public int? AccountId { get; set; }
    public int? CustomerId { get; set; }
    public int? CategoryId { get; set; }
    public decimal VatRate { get; set; } = 20m;
    public bool Later { get; set; }                       // giderde: sonra ödenecek (vadeli)
    public DateOnly? DueDate { get; set; }
    public string? Description { get; set; }
    public string? DocumentNumber { get; set; }
}

// Ön muhasebe hızlı kayıt: en sık üç iş (para geldi, masraf yaptım, para ödedim) tek kısa formda.
// Hesap son seçilen olarak hatırlanır, tarih bugündür; kaydettikten sonra form yeni kayıt için boş açılır.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/hizli")]
public sealed class QuickEntryController : Controller
{
    private const string AccountCookie = "ka_quick_account";
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    public QuickEntryController(AppDbContext db, AccountingService accounting) { _db = db; _accounting = accounting; }

    private static DateOnly Today => PrintDates.Today;

    [HttpGet("")]
    public async Task<IActionResult> Index(string tur = "gelen")
    {
        var mode = tur is "gelen" or "gider" or "giden" ? tur : "gelen";
        var remembered = int.TryParse(Request.Cookies[AccountCookie], out var id) ? id : (int?)null;
        await LoadAsync();
        return View(new QuickEntryVm { Mode = mode, Date = Today, AccountId = remembered, DueDate = Today.AddDays(30) });
    }

    [HttpPost(""), ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(QuickEntryVm input)
    {
        ModelState.Clear();
        try
        {
            if (input.Mode is not ("gelen" or "gider" or "giden")) return NotFound();
            if (input.Amount is not > 0) throw new AccountingException("Tutarı yazın.");
            var amount = InvoiceRules.Money(input.Amount.Value);
            var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            string notice;
            if (input.Mode == "gider")
            {
                if (input.CategoryId is null) throw new AccountingException("Masrafın türünü (kategori) seçin.");
                if (!input.Later && input.AccountId is null) throw new AccountingException("Paranın çıktığı kasa veya bankayı seçin.");
                // Tutar KDV dahil girilir; KDV hariç tutar ondan hesaplanır.
                var net = InvoiceRules.Money(amount / (1 + input.VatRate / 100m));
                var category = await _db.ExpenseCategories.Where(x => x.Id == input.CategoryId).Select(x => x.Name).FirstOrDefaultAsync();
                await _accounting.AddExpenseAsync(new Expense
                {
                    CategoryId = input.CategoryId.Value, Date = input.Date, DueDate = input.Later ? input.DueDate ?? input.Date : input.Date, Net = net, VatRate = input.VatRate,
                    Description = description ?? category ?? "Gider", DocumentNumber = string.IsNullOrWhiteSpace(input.DocumentNumber) ? null : input.DocumentNumber.Trim(),
                    AccountId = input.Later ? null : input.AccountId
                }, input.Later);
                notice = input.Later ? $"Masraf yazıldı ({TurkishNumbers.Money(amount)}); vade gününde Vadeli işlemlerden ödenir." : $"Masraf kaydedildi: {TurkishNumbers.Money(amount)}.";
            }
            else
            {
                if (input.AccountId is null) throw new AccountingException(input.Mode == "gelen" ? "Paranın girdiği kasa veya bankayı seçin." : "Paranın çıktığı kasa veya bankayı seçin.");
                var isIn = input.Mode == "gelen";
                // Cari seçildiyse tahsilat/ödeme olarak cari bakiyesinden ve açık faturalardan düşülür; seçilmediyse diğer giriş/çıkıştır.
                if (input.CustomerId is { } customer) await _accounting.RecordPaymentAsync(isIn, customer, input.AccountId.Value, input.Date, amount, 1m, null, description, null);
                else
                {
                    if (description is null) throw new AccountingException("Cari seçmediyseniz ne için olduğunu açıklamaya yazın.");
                    await _accounting.RecordOtherAsync(isIn, input.AccountId.Value, input.Date, amount, 1m, description);
                }
                notice = $"{(isIn ? "Gelen" : "Çıkan")} para kaydedildi: {TurkishNumbers.Money(amount)}.";
            }
            if (input.AccountId is { } account) Response.Cookies.Append(AccountCookie, account.ToString(), new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, Expires = DateTimeOffset.UtcNow.AddYears(1), Path = "/yonetim/muhasebe" });
            TempData["Notice"] = notice;
            return Redirect($"/yonetim/muhasebe/hizli?tur={input.Mode}");
        }
        catch (AccountingException error)
        {
            ModelState.AddModelError(string.Empty, error.Message);
            await LoadAsync();
            return View(input);
        }
    }

    private async Task LoadAsync()
    {
        // Hızlı kayıt TL hesaplarla yapılır; dövizli işlem Kasa ve banka ekranından girilir.
        ViewBag.Accounts = await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive && x.Currency == "TRY").OrderBy(x => x.Kind).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Customers = await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Categories = await _db.ExpenseCategories.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToDictionaryAsync(x => x.Id, x => x.Name);
        ViewBag.Recent = await _db.CashTransactions.AsNoTracking().Where(x => !x.IsCancelled).OrderByDescending(x => x.Id).Take(10)
            .Select(x => new QuickRecent(x.Date, AccountingLabels.Label(x.Kind), x.Account!.Name, x.Customer != null ? x.Customer.Name : x.Employee != null ? x.Employee.Name : null, x.Description, x.Amount, x.IsIn, x.AccountId)).ToListAsync();
    }
}
