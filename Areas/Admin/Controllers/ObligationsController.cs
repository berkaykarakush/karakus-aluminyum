using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Accounting;
using KarakusAluminyum.Web.Services.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

public sealed record ObligationListVm(List<ObligationRow> Rows, DateOnly Today, string Direction, string State, ObligationKind? Kind, string? Query, decimal PayableOpen, decimal ReceivableOpen, decimal LateOpen, int LateCount);

// Vadeli işlemler: şimdi yazılıp sonra ödenen / tahsil edilen borç ve alacaklar (personel hakedişi, cari, gider, vergi/SGK, kredi...).
[Area("Admin"), Authorize(Roles = "Admin,Accountant"), Route("yonetim/muhasebe/vadeli")]
public sealed class ObligationsController : Controller
{
    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly AccountingQueries _queries;
    public ObligationsController(AppDbContext db, AccountingService accounting, AccountingQueries queries) { _db = db; _accounting = accounting; _queries = queries; }

    private static DateOnly Today => PrintDates.Today;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? yon, string? durum, ObligationKind? tur, string? q)
    {
        var today = Today;
        var all = await _queries.ObligationsAsync();
        var live = all.Where(x => !x.Row.IsCancelled).ToList();
        var late = live.Where(x => x.StateOn(today) == ObligationState.Late).ToList();
        var rows = all.AsEnumerable();
        yon = yon is "odenecek" or "tahsil" ? yon : "tumu";
        durum = durum is "geciken" or "kapanan" or "iptal" or "tumu" ? durum : "acik";
        if (yon == "odenecek") rows = rows.Where(x => x.Row.Direction == ObligationDirection.Payable);
        if (yon == "tahsil") rows = rows.Where(x => x.Row.Direction == ObligationDirection.Receivable);
        if (tur is not null) rows = rows.Where(x => x.Row.Kind == tur);
        if (!string.IsNullOrWhiteSpace(q)) rows = rows.Where(x => x.Row.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (x.PartyName?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false));
        rows = durum switch
        {
            "geciken" => rows.Where(x => x.StateOn(today) == ObligationState.Late),
            "kapanan" => rows.Where(x => x.StateOn(today) == ObligationState.Paid).OrderByDescending(x => x.Row.DueDate),
            "iptal" => rows.Where(x => x.Row.IsCancelled),
            "tumu" => rows,
            _ => rows.Where(x => x.Open > 0)
        };
        await LoadAccounts();
        return View(new ObligationListVm(rows.Take(1000).ToList(), today, yon, durum, tur, q,
            live.Where(x => x.Row.Direction == ObligationDirection.Payable).Sum(x => x.Open), live.Where(x => x.Row.Direction == ObligationDirection.Receivable).Sum(x => x.Open),
            late.Sum(x => x.Open), late.Count));
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(ObligationKind tur = ObligationKind.Employee, ObligationDirection yon = ObligationDirection.Payable, int? personel = null, int? cari = null, decimal? tutar = null)
    {
        if (tur == ObligationKind.Expense) return Redirect("/yonetim/muhasebe/giderler/ekle");
        var input = new ObligationInputVm { Kind = tur, Direction = tur == ObligationKind.Employee ? ObligationDirection.Payable : yon, EmployeeId = personel, CustomerId = cari };
        if (tutar is > 0) input.Amount = tutar.Value;
        else if (personel is int id && await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) is { } employee) input.Amount = employee.NetSalary;
        await LoadParties();
        return View(input);
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ObligationInputVm input, string? donus)
    {
        try
        {
            var rows = await _accounting.AddObligationsAsync(input);
            TempData["Notice"] = rows.Count > 1 ? $"{rows.Count} vadeli kayıt açıldı ({rows[0].DueDate:dd.MM.yyyy} - {rows[^1].DueDate:dd.MM.yyyy})." : "Vadeli kayıt açıldı; ödendiğinde buradan düşün.";
            if (Url.IsLocalUrl(donus)) return Redirect(donus);
            return rows.Count == 1 ? RedirectToAction(nameof(Details), new { id = rows[0].Id }) : RedirectToAction(nameof(Index));
        }
        catch (AccountingException error)
        {
            ModelState.AddModelError(string.Empty, error.Message);
            await LoadParties();
            return View(input);
        }
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var row = (await _queries.ObligationsAsync(q => q.Where(x => x.Id == id))).FirstOrDefault();
        if (row is null) return NotFound();
        ViewBag.Payments = await _db.CashTransactions.AsNoTracking().Include(x => x.Account).Where(x => x.ObligationId == id).OrderBy(x => x.Date).ThenBy(x => x.Id).ToListAsync();
        ViewBag.Series = row.Row.SeriesId is Guid series ? await _queries.ObligationsAsync(q => q.Where(x => x.SeriesId == series)) : new List<ObligationRow>();
        await LoadAccounts();
        return View(row);
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ObligationInputVm input)
    {
        try { await _accounting.UpdateObligationAsync(id, input); TempData["Notice"] = "Kayıt güncellendi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("ode/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(int id, int accountId, DateOnly date, decimal amount, decimal exchangeRate = 1m, string? description = null, string? donus = null)
    {
        try
        {
            var cash = await _accounting.PayObligationAsync(id, accountId, date, amount, exchangeRate, description);
            TempData["Notice"] = cash.IsIn ? "Tahsilat kaydedildi; kalan tutar düştü." : "Ödeme kaydedildi; kalan borç düştü.";
        }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return Url.IsLocalUrl(donus) ? Redirect(donus) : RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("iptal/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        try { await _accounting.CancelObligationAsync(id, reason); TempData["Notice"] = "Kayıt iptal edildi."; }
        catch (AccountingException error) { TempData["Notice"] = error.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }

    // Ödemeleri de birlikte çöp kutusuna gider: hesap ve cari bakiyesinden düşer, geri yüklenince geri gelir.
    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var row = await _db.Obligations.FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (row.Kind == ObligationKind.Expense) { TempData["Notice"] = "Bu kayıt giderin kendisinden silinir (Giderler)."; return RedirectToAction(nameof(Details), new { id }); }
        var payments = await _db.CashTransactions.Where(x => x.ObligationId == id).ToListAsync();
        await this.TrashAsync(row, "Vadeli kayıt", $"{row.Description} · vade {row.DueDate:dd.MM.yyyy} · {row.Amount:N2} TL", $"/yonetim/muhasebe/vadeli/detay/{id}", "Admin,Accountant", new TrashOptions(payments));
        TempData["Notice"] = payments.Count > 0 ? $"Kayıt ve {payments.Count} ödemesi çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir." : "Kayıt çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadAccounts()
        => ViewBag.Accounts = await _db.FinanceAccounts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Kind).ThenBy(x => x.Name).ToListAsync();

    private async Task LoadParties()
    {
        ViewBag.Employees = new SelectList(await _db.Employees.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
    }
}
