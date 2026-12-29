using System.Net;
using System.Text.RegularExpressions;

namespace KarakusAluminyum.Web.Services;

public enum SettingKind { Text, LongText, Toggle }

public sealed record SettingDefinition(string Key, string Group, string Label, string Default, SettingKind Kind = SettingKind.Text, string? Help = null, string? Pattern = null, string? PatternError = null);

// Panelde yönetilen tüm site ayarları. Değerler veritabanındadır; burası yalnızca başlangıç değeri ve form tanımıdır.
public static class SiteSettingCatalog
{
    public const string ContactGroup = "İletişim bilgileri";
    public const string SeoGroup = "Site, SEO ve sosyal medya";
    public const string AnalyticsGroup = "Analitik ve çerezler";
    public const string HomeGroup = "Ana sayfa metinleri";
    public const string AboutGroup = "Kurumsal sayfa metinleri";
    public const string FooterGroup = "Alt bilgi";
    public const string NotificationGroup = "Teklif bildirimleri";
    public const string CustomerNotificationGroup = "Müşteri bildirimleri";

    public static readonly string[] Groups = { ContactGroup, SeoGroup, AnalyticsGroup, HomeGroup, AboutGroup, FooterGroup, NotificationGroup, CustomerNotificationGroup };

    private const string UrlPattern = "^https?://[^\\s\"'<>]+$";
    private const string UrlError = "http:// veya https:// ile başlayan geçerli bir adres yazın.";

