# Tessa Win değişiklik notları

En yeni sürüm en üstte. Tessa açıksa güncellemek için: adaya sağ tıkla > Ayarlar > Güncelle.
Tüm sürümler: [Releases](https://github.com/yunemgo/tessa-win/releases)

## v30 (2026-12-17)
- Yeni "Dönüştür" sekmesi (Raf ile Zamanlayıcı arasında). Dosyaları bırak ya da seç, sağda sadece o dosyaya uyan hedefler çıkar.
  - Office: Word, PowerPoint ve Excel'den PDF; PDF'ten Word; Excel'den CSV (etkin sayfa ya da tüm sayfalar ayrı ayrı); CSV'den Excel; Word'den düz metin. Office kurulu değilse bu seçenekler gri görünür.
  - PDF: birleştir (sırayı ↑ ↓ ile değiştir), sayfalara böl, sayfa aralığı al, sayfaları resme çevir (PNG/JPG, çözünürlük seçilir). Resimlerden tek PDF.
  - Resim: PNG, JPG, BMP'ye çevir, boyutlandır (yüzde ya da en uzun kenar), JPG kalitesi. WEBP ve HEIC dosyaları açılır (HEIC için Windows'un HEIF uzantısı gerekir).
  - Ses ve video: videodan MP3/M4A, sesler arasında MP3/M4A/WAV, videoyu 720p ya da 480p'ye küçült.
- Sonuç orijinal dosyanın yanına "ad_donusturuldu" adıyla kaydedilir. İstersen Ayarlar'dan "Belgeler\Tessa\Dönüştürülenler" klasörünü seçebilirsin.
- Her dosyanın kendi ilerlemesi ve iptal düğmesi var; biri hata verirse diğerleri devam eder. Biten dosyayı klasörde gösterebilir, rafa ekleyebilir ya da cihaza gönderebilirsin.
- "Son dönüşümler" listesi son 10 dosyayı gösterir, tıklayınca açılır.
- Raftaki dosyaları Dönüştür sekmesine sürükleyebilir ya da sağ tık > "Dönüştür..." diyebilirsin.
- Cihazdan gelen dönüştürme istekleri PC'de yapılıp sonuç cihaza geri gönderilir (PC'de dosya bırakılmaz).

## v29 (2026-12-06)
- Odak sesleri yenilendi: hazır yağmur/beyaz/kahverengi gürültü kaldırıldı, yerine kendi seslerini ekleyebileceğin 3 ses yeri geldi (♪ düğmesi).
  - "Ses ekle" ile dosya seç ya da dosyayı satırın üstüne sürükleyip bırak. mp3, m4a, wav, ogg ve Windows'un açabildiği diğer biçimler çalışır.
  - Ses Tessa'ya kopyalanır: orijinal dosyayı silsen ya da taşısan da çalmaya devam eder. Kaldırınca kopyası da silinir.
  - Her sesin adını değiştirebilir, ▶ ile dinleyebilirsin. "Kapalı" ya da 3 sesten biri seçilir.
  - Ses odak boyunca kesintisiz döngüde çalar; tekrar başa dönerken boşluk ya da tık duyulmaz, başlarken ve dururken yumuşakça açılıp kapanır.
  - Odağı duraklatınca ses de durur, devam edince kaldığı yerden sürer. Molada susar; istersen "Molada da çalsın"ı aç.
  - Dosya bozuksa ya da açılamıyorsa satırda "Açılamadı" yazar.
- Bipler, tik sesi ve ses seviyesi kaydırıcısı aynen duruyor.

## v28 (2026-12-03)
- Zamanlayıcı sekmesi yeniden tasarlandı:
  - Solda yeni "Odak" kartı: büyük, dönen (flip) rakamlar ve ilerleme çubuğu. Modlar: Pomodoro 25/5, Uzun 50/10 ve Serbest (eski sayaç).
  - 4 odaktan sonra 15 dk uzun mola. Biten seanslar 4 noktayla gösterilir. Başlat/Duraklat, Sıfırla, Atla düğmeleri var.
  - "Neye çalışıyorsun?" kutusu: yazdığın konu sekmede ve tam ekran sayaçta görünür. Küçük adanın üstüne gelince ipucu olarak çıkar.
  - Bugünün özeti ("3 seans · 1 sa 15 dk") ve son 7 günün grafiği; özete tıklayınca açılır.
  - Sesler (♪ düğmesi): başlangıç/bitiş bipi, son 10 saniye bipi, tik sesi. Arka plan sesi olarak yağmur, beyaz gürültü ya da kahverengi gürültü çalabilir; kendi ses seviyesi var.
  - "Tam ekran" düğmesi büyük bir sayaç açar. Flip koyu, Flip açık ve Minimal stilleri var, renkleri temaya uyar. Esc ile kapanır.
  - Ayarlar'da yeni "Odak" bölümü: Pomodoro süreleri, uzun mola, "mola bitince odak kendiliğinden başlasın", tam ekran stili ve hangi ekranda açılacağı.
  - Odak sürerken küçük adada kalan süre ve altta ince bir ilerleme çubuğu görünür.
