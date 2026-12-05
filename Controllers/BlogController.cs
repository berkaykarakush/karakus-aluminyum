using KarakusAluminyum.Web.Data;
using KarakusAluminyum.Web.Models;
using KarakusAluminyum.Web.Services;
using KarakusAluminyum.Web.Services.Seo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace KarakusAluminyum.Web.Controllers;
[Route("blog")]
public class BlogController : Controller
{
    private readonly AppDbContext _db;
    private readonly SiteSettingsProvider _settings;
    public BlogController(AppDbContext db, SiteSettingsProvider settings) { _db=db; _settings=settings; }
    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        if (!(await _settings.GetAsync()).IsBlogEnabled) return NotFound();
        var rows = await _db.BlogPosts.AsNoTracking().Where(x=>x.IsPublished).OrderByDescending(x=>x.PublishedUtc).ToListAsync();
        ViewData["Seo"] = new SeoViewModel { Title="Bilgi Merkezi | Karakuş Alüminyum", Description="Doğrama, cam, cam balkon ve otomatik kapı seçimi hakkında uygulamadan beslenen rehberler ve teknik bilgiler.", CanonicalPath="/blog", PageType="CollectionPage", Breadcrumbs=new[]{("Bilgi Merkezi","/blog")}, Schema=new[]{SchemaNodes.ItemList("/blog", rows.Select(x=>("/blog/"+x.Slug,x.Title)))} };
        return View(rows);
    }
    [HttpGet("{slug}")]
    public async Task<IActionResult> Detail(string slug)
    {
        if (!(await _settings.GetAsync()).IsBlogEnabled) return NotFound();
        var post=await _db.BlogPosts.AsNoTracking().FirstOrDefaultAsync(x=>x.IsPublished && x.Slug==slug);
        if(post is null) return NotFound();
        ViewData["Seo"] = new SeoViewModel { Title=string.IsNullOrWhiteSpace(post.SeoTitle)?post.Title:post.SeoTitle, Description=string.IsNullOrWhiteSpace(post.SeoDescription)?post.Summary:post.SeoDescription, CanonicalPath="/blog/"+post.Slug, ImagePath=post.Image, Type="article", PublishedUtc=post.PublishedUtc??post.CreatedUtc, ModifiedUtc=post.UpdatedUtc, Breadcrumbs=new[]{("Bilgi Merkezi","/blog"),(post.Title,"/blog/"+post.Slug)}, Schema=new[]{SchemaNodes.Article(post,"/blog/"+post.Slug)} };
        ViewData["TrackEvent"] = "view_article"; ViewData["TrackLabel"] = post.Title; ViewData["TrackId"] = slug;
        return View("Detail",post);
    }
}
