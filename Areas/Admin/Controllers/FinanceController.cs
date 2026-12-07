using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Accounting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed record CashFormVm(string Mode, int? CustomerId, int? InvoiceId, int? OrderId = null, decimal? Amount = null);

// Kasa, banka, tahsilat, ödeme, virman.
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/kasa-banka")]
public sealed class FinanceController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly AccountingQueries _queries;
    private readonly IAuditService _audit;
    public FinanceController(AppDbContext db, AccountingService accounting, AccountingQueries queries, IAuditService audit) { _db = db; _accounting = accounting; _queries = queries; _audit = audit; }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));

    [HttpGet("")]
    public async Task<IActionResult> Index() => View(await _queries.AccountBalancesAsync());

    [HttpGet("hesap/ekle")]
    public IActionResult CreateAccount() => View("EditAccount", new FinanceAccount());

    [HttpPost("hesap/ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAccount(FinanceAccount input)
    {
        input.Id = 0;
        if (!AccountingLabels.Currencies.Contains(input.Currency)) ModelState.AddModelError(nameof(input.Currency), "Geçersiz para birimi.");
        if (!ModelState.IsValid) return View("EditAccount", input);
        _db.FinanceAccounts.Add(input);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "FinanceAccount", input.Id.ToString(), input.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("hesap/duzenle/{id:int}")]
    public async Task<IActionResult> EditAccount(int id)
    {
        var row = await _db.FinanceAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return row is null ? NotFound() : View(row);
    }

    [HttpPost("hesap/duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EditAccount(int id, FinanceAccount input)
    {
        var row = await _db.FinanceAccounts.FindAsync(id);
        if (row is null) return NotFound();
        input.Id = id;
        // Hareket gördükten sonra para birimi değişirse geçmiş tutarlar anlamını yitirir.
        if (input.Currency != row.Currency && await _db.CashTransactions.AnyAsync(x => x.AccountId == id)) ModelState.AddModelError(nameof(input.Currency), "Hareketi olan hesabın para birimi değiştirilemez.");
        if (!AccountingLabels.Currencies.Contains(input.Currency)) ModelState.AddModelError(nameof(input.Currency), "Geçersiz para birimi.");
        if (!ModelState.IsValid) return View(input);
        (row.Name, row.Kind, row.Currency, row.Iban, row.OpeningBalance, row.IsActive) = (input.Name.Trim(), input.Kind, input.Currency, input.Iban?.Trim(), input.OpeningBalance, input.IsActive);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "FinanceAccount", id.ToString(), row.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("hareketler/{id:int}")]
    public async Task<IActionResult> Movements(int id)
    {
        var account = await _db.FinanceAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (account is null) return NotFound();
        ViewBag.Account = account;
        return View(await _db.CashTransactions.AsNoTracking().Include(x => x.Customer).Include(x => x.Employee).Where(x => x.AccountId == id).OrderBy(x => x.Date).ThenBy(x => x.Id).ToListAsync());
    }

    [HttpGet("yeni")]
    public async Task<IActionResult> New(string tur = "tahsilat", int? cari = null, int? fatura = null, int? siparis = null, decimal? tutar = null)
    {
        if (tur is not ("tahsilat" or "odeme" or "virman" or "giris" or "cikis")) return NotFound();
        await LoadOptions(cari);
        return View(new CashFormVm(tur, cari, fatura, siparis, tutar));
    }

    [HttpPost("yeni"), ValidateAntiForgeryToken]
    public async Task<IActionResult> New(string tur, int accountId, int? toAccountId, int? customerId, int? invoiceId, DateOnly date, decimal amount, decimal exchangeRate = 1m, string? description = null, int? orderId = null, bool vadeli = false, DateOnly? dueDate = null)
    {
        try
        {
            // Vadeli: kasaya/bankaya şimdi işlenmez; borç veya alacak olarak yazılır, vade gününde Vadeli işlemlerden ödenir.
            if (vadeli && tur is "tahsilat" or "odeme" or "giris" or "cikis")
            {
                var party = tur is "tahsilat" or "odeme";
                if (party && customerId is null) throw new AccountingException("Cari seçin.");
                var rows = await _accounting.AddObligationsAsync(new ObligationInputVm
                {
                    Kind = party ? ObligationKind.Party : ObligationKind.Other, Direction = tur is "tahsilat" or "giris" ? ObligationDirection.Receivable : ObligationDirection.Payable,
                    CustomerId = party ? customerId : null, Date = date, DueDate = dueDate ?? date, Amount = amount,
                    Description = string.IsNullOrWhiteSpace(description) && party ? (tur == "tahsilat" ? "Vadeli tahsilat" : "Vadeli ödeme") : description
                });
                TempData["Notice"] = "Vadeli kayıt açıldı; vade gününde ödeyip düşebilirsiniz.";
                return Redirect($"/yonetim/muhasebe/vadeli/detay/{rows[0].Id}");
            }
            switch (tur)
            {
                case "tahsilat" or "odeme":
                    if (customerId is null) throw new AccountingException("Cari seçin.");
                    await _accounting.RecordPaymentAsync(tur == "tahsilat", customerId.Value, accountId, date, amount, exchangeRate, invoiceId, description, tur == "tahsilat" ? orderId : null);
                    break;
                case "virman":
                    if (toAccountId is null) throw new AccountingException("Hedef hesabı seçin.");
                    await _accounting.TransferAsync(accountId, toAccountId.Value, date, amount, exchangeRate, description);
                    break;
                case "giris" or "cikis":
                    await _accounting.RecordOtherAsync(tur == "giris", accountId, date, amount, exchangeRate, description);
                    break;
                default: return NotFound();
            }
        }
        catch (AccountingException error)
        {
            ModelState.AddModelError(string.Empty, error.Message);
            await LoadOptions(customerId);
            return View(new CashFormVm(tur, customerId, invoiceId, orderId, amount));
        }
        TempData["Notice"] = "Hareket kaydedildi.";
        if (tur == "tahsilat" && orderId is not null && Request.Query["donus"] == "siparis" && (User.IsInRole("Admin") || User.IsInRole("Editor"))) return Redirect($"/yonetim/siparisler/detay/{orderId}#odeme");
        return invoiceId is not null ? Redirect($"/yonetim/muhasebe/faturalar/detay/{invoiceId}") : customerId is not null ? Redirect($"/yonetim/muhasebe/cariler/{customerId}") : RedirectToAction(nameof(Movements), new { id = accountId });
    }

    [HttpPost("iptal/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        var accountId = await _db.CashTransactions.Where(x => x.Id == id).Select(x => (int?)x.AccountId).FirstOrDefaultAsync();
        if (accountId is null) return NotFound();
        try { await _accounting.CancelCashAsync(id, reason); TempData["Notice"] = "Hareket iptal edildi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Movements), new { id = accountId });
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> EditCash(int id)
    {
        var row = await _db.CashTransactions.AsNoTracking().Include(x => x.Account).Include(x => x.Customer).Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (CashOwnedElsewhere(row) is string notice) { TempData["Notice"] = notice; return RedirectToAction(nameof(Movements), new { id = row.AccountId }); }
        return View(row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCash(int id, DateOnly date, decimal amount, decimal exchangeRate = 1m, string? description = null)
    {
        var row = await _db.CashTransactions.AsNoTracking().Include(x => x.Account).Include(x => x.Customer).Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        try { await _accounting.UpdateCashAsync(id, date, amount, exchangeRate, description); }
        catch (AccountingException error)
        {
            ModelState.AddModelError(string.Empty, error.Message);
            (row.Date, row.Amount, row.ExchangeRate, row.Description) = (date, amount, exchangeRate, description);
            return View(row);
        }
        TempData["Notice"] = "Hareket güncellendi.";
        return RedirectToAction(nameof(Movements), new { id = row.AccountId });
    }

    // Virmanın iki ayağı ve fatura eşleşmeleri birlikte çöp kutusuna gider; hesap ve cari bakiyesinden düşer.
    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCash(int id)
    {
        var row = await _db.CashTransactions.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (CashOwnedElsewhere(row) is string notice) { TempData["Notice"] = notice; return RedirectToAction(nameof(Movements), new { id = row.AccountId }); }
        var legs = row.TransferGroup is null ? new List<CashTransaction>() : await _db.CashTransactions.Where(x => x.TransferGroup == row.TransferGroup && x.Id != id).ToListAsync();
        await this.TrashAsync(row, "Kasa/banka hareketi", $"{AccountingLabels.Label(row.Kind)} · {row.Date:dd.MM.yyyy} · {row.Amount:N2} {(row.Description is null ? "" : "· " + row.Description)}",
            $"/yonetim/muhasebe/kasa-banka/hareketler/{row.AccountId}", "Admin,Accountant", new TrashOptions(legs, new[] { typeof(PaymentAllocation) }));
        TempData["Notice"] = "Hareket çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Movements), new { id = row.AccountId });
    }

    private static string? CashOwnedElsewhere(CashTransaction row) => row.Kind switch
    {
        CashKind.Expense => "Bu hareket giderin kendisinden düzenlenir veya silinir (Giderler).",
        CashKind.ChequeCollected or CashKind.ChequePaid => "Bu hareket çek/senedin kendisinden düzenlenir veya silinir.",
        _ => null
    };

    private async Task LoadOptions(int? customerId)
    {
        ViewBag.Accounts = await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync();
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive || x.Id == customerId).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name", customerId);
        ViewBag.Orders = customerId is null ? new List<KarakusAluminyum.Web.Models.Production.ProductionOrder>()
            : await _db.ProductionOrders.AsNoTracking().Where(x => x.CustomerId == customerId && x.Status != KarakusAluminyum.Web.Models.Production.OrderStatus.Cancelled).OrderByDescending(x => x.Id).Take(50).ToListAsync();
        ViewBag.OpenInvoices = customerId is null ? new List<OpenInvoice>() : await _queries.OpenInvoicesAsync(customerId);
    }
}

[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/cek-senet")]
public sealed class ChequesController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    public ChequesController(AppDbContext db, AccountingService accounting) { _db = db; _accounting = accounting; }

    [HttpGet("")]
    public async Task<IActionResult> Index(ChequeDirection? yon, ChequeStatus? durum)
    {
        var query = _db.Cheques.AsNoTracking().Include(x => x.Customer).AsQueryable();
        if (yon is not null) query = query.Where(x => x.Direction == yon);
        if (durum is not null) query = query.Where(x => x.Status == durum);
        (ViewBag.Direction, ViewBag.Status) = (yon, durum);
        return View(await query.OrderBy(x => x.DueDate).Take(500).ToListAsync());
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(ChequeDirection yon = ChequeDirection.Received, int? cari = null)
    {
        await LoadOptions();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        return View(new Cheque { Direction = yon, CustomerId = cari ?? 0, IssueDate = today, DueDate = today });
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Cheque input)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var row = await _accounting.AddChequeAsync(input);
                return RedirectToAction(nameof(Details), new { id = row.Id });
            }
            catch (AccountingException error) { ModelState.AddModelError(string.Empty, error.Message); }
        }
        await LoadOptions();
        return View(input);
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var row = await _db.Cheques.AsNoTracking().Include(x => x.Customer).Include(x => x.EndorsedToCustomer).Include(x => x.Account).FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        await LoadOptions();
        return View(row);
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Cheques.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        await LoadOptions();
        return View("Create", row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Cheque input)
    {
        var row = await _db.Cheques.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await _accounting.UpdateChequeAsync(id, input);
                TempData["Notice"] = "Belge güncellendi.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (AccountingException error) { ModelState.AddModelError(string.Empty, error.Message); }
        }
        (input.Id, input.Direction, input.Status, input.CustomerId, input.Kind) = (id, row.Direction, row.Status, row.CustomerId, row.Kind);
        await LoadOptions();
        return View("Create", input);
    }

    // Belgenin tahsil/ödeme hareketleri ve fatura eşleşmeleri birlikte çöp kutusuna gider.
    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Cheques.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        var cash = await _db.CashTransactions.Where(x => x.ChequeId == id).ToListAsync();
        await this.TrashAsync(row, AccountingLabels.Label(row.Kind), $"{row.Number} · {row.Amount:N2} TL", "/yonetim/muhasebe/cek-senet/detay/{id}", "Admin,Accountant", new TrashOptions(cash, new[] { typeof(PaymentAllocation) }));
        TempData["Notice"] = "Belge çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("durum/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Status(int id, ChequeStatus status, DateOnly date, int? accountId, int? endorsedTo)
    {
        try { await _accounting.ChangeChequeAsync(id, status, date, accountId, endorsedTo); TempData["Notice"] = "Durum güncellendi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task LoadOptions()
    {
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Accounts = new SelectList(await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive && x.Currency == "TRY").OrderBy(x => x.Kind).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
    }
}

[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/giderler")]
public sealed class ExpensesController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly IAuditService _audit;
    private readonly AccountingQueries _queries;
    public ExpensesController(AppDbContext db, AccountingService accounting, IAuditService audit, AccountingQueries queries) { _db = db; _accounting = accounting; _audit = audit; _queries = queries; }

    [HttpGet("")]
    public async Task<IActionResult> Index(int? kategori)
    {
        var query = _db.Expenses.AsNoTracking().Include(x => x.Category).Include(x => x.Customer).Include(x => x.Account).Include(x => x.Project).AsQueryable();
        if (kategori is not null) query = query.Where(x => x.CategoryId == kategori);
        ViewBag.CategoryId = kategori;
        ViewBag.Categories = await _db.ExpenseCategories.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
        ViewBag.Projects = await _queries.ProjectOptionsAsync();
        var rows = await query.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(500).ToListAsync();
        var ids = rows.Select(x => x.Id).ToList();
        ViewBag.Dues = (await _queries.ObligationsAsync(q => q.Where(x => x.ExpenseId != null && ids.Contains(x.ExpenseId.Value)))).GroupBy(x => x.Row.ExpenseId!.Value).ToDictionary(g => g.Key, g => g.First());
        return View(rows);
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(int? proje = null, bool vadeli = false)
    {
        await LoadOptions(proje);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        ViewBag.Mode = vadeli ? "vadeli" : "pesin";
        return View(new Expense { Date = today, DueDate = vadeli ? today.AddDays(30) : today, VatRate = 20m, ProjectId = proje });
    }

    // odeme: pesin (hesaptan çıktı), veresiye (tedarikçi carisine borç), vadeli (sonra ödenecek; Vadeli işlemlerde takip edilir).
    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Expense input, string? odeme = null)
    {
        if (odeme == "vadeli") (input.AccountId, input.CustomerId) = (null, null);
        if (odeme == "veresiye") input.AccountId = null;
        if (odeme == "pesin" && input.AccountId is null) ModelState.AddModelError(nameof(input.AccountId), "Ödenen hesabı seçin.");
        if (odeme == "veresiye" && input.CustomerId is null) ModelState.AddModelError(nameof(input.CustomerId), "Veresiye için tedarikçiyi seçin.");
        ViewBag.Mode = odeme ?? "pesin";
        if (ModelState.IsValid)
        {
            try
            {
                await _accounting.AddExpenseAsync(input, odeme == "vadeli");
                TempData["Notice"] = "Gider kaydedildi.";
                return input.ProjectId is { } project ? Redirect($"/yonetim/muhasebe/projeler/detay/{project}") : RedirectToAction(nameof(Index));
            }
            catch (AccountingException error) { ModelState.AddModelError(string.Empty, error.Message); }
        }
        await LoadOptions(input.ProjectId);
        return View(input);
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Expenses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        await LoadOptions(row.ProjectId);
        return View("Create", row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Expense input)
    {
        var row = await _db.Expenses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (ModelState.IsValid)
        {
            try
            {
                await _accounting.UpdateExpenseAsync(id, input);
                TempData["Notice"] = "Gider güncellendi.";
                return RedirectToAction(nameof(Index));
            }
            catch (AccountingException error) { ModelState.AddModelError(string.Empty, error.Message); }
        }
        (input.Id, input.AccountId, input.CustomerId) = (id, row.AccountId, row.CustomerId);
        await LoadOptions(input.ProjectId);
        return View("Create", input);
    }

    // Peşin giderin kasa hareketi de birlikte çöp kutusuna gider.
    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Expenses.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        // Peşin giderin kasa hareketi ve vadeli giderin sonradan yapılan ödemeleri.
        var cash = await _db.CashTransactions.Where(x => x.ExpenseId == id || (x.Obligation != null && x.Obligation.ExpenseId == id)).ToListAsync();
        await this.TrashAsync(row, "Gider", $"{row.Date:dd.MM.yyyy} · {row.Description} · {row.Total:N2} TL", "/yonetim/muhasebe/giderler/duzenle/{id}", "Admin,Accountant", new TrashOptions(cash, new[] { typeof(PaymentAllocation) }));
        TempData["Notice"] = "Gider çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("iptal/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        try { await _accounting.CancelExpenseAsync(id, reason); TempData["Notice"] = "Gider iptal edildi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }

    // Tutarları değiştirmez; geçmiş giderler de sonradan projeye bağlanabilir.
    [HttpPost("proje/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SetProject(int id, int? projectId)
    {
        var row = await _db.Expenses.FindAsync(id);
        if (row is null) return NotFound();
        if (projectId is not null && !await _db.CostProjects.AnyAsync(x => x.Id == projectId)) TempData["Notice"] = "Proje bulunamadı.";
        else
        {
            row.ProjectId = projectId;
            await _db.SaveChangesAsync();
            await _audit.RecordAsync("project", "Expense", id.ToString(), projectId?.ToString() ?? "kaldırıldı");
            TempData["Notice"] = "Proje bağlantısı kaydedildi.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("kategori"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddCategory(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120) TempData["Notice"] = "Kategori adı yazın.";
        else
        {
            _db.ExpenseCategories.Add(new ExpenseCategory { Name = name.Trim() });
            await _db.SaveChangesAsync();
            await _audit.RecordAsync("create", "ExpenseCategory", name, name);
        }
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadOptions(int? projectId = null)
    {
        ViewBag.Projects = new SelectList(await _queries.ProjectOptionsAsync(projectId), "Id", "Name");
        ViewBag.Categories = new SelectList(await _db.ExpenseCategories.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Accounts = new SelectList(await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive && x.Currency == "TRY").OrderBy(x => x.Kind).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
    }
}

[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/personel")]
public sealed class EmployeesController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly IAuditService _audit;
    private readonly AccountingQueries _queries;
    public EmployeesController(AppDbContext db, AccountingService accounting, IAuditService audit, AccountingQueries queries) { _db = db; _accounting = accounting; _audit = audit; _queries = queries; }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        ViewBag.Accounts = new SelectList(await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Kind).ThenBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Payments = await _db.CashTransactions.AsNoTracking().Include(x => x.Employee).Include(x => x.Account).Where(x => x.Kind == CashKind.Salary).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(100).ToListAsync();
        ViewBag.AccountList = await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync();
        ViewBag.Dues = (await _queries.ObligationsAsync(q => q.Where(x => x.EmployeeId != null && !x.IsCancelled))).Where(x => x.Open > 0).ToList();
        return View(await _db.Employees.AsNoTracking().OrderByDescending(x => x.IsActive).ThenBy(x => x.Name).ToListAsync());
    }

    [HttpGet("ekle")]
    public IActionResult Create() => View("Edit", new Employee());

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Employee input)
    {
        input.Id = 0;
        if (!ModelState.IsValid) return View("Edit", input);
        _db.Employees.Add(input);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "Employee", input.Id.ToString(), input.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return row is null ? NotFound() : View(row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Employee input)
    {
        if (!await _db.Employees.AnyAsync(x => x.Id == id)) return NotFound();
        input.Id = id;
        if (!ModelState.IsValid) return View(input);
        _db.Employees.Update(input);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "Employee", id.ToString(), input.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("odeme"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int employeeId, int accountId, DateOnly date, decimal amount, decimal exchangeRate = 1m, string? description = null)
    {
        try { await _accounting.SalaryAsync(employeeId, accountId, date, amount, exchangeRate, description); TempData["Notice"] = "Ödeme kaydedildi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Index));
    }
}

[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/urunler")]
public sealed class ProductsController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingQueries _queries;
    private readonly IAuditService _audit;
    public ProductsController(AppDbContext db, AccountingQueries queries, IAuditService audit) { _db = db; _queries = queries; _audit = audit; }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, bool kritik = false)
    {
        var rows = await _queries.StockAsync();
        if (!string.IsNullOrWhiteSpace(q)) rows = rows.Where(x => x.Product.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (x.Product.Code?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)).ToList();
        if (kritik) rows = rows.Where(x => x.Product.Kind == ProductKind.Stock && x.Product.IsActive && x.Quantity <= x.Product.CriticalStock).ToList();
        (ViewBag.Query, ViewBag.Critical) = (q, kritik);
        return View(rows);
    }

    [HttpGet("ekle")]
    public IActionResult Create() => View("Edit", new Product());

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Product input)
    {
        input.Id = 0;
        if (!AccountingLabels.Currencies.Contains(input.PriceCurrency)) input.PriceCurrency = "TRY";
        if (!ModelState.IsValid) return View("Edit", input);
        _db.Products.Add(input);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "Product", input.Id.ToString(), input.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        ViewBag.Movements = await _db.StockMovements.AsNoTracking().Where(x => x.ProductId == id).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).Take(100).ToListAsync();
        return View(row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Product input)
    {
        var row = await _db.Products.FindAsync(id);
        if (row is null) return NotFound();
        input.Id = id;
        if (!ModelState.IsValid) { ViewBag.Movements = new List<StockMovement>(); return View(input); }
        (row.Code, row.Name, row.Kind, row.Unit, row.SalePrice, row.PurchasePrice, row.VatRate, row.CriticalStock, row.IsActive) = (input.Code?.Trim(), input.Name.Trim(), input.Kind, input.Unit.Trim(), input.SalePrice, input.PurchasePrice, input.VatRate, input.CriticalStock, input.IsActive);
        row.PriceCurrency = AccountingLabels.Currencies.Contains(input.PriceCurrency) ? input.PriceCurrency : "TRY";
        row.TargetStock = input.TargetStock;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "Product", id.ToString(), row.Name);
        return RedirectToAction(nameof(Index));
    }

    // Sayım farkı ve açılış: stok hiçbir zaman doğrudan yazılmaz, hareket eklenir.
    [HttpPost("stok/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(int id, decimal quantity, DateOnly date, string? note)
    {
        var product = await _db.Products.FindAsync(id);
        if (product is null) return NotFound();
        if (product.Kind != ProductKind.Stock || quantity == 0) TempData["Notice"] = "Miktar yazın; hizmette stok tutulmaz.";
        else
        {
            _db.StockMovements.Add(new StockMovement { ProductId = id, Date = date, Kind = StockMovementKind.Adjustment, Quantity = quantity, Note = note?.Trim() });
            await _db.SaveChangesAsync();
            await _audit.RecordAsync("stock", "Product", id.ToString(), $"{quantity}");
            TempData["Notice"] = "Stok güncellendi.";
        }
        return RedirectToAction(nameof(Edit), new { id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Products.FindAsync(id);
        if (row is null) return NotFound();
        if (await _db.InvoiceLines.AnyAsync(x => x.ProductId == id) || await _db.StockMovements.AnyAsync(x => x.ProductId == id))
            TempData["Notice"] = "Hareketi olan ürün silinemez; pasif yapın.";
        else
        {
            _db.Products.Remove(row);
            await _db.SaveChangesAsync();
            await _audit.RecordAsync("delete", "Product", id.ToString(), row.Name);
        }
        return RedirectToAction(nameof(Index));
    }
}
