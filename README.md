# Eklenecek Özellikler
1. Çizim listeleri kısmında yer alan Alüminyum Doğrama, Plastik Doğrama, Panjur, Korkuluk, Cam Balkon türleri için her birinin
   - sektördeki tüm markaları araştır ve ekle
   - her markanın kendi içindeki ürün gamını serilerini tüm özellikleri ile çizim modülüne dahil et
   - hesaplamaların kontrolünü yap

   **Durum (17.12.2026): yapıldı.** Ayrıntısı aşağıda, "Marka ve seri kataloğu" ile "Hesap kontrolü" başlıklarında.

# Eklenen Özellikler

## Marka ve seri kataloğu (madde 1)
Seriler üreticilerin kendi sitelerinden derlendi (`Data/BrandSeriesCatalog.cs`). Bilgi alanları (seri tipi, profil derinliği,
odacık, conta, cam kalınlığı, Uf/Uw, ses değeri, kaynak sayfa) sitede yazdığı gibidir; sitede yazmayan değer boş bırakıldı,
tahmin yazılmadı. Fiyatlar boştur. Çizim ölçüleri sitelerde verilmediği için ürün türünün örnek değerleriyle gelir; üretime
geçmeden teknik katalogdan girilmelidir (Ayarlar > Profil sistemleri).

| Ürün türü | Marka | Seriler |
|---|---|---|
| Plastik doğrama | Winsa | Safir 76, Dorado 76, Revotech, Revotech Gold, Comfort Slide Plus, Panorama HS 76, Lotus |
| | Egepen | Legend, Legend Art, Zendow, Legend Sürme Plus, Sürme Sistemi, HS76 Sürme, Slimslide |
| | Pimapen | Nirvana, Carisma, Dynamic Power, Albatros, Infinity HBSB |
| | Fıratpen | Garnet 70, Selenit 75, Elegance 80, Redonit 85, Maxenia Yalıtımlı Sürme |
| | Adopen | Atlantik 777, Pasifik 800-860, 888 Seri, 770 Thermo Slide, Perge 232 Sürme |
| | Rehau | Euro-Design 70, Brillant-Design, Synego, Artevo, Synego Slide, Synego Kaldır-sür |
| | Kompen | KOM 7600, Noble, Hyperline |
| | Gealan | S 9000, S 8000, Kubus |
| | Veka | Softline 76 MD, Softline 82 MD |
| | Aline | Solid 82, Ancha 70, Agena 60 |
| Alüminyum doğrama | Asaş (Rescara) | RWT75, RWT75F, RWT95, RST102 Plus |
| | Çuhadaroğlu (interal) | DS 70, DS 90, ST 70, ST 80, ST 80 HI, ST 80 S, DS 75 KT, S 36 KS, S 50, DS 72 IW, MDS 50 |
| | Alutem | TW64, Aldoks (yalıtımsız) |
| | Reynaers | MasterLine 8, ConceptSystem 77, SlimLine 38 |
| | Schüco | AWS 75.SI+, AWS 90.SI+, AWS 75 PD, AWS 90 BS.SI+, ASS 77 PD.HI, ASE 80.HI |
| Panjur | Winsa | Winstor (lamel 37/55 mm, kutu 185-225 mm) |
| | Pimapen | Storbox (lamel 37/55 mm, kutu 165-235 mm) |
| | Egepen | Storbox (kutu 185×220, 220×255) |
| Korkuluk | Alutem | Bazalı, Kare, Yuvarlak küpeşte |
| Cam balkon | Winsa | Veranda (katlanır, 8-10 mm tek cam, 24-30 mm ısıcam) |
| | Alutem | Kayar Katlanır, Isıcamlı Katlanır, Sürme Cam Balkon |
| | Albert Genau | Tiara Twinmax (ısıcamlı katlanır) |

