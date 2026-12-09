using KarakusAluminyum.Web.Models.Production;
using SkiaSharp;

namespace KarakusAluminyum.Web.Services.Production;

// Telefonda servis formu: sahada çekilen fotoğraflar ve ekrana atılan müşteri imzası.
public static class ServiceMedia
{
    public const int MaxPhotos = 20;          // bir servis formunda en fazla
    public const int PhotoEdge = 1600;        // uzun kenar; formda ve çıktıda yeterli, veritabanını şişirmez
    public const long MaxPhotoBytes = 15_000_000;
    public const long MaxRequestBytes = 120_000_000; // tarayıcı küçültemezse (eski telefon) asıl dosyalar gelir
    private const int MaxSignatureBytes = 400_000;
    private const int MaxSignatureEdge = 2400;
    private const string SignaturePrefix = "data:image/png;base64,";

    // Dosya içeriği çözülemezse uzantısı ne olursa olsun reddedilir; saklanan görsel sunucuda yeniden üretilir (EXIF/konum bilgisi gider).
    public static async Task<ServiceVisitPhoto> ReadPhotoAsync(IFormFile file, ServicePhotoStage stage, CancellationToken cancellationToken = default)
    {
        if (file.Length > MaxPhotoBytes) throw new InvalidOperationException($"\"{file.FileName}\" çok büyük; fotoğraf en fazla 15 MB olabilir.");
        await using var memory = new MemoryStream();
        await file.CopyToAsync(memory, cancellationToken);
        OptimizedImage image;
        try { image = ImageOptimizer.Process(memory.ToArray(), PhotoEdge); }
        catch (ImageFormatException) { throw new InvalidOperationException($"\"{file.FileName}\" okunamadı; JPG, PNG veya WEBP fotoğraf seçin."); }
        return new ServiceVisitPhoto { Stage = stage, Data = image.Main, ContentType = ContentTypeOf(image.Main), Width = image.Width, Height = image.Height };
    }

    // Ekrandan gelen imza: yalnızca PNG data URL kabul edilir; boyutu sınırlanır ve sunucuda yeniden kodlanır.
    // Boş tuval (hiç çizgi yok) imza sayılmaz.
    public static byte[] ParseSignature(string dataUrl)
    {
        if (!dataUrl.StartsWith(SignaturePrefix, StringComparison.Ordinal)) throw new InvalidOperationException("İmza okunamadı.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(dataUrl[SignaturePrefix.Length..]); }
        catch (FormatException) { throw new InvalidOperationException("İmza okunamadı."); }
        if (bytes.Length > MaxSignatureBytes) throw new InvalidOperationException("İmza görüntüsü çok büyük.");
        using var bitmap = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("İmza okunamadı.");
        if (bitmap.Width > MaxSignatureEdge || bitmap.Height > MaxSignatureEdge) throw new InvalidOperationException("İmza görüntüsü çok büyük.");
        if (IsBlank(bitmap)) throw new InvalidOperationException("İmza alanı boş; müşteri ekrana imza atmalı.");
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static string DataUrl(byte[] png) => SignaturePrefix + Convert.ToBase64String(png);

    private static bool IsBlank(SKBitmap bitmap)
    {
        for (var y = 0; y < bitmap.Height; y += 2)
            for (var x = 0; x < bitmap.Width; x += 2)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Alpha > 32 && (c.Red < 200 || c.Green < 200 || c.Blue < 200)) return false;
            }
        return true;
    }

    private static string ContentTypeOf(byte[] data) =>
        data.Length > 3 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F' ? "image/gif"
        : data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 ? "image/jpeg"
        : data.Length > 3 && data[0] == 0x89 && data[1] == 'P' ? "image/png"
        : "image/webp";
}
