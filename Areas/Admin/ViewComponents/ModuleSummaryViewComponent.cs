using KarakusAluminyum.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace KarakusAluminyum.Web.Areas.Admin.ViewComponents;

// Liste sayfalarının üstündeki rapor özeti: tarih aralığı, temel sayılar, ayrıntılı rapor / CSV / yazdır bağlantıları.
// Aralık "rapor" önekli sorgu değerlerinden okunur; listenin kendi filtreleri etkilenmez.
public sealed class ModuleSummaryViewComponent : ViewComponent
{
    private readonly ModuleReportService _reports;
    public ModuleSummaryViewComponent(ModuleReportService reports) => _reports = reports;

    public async Task<IViewComponentResult> InvokeAsync(string module)
    {
        var definition = ModuleReports.Find(module);
        if (definition is null || !definition.Allows(UserClaimsPrincipal)) return Content("");
        var q = Request.Query;
        var range = ReportRange.Parse(q["aralik"].FirstOrDefault() ?? "buay", q["bas"].FirstOrDefault(), q["bit"].FirstOrDefault());
        ViewData["Open"] = q.ContainsKey("aralik");
        return View(await _reports.BuildAsync(definition, range));
    }
}