- Katalog, eksik marka ve ürün türü eşleşmelerini de ekler (ör. Winsa artık panjur ve cam balkon markası olarak da seçilir).
- Panjur serilerinde lamel ve kutu ölçüsü çizime ve hesaba geçer.
- Profil sistemleri listesinde sütunlar ürün türüne göre adlanır (panjurda "Lamel / Kutu"), "Isı / ses" sütunu eklendi.
- **Eklenemeyenler:** Kalde, Winer, Penhouse, Baywin, Linea Rossa, Sistem Alüminyum, Vitrum, Apart Grup ve Black Cam Balkon
  sitelerine erişilemedi (sertifika/DNS hatası) veya sitede seri bilgisi yok. Alumil'in sitesi yalnızca seri ailelerini
  (Smartia, Supreme, Comfort) veriyor. Bu markaların serileri Ayarlar > Profil sistemleri > Yeni seri ile elle girilir.

## Hesap kontrolü (madde 1)
Doğrama (`WindowCalculator`) ile panjur, korkuluk ve cam balkon (`ProductCalculator`) hesapları elle hesaplanan örneklerle
karşılaştırıldı.
- **Düzeltildi: cam çıtası boyu.** Çıta, cam ölçüsünde kesiliyordu; yani cam yuvasından her kenarda cam payı (ör. 2 × 5 mm)
  kadar kısaydı. Artık cam yuvası boyunda kesilir; cam ölçüsü değişmedi. Profil maliyeti de buna göre biraz artar.
- **Doğru bulundu:** kasa ve kanat kesimleri (kaynak payı dahil), kanat bindirmesi, kayıt payları, kemer yay boyu
  (r·2·asin(w/2r)), eğimli üst kenar, sürme bölmede kayıt olmaması, fire/işçilik/kâr sırası; cam balkonda sürme panel
  genişliği ((G + bindirme × (n-1)) / n); korkulukta dikme sayısı ve çubuk aralığının seçilen aralığı (110 mm) aşmaması.
- **Bilerek değiştirilmedi:** panjur lamel adedi perde yüksekliğinin lamel yüksekliğine bölümüdür; kutuya sarılan fazladan
  lamel yoktur. Üretici föyünde fazladan lamel isteniyorsa adet elle artırılmalıdır.

## Yazdırma seçenekleri
Tüm çıktılarda bölüm seçerek yazdırma (`wwwroot/js/print-parts.js`). Seçenekler sayfanın Yazdır menüsündedir; Ctrl+P ilk seçeneği basar.
- **Çizim listesi:** Çizimler · Malzemeler · Kesim planı · Çizimler ve malzemeler · Maliyet. Maliyet başka hiçbir çıktıya girmez.
- **Montaj listesi** (eski ölçü listesi): yalnızca ürün adı, ölçü, adet ve not; çizimli veya çizimsiz.
- **Teklif, sözleşme, iş emri:** çizimli veya çizimsiz. Çizimsiz iş emrinde pozlar tablo olarak basılır.
- **Cam listesi:** fiyatlı/fiyatsız × çizimli/çizimsiz (fiyatsız çıktı camcıya sipariş içindir).
- **Teklif detayı:** iç kullanım için maliyet dökümü.
- **Ürün ve stok:** stok listesi fiyatlı veya fiyatsız.

## ERP eklemeleri
- **Demirbaş ve araçlar** (Saha ve servis > Demirbaş ve araçlar, `/yonetim/demirbaslar`): araç, makine ve aletler; plaka /
  demirbaş no, zimmetli personel, alış değeri, km. Muayene, trafik sigortası, kasko ve bakım tarihleri 30 gün kala menüde ve
  bildirim zilinde uyarı verir. Bakım/onarım/muayene geçmişi masraflarıyla tutulur; kayıtta "sonraki tarih" girilirse ilgili
  takip tarihi güncellenir. Liste ve geçmiş, değerli veya değersiz basılır.
- **Personel izinleri** (Ön muhasebe > İzinler, `/yonetim/muhasebe/personel/izinler`): yıllık, mazeret, raporlu, ücretsiz,
  idari ve doğum izinleri. Yıllık izin hakkı İş Kanunu m.53'e göre işe başlama tarihinden hesaplanır (1-5 yıl 14, 5-15 yıl 20,
  15 yıl ve üstü 26 iş günü). Kalan gün, bugün izinde olanlar ve çakışan izin kontrolü; her izin için imzalı izin formu basılır.