- PC kapatma kartı küçüldü:
  - Kapat / Yeniden başlat / Uyku seçilir, sonra 30 dk, 1 sa, 2 sa, Özel ya da Saatinde.
  - Planlanınca kalan süre, İptal ve +10 dk görünür.
  - Kapanmadan 1 dakika önce adada uyarı çıkar: "Ertele 10 dk" ya da "İptal et".
- Küçük adada saat daha belirgin oldu. Hava durumu, pil ve odak süresi daha küçük ve soluk görünür.
  - Müzik çalarken ses çubukları öne çıkar; saat ve pil aynı küçük boyutta kalır.
  - Pil simgesi küçüldü ve "%100" yerine sadece "100" yazar. Şarj işareti ve %20 altında kırmızı renk aynen duruyor.

## v27 (2026-12-03)
- Cihaz ekranında PC'nin adının yanında bağlı olunan ağın adı görünür (ör. "Bağlı: YUNUS-PC · ev-wifi"). Cihazda Tessa Phone v20 gerekir; cihazda konum izni istenmez.

## v26 (2026-12-03)
- Metin gönderme, iki yönde (cihazda Tessa Phone v20 gerekir):
  - Panoda sadece metin varken Ctrl+V (ya da Ctrl+Alt+V) metni cihaza gönderir. Eskiden hiçbir şey olmuyordu.
  - Kart seçili değilse metin bağlı tek cihaza gider; birden fazla cihaz bağlıysa adada "Metin hangi cihaza gitsin?" diye sorar. Dosya ve resimlerde kural aynı kaldı.
  - Cihaz kartına sağ tıklayınca "Metin gönder": panodaki metinle dolu bir kutu açılır, düzenleyip gönderirsin.
  - Cihazdan gelen metin PC'nin panosuna kopyalanır, adada "Metin kopyalandı" yazar.
- Word veya Excel'den kopyalayıp Ctrl+V yapınca resim yerine metin gider.
- Panoda gönderilecek bir şey yoksa artık "Panoda gönderilecek bir şey yok" yazıyor.
- Cihaz kartının sağ tık menüsünde "Adı değiştir" de var.

## v25 (2026-12-03)
- Hava durumunda en yüksek ve en düşük sıcaklık artık oklarla gösteriliyor: "↑11° ↓5°" (özette, panelde ve 7 günlük listede).
- Hava durumunda hiçbir yerde koordinat görünmez; sadece şehir/bölge adı yazar, ad bulunamazsa "Konumum".
- Hava durumu panelinde "Hissedilen" ve "UV" satırlarının kesilmesi düzeltildi.

