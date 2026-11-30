# Tessa (PC) v0.6

Derleme:
    dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish

Tablet köprüsü: Tessa açılınca TCP 53330 ve UDP 53331 portlarını dinler.
Tablet ve telefon uygulaması (aynı APK) (TessaTablet klasörü) bu sunucuya bağlanır.
Gelen dosyalar: %USERPROFILE%\Tessa\Tabletten

Kısayollar: Ctrl+Alt+S ekran görüntüsü -> tablet, Ctrl+Alt+V panoyu tablete gönder,
panel odaktayken Ctrl+V. Ayarlar'dan "Kopyalanan görüntüyü otomatik gönder" açılabilir.

Güvenlik duvarı (gerekirse, yönetici PowerShell):
    netsh advfirewall firewall add rule name="Tessa" dir=in action=allow protocol=TCP localport=53330 profile=any
    netsh advfirewall firewall add rule name="Tessa UDP" dir=in action=allow protocol=UDP localport=53331 profile=any
