namespace KarakusAluminyum.Web.Models;

// Müteahhitlere yönelik /santiye sayfasının metinleri. Sayfa ile Markdown/llms çıktısı aynı kaynaktan beslenir.
public static class ConstructionPage
{
    public const string Path = "/santiye";
    public const string Title = "Şantiye Projeleri";
    public const string Heading = "Şantiyenizin doğrama, korkuluk ve cephe işleri tek elden.";
    public const string Intro = "Müteahhitler, yapı firmaları ve mimarlar için konut ve ticari projelerin alüminyum işlerini çizimden teslim tutanağına kadar yürütüyoruz.";
    public const string SeoTitle = "Müteahhitlere Doğrama, Korkuluk ve Cephe | Karakuş Alüminyum";
    public const string SeoDescription = "İzmir'deki şantiyeler için alüminyum ve PVC doğrama, balkon korkuluğu ve cephe işleri. Mimari projenizi gönderin, tek teklifte toplayalım.";

    public static readonly (string Title, string Text)[] Reasons =
    {
        ("Tek muhatap", "Doğrama, korkuluk ve cepheyi aynı firma üstlenince renk, kot ve montaj sırası için ekipler arasında gidip gelmezsiniz."),
        ("Poz bazlı takip", "Her açıklığın bir poz numarası olur. Teklif, imalat, sevk ve montaj aynı liste üzerinden konuşulur."),
        ("Belgeli teslim", "Sevk belgesi, eksik listesi ve teslim tutanağıyla neyin tamamlandığı, neyin kaldığı yazılı olarak bellidir.")
    };

    public static readonly (string Title, string Text)[] Steps =
    {
        ("Proje incelemesi", "Kat planı, görünüş ve şartnameyi inceliyor, eksik bilgileri size soruyoruz."),
        ("Poz listesi ve teklif", "Ölçü, adet, açılım, cam ve rengi listeliyor; doğrama, korkuluk ve cepheyi tek teklifte sunuyoruz."),
        ("Yerinde ölçü", "Kaba yapı hazır olunca ölçüleri şantiyede alıyor, projeyle farklarını imalattan önce paylaşıyoruz."),
        ("İmalat", "Onaylanan listeye göre imalatı planlıyor, siparişin durumunu poz bazında izliyoruz."),
        ("Sevk ve montaj", "Blok ve kat sırasını şantiye programınıza göre belirliyor, sevkiyatı belgeyle yapıyoruz."),
        ("Teslim ve sonrası", "Eksikleri listeleyip kapatıyor, teslim tutanağı düzenliyoruz. Servis talepleriniz için de yanınızdayız.")
    };

    public static readonly string[] Documents =
    {
        "Mimari kat planları ve cephe görünüşleri (PDF veya DWG)",
        "Varsa doğrama listesi ve teknik şartname",
        "Blok, kat ve daire sayısı",
        "Şantiyenin konumu ve bugünkü aşaması",
        "Planlanan montaj ve teslim dönemi"
    };

    public const string RenewalTitle = "Kentsel dönüşüm projelerinde doğramayı erken planlayın.";
    public const string RenewalText = "İzmir'deki riskli yapıların yenilenmesine yönelik destek kararı 26 Aralık 2026'da Resmî Gazete'de yayımlandı ve ödemeler inşaatın aşamalarına bağlandı. Doğrama, korkuluk ve cephe kararını kaba inşaat sürerken netleştirmek, sonraki aşamalarda beklemeyi azaltır. Desteğin güncel koşulları için resmî duyuruları esas alın; biz işin alüminyum tarafını programınıza göre planlayalım.";

    public static string ToMarkdown() =>
        $"{Intro}\n\n" + string.Join("\n\n", Reasons.Select(x => $"### {x.Title}\n\n{x.Text}")) +
        "\n\n## Nasıl çalışıyoruz?\n\n" + string.Join('\n', Steps.Select((x, i) => $"{i + 1}. **{x.Title}:** {x.Text}")) +
        "\n\n## Teklif için ne göndermelisiniz?\n\n" + string.Join('\n', Documents.Select(x => "- " + x)) +
        $"\n\n## {RenewalTitle}\n\n{RenewalText}\n\nTeklif formu: /iletisim";
}