## v24 (2026-12-03)
- Tema ayarları düzeltildi: bir seçim artık başka bir ayarı kendiliğinden değiştirmiyor.
  - Palet seçmek bütün renkleri değiştirir ama modu (Koyu/Açık) değiştirmez. Açık moddayken koyu bir palet seçince o paletin açık hâli gelir.
  - "Renkler" satırı artık sadece vurgu rengini değiştirir; "Paletin rengi" ile paletin kendi vurgusuna dönülür.
  - Windows vurgusu açıkken renk ya da palet seçince seçtiğin renk görünür (eskiden Windows'un rengi kalıyordu).
  - Özel renk sadece seçtiğin hedefi (Arka plan / Kart / Vurgu / Yazı) değiştirir ve renk tam olarak seçtiğin gibi uygulanır. Bir renge tıklayınca kart ya da yazı renginin kendiliğinden kayması düzeldi.
- Yeni renk seçici: kare renk alanı, yanında ton çubuğu ve altında koyuluk/açıklık kaydırıcısı. Sürükledikçe ada anında değişir. Renk kodu kutusu ve hazır renk noktaları isteyen için duruyor.
- Seçili olan her zaman belli: seçili renk ve palette ✓ işareti, özel renk hedefi dolu görünür. Özel renklerin "Benim paletlerim"de "Özel" kartı olarak durur, palet denedikten sonra ona geri dönebilirsin.
- Seçtiğin renkler okunmayı zorlaştırırsa "Okunması zor" uyarısı ve "Düzelt" düğmesi çıkar. Koyu moddayken açık bir arka plan seçersen "Açık moda geç" önerisi gelir; basmazsan hiçbir şey değişmez.
- "Saydamlık" etiketi "Opaklık" oldu (%100 = tamamen opak). Kayıtlı değerin aynen kalır.
- Eski 8 tema (Lavanta, Okyanus, Mint, Gül, Şeftali, Grafit, Bulut, Kum) Paletler'e taşındı, renkleri aynı. Mevcut temanın görünümü değişmez.

## v23 (2026-12-03)
- Kapalı adada solda hava durumu (simge ve sıcaklık), sağda pil yüzdesi. Şarjdayken şimşek işareti çıkar, pil %20'nin altındaysa kırmızı olur.
- Müzik çalarken eski düzen aynen duruyor (solda soluk saat, ortada çubuklar), pil yine sağda. Solda sayaç ya da aktarım görünürken hava gizlenir.
- Ada, sığmayan bir şey olursa biraz genişler (en fazla 240 px); yazılar kesilmez.
- Açık adada sekmelerin yanında hava özeti: "Gebze · Hafif yağmur · 9° · Y:11° D:5°". Tıklayınca hava paneli açılır: şimdiki durum (hissedilen, nem, UV, rüzgâr, gün doğumu ve batımı), saatlik tahmin (sıcaklık, yağış olasılığı, rüzgâr) ve 7 günlük tahmin.
- Ayarlar'da yeni "Hava durumu" bölümü: aç/kapa, şehir arama ve "Konumumu kullan". Konum seçiliyse laptopla yer değiştirince hava da kendiliğinden değişir.
- İlk açılışta bir kez "Hava durumu için konumun kullanılsın mı?" diye sorar. İzin yoksa şehir aramaya geçer.
- Hava durumu yarım saatte bir güncellenir. İnternet yoksa son veri "son güncelleme" saatiyle gösterilir. Veri: Open-Meteo.

## v22 (2026-12-03)
- Ana sekmedeki hızlı ayarlara "Paylaşım" satırı eklendi: Windows Mobil etkin noktayı tek dokunuşla açıp kapatabilirsin. Satırda "Kapalı" ya da "Açık · 2 cihaz bağlı" gibi durum görünür.
- "Paylaşım" yazısının yanındaki (i) simgesi ağ adını ve şifreyi gösterir. Şifre gizli gelir, göz simgesiyle görünür; ikisi de kopyalanabilir.
- Paylaşım açılamazsa (internet yok, Wi-Fi kapalı, Wi-Fi kartı desteklemiyor, yönetici kısıtlaması) sebebi Türkçe olarak yazılır.
- Cihazlar PC'nin paylaştığı ağa bağlanınca da Tessa çalışır. İlk açılışta bir kez yönetici izni ister. Bu izin portu sadece PC'nin kendi paylaşım ağında açar; kafe Wi-Fi'ı gibi diğer ortak ağlarda port kapalı kalır. Daha önce Windows'un izin penceresinde "Ortak ağlar" işaretlendiyse o izin de sadece özel ağlarla sınırlanır.
- Kart sığmadığında (ör. büyük yazı boyutunda) Wi-Fi, Bluetooth, pil ve parlaklık satırları birlikte biraz küçülür.

## v21 (2026-12-03)
- Ayarlar sayfası yenilendi: solda Tema, sağda tek bir "Genel" alanı (Cihazlar, Uygulama, Takvim). İki alan da kaydırılabiliyor.
- Hiçbir yazı ya da buton kesilmiyor; sığmayan buton alt satıra geçiyor ("Cihaz kartları" satırındaki kesik buton düzeldi).
- Takvim kompakt: "1 takvim bağlı · Son senkron 03:07" ve yanında Düzenle / Nasıl?. Düzenle'de adresler şifre gibi gizli (başı ve sonu görünür); göz simgesiyle tamamı görülebiliyor, × ile siliniyor.
- Tema: Koyu / Açık / Windows'a uy modu. Açık modda koyu renkler, koyu modda açık renkler kendiliğinden uyarlanıyor.
- 11 yeni hazır palet (Gece mavisi, Derin okyanus, Orman, Gün batımı, Lavanta gecesi, Kiraz, Kum (koyu), Kahve, Buz (açık), Kağıt (açık), Neon); her biri arka plan, kart, vurgu ve yazı renklerini birlikte değiştiriyor. Mevcut renkler aynen duruyor.
- Özel renk: arka plan, kart, vurgu ya da yazı için paletten seç veya renk kodu yaz. Beğendiğin kombinasyonu "Paletimi kaydet" ile saklayabilirsin (silmek için palete sağ tık).
- "Windows vurgu rengini kullan", saydamlık kaydırıcısı, köşe yuvarlaklığı (Az / Normal / Çok), yazı boyutu (Küçük / Normal / Büyük), animasyon (Hızlı / Normal / Kapalı). Her değişiklik anında görünüyor.
- Yazılar her renkte okunur kalıyor: okunması zor bir renk seçilirse ton kendiliğinden ayarlanıyor. Bu yüzden Grafit, Bulut ve Kum'da gri yazı ve vurgu tonu çok az değişti.
- Mevcut tema, takvim adresi ve cihazlar korunuyor.

## v20 (2026-12-03)
- Cihaz kartları artık ada açılıp kapanırken kaymıyor ve zıplamıyor, hep aynı yerde duruyor.
- Ayarlar'da "Cihaz kartları: Yan yana / Alt alta" seçimi. Alt alta düzende 3-4 cihaz 2x2 dizilir; yan yana düzende kartlar sığacak kadar küçülür.
- Kartın genişliği sol alt köşesinden sürüklenerek ayarlanıyor. Raf ile cihazlar arasındaki ayraç kaldırıldı.
- Alttaki "Tabletten geldi" yazısı kalktı: dosya gelince o cihazın kartında birkaç saniye "1 dosya geldi" yazıyor. Gönderim durumu da hedef kartta görünüyor.
- En fazla 4 cihaz eşleşebiliyor; 5. cihazda "En fazla 4 cihaz; önce birini kaldır" uyarısı çıkıyor. Ayarlar'da her cihazın yanında "Kaldır" butonu var.
- Yeni eşleşen cihazın adı "Cihaz 1", "Cihaz 2" gibi oluyor; kartta altında cihazın model kodu görünüyor. Adı kalem simgesiyle değiştirebilirsin. Mevcut cihaz adları değişmedi.
- Aynı cihaz yeniden eşleşince adını, kart genişliğini ve yerini koruyor.
- Arayüzde "telefon/tablet" yerine genel "cihaz" ifadesi kullanılıyor.

## v19 (2026-12-03)
- Raf artık masaüstündeki dosyalar gibi çalışıyor: boş yerde basılı tutup sürükleyerek seçim, Ctrl+tık, Shift+tık, Ctrl+A. Boşa tıklayınca seçim kalkıyor, seçili öğeler daha belirgin.
- Raftaki öğeleri (birden fazla da olur) cihaz kartına sürükleyince o cihaza gidiyor; bırakırken kart vurgulanıyor.
- Klasörler de gönderilebiliyor: içindeki dosyalar tek tek gider. 50'den fazla dosya varsa "Tek tek / Zip olarak" diye soruyor.
- Raftaki öğeler masaüstüne, Explorer'a, WhatsApp'a, Chrome'a sürüklenebiliyor; kopyalanıyor, raftan silinmiyor.
- Raftaki klasöre çift tıklayınca (ya da Enter) içi rafta açılıyor; içindeki dosyalar da seçilip sürüklenebiliyor. Geri butonu ya da Backspace ile dönülüyor.
- Kısayollar: Delete raftan kaldırır (dosya silinmez), Enter açar, Ctrl+C dosyaları kopyalar (Explorer'da Ctrl+V ile yapıştırılır).
- Sağ tık menüsüne "Kopyala", "Explorer'da aç" ve klasör içindeyken "Rafa ekle" eklendi; "Gönder" altında cihazlar listeleniyor.
- Sürükleme sırasında ada kapanmıyor.

## v18 (2026-12-03)
- Tam ekranda iki aşamalı açılma: imleç üst ortaya gelince önce küçük ada görünür, biraz bekleyince tam açılır.

## v17 (2026-12-03)
- Ada artık büyütülmüş pencerelerin (Chrome, Claude) ve masaüstünün altında kaybolmuyor, hep üstte kalıyor.
- Ada sadece gerçek tam ekranda (video, oyun, F11) gizleniyor.
- Tam ekrandayken gelen dosyalar sessizce kaydediliyor, çıkınca "X dosya geldi" özeti çıkıyor.
- Açılışta "Tessa açıldı" bildirimi. Zaten açıkken tekrar açılırsa ikinci kopya açılmıyor, ada "Tessa açık" yazıyor.

## v16 (2026-12-02)
- Medya çalarken saat sola kayıp soluklaşıyor, ses barları ortaya geliyor. Medya durunca eski haline dönüyor.

## v15 (2026-12-02)
- Ayarlar'daki eşleşme "Sıfırla" butonuna onay penceresi eklendi (varsayılan: Vazgeç).

## v14 (2026-12-02)
- İlk açılış kurulum sihirbazı: güvenlik duvarı, ağ türü, gelen klasörü, otomatik başlatma, telefon eşleştirme.
- Ayarlar'dan "Kurulum sihirbazını yeniden aç".
- Eski bir sürümü gösteren "Windows ile başlat" kaydı otomatik düzeltiliyor.

## v13 (2026-12-02)
- Yeni kullanıcılarda varsayılan gelen klasörü Belgeler\Tessa (mevcut ayarlar korunuyor).
- MIT lisansı ve hata bildirimi formu.
- Sadece doküman değişen güncellemeler artık yeni sürüm çıkarmıyor.

## v12 (2026-12-02)
- Güncelleyici yavaş bağlantıda yarıda kalmıyor; kaldığı yerden devam ediyor, daha açık hata mesajları veriyor.

## v11 (2026-12-02)
- Word, PowerPoint ve Excel dosyaları gönderilmeden önce PDF'e çevrilebiliyor. Çeviri başarısız olursa orijinali gidiyor.

## v10 (2026-12-02)
- Ayarlar sayfası kaydırılabiliyor, parmak izi kopyalanabiliyor.
- Ctrl+Alt+S ve Ctrl+Alt+V gizli adayı da geri getiriyor.

## v9 (2026-12-02)
- Sistem tepsisi simgesi ve Başlat menüsü kısayolu.

## v8 (2026-12-02)
- Uygulamanın simgesi ve adı artık "Tessa" (pencere, görev yöneticisi ve exe dosyası).

## v7 (2026-12-02)
- Telefonla aktarım artık şifreli (TLS). Bağlantının doğru PC'ye gittiği parmak iziyle doğrulanıyor.
- Tek dosya exe: çalıştırmak için ayrıca .NET kurmak gerekmiyor.

## v6 (2026-11-30)
- 100 MB ve üstü aktarımlarda cihaz kartında ilerleme çubuğu, bitince "Gönderim tamamlandı".

## v5 (2026-11-30)
- Çok cihaz varsa cihaz kartları kaydırılabiliyor, önceki/sonraki cihaz butonları eklendi.

## v4 (2026-11-30)
- Wi-Fi ve Bluetooth adadan açılıp kapatılabiliyor, listeden ağa veya cihaza bağlanılabiliyor.
- Raf ve cihaz alanının boyutu sürükleyerek ayarlanabiliyor.
- Raf görünümü değiştirilebiliyor: büyük simge, küçük simge, liste.

## v3 (2026-11-30)
- Sistem paneli: Wi-Fi, Bluetooth, pil ve ekran parlaklığı.
- Ses çıkışı seçimi (hoparlör, kulaklık).
- Takvimde bir güne tıklayınca o günün etkinlikleri.

## v2 (2026-11-30)
- Eşleşmiş her telefon/tablet için ayrı kart: adı değiştirilebiliyor, "Otomatik SS" seçeneği var.
- Raftaki dosyalar istenen cihaza gönderilebiliyor.
- Raftan kaldırma ve Ctrl+Z ile geri alma.

## v1 (2026-11-30)
- İlk sürüm: ekranın üst ortasında duran ada; dosya rafı, takvim, medya kontrolü, zamanlayıcı ve kapatma zamanlayıcısı.
- Telefon/tabletle kablosuz dosya aktarımı (6 haneli kodla eşleşme).
- Uygulama içinden güncelleme.
