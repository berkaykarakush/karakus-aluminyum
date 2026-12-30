using Xunit;

namespace KarakusAluminyum.Tests;

// Yönetim menüsü: aynı öneki paylaşan bağlantılardan yalnızca en özel olanı seçili görünür.
[Collection("postgres")]
public sealed class AdminLayoutTests(PostgresFixture postgres)
{
    [Theory]
    [InlineData("/yonetim/siparisler", "Siparişler")]
    [InlineData("/yonetim/siparisler/planlama", "Üretim planı")]
    [InlineData("/yonetim/siparisler/montajcilar", "Montajcılar")]
    [InlineData("/yonetim/cizim/sistemler", "Profil sistemleri")]
    [InlineData("/yonetim/cizim", "Çizim listeleri")]
    public async Task ExactlyOneMenuLink_IsCurrent(string url, string text)
    {
        var (client, _) = await QuoteDocumentTests.AdminAsync(postgres.Shared);
        var html = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync(url));
        var current = html.Split("aria-current=\"page\"").Skip(1).ToList();
        var only = Assert.Single(current);
        Assert.StartsWith($"><span>{text}</span>", only);
    }

    // Menü sadeleşse de hiçbir ekran ulaşılmaz kalmaz: her sayfa bölüm sekmesinde veya "Daha fazla" menüsündedir ve açılır.
    [Fact]
    public async Task EveryMenuPage_IsListedOnce_AndOpens()
    {
        var (client, _) = await QuoteDocumentTests.AdminAsync(postgres.Shared);
        var home = await client.GetStringAsync("/yonetim");
        var jump = home[home.IndexOf("id=\"admin-jump\"", StringComparison.Ordinal)..];
        jump = jump[..jump.IndexOf("</nav>", StringComparison.Ordinal)];
        var pages = System.Text.RegularExpressions.Regex.Matches(jump, "href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(pages.Distinct().Count(), pages.Count);
        Assert.True(pages.Count >= 47, $"Menüde yalnızca {pages.Count} sayfa var.");
        foreach (var page in pages)
        {
            var response = await client.GetAsync(page);
            if (response.StatusCode == System.Net.HttpStatusCode.Redirect && !response.Headers.Location!.ToString().Contains("yonetim-giris")) response = await client.GetAsync(response.Headers.Location);
            Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK, $"{page} açılmadı ({(int)response.StatusCode}).");
        }
    }
}
