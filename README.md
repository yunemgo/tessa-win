# Tessa Win

Windows'ta üst ortada duran küçük bir "ada": dosya rafı, takvim, medya kontrolü, zamanlayıcılar ve
telefon/tabletle kablosuz dosya aktarımı. Android karşılığı: Tessa Phone (`tessa-phone` deposu).

## Kurulum
`Releases` bölümünden `Tessa-Win.exe` indir ve çalıştır. .NET kurmana gerek yok (exe'nin içinde).
Windows 10 (2004 ve üstü) veya Windows 11 gerekir. Güvenlik duvarı sorarsa "Özel ağlar"a izin ver.
İmzasız olduğu için SmartScreen uyarısı çıkabilir: Ek bilgi > Yine de çalıştır.
Güncelleme: Ayarlar > Güncelle.

## Gizlilik ve güvenlik
- Hiçbir veri toplanmaz, hiçbir sunucuya gönderilmez. Aktarım sadece aynı yerel ağdaki eşleşmiş cihazlarla yapılır.
- İnternet yalnızca güncelleme kontrolü ve (isteğe bağlı) takvim bağlantıları için kullanılır.
- Bağlantılar TLS ile şifrelidir. PC kendi sertifikasını üretir (anahtar PC'den çıkmaz), telefon eşleşirken
  sertifikanın parmak izini sabitler. Eşleşme kodu parmak iziyle birlikte doğrulanır.
- Eşleşme sonrası Ayarlar'da "Güvenlik parmak izi" görünür; telefonda da aynısı yazar. Aynıysa araya giren yoktur.
- Uzak/herkese açık Wi-Fi'larda da şifreli çalışır, ama eşleşmeyi evde yapmak en güvenlisidir.

## Office dosyalarını PDF olarak gönderme
Cihaza `.doc`, `.docx`, `.ppt`, `.pptx`, `.xls` veya `.xlsx` gönderirken adada "PDF olarak mı, orijinal olarak mı?"
sorusu çıkar (15 sn cevap verilmezse orijinal gider; aynı anda bırakılan Office dosyaları için tek soru sorulur).
Diğer dosyalar (PDF, resim, video...) eskisi gibi sormadan gider. Telefondan Paylaş > Tessa ile gönderirken de
aynı soru çıkar; PDF seçilirse çeviriyi PC yapar ve gelen klasöre yalnızca PDF konur.

- Dönüşüm için PC'de **Microsoft Office** (Word, PowerPoint, Excel) kurulu olmalı. Office görünmeden çalışır,
  iş bitince kapanır. Geçici dosyalar `%TEMP%\Tessa-pdf-...` içinde oluşturulur ve iş bitince silinir.
- Çeviri olmazsa (Office kurulu değil, parola korumalı ya da bozuk dosya, zaman aşımı) dosya **orijinal haliyle**
  gider/kaydedilir ve "PDF'e çevrilemedi" bildirimi çıkar. Dosya hiçbir durumda kaybolmaz.
- **Excel notu:** Geniş tablolar PDF'te birden fazla sayfaya bölünebilir ya da sütunlar sayfalara dağılabilir.
  PDF, Excel'deki sayfa düzeni (yönlendirme, ölçek, yazdırma alanı) ayarlarına göre oluşur. Düzgün çıkmazsa
  orijinal olarak gönder ya da Excel'de Sayfa Düzeni > "Sığdır" ayarını yapıp tekrar dene.

## Portlar
TCP 53330 (HTTPS) ve UDP 53331 (cihaz bulma). Güvenlik duvarı gerekirse (yönetici PowerShell):

    netsh advfirewall firewall add rule name="Tessa" dir=in action=allow protocol=TCP localport=53330 profile=private
    netsh advfirewall firewall add rule name="Tessa UDP" dir=in action=allow protocol=UDP localport=53331 profile=private

## Sorun bildirme
Sağ üstteki **Issues** sekmesinden yeni bir kayıt aç. Şunları yaz: Windows sürümü, Tessa sürümü
(Ayarlar'da görünür), ne yapmaya çalıştığın ve ne olduğu. Mümkünse ekran görüntüsü ekle.

## Derleme (geliştiriciler için)
    dotnet publish Tessa.csproj -c Release -o publish
