using System.IO.Compression;
using System.Net;
using System.Text;
using KarakusAluminyum.Web.Models.Accounting;
using KarakusAluminyum.Web.Models.Crm;
using KarakusAluminyum.Web.Services.Accounting;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace KarakusAluminyum.Tests;

// e-Fatura XML / PDF / ZIP okuma
public sealed class InvoiceFileReaderTests
{
    internal static byte[] Fixture(string? uuid = null, string? number = null)
    {
        var xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "efatura-alis.xml"));
        if (uuid is not null) xml = xml.Replace("8F3C2A10-5B6D-4E7F-9A1B-2C3D4E5F6A7B", uuid);
        if (number is not null) xml = xml.Replace("ABC2026000000123", number);
        return Encoding.UTF8.GetBytes(xml);
    }

    private static Invoice Calc(ImportedInvoice x)
    {
        var invoice = new Invoice { ExchangeRate = 1, Lines = x.Lines.Select(l => new InvoiceLine { Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountRate = l.DiscountRate, VatRate = l.VatRate, WithholdingRate = l.WithholdingRate }).ToList() };
        InvoiceRules.Calculate(invoice);
        return invoice;
    }

    [Fact]
    public void Xml_ReadsHeaderPartiesLinesAndTotals()
    {
        var x = InvoiceFileReader.ReadOne("a.xml", Fixture());
        Assert.Null(x.Error);
        Assert.Equal(("ABC2026000000123", "8f3c2a10-5b6d-4e7f-9a1b-2c3d4e5f6a7b", new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 25)), (x.Number, x.Ettn, x.Date!.Value, x.DueDate!.Value));
        Assert.Equal(("1112223334", "Örnek Profil Sanayi A.Ş.", "Bornova", "İzmir"), (x.Supplier.TaxNumber, x.Supplier.Name, x.Supplier.TaxOffice, x.Supplier.City));
        Assert.Equal("5556667778", x.Buyer.TaxNumber); // imzadaki VKN değil, alıcınınki
        Assert.Equal(2, x.Lines.Count);
        var first = x.Lines[0];
        Assert.Equal(("PRF-60", "Metre", 60m, 100m, 3m, 20m), (first.Code, first.Unit, first.Quantity, first.UnitPrice, first.DiscountRate, first.VatRate));
        Assert.Equal("Adet", x.Lines[1].Unit);
        var calc = Calc(x);
        Assert.Equal((8820m, 1764m, 10584m), (calc.Net, calc.VatTotal, calc.Payable));
        Assert.Equal(10584m, x.FilePayable);
    }

    [Fact]
    public void Xml_Withholding_IsReadAsShareOfVat()
    {
        var xml = Encoding.UTF8.GetString(Fixture()).Replace("<cac:Item><cbc:Name>Isıcamlı kanat seti</cbc:Name></cac:Item>",
            "<cac:WithholdingTaxTotal><cbc:TaxAmount currencyID=\"TRY\">300.00</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxAmount currencyID=\"TRY\">300.00</cbc:TaxAmount><cbc:Percent>50</cbc:Percent><cac:TaxCategory><cac:TaxScheme><cbc:TaxTypeCode>606</cbc:TaxTypeCode></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:WithholdingTaxTotal><cac:Item><cbc:Name>Montaj</cbc:Name></cac:Item>");
        var x = InvoiceFileReader.ReadOne("t.xml", Encoding.UTF8.GetBytes(xml));
        Assert.Equal((20m, 50m), (x.Lines[1].VatRate, x.Lines[1].WithholdingRate));
    }

    [Fact]
    public void Zip_YieldsEveryInvoice_AndSkipsOtherFiles()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] data) { using var s = zip.CreateEntry(name).Open(); s.Write(data); }
            Add("kasim/1.xml", Fixture());
            Add("kasim/2.xml", Fixture(Guid.NewGuid().ToString(), "ABC2026000000124"));
            Add("oku-beni.txt", Encoding.UTF8.GetBytes("x"));
        }
        var all = InvoiceFileReader.Read("kasim.zip", buffer.ToArray());
        Assert.Equal(2, all.Count);
        Assert.All(all, x => Assert.Null(x.Error));
        Assert.Contains(all, x => x.Number == "ABC2026000000124" && x.FileName == "kasim.zip / 2.xml");
    }

    [Fact]
    public void UnknownFile_AndScannedPdf_GiveReadableErrors()
    {
        Assert.NotNull(InvoiceFileReader.ReadOne("a.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 }).Error);
        Assert.NotNull(InvoiceFileReader.ReadOne("bozuk.xml", Encoding.UTF8.GetBytes("<Invoice><cbc:ID>")).Error);
        Assert.Contains("taranmış", InvoiceFileReader.ReadText("s.pdf", "  \n ").Error);
    }

    internal static byte[] Pdf(params string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var y = 800.0;
        foreach (var line in lines) { page.AddText(line, 10, new PdfPoint(40, y), font); y -= 16; }
        return builder.Build();
    }

    [Fact]
    public void PdfText_ReadsLinesWhenTheyAddUpToTheTotal()
    {
        var pdf = Pdf("Ornek Cam Ticaret Ltd", "Vergi Dairesi: Konak VKN: 2223334445", "e-FATURA",
            "SAYIN", "Karakus Aluminyum", "VKN: 5556667778",
            "Fatura No: CAM2026000000042", "Fatura Tarihi: 03-12-2026", "ETTN: 0a1b2c3d-1111-2222-3333-444455556666",
            "1 Temperli cam 4+16+4 12,5 m2 800,00 TL %20 2.000,00 TL 10.000,00 TL",
            "2 Montaj iscilik 1 Adet 1.500,00 TL %20 300,00 TL 1.500,00 TL",
            "Mal Hizmet Toplam Tutari 11.500,00 TL", "Hesaplanan KDV(%20) 2.300,00 TL", "Odenecek Tutar 13.800,00 TL");
        var x = InvoiceFileReader.ReadOne("cam.pdf", pdf);
        Assert.Null(x.Error);
        Assert.True(x.FromText);
        Assert.Equal(("CAM2026000000042", new DateOnly(2026, 12, 3), "2223334445", "5556667778"), (x.Number, x.Date!.Value, x.Supplier.TaxNumber, x.Buyer.TaxNumber));
        Assert.Equal("0a1b2c3d-1111-2222-3333-444455556666", x.Ettn);
        Assert.Equal(2, x.Lines.Count);
        Assert.Equal((12.5m, "m²", 800m), (x.Lines[0].Quantity, x.Lines[0].Unit, x.Lines[0].UnitPrice));
        Assert.Equal(13800m, Calc(x).Payable);
    }

    [Fact]
    public void PdfText_FallsBackToOneLinePerVatRate()
    {
        var x = InvoiceFileReader.ReadText("x.pdf", string.Join("\n", "Tedarikci A.S.", "VKN: 2223334445 xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx", "Fatura No: TED2026000000001", "Fatura Tarihi: 01.12.2026",
            "Mal Hizmet Toplam Tutarı 1.100,00", "Hesaplanan KDV (%20) 200,00", "Hesaplanan KDV (%10) 10,00", "Ödenecek Tutar 1.310,00"));
        Assert.Null(x.Error);
        Assert.Equal(2, x.Lines.Count);
        Assert.Equal(1310m, Calc(x).Payable);
    }
}

// Yükle → önizle → kaydet akışı
[Collection("postgres")]
public sealed class InvoiceImportFlowTests(PostgresFixture postgres)
{
    private static MultipartFormDataContent Upload(string token, string mode, params (string Name, byte[] Data)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" }, { new StringContent(mode), "mode" }, { new StringContent("5556667778"), "ownTaxNumber" } };
        foreach (var (name, data) in files) form.Add(new ByteArrayContent(data), "files", name);
        return form;
    }

    [Fact]
    public async Task UploadPreviewSave_CreatesSupplierInvoice_MatchesProduct_AndSkipsDuplicates()
    {
        await using var app = postgres.CreateApp("invoice_import");
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        var token = await client.GetTokenAsync("/yonetim/muhasebe/faturalar/yukle");
        var productId = await app.WithDbAsync(async db => { var p = new Product { Name = "Profil", Code = "PRF-60", Kind = ProductKind.Stock }; db.Products.Add(p); await db.SaveChangesAsync(); return p.Id; });

        var response = await client.PostAsync("/yonetim/muhasebe/faturalar/yukle", Upload(token, "onizle", ("fatura.xml", InvoiceFileReaderTests.Fixture())));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("/onizle?id=", location);
        var fileId = location.Split("id=")[1];
        var preview = WebUtility.HtmlDecode(await client.GetStringAsync(location));
        Assert.Contains("ABC2026000000123", preview);
        Assert.Contains("Yeni cari aç: Örnek Profil Sanayi A.Ş.", preview);
        Assert.Contains("Firmamız", preview);

        response = await client.PostFormAsync("/yonetim/muhasebe/faturalar/yukle/kaydet", token, ("items[0].FileId", fileId), ("items[0].Selected", "true"), ("items[0].Kind", "Purchase"), ("items[0].CustomerId", "0"), ("islem", "onayla"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var invoice = await app.WithDbAsync(db => db.Invoices.Include(x => x.Customer).Include(x => x.Files).SingleAsync(x => x.Number == "ABC2026000000123"));
        Assert.Equal((InvoiceKind.Purchase, InvoiceStatus.Approved, 10584m), (invoice.Kind, invoice.Status, invoice.PayableTry));
        Assert.Equal(("1112223334", PartyType.Supplier), (invoice.Customer!.TaxNumber, invoice.Customer.PartyType));
        Assert.Single(invoice.Files);
        Assert.Equal(60m, await app.WithDbAsync(db => db.StockMovements.Where(x => x.ProductId == productId).SumAsync(x => x.Quantity)));
        Assert.Equal($"/yonetim/muhasebe/faturalar/detay/{invoice.Id}", response.Headers.Location!.OriginalString);
        Assert.Contains("Asıl dosya", WebUtility.HtmlDecode(await client.GetStringAsync(response.Headers.Location!.OriginalString)));

        // Aynı fatura ikinci kez önizlemesiz yüklenirse kaydedilmez; aynı tedarikçinin yeni faturası mevcut cariye bağlanır.
        response = await client.PostAsync("/yonetim/muhasebe/faturalar/yukle", Upload(token, "taslak", ("fatura.xml", InvoiceFileReaderTests.Fixture()), ("ikinci.xml", InvoiceFileReaderTests.Fixture(Guid.NewGuid().ToString(), "ABC2026000000200"))));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var (count, customers, second) = await app.WithDbAsync(async db => (await db.Invoices.CountAsync(), await db.Customers.CountAsync(x => x.TaxNumber == "1112223334"), await db.Invoices.SingleAsync(x => x.Number == "ABC2026000000200")));
        Assert.Equal((2, 1, InvoiceStatus.Draft, invoice.CustomerId), (count, customers, second.Status, second.CustomerId));
    }

    [Fact]
    public async Task OwnInvoice_IsImportedAsSale_KeepingItsNumber()
    {
        await using var app = postgres.CreateApp("invoice_import_sale");
        var client = app.NewClient();
        await client.LoginAsync(AppFactory.AdminEmail);
        var token = await client.GetTokenAsync("/yonetim/muhasebe/faturalar/yukle");
        // Firmanın VKN'si satıcı tarafında: satış faturası
        var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" }, { new StringContent("onayla"), "mode" }, { new StringContent("1112223334"), "ownTaxNumber" } };
        form.Add(new ByteArrayContent(InvoiceFileReaderTests.Fixture()), "files", "satis.xml");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/yonetim/muhasebe/faturalar/yukle", form)).StatusCode);
        var invoice = await app.WithDbAsync(db => db.Invoices.Include(x => x.Customer).SingleAsync());
        Assert.Equal((InvoiceKind.Sale, InvoiceStatus.Approved, "ABC2026000000123", "5556667778"), (invoice.Kind, invoice.Status, invoice.Number, invoice.Customer!.TaxNumber));
    }

    [Fact]
    public async Task InvoiceFile_RequiresAccountingRole()
    {
        var client = postgres.Shared.NewClient();
        var response = await client.GetAsync("/yonetim/muhasebe/faturalar/yukle/dosya/1");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
