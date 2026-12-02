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

## Portlar
TCP 53330 (HTTPS) ve UDP 53331 (cihaz bulma). Güvenlik duvarı gerekirse (yönetici PowerShell):

    netsh advfirewall firewall add rule name="Tessa" dir=in action=allow protocol=TCP localport=53330 profile=private
    netsh advfirewall firewall add rule name="Tessa UDP" dir=in action=allow protocol=UDP localport=53331 profile=private

## Sorun bildirme
Sağ üstteki **Issues** sekmesinden yeni bir kayıt aç. Şunları yaz: Windows sürümü, Tessa sürümü
(Ayarlar'da görünür), ne yapmaya çalıştığın ve ne olduğu. Mümkünse ekran görüntüsü ekle.

## Derleme (geliştiriciler için)
    dotnet publish Tessa.csproj -c Release -o publish
