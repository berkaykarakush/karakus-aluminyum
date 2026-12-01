using System.Text.Json;
using System.Text.RegularExpressions;
using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Models.Drawing;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Documents;
using KarakusAluminyum.Web.Services.Drawing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace KarakusAluminyum.Web.Areas.Admin.Controllers;

// Çizim listeleri: her çizim bir listenin pozudur ve yalnızca listesinin içinde düzenlenir. Ölçüye göre şekildir; teklif ve sözleşmelere eklenir. Sistem seçilen çizimlerin malzeme ve kesim hesabı çıkar.
[Area("Admin"), Authorize(Roles = "Admin,Editor"), Route("yonetim/cizim")]
public sealed class DrawingController : Controller
{
    private const int MaxRows = 200;
    private static readonly JsonSerializerOptions RowJson = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly IAuditService _audit;
    private readonly LengthUnits _units;
    public DrawingController(AppDbContext db, IAuditService audit, LengthUnits units) { _db = db; _audit = audit; _units = units; }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? tur)
    {
        var query = _db.DrawingLists.AsNoTracking().Include(x => x.Customer).Include(x => x.Items).AsQueryable();
        if (ProductCategories.All.Contains(tur)) query = query.Where(x => x.Items.Any(i => i.Category == tur));
        ViewBag.Category = tur;
        return View(await query.OrderByDescending(x => x.UpdatedUtc).Take(500).ToListAsync());
    }

    [HttpGet("ekle")]
    public async Task<IActionResult> Create(string? tur)
    {
        ViewBag.Category = ProductCategories.All.Contains(tur) ? tur : ProductCategories.Aluminum;
        await LoadListOptions();
        return View("ListEditor", new DrawingListInputVm());
    }

    [HttpPost("ekle"), ValidateAntiForgeryToken, RequestSizeLimit(4_000_000)]
    public async Task<IActionResult> Create(DrawingListInputVm input)
    {
        input.Id = 0;
        var list = new DrawingList();
        if (!await ApplyListAsync(list, input))
        {
            await LoadListOptions();
            return View("ListEditor", input);
        }
        _db.DrawingLists.Add(list);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("create", "DrawingList", list.Id.ToString(), $"{list.Name}; {list.Items.Count} çizim");
        TempData["Notice"] = $"Liste kaydedildi: {list.Items.Count} çizim.";
        return RedirectToAction(nameof(Details), new { id = list.Id });
    }

    // Pozlar Ercom'daki sipariş ekranı gibi tek ekranda düzenlenir: liste solda, seçili pozun çizimi editörde.
    [HttpGet("duzenle/{id:int}")]
    public async Task<IActionResult> Edit(int id, int? poz)
    {
        var list = await _db.DrawingLists.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id);
        if (list is null) return NotFound();
        await LoadListOptions();
        ViewBag.SelectedPoz = poz;
        return View("ListEditor", new DrawingListInputVm
        {
            Id = list.Id, Name = list.Name, CustomerId = list.CustomerId, Notes = list.Notes,
            ItemsJson = JsonSerializer.Serialize(list.Items.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => new DrawingRowInput
            {
                Id = x.Id, Category = x.Category, BrandId = x.BrandId, ProfileSystemId = x.ProfileSystemId, Name = x.Name, WidthMm = x.WidthMm, HeightMm = x.HeightMm, Quantity = x.Quantity,
                ColorHex = x.ColorHex, Shape = x.Shape, ShapeParamMm = x.ShapeParamMm, LayoutJson = x.LayoutJson, ParamsJson = x.ParamsJson, GlassSpec = x.GlassSpec, Notes = x.Notes
            }), RowJson)
        });
    }

    [HttpPost("duzenle/{id:int}"), ValidateAntiForgeryToken, RequestSizeLimit(4_000_000)]
    public async Task<IActionResult> Edit(int id, DrawingListInputVm input)
    {
        var list = await _db.DrawingLists.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id);
        if (list is null) return NotFound();
        input.Id = id;
        if (!await ApplyListAsync(list, input))
        {
            await LoadListOptions();
            return View("ListEditor", input);
        }
        list.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("update", "DrawingList", id.ToString(), $"{list.Name}; {list.Items.Count} çizim");
        TempData["Notice"] = $"Liste kaydedildi: {list.Items.Count} çizim.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("detay/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var list = await _db.DrawingLists.AsNoTracking().Include(x => x.Customer).Include(x => x.Items).ThenInclude(x => x.Brand)
            .Include(x => x.Items).ThenInclude(x => x.ProfileSystem).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (list is null) return NotFound();
        var materials = DrawingMaterials.Build(list.Items.OrderBy(x => x.SortOrder).ThenBy(x => x.Id));
        ViewBag.Materials = materials;
        ViewBag.Quotes = await _db.Quotes.AsNoTracking().Where(x => x.DrawingListId == id).OrderByDescending(x => x.CreatedUtc).ToListAsync();
        ViewBag.Orders = await _db.ProductionOrders.AsNoTracking().Where(x => x.DrawingListId == id).OrderByDescending(x => x.Id).ToListAsync();
        ViewData["Qr"] = DocumentLinks.Qr(Request, DocumentLinks.Drawing, await DocumentLinks.EnsureDrawingAsync(_db, list.Id, list.PublicToken));
        return View(list);
    }

    // QR bağlantısını yeniler: eski QR kodlu çıktılar artık açılmaz.
    [HttpPost("baglantiyi-yenile/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RenewLink(int id)
    {
        if (await _db.DrawingLists.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.PublicToken, DocumentLinks.NewToken())) == 0) return NotFound();
        await _audit.RecordAsync("renew-link", "DrawingList", id.ToString(), "QR bağlantısı yenilendi");
        TempData["Notice"] = "QR bağlantısı yenilendi. Önceki çıktılardaki QR kodu artık açılmaz; listeyi yeniden yazdırın.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("olcu-listesi/{id:int}")]
    public async Task<IActionResult> Measurements(int id)
    {
        var list = await _db.DrawingLists.AsNoTracking().Include(x => x.Customer).Include(x => x.Items).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (list is null) return NotFound();
        ViewBag.Surveyors = await DocumentPeople.SurveyorsAsync(_db, id, Array.Empty<int>());
        return View(list);
    }

    // Eski tek çizim bağlantıları (arama, kayıtlı yer imleri) pozun listesinde açılır.
    [HttpGet("poz/{id:int}")]
    public async Task<IActionResult> OpenPoz(int id)
    {
        var listId = await _db.WindowDesigns.Where(x => x.Id == id).Select(x => (int?)x.DrawingListId).FirstOrDefaultAsync();
        return listId is null ? NotFound() : Redirect($"/yonetim/cizim/duzenle/{listId}?poz={id}");
    }

    // Editörün canlı özeti: ölçü ve maliyet her zaman sunucuda hesaplanır.
    [HttpPost("hesapla"), ValidateAntiForgeryToken, RequestSizeLimit(256_000)]
    public async Task<IActionResult> Calculate([FromBody] DesignInputVm input)
    {
        var errors = WindowDrawings.Validate(input.Category, input.WidthMm, input.HeightMm, input.Shape, input.ShapeParamMm, input.Quantity, input.LayoutJson, input.ParamsJson);
        if (errors.Count > 0) return BadRequest(new { errors });
        var system = await _db.ProfileSystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.ProfileSystemId && x.Category == input.Category);
        var calculation = system is null ? null : DrawingCalculation.Calculate(input.Category, input.WidthMm, input.HeightMm, input.Shape, input.ShapeParamMm, input.Quantity, input.LayoutJson, input.ParamsJson, system);
        return calculation is null ? BadRequest(new { errors = new[] { "Profil sistemi veya çizim verisi geçersiz." } }) : Json(ToResponse(calculation));
    }

    [HttpGet("imalat/{id:int}")]
    public async Task<IActionResult> Manufacturing(int id)
    {
        var row = await _db.WindowDesigns.AsNoTracking().Include(x => x.Customer).Include(x => x.ProfileSystem).Include(x => x.Brand).FirstOrDefaultAsync(x => x.Id == id);
        if (row is null) return NotFound();
        if (row.ProfileSystem is null)
        {
            TempData["Notice"] = "İmalat föyü için önce poza bir profil sistemi seçin.";
            return Redirect($"/yonetim/cizim/duzenle/{row.DrawingListId}?poz={id}");
        }
        var calculation = DrawingCalculation.Calculate(row, row.ProfileSystem);
        if (calculation is null) return BadRequest();

        ViewBag.Calculation = calculation;
        ViewBag.Plans = calculation.IsValid ? DrawingMaterials.Plans(new[] { (row, calculation) }, row.ProfileSystem) : new List<BarPlan>();
        ViewBag.GlassLists = new SelectList(await _db.GlassLists.AsNoTracking().OrderByDescending(x => x.UpdatedUtc).Take(100).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        return View(row);
    }

    // Birden çok çizimi aynı boy profillerinden keser; sistemler ayrı ayrı planlanır. Sistemsiz çizim atlanır.
    [HttpGet("optimizasyon")]
    public async Task<IActionResult> Optimization([FromQuery] int[] ids)
    {
        var rows = await _db.WindowDesigns.AsNoTracking().Include(x => x.ProfileSystem).Where(x => ids.Contains(x.Id) && x.ProfileSystemId != null).ToListAsync();
        if (rows.Count == 0)
        {
            TempData["Notice"] = "Optimizasyon için profil sistemi seçilmiş en az bir çizim seçin.";
            return RedirectToAction(nameof(Index));
        }

        var groups = new List<(ProfileSystem System, List<WindowDesign> Designs, List<BarPlan> Plans)>();
        foreach (var group in rows.GroupBy(x => x.ProfileSystemId))
        {
            var system = group.First().ProfileSystem!;
            var calculated = new List<(WindowDesign, WindowCalculation)>();
            foreach (var row in group)
            {
                var calculation = DrawingCalculation.Calculate(row, system);
                if (calculation is { IsValid: true }) calculated.Add((row, calculation));
            }
            groups.Add((system, calculated.Select(x => x.Item1).ToList(), DrawingMaterials.Plans(calculated, system)));
        }
        return View(groups);
    }

    [HttpPost("kopyala/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Copy(int id)
    {
        var list = await _db.DrawingLists.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id);
        if (list is null) return NotFound();
        var name = list.Name + " (kopya)";
        var copy = new DrawingList
        {
            Name = name.Length > 160 ? name[..160] : name, CustomerId = list.CustomerId, Notes = list.Notes,
            Items = list.Items.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => new WindowDesign
            {
                Name = x.Name, CustomerId = x.CustomerId, SortOrder = x.SortOrder, BrandId = x.BrandId, Category = x.Category, ProfileSystemId = x.ProfileSystemId, ParamsJson = x.ParamsJson, ColorHex = x.ColorHex,
                WidthMm = x.WidthMm, HeightMm = x.HeightMm, Shape = x.Shape, ShapeParamMm = x.ShapeParamMm, Quantity = x.Quantity, LayoutJson = x.LayoutJson, GlassSpec = x.GlassSpec, Notes = x.Notes
            }).ToList()
        };
        _db.DrawingLists.Add(copy);
        await _db.SaveChangesAsync();
        await _audit.RecordAsync("copy", "DrawingList", copy.Id.ToString(), copy.Name);
        return RedirectToAction(nameof(Edit), new { id = copy.Id });
    }

    [HttpPost("sil/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var list = await _db.DrawingLists.FindAsync(id);
        if (list is null) return NotFound();
        await this.TrashAsync(list, "Çizim listesi", list.Name, "/yonetim/cizim/detay/{id}");
        TempData["Notice"] = "Çizim listesi çöp kutusuna taşındı; 30 gün içinde geri yüklenebilir.";
        return RedirectToAction(nameof(Index));
    }

    // Satırların tamamı geçerli olmalıdır: hatalar satır numarasıyla bildirilir ve hiçbiri kaydedilmez.
    private async Task<bool> ApplyListAsync(DrawingList list, DrawingListInputVm input)
    {
        List<DrawingRowInput>? rows = null;
        try { rows = JsonSerializer.Deserialize<List<DrawingRowInput>>(input.ItemsJson, RowJson); }
        catch (JsonException) { }
        if (rows is null) ModelState.AddModelError(nameof(input.ItemsJson), "Çizim satırları okunamadı.");
        else if (rows.Count == 0) ModelState.AddModelError(nameof(input.ItemsJson), "Listede en az bir çizim olmalıdır.");
        else if (rows.Count > MaxRows) ModelState.AddModelError(nameof(input.ItemsJson), $"Bir listede en fazla {MaxRows} çizim olabilir.");
        if (input.CustomerId is not null && !await _db.Customers.AnyAsync(x => x.Id == input.CustomerId))
            ModelState.AddModelError(nameof(input.CustomerId), "Geçerli bir müşteri seçin.");
        if (!ModelState.IsValid) return false;

        // Yeni satıra türünün ilk aktif sistemi atanır; çizimden değiştirilebilir.
        var systems = (await _db.ProfileSystems.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync()).GroupBy(x => x.Category).ToDictionary(g => g.Key, g => g.First().Id);
        var brands = await _db.Brands.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Category);
        var existing = list.Items.ToDictionary(x => x.Id);
        var used = rows!.Where(x => !string.IsNullOrWhiteSpace(x.Name)).Select(x => x.Name!.Trim()).ToHashSet();
        var nextName = 1;
        var kept = new List<WindowDesign>();
        for (var i = 0; i < rows.Count; i++)
        {
            var item = rows[i];
            WindowDesign? current = null;
            if (item.Id is not null && !existing.TryGetValue(item.Id.Value, out current))
            {
                ModelState.AddModelError(string.Empty, $"Poz {i + 1}: Bu poz listeye ait değil.");
                continue;
            }
            // Kayıtlı pozun türü değişmez. Şekil yazılmamışsa (toplu ekleme, eski istemci) kayıtlı şekil korunur.
            var category = current?.Category ?? item.Category;
            var window = ProductCategories.IsWindow(category);
            var shape = !window ? WindowShapes.Rect : string.IsNullOrEmpty(item.Shape) ? current?.Shape ?? WindowShapes.Rect : item.Shape;
            var shapeParam = shape == WindowShapes.Rect ? 0 : string.IsNullOrEmpty(item.Shape) ? current?.ShapeParamMm ?? 0 : item.ShapeParamMm;
            // Sistem 0 gönderilirse poz sistemsiz kalır; boşsa kayıtlı sistemi, yeni pozda türün ilk aktif sistemini alır.
            var systemId = item.ProfileSystemId == 0 ? null : item.ProfileSystemId ?? current?.ProfileSystemId ?? (systems.TryGetValue(category, out var found) ? found : null);
            // Sistemsiz kaydedilmiş eski çizim, otomatik atanan sistemin kuralına uymuyor diye kaydı engellemez; sistemsiz kalır.
            if (current is { ProfileSystemId: null } && item.ProfileSystemId is null && systemId is not null
                && (await ErrorsAsync(category, item.WidthMm, item.HeightMm, shape, shapeParam, item.Quantity, item.LayoutJson, item.ParamsJson, systemId)).Count > 0) systemId = null;

            var errors = await ErrorsAsync(category, item.WidthMm, item.HeightMm, shape, shapeParam, item.Quantity, item.LayoutJson, item.ParamsJson, systemId);
            if (item.BrandId is not null && (!brands.TryGetValue(item.BrandId.Value, out var brandCategory) || brandCategory != category)) errors.Add("Bu ürün türüne ait geçerli bir marka seçin.");
            if (!string.IsNullOrEmpty(item.ColorHex) && !Regex.IsMatch(item.ColorHex, "^#[0-9a-fA-F]{6}$")) errors.Add("Geçersiz renk.");
            if (item.Name?.Trim().Length > 160) errors.Add("Ad en fazla 160 karakter olabilir.");
            if (item.GlassSpec?.Trim().Length > 60) errors.Add("Cam tanımı en fazla 60 karakter olabilir.");
            if (item.Notes?.Trim().Length > 1000) errors.Add("Not en fazla 1000 karakter olabilir.");
            foreach (var error in errors) ModelState.AddModelError(string.Empty, $"Poz {i + 1}: {error}");
            if (errors.Count > 0) continue;

            var name = item.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                do name = $"Poz {nextName++}"; while (!used.Add(name));
            }
            var row = current ?? new WindowDesign { Category = category };
            row.Name = name;
            row.Shape = shape;
            row.ShapeParamMm = shapeParam;
            row.GlassSpec = window && !string.IsNullOrWhiteSpace(item.GlassSpec) ? item.GlassSpec.Trim() : null;
            // Not yazılmamış eski istemciden gelen kayıt notu silmez.
            if (item.Notes is not null) row.Notes = string.IsNullOrWhiteSpace(item.Notes) ? null : item.Notes.Trim();
            row.SortOrder = i;
            row.CustomerId = input.CustomerId;
            row.BrandId = item.BrandId;
            row.ProfileSystemId = systemId;
            row.ColorHex = string.IsNullOrEmpty(item.ColorHex) ? input.ColorHex : item.ColorHex;
            row.WidthMm = item.WidthMm;
            row.HeightMm = item.HeightMm;
            row.Quantity = item.Quantity;
            row.UpdatedUtc = DateTime.UtcNow;
            if (window) row.LayoutJson = WindowLayout.Serialize(WindowLayout.Parse(item.LayoutJson)!);
            else row.ParamsJson = WindowDrawings.Serialize(WindowDrawings.ParseParams(item.ParamsJson)!);
            kept.Add(row);
        }
        if (!ModelState.IsValid) return false;

        list.Name = input.Name.Trim();
        list.CustomerId = input.CustomerId;
        list.Notes = input.Notes?.Trim();
        foreach (var removed in list.Items.Except(kept).ToList()) _db.WindowDesigns.Remove(removed);
        list.Items = kept;
        return true;
    }

    // Şekil her zaman denetlenir; imalat kuralları sistem seçiliyken.
    private async Task<List<string>> ErrorsAsync(string category, int width, int height, string shape, int shapeParam, int quantity, string? layoutJson, string? paramsJson, int? systemId)
    {
        var errors = WindowDrawings.Validate(category, width, height, shape, shapeParam, quantity, layoutJson, paramsJson);
        if (errors.Count > 0 || systemId is null) return errors;
        var system = await _db.ProfileSystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == systemId && x.Category == category);
        if (system is null) { errors.Add("Bu ürün türüne ait geçerli bir profil sistemi seçin."); return errors; }
        var calculation = DrawingCalculation.Calculate(category, width, height, shape, shapeParam, quantity, layoutJson, paramsJson, system);
        if (calculation is null) errors.Add("Çizim verisi okunamadı.");
        else errors.AddRange(calculation.Errors);
        return errors;
    }

    private static object ToResponse(WindowCalculation c) => new
    {
        errors = c.Errors, warnings = c.Warnings, cuts = c.Cuts, glassCount = c.Glass.Sum(g => g.Count), hardware = c.Hardware,
        profileCost = c.ProfileCost, panelCost = c.PanelCost, hardwareCost = c.HardwareCost, laborCost = c.LaborCost,
        unitCost = c.UnitCost, unitPrice = c.UnitPrice, totalPrice = c.TotalPrice
    };

    private async Task LoadListOptions()
    {
        ViewBag.Customers = new SelectList(await _db.Customers.AsNoTracking().Where(x => x.Status != CustomerStatus.Passive).OrderBy(x => x.Name).Select(x => new { x.Id, x.Name }).ToListAsync(), "Id", "Name");
        ViewBag.Brands = await _db.Brands.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
        ViewBag.Systems = await _db.ProfileSystems.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
    }
}
