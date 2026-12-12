using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;

namespace KarakusAluminyum.Web.Services.Accounting;

// Yüklenen fatura dosyasından okunan bilgiler. Kayıt oluşturulmadan önce önizlemede gösterilir.
public sealed class ImportedParty
{
    public string? Name { get; set; }
    public string? TaxNumber { get; set; } // VKN (10) veya TCKN (11)
    public string? TaxOffice { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? District { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}

public sealed class ImportedLine
{
    public string? Code { get; set; } // satıcının ürün kodu: ürün eşleştirmede kullanılır
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    public string Unit { get; set; } = "Adet";
    public decimal UnitPrice { get; set; }
    public decimal DiscountRate { get; set; }
    public decimal VatRate { get; set; }
    public decimal WithholdingRate { get; set; }
}

public sealed class ImportedInvoice
{
    public string FileName { get; set; } = "";
    public string Source { get; set; } = ""; // e-Fatura XML / PDF içindeki XML / PDF metni
    public bool FromText { get; set; } // PDF metninden tahminle okundu: mutlaka kontrol edilmeli
    public string? Ettn { get; set; }
    public string? Number { get; set; }
    public DateOnly? Date { get; set; }
    public DateOnly? DueDate { get; set; }
    public string Currency { get; set; } = "TRY";
    public decimal ExchangeRate { get; set; } = 1m;
    public string? TypeCode { get; set; } // SATIS, IADE, TEVKIFAT, ISTISNA...
    public string? Profile { get; set; } // TEMELFATURA, TICARIFATURA, EARSIVFATURA...
    public ImportedParty Supplier { get; set; } = new();
    public ImportedParty Buyer { get; set; } = new();
    public List<ImportedLine> Lines { get; set; } = new();
    public decimal? FileNet { get; set; } // dosyadaki KDV hariç toplam
    public decimal? FileVat { get; set; }
    public decimal? FilePayable { get; set; } // dosyadaki ödenecek tutar
    public string? Notes { get; set; }
    public List<string> Warnings { get; set; } = new();
    public string? Error { get; set; }
    public bool IsReturn => string.Equals(TypeCode, "IADE", StringComparison.OrdinalIgnoreCase);
}

public sealed record InvoiceFileEntry(string FileName, byte[] Data);

// e-Fatura / e-Arşiv dosyalarını okur: UBL-TR XML, XML eki taşıyan PDF, metin içeren PDF ve bunları içeren ZIP.
// Taranmış (resim) PDF okunmaz: metin katmanı olmadığı söylenir.
public static class InvoiceFileReader
{
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxInvoices = 200;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ZIP açılır, içindeki her XML/PDF ayrı bir fatura dosyası olur. Okunamayan dosyalar failures listesine yazılır.
    public static List<InvoiceFileEntry> Expand(string fileName, byte[] data, List<ImportedInvoice> failures, int depth = 0)
    {
        var result = new List<InvoiceFileEntry>();
        if (data.Length == 0) { failures.Add(Failed(fileName, "Dosya boş.")); return result; }
        if (!IsZip(data)) { result.Add(new InvoiceFileEntry(fileName, data)); return result; }
        if (depth > 1) { failures.Add(Failed(fileName, "İç içe ZIP okunmaz.")); return result; }
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            long total = 0;
            foreach (var entry in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) && !e.FullName.StartsWith("__MACOSX")).OrderBy(e => e.FullName))
            {
                var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (ext is not (".xml" or ".pdf" or ".zip")) continue;
                var name = $"{fileName} / {entry.Name}";
                // Sıkıştırma bombasına karşı açılmış boyut sınırı
                if (entry.Length > MaxFileBytes || (total += entry.Length) > 8L * MaxFileBytes) { failures.Add(Failed(name, "Dosya çok büyük.")); continue; }
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                result.AddRange(Expand(name, buffer.ToArray(), failures, depth + 1));
            }
        }
        catch (InvalidDataException) { failures.Add(Failed(fileName, "ZIP dosyası açılamadı.")); return result; }
        if (result.Count == 0 && failures.Count == 0) failures.Add(Failed(fileName, "ZIP içinde XML veya PDF fatura bulunamadı."));
        return result;
    }

    // Tek dosyada birden çok fatura olabilir (ZIP): hepsi sırayla okunur.
    public static List<ImportedInvoice> Read(string fileName, byte[] data)
    {
        var failures = new List<ImportedInvoice>();
        var result = Expand(fileName, data, failures).Select(e => ReadOne(e.FileName, e.Data)).ToList();
        result.AddRange(failures);
        return result;
    }

    // Tek bir XML veya PDF dosyası okunur.
    public static ImportedInvoice ReadOne(string fileName, byte[] data)
    {
        try
        {
            if (data.Length == 0) return Failed(fileName, "Dosya boş.");
            if (IsPdf(data)) return ReadPdf(fileName, data);
            if (LooksLikeXml(data)) return ReadXml(fileName, data, "e-Fatura XML");
            return Failed(fileName, "Bu dosya türü okunamıyor. e-Fatura XML, PDF veya bunları içeren ZIP yükleyin.");
        }
        catch (Exception error) when (error is XmlException or InvalidDataException or FormatException or InvalidOperationException or ArgumentException or IOException or NotSupportedException or OverflowException || error.GetType().Namespace?.StartsWith("UglyToad") == true)
        {
            return Failed(fileName, "Dosya okunamadı: bozuk veya desteklenmeyen biçim.");
        }
    }

    public static string ContentType(byte[] data) => IsPdf(data) ? "application/pdf" : LooksLikeXml(data) ? "application/xml" : "application/octet-stream";

    private static ImportedInvoice Failed(string fileName, string error) => new() { FileName = fileName, Error = error };
    private static bool IsZip(byte[] d) => d.Length > 4 && d[0] == 'P' && d[1] == 'K' && d[2] == 3 && d[3] == 4;
    private static bool IsPdf(byte[] d) => d.Length > 5 && Encoding.ASCII.GetString(d, 0, Math.Min(d.Length, 1024)).Contains("%PDF-");
    private static bool LooksLikeXml(byte[] d)
    {
        var head = Encoding.UTF8.GetString(d, 0, Math.Min(d.Length, 512)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return head.StartsWith('<');
    }

    // ---------- UBL-TR XML ----------

    private static XElement? E(XElement? parent, string name) => parent?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    private static IEnumerable<XElement> Es(XElement? parent, string name) => parent?.Elements().Where(x => x.Name.LocalName == name) ?? Enumerable.Empty<XElement>();
    private static XElement? Child(XElement? parent, params string[] names) { foreach (var n in names) parent = E(parent, n); return parent; }
    private static string? T(XElement? x) => string.IsNullOrWhiteSpace(x?.Value) ? null : Regex.Replace(x!.Value.Trim(), @"\s+", " ");
    private static decimal? D(XElement? x) => decimal.TryParse(x?.Value.Trim(), NumberStyles.Number, Inv, out var v) ? v : null;
    private static DateOnly? Date(XElement? x) => DateOnly.TryParseExact(x?.Value.Trim(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out var v) ? v : null;

    public static ImportedInvoice ReadXml(string fileName, byte[] data, string source)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 50_000_000 };
        using var reader = XmlReader.Create(new MemoryStream(data), settings);
        var doc = XDocument.Load(reader);
        var root = doc.Root!;
        // Bazı entegratörler faturayı zarf (StandardBusinessDocument) içinde verir.
        if (root.Name.LocalName != "Invoice") root = doc.Descendants().FirstOrDefault(x => x.Name.LocalName == "Invoice") ?? root;
        if (root.Name.LocalName != "Invoice") return Failed(fileName, "XML bir e-Fatura (UBL-TR Invoice) değil.");

        var x = new ImportedInvoice { FileName = fileName, Source = source };
        x.Ettn = T(E(root, "UUID"))?.ToLowerInvariant();
        x.Number = T(E(root, "ID"));
        x.Date = Date(E(root, "IssueDate"));
        x.TypeCode = T(E(root, "InvoiceTypeCode"))?.ToUpperInvariant();
        x.Profile = T(E(root, "ProfileID"))?.ToUpperInvariant();
        var currency = T(E(root, "DocumentCurrencyCode"))?.ToUpperInvariant() ?? "TRY";
        x.Currency = currency == "TL" ? "TRY" : currency;
        if (x.Currency != "TRY")
        {
            x.ExchangeRate = D(Child(root, "PricingExchangeRate", "CalculationRate")) ?? 0;
            if (x.ExchangeRate <= 0) x.Warnings.Add("Dövizli faturada kur bulunamadı; kuru yazın.");
        }
        x.DueDate = Date(Child(root, "PaymentMeans", "PaymentDueDate")) ?? Date(Child(root, "PaymentTerms", "PaymentDueDate"));
        x.Notes = string.Join(" ", Es(root, "Note").Select(T).Where(n => n is not null && !n.StartsWith("#")).Take(3));
        if (x.Notes.Length > 500) x.Notes = x.Notes[..500];
        x.Supplier = Party(Child(root, "AccountingSupplierParty", "Party"));
        x.Buyer = Party(Child(root, "AccountingCustomerParty", "Party"));

        var total = E(root, "LegalMonetaryTotal");
        x.FileNet = D(E(total, "TaxExclusiveAmount"));
        x.FilePayable = D(E(total, "PayableAmount"));
        x.FileVat = Es(root, "TaxTotal").SelectMany(t => Es(t, "TaxSubtotal")).Where(IsVat).Sum(s => D(E(s, "TaxAmount")) ?? 0);

        foreach (var line in Es(root, "InvoiceLine"))
        {
            var item = E(line, "Item");
            var qtyEl = E(line, "InvoicedQuantity");
            var quantity = D(qtyEl) ?? 1;
            var price = D(Child(line, "Price", "PriceAmount")) ?? 0;
            var lineNet = D(E(line, "LineExtensionAmount"));
            var discount = Es(line, "AllowanceCharge").Where(a => T(E(a, "ChargeIndicator")) == "false").Sum(a => D(E(a, "Amount")) ?? 0);
            var charge = Es(line, "AllowanceCharge").Where(a => T(E(a, "ChargeIndicator")) == "true").Sum(a => D(E(a, "Amount")) ?? 0);
            var name = T(E(item, "Name")) ?? T(E(item, "Description")) ?? "Kalem";
            var description = T(E(item, "Description"));
            if (description is not null && description != name && name.Length + description.Length < 290) name = $"{name} - {description}";
            var parsed = new ImportedLine
            {
                Code = T(Child(item, "SellersItemIdentification", "ID")) ?? T(Child(item, "BuyersItemIdentification", "ID")),
                Description = name.Length > 300 ? name[..300] : name,
                Quantity = quantity <= 0 ? 1 : quantity,
                Unit = UnitName(qtyEl?.Attribute("unitCode")?.Value),
                VatRate = Es(E(line, "TaxTotal"), "TaxSubtotal").Where(IsVat).Select(s => D(E(s, "Percent"))).FirstOrDefault(p => p is not null) ?? 0,
                WithholdingRate = Es(E(line, "WithholdingTaxTotal"), "TaxSubtotal").Select(s => D(E(s, "Percent"))).FirstOrDefault(p => p is not null) ?? 0
            };
            if (quantity <= 0) x.Warnings.Add($"\"{parsed.Description}\" satırında miktar yok; 1 alındı.");
            SetPrice(parsed, price, discount, charge, lineNet);
            x.Lines.Add(parsed);
        }

        // Fatura altı iskonto: bu modelde satır iskontosu olarak her satıra aynı oranla dağıtılır.
        var docDiscount = Es(root, "AllowanceCharge").Where(a => T(E(a, "ChargeIndicator")) == "false").Sum(a => D(E(a, "Amount")) ?? 0);
        var linesNet = x.Lines.Sum(l => InvoiceRules.Money(l.Quantity * l.UnitPrice) - InvoiceRules.Money(l.Quantity * l.UnitPrice * l.DiscountRate / 100m));
        if (docDiscount > 0 && linesNet > 0)
        {
            var rate = docDiscount / linesNet;
            foreach (var l in x.Lines) l.DiscountRate = decimal.Round(100 - (100 - l.DiscountRate) * (1 - rate), 2);
            x.Warnings.Add("Fatura altı iskonto satırlara oranla dağıtıldı.");
        }
        if (x.Lines.Count == 0) x.Error = "Faturada satır bulunamadı.";
        return x;
    }

    private static bool IsVat(XElement subtotal)
    {
        var code = T(Child(subtotal, "TaxCategory", "TaxScheme", "TaxTypeCode"));
        var name = T(Child(subtotal, "TaxCategory", "TaxScheme", "Name"));
        return code == "0015" || (code is null && (name ?? "KDV").Contains("KDV", StringComparison.OrdinalIgnoreCase));
    }

    // Birim fiyat, iskonto ve satır tutarı dosyadaki satır tutarını tutacak biçimde yazılır.
    private static void SetPrice(ImportedLine line, decimal price, decimal discount, decimal charge, decimal? lineNet)
    {
        var gross = line.Quantity * price;
        line.UnitPrice = decimal.Round(price, 4, MidpointRounding.AwayFromZero);
        if (discount > 0 && gross > 0) line.DiscountRate = decimal.Round(discount / gross * 100m, 2, MidpointRounding.AwayFromZero);
        var net = InvoiceRules.Money(line.Quantity * line.UnitPrice) - InvoiceRules.Money(line.Quantity * line.UnitPrice * line.DiscountRate / 100m);
        var target = lineNet ?? InvoiceRules.Money(gross - discount + charge);
        if (Math.Abs(net - target) > 0.01m && line.Quantity > 0)
        {
            // Oran yuvarlaması veya artırım tutarı tutmuyorsa net birim fiyat kullanılır.
            line.DiscountRate = 0;
            line.UnitPrice = decimal.Round(target / line.Quantity, 4, MidpointRounding.AwayFromZero);
        }
    }

    private static ImportedParty Party(XElement? party)
    {
        var p = new ImportedParty();
        if (party is null) return p;
        foreach (var id in Es(party, "PartyIdentification").Select(x => E(x, "ID")))
        {
            var scheme = id?.Attribute("schemeID")?.Value.ToUpperInvariant();
            if (scheme is "VKN" or "TCKN" && T(id) is { } value) { p.TaxNumber = value; break; }
        }
        p.Name = T(Child(party, "PartyName", "Name"));
        var person = E(party, "Person");
        if (p.Name is null && person is not null) p.Name = string.Join(" ", new[] { T(E(person, "FirstName")), T(E(person, "MiddleName")), T(E(person, "FamilyName")) }.Where(s => s is not null));
        var address = E(party, "PostalAddress");
        var street = string.Join(" ", new[] { T(E(address, "StreetName")), T(E(address, "BuildingName")), T(E(address, "BuildingNumber")) is { } no ? "No:" + no : null, T(E(address, "Room")) is { } room ? "D:" + room : null }.Where(s => !string.IsNullOrEmpty(s)));
        p.Address = string.IsNullOrWhiteSpace(street) ? null : street;
        p.District = T(E(address, "CitySubdivisionName"));
        p.City = T(E(address, "CityName"));
        p.TaxOffice = T(Child(party, "PartyTaxScheme", "TaxScheme", "Name"));
        p.Phone = T(Child(party, "Contact", "Telephone"));
        p.Email = T(Child(party, "Contact", "ElectronicMail"));
        if (p.Email is not null && !p.Email.Contains('@')) p.Email = null;
        return p;
    }

    // UN/ECE birim kodları (GİB kod listesi)
    public static string UnitName(string? code) => code?.ToUpperInvariant() switch
    {
        null or "" or "C62" or "NIU" or "H87" or "EA" => "Adet",
        "MTR" => "Metre", "MTK" => "m²", "MTQ" => "m³", "KGM" => "Kg", "GRM" => "Gram", "TNE" => "Ton", "LTR" => "Litre",
        "SET" => "Takım", "PA" => "Paket", "BX" => "Kutu", "PR" => "Çift", "HUR" => "Saat", "DAY" => "Gün", "MON" => "Ay", "ANN" => "Yıl",
        "KWH" => "kWh", "CMT" => "cm", "MMT" => "mm", "R9" => "1000 m³", "D61" => "Dakika", "K20" => "kVAh", "CS" => "Koli", "PK" => "Paket",
        var other => other.Length <= 20 ? other : "Adet"
    };

    // ---------- PDF ----------

    private static ImportedInvoice ReadPdf(string fileName, byte[] data)
    {
        using var pdf = PdfDocument.Open(data);
        // e-Fatura PDF'lerinin bir kısmı UBL XML'ini ek olarak taşır: varsa kesin bilgi oradan okunur.
        if (pdf.Advanced.TryGetEmbeddedFiles(out var files))
        {
            foreach (var file in files)
            {
                var bytes = file.Bytes.ToArray();
                if (!LooksLikeXml(bytes)) continue;
                try
                {
                    var fromXml = ReadXml(fileName, bytes, "PDF içindeki e-Fatura XML");
                    if (fromXml.Error is null) return fromXml;
                }
                catch (XmlException) { }
            }
        }
        var text = new StringBuilder();
        foreach (var page in pdf.GetPages().Take(20))
        {
            // Sözcükler satır yüksekliğine göre gruplanır, satır içinde soldan sağa dizilir.
            var words = page.GetWords().ToList();
            foreach (var row in words.GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3.0)).OrderByDescending(g => g.Key))
                text.AppendLine(string.Join(" ", row.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
        }
        return ReadText(fileName, text.ToString());
    }

    private static readonly Regex Amount = new(@"(?<![\d.,])-?\d{1,3}(?:\.\d{3})*,\d{2}(?![\d])|(?<![\d.,])-?\d+,\d{2}(?![\d])", RegexOptions.Compiled);
    private static decimal ParseTr(string s) => decimal.Parse(s.Replace(".", "").Replace(',', '.'), Inv);

    // PDF metninden fatura başlığı ve toplamlar okunur. Satırlar okunamazsa KDV oranı başına tek satır yazılır;
    // böylece toplamlar her zaman dosyadakiyle aynı kalır.
    public static ImportedInvoice ReadText(string fileName, string text)
    {
        var x = new ImportedInvoice { FileName = fileName, Source = "PDF metni", FromText = true };
        if (text.Count(char.IsLetterOrDigit) < 40) return Failed(fileName, "PDF'te okunabilir metin yok (taranmış belge olabilir). e-Fatura XML dosyasını yükleyin veya faturayı elle girin.");
        var lines = text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0).ToList();
        var flat = string.Join("\n", lines);

        x.Ettn = Regex.Match(flat, @"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b") is { Success: true } u ? u.Value.ToLowerInvariant() : null;
        x.Number = Regex.Match(flat, @"Fatura\s*No\s*:?\s*([A-Z0-9]{3}20\d{11})", RegexOptions.IgnoreCase) is { Success: true } n ? n.Groups[1].Value.ToUpperInvariant()
            : Regex.Match(flat, @"\b([A-Z][A-Z0-9]{2}20\d{2}\d{9})\b") is { Success: true } n2 ? n2.Groups[1].Value
            : Regex.Match(flat, @"(?:Fatura|Belge)\s*No\s*:?\s*([A-Z0-9\-/]{3,30})", RegexOptions.IgnoreCase) is { Success: true } n3 ? n3.Groups[1].Value : null;
        x.Date = FindDate(flat, @"(?:Fatura|D[üu]zenlenme|Belge)\s*Tarihi");
        x.DueDate = FindDate(flat, @"(?:Son\s*[ÖO]deme|Vade)\s*Tarihi");
        x.TypeCode = Regex.Match(flat, @"Fatura\s*Tipi\s*:?\s*([A-ZİŞĞÜÇÖ]+)", RegexOptions.IgnoreCase) is { Success: true } t ? t.Groups[1].Value.ToUpperInvariant().Replace('İ', 'I').Replace("İADE", "IADE") : null;
        x.Profile = Regex.Match(flat, @"Senaryo\s*:?\s*([A-ZİŞĞÜÇÖ]+)", RegexOptions.IgnoreCase) is { Success: true } s ? s.Groups[1].Value.ToUpperInvariant() : null;
        if (Regex.IsMatch(flat, @"\b(USD|EUR)\b") && Regex.Match(flat, @"(?:D[öo]viz\s*)?Kur[u]?\s*:?\s*(\d+,\d{2,6})", RegexOptions.IgnoreCase) is { Success: true } rate)
        {
            x.Currency = Regex.Match(flat, @"\b(USD|EUR)\b").Value;
            x.ExchangeRate = decimal.Parse(rate.Groups[1].Value.Replace(',', '.'), Inv);
        }

        // Taraflar: ilk VKN/TCKN satıcıya, "SAYIN" sonrası ilk numara alıcıya aittir.
        var sayin = lines.FindIndex(l => l.StartsWith("SAYIN", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Sayın", StringComparison.Ordinal));
        x.Supplier = TextParty(lines, 0, sayin > 0 ? sayin : lines.Count);
        if (sayin >= 0) x.Buyer = TextParty(lines, sayin + (lines[sayin].Length > 6 ? 0 : 1), Math.Min(lines.Count, sayin + 12), sayin);

        x.FilePayable = LabelAmount(lines, @"[ÖO]denecek\s*Tutar");
        x.FileNet = LabelAmount(lines, @"Mal\s*Hizmet\s*Toplam\s*Tutar") is { } gross ? gross - (LabelAmount(lines, @"Toplam\s*[İI]skonto") ?? 0) : null;
        var vatByRate = new Dictionary<decimal, decimal>();
        foreach (Match m in Regex.Matches(flat, @"Hesaplanan\s*(?:KDV|Katma\s*De[ğg]er\s*Vergisi)\s*\(?\s*%\s*(\d{1,2}(?:,\d{1,2})?)\s*\)?[^\n\d]*(" + Amount + ")", RegexOptions.IgnoreCase))
        {
            var rate2 = ParseTr(m.Groups[1].Value.Contains(',') ? m.Groups[1].Value : m.Groups[1].Value + ",00");
            vatByRate[rate2] = vatByRate.GetValueOrDefault(rate2) + ParseTr(m.Groups[2].Value);
        }
        x.FileVat = vatByRate.Count > 0 ? vatByRate.Values.Sum() : LabelAmount(lines, @"(?:Toplam\s*)?(?:Hesaplanan\s*)?KDV(?:\s*Tutar)?");
        var withholding = LabelAmount(lines, @"(?:KDV\s*)?Tevkifat\s*(?:Tutar|Uygulanan)?");
        x.FileNet ??= x.FilePayable is { } pay && x.FileVat is { } vat0 ? pay - vat0 + (withholding ?? 0) : null;

        x.Lines = TextLines(lines, x.FileNet);
        if (x.Lines.Count == 0 && x.FileNet is { } net && net > 0)
        {
            // Kalemler okunamadı: KDV oranı başına tek satır.
            if (vatByRate.Count == 0 && x.FileVat is { } v) vatByRate[NearestRate(net, v)] = v;
            if (vatByRate.Count <= 1)
            {
                var rate3 = vatByRate.Keys.FirstOrDefault();
                x.Lines.Add(new ImportedLine { Description = "Fatura toplamı", Quantity = 1, UnitPrice = net, VatRate = rate3 });
            }
            else
            {
                foreach (var (rate4, vat) in vatByRate.OrderByDescending(r => r.Key))
                    x.Lines.Add(new ImportedLine { Description = $"%{rate4:0.##} KDV'li kalemler", Quantity = 1, UnitPrice = rate4 == 0 ? 0 : InvoiceRules.Money(vat / rate4 * 100m), VatRate = rate4 });
                var rest = net - x.Lines.Sum(l => l.UnitPrice);
                if (rest > 0.01m) x.Lines.Add(new ImportedLine { Description = "KDV'siz kalemler", Quantity = 1, UnitPrice = rest, VatRate = 0 });
            }
            x.Warnings.Add("Kalemler PDF'ten ayrı ayrı okunamadı; toplam tek satır olarak yazıldı.");
        }
        if (withholding is > 0 && x.FileVat is > 0)
        {
            var w = decimal.Round(withholding.Value / x.FileVat.Value * 10m, 0) * 10m; // 2/10 ... 10/10
            foreach (var l in x.Lines) l.WithholdingRate = w;
        }
        x.Warnings.Insert(0, "PDF metninden okundu: tutarları ve tarafları kontrol edin. Mümkünse XML dosyasını yükleyin.");
        if (x.Lines.Count == 0) x.Error = "PDF'te fatura tutarları bulunamadı.";
        if (x.Supplier.TaxNumber is null && x.Buyer.TaxNumber is null) x.Warnings.Add("VKN/TCKN bulunamadı; cariyi seçin.");
        return x;
    }

    private static decimal NearestRate(decimal net, decimal vat)
    {
        if (net <= 0) return 0;
        var actual = vat / net * 100m;
        return new[] { 0m, 1m, 8m, 10m, 18m, 20m }.OrderBy(r => Math.Abs(r - actual)).First();
    }

    private static DateOnly? FindDate(string text, string label)
    {
        var m = Regex.Match(text, label + @"[^\d\n]{0,12}(\d{1,2})[.\-/](\d{1,2})[.\-/](\d{4})", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        try { return new DateOnly(int.Parse(m.Groups[3].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    // Etiketin bulunduğu satırdaki (yoksa sonraki satırdaki) son tutar.
    private static decimal? LabelAmount(List<string> lines, string label)
    {
        var regex = new Regex(label, RegexOptions.IgnoreCase);
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var m = regex.Match(lines[i]);
            if (!m.Success) continue;
            var after = lines[i][(m.Index + m.Length)..];
            var amounts = Amount.Matches(after);
            if (amounts.Count == 0 && i + 1 < lines.Count) amounts = Amount.Matches(lines[i + 1]);
            if (amounts.Count > 0) return ParseTr(amounts[^1].Value);
        }
        return null;
    }

    private static ImportedParty TextParty(List<string> lines, int from, int to, int nameLine = -1)
    {
        var p = new ImportedParty();
        for (var i = from; i < to && i < lines.Count; i++)
        {
            var m = Regex.Match(lines[i], @"(?:VKN|TCKN|Vergi\s*(?:Kimlik\s*)?(?:No|Numaras[ıi])|T\.?C\.?\s*Kimlik\s*No)\s*:?\s*(\d{10,11})\b", RegexOptions.IgnoreCase);
            if (m.Success && p.TaxNumber is null)
            {
                p.TaxNumber = m.Groups[1].Value;
                var office = Regex.Match(lines[i], @"Vergi\s*Dairesi\s*:?\s*([^\d:]+?)(?:\s+(?:VKN|TCKN|Vergi\s*No)|$)", RegexOptions.IgnoreCase);
                if (office.Success) p.TaxOffice = office.Groups[1].Value.Trim();
            }
            if (p.TaxOffice is null && Regex.Match(lines[i], @"Vergi\s*Dairesi\s*:?\s*([A-Za-zÇĞİÖŞÜçğıöşü .]+)", RegexOptions.IgnoreCase) is { Success: true } o) p.TaxOffice = o.Groups[1].Value.Trim();
            if (p.Phone is null && Regex.Match(lines[i], @"Tel(?:efon)?\s*:?\s*(\+?[\d ()\-]{10,20})", RegexOptions.IgnoreCase) is { Success: true } tel) p.Phone = tel.Groups[1].Value.Trim();
            if (p.Email is null && Regex.Match(lines[i], @"[\w.+\-]+@[\w\-]+\.[\w.\-]+") is { Success: true } mail) p.Email = mail.Value;
        }
        // Ad: SAYIN'dan sonraki satır veya belgenin ilk anlamlı satırı.
        var nameIndex = nameLine >= 0 ? nameLine : from;
        for (var i = nameIndex; i < Math.Min(to, nameIndex + 4) && i < lines.Count; i++)
        {
            var candidate = Regex.Replace(lines[i], @"^(SAYIN|Sayın)\s*:?", "").Trim();
            if (candidate.Length >= 3 && !Regex.IsMatch(candidate, @"\d{6,}|e-?Fatura|e-?Ar[şs]iv|Vergi|Tel|Adres|www\.|@", RegexOptions.IgnoreCase)) { p.Name = candidate.Length > 160 ? candidate[..160] : candidate; break; }
        }
        return p;
    }

    // Kalem tablosu: "sıra açıklama miktar birim fiyat ... %KDV ... tutar" biçimindeki satırlar.
    // Okunan satırların toplamı dosyadaki toplamı tutmazsa hiçbiri kullanılmaz.
    private static List<ImportedLine> TextLines(List<string> lines, decimal? fileNet)
    {
        var result = new List<ImportedLine>();
        var row = new Regex(@"^(\d{1,3})\s+(.+?)\s+(\d+(?:[.,]\d+)?)\s*(Adet|ADET|Ad|AD|Metre|METRE|MT|m|M|m2|M2|m²|Kg|KG|kg|Takım|TAKIM|Set|SET|Paket|PAKET|Litre|LT|Saat|Gün|Ay|Kutu|Çift)\b\s+(.*)$");
        foreach (var line in lines)
        {
            var m = row.Match(line);
            if (!m.Success) continue;
            var rest = m.Groups[5].Value;
            var amounts = Amount.Matches(rest).Select(a => ParseTr(a.Value)).ToList();
            var vat = Regex.Match(rest, @"%\s*(\d{1,2})(?:,\d+)?") is { Success: true } v ? decimal.Parse(v.Groups[1].Value, Inv) : (decimal?)null;
            if (amounts.Count < 2) continue;
            var quantity = decimal.Parse(m.Groups[3].Value.Replace(',', '.'), Inv);
            if (quantity <= 0) continue;
            var unitPrice = amounts[0];
            var lineTotal = amounts[^1];
            var parsed = new ImportedLine { Description = m.Groups[2].Value.Trim(), Quantity = quantity, Unit = NormalizeUnit(m.Groups[4].Value), VatRate = vat ?? 20 };
            SetPrice(parsed, unitPrice, Math.Max(0, InvoiceRules.Money(quantity * unitPrice) - lineTotal), 0, lineTotal);
            result.Add(parsed);
        }
        if (result.Count == 0 || fileNet is null) return new();
        var sum = result.Sum(l => InvoiceRules.Money(l.Quantity * l.UnitPrice) - InvoiceRules.Money(l.Quantity * l.UnitPrice * l.DiscountRate / 100m));
        return Math.Abs(sum - fileNet.Value) <= 0.05m ? result : new();
    }

    private static string NormalizeUnit(string unit) => unit.ToLowerInvariant() switch
    {
        "adet" or "ad" => "Adet", "metre" or "mt" or "m" => "Metre", "m2" or "m²" => "m²", "kg" => "Kg", "takım" or "set" => "Takım", "paket" => "Paket", "litre" or "lt" => "Litre",
        "saat" => "Saat", "gün" => "Gün", "ay" => "Ay", "kutu" => "Kutu", "çift" => "Çift", _ => "Adet"
    };
}
