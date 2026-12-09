using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Production;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Production;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Satış sonrası servis: bitmiş işlerde servis talebi, ziyaret (servis formu) ve yazdırılabilir formlar.
[Area("Admin"), Authorize(Roles = "Admin,Editor"), Route("yonetim/servis")]
public sealed class ServiceController : Controller
{
    private readonly AppDbContext _db;
    private readonly ServiceDesk _desk;
    private readonly IAuditService _audit;
    private readonly KarakusAluminyum.Web.Services.Notifications.CustomerNotifier _notifier;
    public ServiceController(AppDbContext db, ServiceDesk desk, IAuditService audit, KarakusAluminyum.Web.Services.Notifications.CustomerNotifier notifier) { _db = db; _desk = desk; _audit = audit; _notifier = notifier; }

    private string? UserName => User.Identity?.Name;

    [HttpGet("")]
    public async Task<IActionResult> Index(ServiceStatus? durum, string? q, bool tumu = false)
    {
        var query = _db.ServiceRequests.AsNoTracking().Include(x => x.Customer).Include(x => x.ProductionOrder).Include(x => x.Installer).AsQueryable();
        if (durum is ServiceStatus status) query = query.Where(x => x.Status == status);
        else if (!tumu) query = query.Where(x => x.Status == ServiceStatus.Open || x.Status == ServiceStatus.Scheduled);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(x => EF.Functions.ILike(x.Number, $"%{q}%") || EF.Functions.ILike(x.Customer!.Name, $"%{q}%") || EF.Functions.ILike(x.Complaint, $"%{q}%"));
        ViewBag.Counts = await _db.ServiceRequests.GroupBy(x => x.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        (ViewBag.Status, ViewBag.Query, ViewBag.All) = (durum, q, tumu);
        return View(await query.OrderByDescending(x => x.Urgent).ThenBy(x => x.PlannedOn == null).ThenBy(x => x.PlannedOn).ThenByDescending(x => x.Id).Take(500).ToListAsync());
    }

    // siparis: bitmiş işten talep açılır; müşteri, adres, telefon ve garanti durumu siparişten gelir.
    [HttpGet("ekle")]
    public async Task<IActionResult> Create(int? siparis, int? musteri)
    {
        var input = new ServiceRequestInputVm { CustomerId = musteri ?? 0 };
        if (siparis is int orderId && await _db.ProductionOrders.AsNoTracking().Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == orderId) is { } order)
        {
            input.ProductionOrderId = order.Id;
            input.CustomerId = order.CustomerId;
            input.Address = order.InstallAddress ?? OrderService.Location(order.Customer);
            input.ContactPhone = order.ContactPhone ?? order.Customer?.Phone;
            input.ContactName = order.Customer?.ContactPerson ?? order.Customer?.Name;
            input.Warranty = ServiceDesk.SuggestWarranty(order.DeliveredOn, await _desk.WarrantyYearsAsync(order), input.ReceivedOn);
        }
        else if (musteri is int customerId && await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId) is { } customer)
        {
            input.Address = OrderService.Location(customer);
            input.ContactPhone = customer.Phone;
            input.ContactName = customer.ContactPerson ?? customer.Name;
        }
        await LoadOptions(input.ProductionOrderId);
        return View("Editor", input);
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ServiceRequestInputVm input)
    {
        input.Id = 0;
        await Validate(input);
        if (!ModelState.IsValid) { await LoadOptions(input.ProductionOrderId); return View("Editor", input); }
        var request = new ServiceRequest { Number = await _desk.NextRequestNumberAsync(input.ReceivedOn) };
        Apply(request, input);
        _db.ServiceRequests.Add(request);
        await _notifier.ServiceChangedAsync(request, KarakusAluminyum.Web.Services.Notifications.ServiceSnapshot.None);
        await _desk.RecordOnOrderAsync(request.ProductionOrderId, $"Servis talebi açıldı: {request.Number} ({request.Category}).", UserName);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "ServiceRequest", request.Id.ToString(), request.Number);
        TempData["Notice"] = $"Servis talebi {request.Number} açıldı.";
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var r = await _db.ServiceRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        await LoadOptions(r.ProductionOrderId);
        return View("Editor", new ServiceRequestInputVm
        {
            Id = id, CustomerId = r.CustomerId, ProductionOrderId = r.ProductionOrderId, ReceivedOn = r.ReceivedOn, Channel = r.Channel, Category = r.Category, Urgent = r.Urgent,
            ContactName = r.ContactName, ContactPhone = r.ContactPhone, Address = r.Address, PozIds = ServiceDesk.ParsePozIds(r.PozIds), Complaint = r.Complaint,
            Warranty = r.Warranty, PlannedOn = r.PlannedOn, PlannedAt = r.PlannedAt, InstallerId = r.InstallerId, Notes = r.Notes
        });
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ServiceRequestInputVm input)
    {
        var request = await _db.ServiceRequests.FirstOrDefaultAsync(x => x.Id == id);
        if (request is null) return NotFound();
        input.Id = id;
        await Validate(input);
        if (!ModelState.IsValid) { await LoadOptions(input.ProductionOrderId); return View("Editor", input); }
        var before = KarakusAluminyum.Web.Services.Notifications.ServiceSnapshot.Of(request);
        Apply(request, input);
        await _notifier.ServiceChangedAsync(request, before);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "ServiceRequest", id.ToString(), request.Number);
        TempData["Notice"] = "Servis talebi güncellendi.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var request = await LoadAsync(id);
        if (request is null) return NotFound();
        ViewBag.Pozlar = (await _desk.OrderPozlarAsync(request.ProductionOrderId)).Where(x => ServiceDesk.ParsePozIds(request.PozIds).Contains(x.Id)).ToList();
        ViewBag.WarrantyEnds = ServiceDesk.WarrantyEnds(request.ProductionOrder?.DeliveredOn, await _desk.WarrantyYearsAsync(request.ProductionOrder));
        ViewBag.Notices = await _db.NotificationJobs.AsNoTracking().Where(x => x.ServiceRequestId == id).OrderByDescending(x => x.Id).Take(50).ToListAsync();
        ViewBag.PhotoCounts = await _db.ServiceVisitPhotos.Where(x => x.ServiceVisit!.ServiceRequestId == id).GroupBy(x => x.ServiceVisitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        return View(request);
    }

    [HttpPost("durum/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, ServiceStatus status)
    {
        var request = await _db.ServiceRequests.FirstOrDefaultAsync(x => x.Id == id);
        if (request is null) return NotFound();
        if (!Enum.IsDefined(status) || status == request.Status) return RedirectToAction(nameof(Details), new { id });
        var before = KarakusAluminyum.Web.Services.Notifications.ServiceSnapshot.Of(request);
        request.Status = status;
        request.CompletedOn = status == ServiceStatus.Completed ? request.CompletedOn ?? KarakusAluminyum.Web.Services.Documents.PrintDates.Today : null;
        request.UpdatedUtc = DateTime.UtcNow;
        await _notifier.ServiceChangedAsync(request, before);
        await _desk.RecordOnOrderAsync(request.ProductionOrderId, $"Servis talebi {request.Number}: {ServiceLabels.Label(status)}.", UserName);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("status", "ServiceRequest", id.ToString(), $"{request.Number}: {status}");
        TempData["Notice"] = $"Durum: {ServiceLabels.Label(status)}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var request = await _db.ServiceRequests.Include(x => x.Visits).FirstOrDefaultAsync(x => x.Id == id);
        if (request is null) return NotFound();
        // Servis formları ve formlarda düşülen stok hareketleri de birlikte gider (stok geri gelir).
        await this.TrashAsync(request, "Servis talebi", request.Number, "/yonetim/servis/detay/{id}", options: new TrashOptions(Take: new[] { typeof(StockMovement) }));
        TempData["Notice"] = "Servis talebi çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    // ---- Servis formu (ziyaret) ----

    [HttpGet("ziyaret/ekle/{requestId:int}")]
    public async Task<IActionResult> CreateVisit(int requestId)
    {
        var request = await LoadAsync(requestId);
        if (request is null) return NotFound();
        ViewBag.Request = request;
        await LoadParts();
        return View("VisitEditor", new ServiceVisitInputVm { Date = request.PlannedOn ?? KarakusAluminyum.Web.Services.Documents.PrintDates.Today, Technicians = request.Installer?.Name });
    }

    [HttpPost("ziyaret/ekle/{requestId:int}"), ValidateAntiForgeryToken, RequestSizeLimit(ServiceMedia.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = ServiceMedia.MaxRequestBytes)]
    public async Task<IActionResult> CreateVisit(int requestId, ServiceVisitInputVm input)
    {
        var request = await _db.ServiceRequests.FirstOrDefaultAsync(x => x.Id == requestId);
        if (request is null) return NotFound();
        if (request.Status == ServiceStatus.Cancelled) ModelState.AddModelError(string.Empty, "İptal edilen talebe servis formu eklenemez.");
        var products = await ValidateVisitAsync(input);
        var media = await ReadMediaAsync(input, 0);
        if (!ModelState.IsValid) { ViewBag.Request = await LoadAsync(requestId); await LoadParts(); return View("VisitEditor", input); }

        var visit = new ServiceVisit { Number = await _desk.NextVisitNumberAsync(input.Date), ServiceRequestId = requestId };
        ApplyVisitInput(visit, input, products);
        ApplyMedia(visit, input, media, request, 0);
        _db.ServiceVisits.Add(visit);
        ServiceDesk.ApplyVisit(request, visit);
        await _desk.RecordOnOrderAsync(request.ProductionOrderId, $"Servis formu {visit.Number} ({request.Number}): {ServiceLabels.Label(visit.Result)}.", UserName);
        await _db.SaveChangesAsync();
        if (AddStockUse(visit, products) > 0) await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "ServiceVisit", visit.Id.ToString(), visit.Number);
        TempData["Notice"] = $"Servis formu {visit.Number} kaydedildi. Talep: {ServiceLabels.Label(request.Status)}.";
        return RedirectToAction(nameof(Details), new { id = requestId });
    }

    [HttpGet("ziyaret/duzenle/{id:int}")]
    public async Task<IActionResult> EditVisit(int id)
    {
        var visit = await _db.ServiceVisits.AsNoTracking().Include(x => x.Parts).FirstOrDefaultAsync(x => x.Id == id);
        if (visit is null) return NotFound();
        ViewBag.Request = await LoadAsync(visit.ServiceRequestId);
        ViewBag.Visit = visit;
        ViewBag.Photos = await PhotoListAsync(id);
        await LoadParts();
        return View("VisitEditor", new ServiceVisitInputVm
        {
            Date = visit.Date, ArrivedAt = visit.ArrivedAt, LeftAt = visit.LeftAt, Technicians = visit.Technicians, Findings = visit.Findings, WorkDone = visit.WorkDone,
            Result = visit.Result, LaborCharge = visit.LaborCharge, CustomerNote = visit.CustomerNote, SignedBy = visit.SignedBy,
            Parts = visit.Parts.OrderBy(p => p.SortOrder).Select(p => new ServicePartInput { ProductId = p.ProductId, Description = p.Description, Quantity = p.Quantity, Unit = p.Unit, UnitPrice = p.UnitPrice }).ToList()
        });
    }

    // Parçalar değişince formun stok hareketleri yeniden yazılır; talebin durumu son forma göre güncellenir.
    [HttpPost("ziyaret/duzenle/{id:int}"), ValidateAntiForgeryToken, RequestSizeLimit(ServiceMedia.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = ServiceMedia.MaxRequestBytes)]
    public async Task<IActionResult> EditVisit(int id, ServiceVisitInputVm input)
    {
        var visit = await _db.ServiceVisits.Include(x => x.Parts).Include(x => x.ServiceRequest).ThenInclude(x => x!.Visits).FirstOrDefaultAsync(x => x.Id == id);
        if (visit is null) return NotFound();
        var products = await ValidateVisitAsync(input);
        var photos = await PhotoListAsync(id);
        input.RemovePhotoIds = input.RemovePhotoIds.Where(x => photos.Any(p => p.Id == x)).Distinct().ToList();
        var media = await ReadMediaAsync(input, photos.Count - input.RemovePhotoIds.Count);
        if (!ModelState.IsValid) { ViewBag.Request = await LoadAsync(visit.ServiceRequestId); ViewBag.Visit = visit; ViewBag.Photos = photos; await LoadParts(); return View("VisitEditor", input); }

        _db.ServiceParts.RemoveRange(visit.Parts);
        ApplyVisitInput(visit, input, products);
        foreach (var removed in input.RemovePhotoIds) _db.ServiceVisitPhotos.Remove(new ServiceVisitPhoto { Id = removed, ServiceVisitId = id });
        ApplyMedia(visit, input, media, visit.ServiceRequest!, photos.Where(p => !input.RemovePhotoIds.Contains(p.Id)).Select(p => p.SortOrder + 1).DefaultIfEmpty(0).Max());
        _db.StockMovements.RemoveRange(await _db.StockMovements.Where(x => x.ServiceVisitId == id).ToListAsync());
        AddStockUse(visit, products);
        var request = visit.ServiceRequest!;
        var last = request.Visits.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).First();
        ServiceDesk.ApplyVisit(request, last);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "ServiceVisit", id.ToString(), visit.Number);
        TempData["Notice"] = $"Servis formu {visit.Number} güncellendi.";
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    // Form, parçaları ve düşülen stok hareketleriyle çöp kutusuna gider (stok geri gelir). Açılmış fatura yerinde kalır.
    [HttpPost("ziyaret/sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteVisit(int id)
    {
        var visit = await _db.ServiceVisits.Include(x => x.ServiceRequest).ThenInclude(x => x!.Visits).FirstOrDefaultAsync(x => x.Id == id);
        if (visit is null) return NotFound();
        var request = visit.ServiceRequest!;
        // Talebin durumu kalan son ziyarete göre yeniden belirlenir.
        var last = request.Visits.Where(x => x.Id != id).OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).FirstOrDefault();
        if (last is not null) ServiceDesk.ApplyVisit(request, last);
        else if (request.Status == ServiceStatus.Completed) { request.Status = ServiceStatus.Open; request.CompletedOn = null; }
        await this.TrashAsync(visit, "Servis formu", $"{visit.Number} · {request.Number}", $"/yonetim/servis/detay/{request.Id}", options: new TrashOptions(Take: new[] { typeof(StockMovement) }));
        TempData["Notice"] = "Servis formu çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    private async Task<Dictionary<int, Product>> ValidateVisitAsync(ServiceVisitInputVm input)
    {
        var parts = input.Parts.Where(x => !string.IsNullOrWhiteSpace(x.Description) || x.ProductId is > 0).ToList();
        var productIds = parts.Where(x => x.ProductId is > 0).Select(x => x.ProductId!.Value).Distinct().ToList();
        var products = await _db.Products.Where(x => productIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        if (products.Count != productIds.Count) ModelState.AddModelError(string.Empty, "Parçalardaki stok kartlarından biri bulunamadı.");
        foreach (var (part, i) in parts.Select((p, i) => (p, i + 1)))
            if (part.Quantity <= 0 || part.UnitPrice < 0) ModelState.AddModelError(string.Empty, $"Parça satırı {i}: miktar 0'dan büyük, fiyat negatif olmamalı.");
        if (input.ArrivedAt is TimeOnly a && input.LeftAt is TimeOnly l && l < a) ModelState.AddModelError(nameof(input.LeftAt), "Çıkış saati varış saatinden önce olamaz.");
        if (!Enum.IsDefined(input.Result)) ModelState.AddModelError(nameof(input.Result), "Geçersiz sonuç.");
        input.Parts = parts;
        return products;
    }

    private sealed record MediaInput(List<ServiceVisitPhoto> Photos, byte[]? Signature);

    // Fotoğraflar ve imza: hatalar forma yazılır. Yüklenen dosyalar hata sonrası tarayıcıda yeniden seçilmelidir; imza formda korunur.
    private async Task<MediaInput> ReadMediaAsync(ServiceVisitInputVm input, int existingPhotos)
    {
        var photos = new List<ServiceVisitPhoto>();
        var files = input.BeforePhotos.Select(f => (f, ServicePhotoStage.Before)).Concat(input.AfterPhotos.Select(f => (f, ServicePhotoStage.After))).Where(x => x.f.Length > 0).ToList();
        if (existingPhotos + files.Count > ServiceMedia.MaxPhotos) ModelState.AddModelError(string.Empty, $"Bir servis formuna en fazla {ServiceMedia.MaxPhotos} fotoğraf eklenebilir.");
        else
            foreach (var (file, stage) in files)
                try { photos.Add(await ServiceMedia.ReadPhotoAsync(file, stage, HttpContext.RequestAborted)); }
                catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        if (photos.Count > 0 && !ModelState.IsValid) ModelState.AddModelError(string.Empty, "Fotoğraflar kaydedilmedi; düzeltip yeniden seçin.");

        byte[]? signature = null;
        if (!input.ClearSignature && !string.IsNullOrWhiteSpace(input.Signature))
            try { signature = ServiceMedia.ParseSignature(input.Signature.Trim()); }
            catch (InvalidOperationException ex) { ModelState.AddModelError(nameof(input.Signature), ex.Message); input.Signature = null; }
        return new MediaInput(photos, signature);
    }

    private static void ApplyMedia(ServiceVisit visit, ServiceVisitInputVm input, MediaInput media, ServiceRequest request, int nextSort)
    {
        foreach (var (photo, i) in media.Photos.Select((p, i) => (p, i))) { photo.SortOrder = nextSort + i; visit.Photos.Add(photo); }
        if (input.ClearSignature) (visit.CustomerSignature, visit.SignedBy, visit.SignedUtc) = (null, null, null);
        else if (media.Signature is not null) (visit.CustomerSignature, visit.SignedUtc) = (media.Signature, DateTime.UtcNow);
        if (visit.CustomerSignature is not null) visit.SignedBy = string.IsNullOrWhiteSpace(input.SignedBy) ? request.ContactName ?? visit.SignedBy : input.SignedBy.Trim();
    }

    public sealed record PhotoItem(int Id, ServicePhotoStage Stage, int SortOrder, int Width, int Height);

    private Task<List<PhotoItem>> PhotoListAsync(int visitId) => _db.ServiceVisitPhotos.AsNoTracking().Where(x => x.ServiceVisitId == visitId)
        .OrderBy(x => x.Stage).ThenBy(x => x.SortOrder).Select(x => new PhotoItem(x.Id, x.Stage, x.SortOrder, x.Width, x.Height)).ToListAsync();

    // Fotoğraflar yalnızca panelden görülür (müşterinin evi); tarayıcı kendi önbelleğinde tutabilir.
    [HttpGet("foto/{id:int}")]
    public async Task<IActionResult> Photo(int id)
    {
        var photo = await _db.ServiceVisitPhotos.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Data, x.ContentType }).FirstOrDefaultAsync();
        if (photo is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(photo.Data, photo.ContentType);
    }

    private static void ApplyVisitInput(ServiceVisit visit, ServiceVisitInputVm input, Dictionary<int, Product> products)
    {
        Product? Card(ServicePartInput p) => p.ProductId is int id ? products.GetValueOrDefault(id) : null;
        (visit.Date, visit.ArrivedAt, visit.LeftAt, visit.Technicians, visit.Findings, visit.WorkDone, visit.Result, visit.LaborCharge, visit.CustomerNote) =
            (input.Date, input.ArrivedAt, input.LeftAt, input.Technicians?.Trim(), input.Findings?.Trim(), input.WorkDone.Trim(), input.Result, input.LaborCharge, input.CustomerNote?.Trim());
        visit.Parts = input.Parts.Select((p, i) => new ServicePart
        {
            SortOrder = i, ProductId = Card(p)?.Id, Description = string.IsNullOrWhiteSpace(p.Description) ? Card(p)!.Name : p.Description.Trim(), Quantity = p.Quantity,
            Unit = string.IsNullOrWhiteSpace(p.Unit) ? Card(p)?.Unit ?? "Adet" : p.Unit.Trim(), UnitPrice = p.UnitPrice
        }).ToList();
    }

    // Stok kartlı parçalar ziyaret tarihiyle stoktan düşer (faturaya stok kartı bağlanmaz, yoksa onayda ikinci kez düşerdi).
    private int AddStockUse(ServiceVisit visit, Dictionary<int, Product> products)
    {
        var used = visit.Parts.Where(p => p.ProductId is int id && products[id].Kind == ProductKind.Stock).ToList();
        foreach (var part in used)
            _db.StockMovements.Add(new StockMovement { ProductId = part.ProductId!.Value, Date = visit.Date, Kind = StockMovementKind.ServiceUse, Quantity = -part.Quantity, ServiceVisitId = visit.Id, Note = $"Servis: {visit.Number}" });
        return used.Count;
    }

    // Ücretli servis: parçalar ve işçilik taslak satış faturası olur. Satırlar stok kartına bağlanmaz (parça ziyarette düşüldü).
    [HttpPost("fatura/{visitId:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateInvoice(int visitId)
    {
        var visit = await _db.ServiceVisits.Include(x => x.Parts).Include(x => x.ServiceRequest).FirstOrDefaultAsync(x => x.Id == visitId);
        if (visit is null) return NotFound();
        var request = visit.ServiceRequest!;
        if (visit.InvoiceId is int existing && await _db.Invoices.AnyAsync(x => x.Id == existing && x.Status != InvoiceStatus.Cancelled))
        {
            TempData["Notice"] = "Bu servis formunun faturası zaten açılmış.";
            return RedirectToAction(nameof(Details), new { id = request.Id });
        }
        var productIds = visit.Parts.Where(x => x.ProductId != null).Select(x => x.ProductId!.Value).ToList();
        var vat = await _db.Products.Where(x => productIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.VatRate);
        var lines = visit.Parts.Where(p => p.UnitPrice > 0).OrderBy(p => p.SortOrder)
            .Select(p => (Description: p.Description, p.Quantity, p.Unit, p.UnitPrice, Vat: p.ProductId is int id ? vat.GetValueOrDefault(id, 20m) : 20m)).ToList();
        if (visit.LaborCharge > 0) lines.Add(("Servis işçiliği", 1, "Hizmet", visit.LaborCharge, 20m));
        if (lines.Count == 0)
        {
            TempData["Notice"] = "Bu servis formunda ücretli kalem yok.";
            return RedirectToAction(nameof(Details), new { id = request.Id });
        }
        var today = KarakusAluminyum.Web.Services.Documents.PrintDates.Today;
        var invoice = new Invoice
        {
            Kind = InvoiceKind.Sale, Status = InvoiceStatus.Draft, CustomerId = request.CustomerId, Date = today, DueDate = today.AddDays(15), Currency = "TRY", ExchangeRate = 1,
            Notes = $"Servis: {request.Number} / {visit.Number} ({visit.Date:dd.MM.yyyy})."
        };
        invoice.Lines.AddRange(lines.Select((l, i) => new InvoiceLine { SortOrder = i, Description = l.Description, Quantity = l.Quantity, Unit = l.Unit, UnitPrice = l.UnitPrice, VatRate = l.Vat }));
        KarakusAluminyum.Web.Services.Accounting.InvoiceRules.Calculate(invoice);
        _db.Invoices.Add(invoice);
        await _db.SaveChangesAsync();
        visit.InvoiceId = invoice.Id;
        await _desk.RecordOnOrderAsync(request.ProductionOrderId, $"Servis formu {visit.Number} için satış faturası taslağı açıldı.", UserName);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "Invoice", invoice.Id.ToString(), $"Servis {visit.Number}");
        TempData["Notice"] = $"Taslak satış faturası açıldı ({lines.Count} kalem, {invoice.GrandTotal:#,0.00} TL). Muhasebede onaylanınca kesinleşir."
            + (request.Warranty == ServiceWarranty.InWarranty ? " Not: talep garanti kapsamında işaretli." : "");
        return RedirectToAction(nameof(Details), new { id = request.Id });
    }

    private async Task LoadParts() => ViewBag.Products = await _db.Products.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).ThenBy(x => x.Name).ToListAsync();

    // ---- Çıktılar ----

    [HttpGet("yazdir/{id:int}")]
    public async Task<IActionResult> PrintRequest(int id)
    {
        var request = await LoadAsync(id);
        if (request is null) return NotFound();
        await LoadPrint(request);
        return View("RequestPrint", request);
    }

    [HttpGet("form/{visitId:int}")]
    public async Task<IActionResult> PrintVisit(int visitId)
    {
        var visit = await _db.ServiceVisits.AsNoTracking().Include(x => x.Parts).FirstOrDefaultAsync(x => x.Id == visitId);
        if (visit is null) return NotFound();
        var request = await LoadAsync(visit.ServiceRequestId);
        await LoadPrint(request!);
        ViewBag.Request = request;
        ViewBag.Photos = await PhotoListAsync(visitId);
        return View("VisitPrint", visit);
    }

    // Boş servis formu: talepsiz, sahada elle doldurmak için.
    [HttpGet("bos-form")]
    public async Task<IActionResult> BlankForm()
    {
        ViewBag.Template = await KarakusAluminyum.Web.Services.Documents.DocumentViews.CurrentTemplateAsync(_db, KarakusAluminyum.Web.Models.Documents.DocumentKinds.Contract);
        return View("BlankPrint");
    }

    private async Task LoadPrint(ServiceRequest request)
    {
        ViewBag.Template = await KarakusAluminyum.Web.Services.Documents.DocumentViews.CurrentTemplateAsync(_db, KarakusAluminyum.Web.Models.Documents.DocumentKinds.Contract);
        ViewBag.Pozlar = (await _desk.OrderPozlarAsync(request.ProductionOrderId)).Where(x => ServiceDesk.ParsePozIds(request.PozIds).Contains(x.Id)).ToList();
        ViewBag.WarrantyEnds = ServiceDesk.WarrantyEnds(request.ProductionOrder?.DeliveredOn, await _desk.WarrantyYearsAsync(request.ProductionOrder));
    }

    private Task<ServiceRequest?> LoadAsync(int id) => _db.ServiceRequests.AsNoTracking()
        .Include(x => x.Customer).Include(x => x.Installer).Include(x => x.ProductionOrder).ThenInclude(x => x!.DrawingList)
        .Include(x => x.Visits).ThenInclude(x => x.Parts).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);

    private async Task Validate(ServiceRequestInputVm input)
    {
        if (!await _db.Customers.AnyAsync(x => x.Id == input.CustomerId && x.PartyType != PartyType.Supplier)) ModelState.AddModelError(nameof(input.CustomerId), "Müşteri seçin.");
        if (input.ProductionOrderId is int orderId && !await _db.ProductionOrders.AnyAsync(x => x.Id == orderId && x.CustomerId == input.CustomerId))
            ModelState.AddModelError(nameof(input.ProductionOrderId), "Seçilen sipariş bu müşteriye ait değil.");
        if (input.InstallerId is int installer && !await _db.Installers.AnyAsync(x => x.Id == installer)) ModelState.AddModelError(nameof(input.InstallerId), "Ekip bulunamadı.");
        if (!ServiceLabels.Channels.Contains(input.Channel)) input.Channel = ServiceLabels.Channels[0];
        if (!ServiceLabels.Categories.Contains(input.Category)) input.Category = "Diğer";
        if (!Enum.IsDefined(input.Warranty)) ModelState.AddModelError(nameof(input.Warranty), "Geçersiz garanti durumu.");
        if (input.PlannedOn is DateOnly planned && planned < input.ReceivedOn) ModelState.AddModelError(nameof(input.PlannedOn), "Ziyaret tarihi talep tarihinden önce olamaz.");
        var valid = (await _desk.OrderPozlarAsync(input.ProductionOrderId)).Select(x => x.Id).ToHashSet();
        input.PozIds = input.PozIds.Where(valid.Contains).Distinct().ToList();
    }

    private static void Apply(ServiceRequest request, ServiceRequestInputVm input)
    {
        request.CustomerId = input.CustomerId;
        request.ProductionOrderId = input.ProductionOrderId;
        request.ReceivedOn = input.ReceivedOn;
        request.Channel = input.Channel;
        request.Category = input.Category;
        request.Urgent = input.Urgent;
        request.ContactName = input.ContactName?.Trim();
        request.ContactPhone = input.ContactPhone?.Trim();
        request.Address = input.Address?.Trim();
        request.PozIds = input.PozIds.Count == 0 ? null : string.Join(",", input.PozIds);
        request.Complaint = input.Complaint.Trim();
        request.Warranty = input.Warranty;
        request.PlannedOn = input.PlannedOn;
        request.PlannedAt = input.PlannedOn is null ? null : input.PlannedAt;
        request.InstallerId = input.InstallerId;
        request.Notes = input.Notes?.Trim();
        // Ziyaret tarihi verilen açık talep "planlandı" olur; tarih kaldırılırsa tekrar açılır.
        if (request.Status is ServiceStatus.Open or ServiceStatus.Scheduled) request.Status = input.PlannedOn is null ? ServiceStatus.Open : ServiceStatus.Scheduled;
        request.UpdatedUtc = DateTime.UtcNow;
    }

    private async Task LoadOptions(int? orderId)
    {
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().Where(x => x.PartyType != PartyType.Supplier).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        var orders = await _db.ProductionOrders.AsNoTracking().OrderByDescending(x => x.Status == OrderStatus.Delivered).ThenByDescending(x => x.Id).Take(500)
            .Select(x => new { x.Id, x.CustomerId, x.OrderNumber, Customer = x.Customer!.Name, x.Title, x.DeliveredOn }).ToListAsync();
        ViewBag.Orders = orders.Select(x => new OrderOption(x.Id, x.CustomerId, $"{x.OrderNumber} · {x.Customer} · {x.Title}" + (x.DeliveredOn is DateOnly d ? $" (teslim {d:dd.MM.yyyy})" : ""))).ToList();
        ViewBag.Installers = new SelectList(await _db.Installers.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.OrderPozlar = await _desk.OrderPozlarAsync(orderId);
    }
}