- **Stok sayımı** (Ön muhasebe > Stok sayımı, `/yonetim/muhasebe/urunler/sayim`): sayım açılınca kayıtlı miktarlar yazılır;
  kör veya kayıtlı miktarlı sayım formu basılır; sayılan miktarlar girilip onaylanınca farklar "Düzeltme" hareketi olarak
  stoğa işlenir. Fark, onay anındaki stoğa göre hesaplanır; sayım sırasında olan hareketler kaybolmaz.
- **Garanti belgesi** (sipariş sayfası > Yazdır > Garanti belgesi): teslim edilen ürünler, marka/seri, ölçü ve adet;
  garanti süresi (sözleşmedeki `garanti_suresi`, yoksa şablon, varsayılan 2 yıl) ve bitiş tarihi, kapsam dışı haller, bakım
  önerileri ve servis talebi için takip QR kodu.

## Sade panel düzeni
- Solda yalnızca bölümler, üstte seçili bölümün sayfaları, az kullanılanlar "Daha fazla" menüsünde; hiçbir ekran kaldırılmadı.
  Arama kutusu sayfa adlarını da bulur ("/" kısayolu). Menü `_AdminLayout.cshtml`, görünüm `admin.css`, ortak davranışlar `wwwroot/js/admin-layout.js`.
- Uzun sayfa: kapsayıcıya `data-tabs`, bölümlere `data-tab="Ad"` yazılır. Satır düğmeleri kendiliğinden "⋯" menüsüne, uzun
  açıklamalar başlık yanındaki "i" düğmesine toplanır; yeni ekranda ek kod gerekmez.

## Şantiye odaklı site içeriği
- Cephe ve korkuluk hizmet sayfaları, müteahhitlere yönelik `/santiye` sayfası, yenilenen ana sayfa ve arama metinleri.
  Gerekçe, rakip incelemesi ve firmadan beklenen bilgiler: `docs/pazarlama-arastirmasi.md`.

# Sonraki Adımlar (önerilen, yapılmadı)

## Öncelikli
1. **Sipariş bazında gerçek kâr:** kullanılan malzeme, adam-gün işçiliği ve masraflar satış tutarıyla ve teklifteki tahmini
   maliyetle karşılaştırılır.
2. **Keşifte fotoğraf:** telefondan her ölçü satırına fotoğraf eklenir (servis formundaki fotoğraf altyapısı örnek alınır).
3. **Sitedeki teklif formuna fotoğraf ve yaklaşık ölçü:** müşteri fotoğraf gönderir, keşfe gitmeden ön fiyat verilebilir.
4. **Önce/sonra fotoğraflarını yayınlama (7.21):** servis fotoğrafları müşterinin izniyle galeriye ve sosyal medya
   görsellerine aktarılır.

## Satış
5. **Seçenekli teklif:** ekonomik, standart ve üst seri fiyatları tek belgede; müşteri online onay sayfasında birini seçer.
6. **Teklif revizyonları:** eski sürümler saklanır; neyin değiştiği ve hangi sürümün onaylandığı görünür.
7. **Sitede yaklaşık fiyat hesaplayıcı:** ürün türü ve ölçüye göre fiyat aralığı verir, sonunda keşif talebi alır.
   Karar gerekli: fiyat aralığı herkese açık olsun mu?

## İşletme ve güvenlik
8. **İki adımlı giriş:** yönetim paneli hesapları için.
9. **Telefona kurulan panel (PWA):** ekip paneli ana ekrandan uygulama gibi açar.
10. **Satın alma siparişi:** tedarikçiye sipariş, kısmi teslim alma ve faturayla eşleştirme (şu an malzeme ihtiyacından taslak
    alış faturası oluşuyor).
11. **Resmi tatil takvimi:** izin günü hesabında ve personel takviminde resmi tatillerin otomatik düşülmesi.

## Dış karara veya bilgiye bağlı
- **e-Fatura / e-Arşiv:** resmi gönderim için GİB onaylı bir entegratör seçilmeli.
- **Bordro:** brüt-net maaş, SGK ve vergi hesabı (şu an net maaş ve hakediş takibi var); mali müşavir yapıyorsa gerekmez.
- **Eksik marka serileri:** siteleri açılmayan markaların (Kalde, Winer, Penhouse, Baywin, Vitrum, Apart, Black Cam Balkon)
  serilerinin kataloğa eklenmesi.