    public static readonly IReadOnlyList<SettingDefinition> All = new SettingDefinition[]
    {
        new("PhoneDisplay", ContactGroup, "Görünen telefon", "+90 553 835 48 72"),
        new("PhoneE164", ContactGroup, "Telefon (aranabilir biçim)", "+905538354872", Help: "Örn. +905551112233", Pattern: "^\\+?[0-9]{7,15}$", PatternError: "Yalnızca rakam ve başta + kullanın."),
        new("Phone2Display", ContactGroup, "İkinci telefon: görünen", "", Help: "İki alan da doluysa sitede her yerde birinci numaranın yanında görünür."),
        new("Phone2E164", ContactGroup, "İkinci telefon: aranabilir biçim", "", Help: "Örn. +905551112233", Pattern: "^\\+?[0-9]{7,15}$", PatternError: "Yalnızca rakam ve başta + kullanın."),
        new("WhatsAppNumber", ContactGroup, "WhatsApp numarası", "905538354872", Help: "Ülke koduyla, + olmadan. Boş bırakılırsa düğme gizlenir.", Pattern: "^[0-9]{7,15}$", PatternError: "Yalnızca rakam kullanın."),
        new("Email", ContactGroup, "E-posta", "info@karakusaluminyum.com", Pattern: "^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$", PatternError: "Geçerli bir e-posta yazın."),
        new("LegalName", ContactGroup, "Tam ticari unvan", "Karakuş Alüminyum", Help: "KVKK ve gizlilik metinlerinde veri sorumlusu olarak görünür. Vergi levhasındaki unvanı yazın."),
        new("Address", ContactGroup, "Adres", "Karacaoğlan Mah. 6252 Sk. No: 3, Bornova/İzmir"),
        new("City", ContactGroup, "Şehir", "İzmir"),
        new("PrimaryServiceArea", ContactGroup, "Ana hizmet bölgesi", "Bornova"),
        new("OpeningHours", ContactGroup, "Çalışma saatleri", "", Help: "Arama motorları için. Örn. Mo-Fr 08:30-18:30, Sa 09:00-14:00 (günler İngilizce kısaltmayla, gruplar virgülle).", Pattern: "^(Mo|Tu|We|Th|Fr|Sa|Su)(-(Mo|Tu|We|Th|Fr|Sa|Su))? [0-2][0-9]:[0-5][0-9]-[0-2][0-9]:[0-5][0-9](, ?(Mo|Tu|We|Th|Fr|Sa|Su)(-(Mo|Tu|We|Th|Fr|Sa|Su))? [0-2][0-9]:[0-5][0-9]-[0-2][0-9]:[0-5][0-9])*$", PatternError: "Örn. Mo-Fr 08:30-18:30, Sa 09:00-14:00"),
        new("GoogleMapsUrl", ContactGroup, "Google Haritalar gömme adresi", "https://www.google.com/maps/embed?pb=!1m18!1m12!1m3!1d3125.168057091929!2d27.206807025382613!3d38.43758697370485!2m3!1f0!2f0!3f0!3m2!1i1024!2i768!4f13.1!3m3!1m2!1s0x14b962db502ab2f7%3A0xe5025465f1957d53!2zS2FyYWt1xZ8gQWzDvG1pbnl1bQ!5e0!3m2!1str!2str!4v1793255765258!5m2!1str!2str", Help: "Google Haritalar'da Paylaş > Harita yerleştir ekranındaki kodu veya adresi yapıştırın. Boş bırakılırsa İletişim sayfasında harita gösterilmez.", Pattern: "^https://www\\.google\\.com/maps/embed[?/][^\\s\"'<>]*$", PatternError: "Paylaş > Harita yerleştir ekranındaki kodu veya https://www.google.com/maps/embed ile başlayan adresi yapıştırın."),

        new("SiteName", SeoGroup, "Site adı", "Karakuş Alüminyum"),
        new("BaseUrl", SeoGroup, "Site adresi", "https://www.karakusaluminyum.com", Help: "Site haritası ve arama motoru bağlantıları bu adresi kullanır.", Pattern: UrlPattern, PatternError: UrlError),
        new("SiteDescription", SeoGroup, "İşletme açıklaması", "Karakuş Alüminyum, İzmir'de müteahhitler ve yapı firmaları için alüminyum ve PVC doğrama, cephe sistemleri, merdiven ve balkon korkuluğu işlerini üstlenen; giyotin ve katlanır cam sistemleri de uygulayan bir firmadır.", SettingKind.LongText, "Arama motoru şeması ve yapay zekâ özeti (llms.txt) bu metni kullanır."),
        new("IndexNowEnabled", SeoGroup, "Yeni ve değişen sayfaları arama motorlarına otomatik bildir (Bing, Yandex)", "true", SettingKind.Toggle),
        new("AiCrawlersAllowed", SeoGroup, "Yapay zekâ tarayıcılarının siteyi okumasına izin ver (ChatGPT, Claude, Perplexity, Gemini)", "true", SettingKind.Toggle),
        new("BlogEnabled", SeoGroup, "Bilgi Merkezi (blog) sitede görünsün", "false", SettingKind.Toggle, "Kapalıyken menüde, alt bilgide, site haritasında görünmez; blog adresleri bulunamadı sayfası verir. Yazılar panelde saklanmaya devam eder."),
        new("GoogleBusinessProfileUrl", SeoGroup, "Google İşletme Profili", "https://share.google/0QhP26b6Mp7BmGUGt", Pattern: UrlPattern, PatternError: UrlError),
        new("InstagramUrl", SeoGroup, "Instagram", "https://www.instagram.com/karakusaluminyum", Pattern: UrlPattern, PatternError: UrlError),
        new("FacebookUrl", SeoGroup, "Facebook", "https://www.facebook.com/karakusaluminyumizmir", Pattern: UrlPattern, PatternError: UrlError),
        new("LinkedInUrl", SeoGroup, "LinkedIn", "", Pattern: UrlPattern, PatternError: UrlError),

        new("Ga4MeasurementId", AnalyticsGroup, "Google Analytics 4 ölçüm kimliği", "", Help: "Örn. G-ABC123DEF4. Analytics > Yönetici > Veri akışları ekranında yazar.", Pattern: "^G-[A-Z0-9]{4,20}$", PatternError: "G- ile başlayan kimliği büyük harflerle yazın."),
        new("MetaPixelId", AnalyticsGroup, "Meta Pixel kimliği", "", Help: "Yalnızca rakamlardan oluşur. Meta Events Manager > Veri kaynakları ekranında yazar.", Pattern: "^[0-9]{6,20}$", PatternError: "Yalnızca rakam kullanın."),
        new("GoogleSiteVerification", AnalyticsGroup, "Google Search Console doğrulama kodu", "", Help: "Yalnızca content değeri.", Pattern: "^[A-Za-z0-9_\\-]{10,120}$", PatternError: "Yalnızca kodun kendisini yazın."),
        new("BingSiteVerification", AnalyticsGroup, "Bing Webmaster Tools doğrulama kodu", "", Help: "msvalidate.01 etiketinin yalnızca content değeri. ChatGPT ve Copilot aramaları Bing dizinini kullanır.", Pattern: "^[A-Za-z0-9_\\-]{10,120}$", PatternError: "Yalnızca kodun kendisini yazın."),
        new("YandexVerification", AnalyticsGroup, "Yandex Webmaster doğrulama kodu", "", Help: "yandex-verification etiketinin yalnızca content değeri.", Pattern: "^[A-Za-z0-9_\\-]{10,120}$", PatternError: "Yalnızca kodun kendisini yazın."),
        new("MetaDomainVerification", AnalyticsGroup, "Meta alan adı doğrulama kodu", "", Help: "Yalnızca content değeri.", Pattern: "^[A-Za-z0-9_\\-]{10,120}$", PatternError: "Yalnızca kodun kendisini yazın."),
        new("FirstPartyAnalyticsEnabled", AnalyticsGroup, "Panel raporları için site ziyaretlerini kaydet", "true", SettingKind.Toggle, "Yalnızca çerez onayı veren ziyaretçiler için, IP adresi olmadan kaydedilir."),
        new("ConsentText", AnalyticsGroup, "Çerez bildirimi metni", "Sitemizi geliştirmek ve reklamlarımızı ölçmek için analiz çerezleri kullanıyoruz. Google ve Meta hizmetleri nedeniyle veriler yurt dışına aktarılabilir. Onay vermezseniz bu çerezler yüklenmez.", SettingKind.LongText),

        new("NotifyEmailEnabled", NotificationGroup, "Yeni talepte ekibe e-posta gönder", "true", SettingKind.Toggle),
        new("NotifyEmailTo", NotificationGroup, "Bildirim e-postası alıcıları", "", Help: "Virgülle ayırarak birden çok adres yazabilirsiniz.", Pattern: "^[^@\\s,;]+@[^@\\s,;]+\\.[^@\\s,;]+(\\s*,\\s*[^@\\s,;]+@[^@\\s,;]+\\.[^@\\s,;]+)*$", PatternError: "Geçerli e-posta adreslerini virgülle ayırarak yazın."),
        new("NotifyCustomerEmailEnabled", NotificationGroup, "E-posta bırakan müşteriye onay e-postası gönder", "true", SettingKind.Toggle),
        new("NotifyWhatsAppEnabled", NotificationGroup, "Yeni talepte ekibe WhatsApp bildirimi gönder", "false", SettingKind.Toggle, "Otomatik WhatsApp gönderimi kapalı tutulur; mesajlara panelden \"WhatsApp ile yanıtla\" ile elle yanıt verin."),
        new("NotifyWhatsAppTo", NotificationGroup, "WhatsApp bildirim numaraları", "", Help: "Ülke koduyla, örn. 905xxxxxxxxx. Virgülle ayırarak birden çok numara yazabilirsiniz.", Pattern: "^\\+?[0-9]{10,15}(\\s*,\\s*\\+?[0-9]{10,15})*$", PatternError: "Numaraları ülke koduyla, virgülle ayırarak yazın."),
        new("WhatsAppTemplateName", NotificationGroup, "WhatsApp şablon adı", "", Help: "Meta'da onaylanan şablonun adı. Kurulum için Bildirimler sayfasına bakın.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateLanguage", NotificationGroup, "WhatsApp şablon dili", "tr", Pattern: "^[a-z]{2}(_[A-Z]{2})?$", PatternError: "Örn. tr"),

        new("CustomerNotifyEmailEnabled", CustomerNotificationGroup, "Müşteriye e-posta ile bildir", "true", SettingKind.Toggle, "Cari kartında e-posta adresi olan müşterilere gönderilir."),
        new("CustomerNotifyWhatsAppEnabled", CustomerNotificationGroup, "Müşteriye WhatsApp ile bildir", "false", SettingKind.Toggle, "Otomatik WhatsApp gönderimi kapalı tutulur. Açılırsa Meta onaylı şablon ister; şablon adı yazılmayan olay WhatsApp ile gönderilmez."),
        new("CustomerNotifyProduction", CustomerNotificationGroup, "Sipariş üretime girince bildir", "true", SettingKind.Toggle),
        new("CustomerNotifyShipDate", CustomerNotificationGroup, "Sevk tarihi belirlenince veya değişince bildir", "true", SettingKind.Toggle, "Onaylanmış ve henüz sevk edilmemiş siparişlerde."),
        new("CustomerNotifyInstallation", CustomerNotificationGroup, "Montajdan bir gün önce hatırlat", "true", SettingKind.Toggle, "Montaj gününden önceki akşam 18:00'de gönderilir."),
        new("CustomerNotifyServiceVisit", CustomerNotificationGroup, "Servis ziyareti planlanınca bildir", "true", SettingKind.Toggle, "Servis talebine ziyaret günü (ve saati) yazılınca gönderilir."),
        new("CustomerNotifySurvey", CustomerNotificationGroup, "Keşif randevusu verilince bildir", "true", SettingKind.Toggle, "Keşfe gün (ve saat) yazılınca gönderilir."),
        new("CustomerNotifyPayment", CustomerNotificationGroup, "Ödeme vadesinden bir gün önce hatırlat", "true", SettingKind.Toggle, "Siparişin ödeme planındaki taksit ödenmemişse vadeden önceki gün 10:00'da gönderilir; teklif şablonundaki banka bilgisi eklenir."),
        new("CustomerNotifyMaintenance", CustomerNotificationGroup, "Teslimin yıldönümünde bakım, garanti bitmeden 30 gün önce hatırlat", "true", SettingKind.Toggle, "Teslim edilmiş işlerde (en fazla 10 yıl); mesajdaki bağlantı takip sayfasında bakım talebini hazır açar."),
        new("CustomerReviewRequestEnabled", CustomerNotificationGroup, "Teslimden sonra Google yorum isteği gönder", "true", SettingKind.Toggle, "Açık eksiği veya servis talebi olan işe gönderilmez. Yorum bağlantısı boşsa hiç gönderilmez."),
        new("ReviewRequestDelayDays", CustomerNotificationGroup, "Yorum isteği teslimden kaç gün sonra", "3", Pattern: "^([1-9]|[1-5][0-9]|60)$", PatternError: "1 ile 60 arasında bir gün sayısı yazın."),
        new("GoogleReviewUrl", CustomerNotificationGroup, "Google yorum bağlantısı", "", Help: "Google İşletme Profili > Yorum iste bölümündeki kısa bağlantı (ör. https://g.page/r/.../review).", Pattern: UrlPattern, PatternError: UrlError),
        new("WhatsAppTemplateProduction", CustomerNotificationGroup, "WhatsApp şablonu: üretime girdi", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} sipariş no, {{3}} planlanan sevk tarihi, {{4}} iş adı.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateShipDate", CustomerNotificationGroup, "WhatsApp şablonu: sevk tarihi", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} sipariş no, {{3}} sevk tarihi, {{4}} iş adı.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateInstallation", CustomerNotificationGroup, "WhatsApp şablonu: montaj hatırlatması", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} sipariş no, {{3}} montaj tarihi, {{4}} montaj adresi.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateServiceVisit", CustomerNotificationGroup, "WhatsApp şablonu: servis ziyareti", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} servis no, {{3}} ziyaret günü ve saati, {{4}} adres.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateSurvey", CustomerNotificationGroup, "WhatsApp şablonu: keşif randevusu", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} keşif no, {{3}} randevu günü ve saati, {{4}} adres.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplatePayment", CustomerNotificationGroup, "WhatsApp şablonu: ödeme hatırlatması", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} sipariş no, {{3}} vade günü, {{4}} ödenecek tutar.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateMaintenance", CustomerNotificationGroup, "WhatsApp şablonu: bakım / garanti hatırlatması", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} sipariş no, {{3}} tarih (yıldönümü veya garanti bitişi), {{4}} bakım talebi bağlantısı.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),
        new("WhatsAppTemplateReview", CustomerNotificationGroup, "WhatsApp şablonu: Google yorum isteği", "", Help: "Değişkenler: {{1}} müşteri adı, {{2}} iş adı, {{3}} yorum bağlantısı, {{4}} takip bağlantısı.", Pattern: "^[a-z0-9_]{1,512}$", PatternError: "Yalnızca küçük harf, rakam ve alt çizgi kullanın."),

        new("HeroEyebrow", HomeGroup, "Üst başlık", "Doğrama · Korkuluk · Cephe"),
        new("HeroTitle", HomeGroup, "Büyük başlık", "İzmir’de şantiyenizin"),
        new("HeroTitleEmphasis", HomeGroup, "Büyük başlık (vurgulu kısım)", "alüminyum işleri tek elden."),
        new("HeroText", HomeGroup, "Giriş metni", "Konut ve ticari projelerin doğrama, korkuluk ve cephe işlerini çizimden montaja yürütüyoruz. Mimari projenizi gönderin, üçünü tek teklifte toplayalım.", SettingKind.LongText),
        new("ApproachTitle", HomeGroup, "Yaklaşım başlığı", "Şantiye programına göre çalışıyoruz."),
        new("ApproachText", HomeGroup, "Yaklaşım metni", "Çok daireli bir projede yüzlerce doğrama ve metrelerce korkuluk aynı anda ilerler. Her açıklığı poz numarasıyla listeliyor; ölçü, imalat, sevk ve montajı bu liste üzerinden yürütüyoruz. Böylece neyin hazır, neyin eksik olduğunu siz de görürsünüz.", SettingKind.LongText),
        new("CtaTitle", HomeGroup, "Sayfa sonu çağrı başlığı", "Projenizi gönderin, teklifinizi hazırlayalım."),
        new("CtaText", HomeGroup, "Sayfa sonu çağrı metni", "Kat planı, görünüş veya doğrama listesi yeterli. Tek bir daire ya da teras için de bize yazabilirsiniz."),

        new("AboutTitle", AboutGroup, "Başlık", "Bizi yakından tanıyın."),
        new("AboutIntro", AboutGroup, "Giriş metni", "Karakuş Alüminyum olarak 2001'den beri Bornova/İzmir'de çalışıyoruz. Odağımız şantiyeler: konut ve ticari projelerin doğrama, korkuluk ve cephe işleri.", SettingKind.LongText),
        new("AboutSectionTitle", AboutGroup, "Bölüm başlığı", "Proje odaklı çalışıyoruz."),
        new("AboutText", AboutGroup, "Bölüm metni", "Müteahhitler, yapı firmaları ve mimarlarla mimari proje üzerinden çalışıyoruz. Önce çizimleri inceliyor, poz listesini ve teklifi hazırlıyor, ardından ölçüleri şantiyede doğruluyoruz. İmalat ve montajı şantiye programına göre planlıyor, işi teslim tutanağıyla kapatıyoruz. Giyotin ve katlanır cam gibi sistemlerde bireysel müşterilere de hizmet veriyoruz.", SettingKind.LongText),

        new("FooterText", FooterGroup, "Alt bilgi tanıtım metni", "İzmir'deki şantiyeler için alüminyum ve PVC doğrama, korkuluk ve cephe işlerini üstleniyoruz. 2001'den beri Bornova'dayız.", SettingKind.LongText)
    };

    public static SettingDefinition? Find(string key) => All.FirstOrDefault(x => x.Key == key);

    // Google'ın verdiği <iframe> kodunun tamamı yapıştırılırsa yalnızca adresi saklanır.
    public static string Normalize(string key, string value)
    {
        if (key != "GoogleMapsUrl") return value;
        var match = Regex.Match(value, "<iframe\\b[^>]*?\\ssrc\\s*=\\s*[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value).Trim() : value;
    }

    // Boş değer geçerlidir (ör. Analytics henüz bağlanmamış olabilir).
    public static string? Validate(SettingDefinition definition, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || definition.Pattern is null) return null;
        return Regex.IsMatch(value.Trim(), definition.Pattern) ? null : $"{definition.Label}: {definition.PatternError}";
    }
}
