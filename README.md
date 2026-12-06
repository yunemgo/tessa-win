# Tessa Win

[![Son sürüm](https://img.shields.io/github/v/release/yunemgo/tessa-win?label=Son%20s%C3%BCr%C3%BCm)](https://github.com/yunemgo/tessa-win/releases/latest)
· [Değişiklik notları (CHANGELOG)](CHANGELOG.md)

> **English summary:** Tessa Win is a small "dynamic island" for Windows 10/11 that sits at the top of the screen:
> a file shelf, calendar, media controls, timers and quick toggles. It also sends files wirelessly between your PC
> and Android devices running [Tessa Phone](https://github.com/yunemgo/tessa-phone), over your local network only
> (TLS encrypted, no cloud, no account). Download `Tessa-Win.exe` from Releases and the setup wizard does the rest.

Windows'ta ekranın üst ortasında duran küçük bir "ada": dosya rafı, takvim, medya kontrolü ve telefonla kablosuz dosya aktarımı tek yerde.

## Özellikler
- **Dosya ve metin aktarımı, iki yönde:** PC'den telefona/tablete sürükle-bırak ya da Ctrl+V; telefondan PC'ye Paylaş > Tessa. Gelen metin PC'de panoya kopyalanır.
- **Office dosyalarını PDF'e çevirerek gönderme:** Word, PowerPoint ve Excel dosyaları istersen PDF olarak gider.
- **Raf:** Dosyaları adaya bırakıp sonra kullanmak üzere bekletme.
- **Takvim:** Yaklaşan etkinlikler adada.
- **Medya:** Çalan şarkıyı görme, oynat/duraklat/ileri/geri, ses çıkışını seçme.
- **Odak ve zamanlayıcılar:** Pomodoro/uzun/serbest odak sayacı, tam ekran sayaç, PC kapatma. Kendi seslerini ekleyebilirsin (mp3, m4a, wav). Ücretsiz telifsiz sesler için Pixabay veya YouTube Ses Kitaplığı'na bakabilirsin.
- **Hızlı ayarlar:** Wi-Fi, Bluetooth, pil, parlaklık.
- **Temalar.**

## Kurulum
1. [Releases](https://github.com/yunemgo/tessa-win/releases/latest) sayfasından **Tessa-Win.exe** dosyasını indir.
   .NET ya da başka bir şey kurmana gerek yok.
2. Exe'yi kalıcı bir klasöre taşı, ör. `C:\Users\<kullanıcı adın>\Tessa-Win\`. **İndirilenler'de bırakma:**
   Başlat menüsü kısayolu ve "Windows ile başlat" bu dosyayı gösterir, İndirilenler temizlenince Tessa açılmaz.
3. Exe'ye çift tıkla. "Windows kişisel bilgisayarınızı korudu" penceresi çıkarsa **Ek bilgi > Yine de çalıştır**.
   (Uygulama ücretli bir kod imzalama sertifikasıyla imzalı olmadığı için çıkar. Kodun tamamı bu depoda,
   exe'yi GitHub Actions bu koddan derler.)

   ![SmartScreen uyarısı](docs/smartscreen.png)
4. **Kurulum sihirbazı** açılır ve gerisini halleder. Her adım atlanabilir:
   - **Güvenlik duvarı:** Telefonun PC'ye bağlanabilmesi için izin ekler (Windows yönetici onayı ister, Evet de).
   - **Ağ türü:** Ağın "Ortak" ise "Özel" yapmayı önerir (sadece kendi evinin ya da kendi telefonunun ağı için).
   - **Gelen dosyalar:** Telefondan gelen dosyaların kaydedileceği klasör (varsayılan: `Belgeler\Tessa`).
   - **Otomatik başlatma:** Windows açılınca Tessa'nın da açılması.
   - **Telefonu eşleştir:** Ekranda 6 haneli kod çıkar; telefonda Tessa Phone'u açıp bu kodu gir.

**Telefon/tablet için:** [Tessa Phone Releases](https://github.com/yunemgo/tessa-phone/releases/latest) sayfasından
APK'yı kur (ayrıntılar o sayfada).

**Kullanım:** Dosyayı adaya sürükle ya da ada açıkken **Ctrl+V** yap: telefona gider. Telefondan PC'ye:
dosyada **Paylaş > Tessa** ya da Tessa bildirimindeki **Dosya gönder**.

**Ayarlar:** Fareyi adanın üstüne getir, sağ üstteki dişli simgesine tıkla. Sistem tepsisindeki Tessa simgesinden de açılır.

**Güncelleme:** Ayarlar > **Güncelle**. Yeniden indirmen gerekmez.

## Sık sorunlar
**Telefon PC'yi bulamıyor**
1. İki cihaz **aynı Wi-Fi'da** mı? (Ya da PC telefonun hotspot'una bağlı mı?) Okul/iş ağları cihazların birbirini
   görmesini engelleyebilir; telefonun hotspot'unu dene.
   Not: Tessa'nın dosya aktarımı mobil veri harcamaz, ama PC hotspot'a bağlıyken PC'nin kendi internet trafiği
   (OneDrive, Windows Update) harcar. Bunu önlemek için Windows'ta o bağlantıyı Tarifeli bağlantı yap:
   Ayarlar > Ağ ve İnternet > Wi-Fi > ağın adı > Tarifeli bağlantı.
2. Ağ **Özel** mi? Windows Ortak ağlarda gelen bağlantıları engeller. Kendi ağınsa Özel yap.
3. Ayarlar > **Kurulum sihirbazını yeniden aç**: Güvenlik duvarı ve Ağ türü adımları neyin eksik olduğunu gösterir
   ve tek tıkla düzeltir.

**PC'den gönderilen dosya telefona gelmiyor ya da geç geliyor**
Telefon pil tasarrufu için Tessa'yı kapatıyor olabilir. Telefonda Tessa'yı aç: **Arka planda çalışma** kartı
görünüyorsa adımlarını tamamla. Kart görünmüyorsa her şey tamamdır (ana ekrandaki "Arka planda çalışma"
butonuyla tekrar açılır).

**Huawei / Honor:** Kartın tarifine ek olarak Ayarlar > Pil > Uygulama başlatma > Tessa Phone anahtarını kapat,
açılan pencerede üç anahtarı da aç (Otomatik başlatma, İkincil başlatma, Arka planda çalıştır).

**Samsung:** Ayarlar > Uygulamalar > Tessa Phone > Pil > **Kısıtlamasız** seçili olmalı. "Kısıtlı" seçiliyse
Tessa arka planda hiç çalışamaz.

**"PDF'e çevrilemedi" bildirimi**
PDF dönüşümü için PC'de Microsoft Office kurulu olmalı. Parola korumalı ya da bozuk dosyalar çevrilemez; bu durumda
dosya orijinal haliyle gider, kaybolmaz. Geniş Excel tabloları PDF'te birden çok sayfaya bölünebilir: Excel'de
Sayfa Düzeni > Sığdır ayarını yapıp tekrar dene ya da orijinal gönder.

**Eşleşme bozuldu ya da yeni telefon**
Telefonda Tessa'ya PC'nin Ayarlar'ındaki güncel kodu girmen yeter. Kod her eşleşmeden sonra yenilenir; aynı cihaz
tekrar eşleşince eski kaydının yerine geçer, diğer eşleşmiş cihazlar etkilenmez. Yeni cihaz eklemek de aynı şekilde.
Ayarlar'daki **Sıfırla** butonu ise **eşleşmiş tüm cihazları siler** ve yeni kod üretir; sonra her cihazda kodu
yeniden girmen gerekir. Sadece tüm eşleşmeleri kaldırmak istediğinde kullan.

## Gizlilik ve güvenlik
- Dosyalar **sadece yerel ağda**, doğrudan PC ile telefon arasında gider. Bulut, hesap, aracı sunucu yok.
  Hiçbir veri toplanmaz.
- İnternet sadece güncelleme kontrolü, (isteğe bağlı) takvim ve hava durumu için kullanılır.
- **Hava durumu** açıkken seçtiğin şehrin ya da konumunun koordinatı (yaklaşık konum) yarım saatte bir
  [Open-Meteo](https://open-meteo.com)'ya gönderilir; Ayarlar'da şehir ararken yazdığın metin de Open-Meteo'ya gider.
  "Konumumu kullan" seçiliyse konumun Windows'tan alınır ve şehir adını bulmak için koordinat
  [OpenStreetMap Nominatim](https://nominatim.openstreetmap.org)'e gönderilir (sadece konum ~5 km'den fazla değişince).
  Hesap ya da anahtar yok. Ayarlar > Hava durumu > "Hava durumunu göster" kapatılırsa hiçbir istek yapılmaz.
- Bağlantı **TLS ile şifrelidir**. PC kendi sertifikasını üretir, anahtarı PC'den çıkmaz.
- Eşleşirken telefon PC'nin sertifika **parmak izini** kaydeder ve sonra sadece o PC'ye bağlanır. Parmak izi PC'de
  Ayarlar'da ve telefonda görünür: ikisi aynıysa araya giren yoktur. Eşleşmeyi en güvenlisi evde yapmaktır.

## Hata bildirimi
[Issues](https://github.com/yunemgo/tessa-win/issues) sayfasından yeni kayıt aç (hazır form var). Windows sürümü,
Tessa sürümü (Ayarlar'da yazar), ne yapmaya çalıştığın ve ne olduğu; mümkünse ekran görüntüsü.

## Lisans
[MIT](LICENSE): ücretsiz kullan, değiştir, paylaş.

---

## Gelişmiş
Normal kullanım için bu bölümü okuman gerekmez.

**Gereksinimler:** Windows 10 (2004 ve üstü) veya Windows 11, x64. Telefon: Android 10 ve üstü.

**Portlar:** TCP 53330 (HTTPS sunucu) ve UDP 53331 (cihaz bulma). Sihirbaz "Tessa" adlı bir güvenlik duvarı kural
grubu ekler, sadece Özel ve Etki alanı ağları için (Ortak ağlar bilerek kapalı). Kurallar porta bağlıdır,
güncelleme ya da exe'yi taşımak onları bozmaz. Elle eklemek için (yönetici PowerShell):

    netsh advfirewall firewall add rule name="Tessa" dir=in action=allow protocol=TCP localport=53330 profile=private,domain
    netsh advfirewall firewall add rule name="Tessa UDP" dir=in action=allow protocol=UDP localport=53331 profile=private,domain

Ağı Özel yapmak için: Windows Ayarlar > Ağ ve İnternet > Wi-Fi (ya da Ethernet) > ağın adı > **Özel ağ**.

**Klavye kısayolları:** Ctrl+V (ada açıkken) panodakini gönderir: dosya, resim ya da metin. Ctrl+Alt+V ada kapalıyken de gönderir,
Ctrl+Alt+S ekran görüntüsü alıp gönderir. Bir cihaz kartı seçiliyse hedef odur. Metinde kart seçili değilse bağlı tek cihaza gider,
birden fazla cihaz bağlıysa adada "Hangi cihaza?" diye sorar. Cihaz kartına sağ tıklayıp **Metin gönder** de seçebilirsin.

**PDF dönüşümü:** Office görünmeden çalışır, sadece kendi açtığı Office sürecini kapatır (açık belgelerine dokunmaz).
Geçici dosyalar `%TEMP%\Tessa-pdf-...` içinde oluşur ve iş bitince silinir. Soruya 15 sn içinde cevap verilmezse orijinal gider.

**Dosyalar:** Ayarlar, TLS sertifikası (`tls.pfx`) ve güncelleme günlüğü (`update.log`) `%AppData%\Tessa\` içinde.
Seçilen gelen klasörüne ulaşılamazsa (ör. çıkarılmış USB disk) dosyalar geçici olarak `Belgeler\Tessa`'ya kaydedilir
ve bildirim çıkar.

**Derleme:**

    dotnet publish Tessa.csproj -c Release -o publish

Her push'ta GitHub Actions exe'yi derleyip `v{numara}` etiketiyle yayınlar.
