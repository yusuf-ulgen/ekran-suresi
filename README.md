# Ekran Süresi

Windows'ta hangi uygulamada ve hangi sitede ne kadar vakit geçirdiğini gösteren küçük bir program. Sistem tepsisinde sessizce çalışır; bütün veriler yalnızca senin bilgisayarında kalır.

*A small Windows screen time tracker for apps and websites. The interface is in Turkish, and all data stays on your computer.*

## Özellikler

- Günlük, haftalık ve aylık uygulama ve site süreleri
- Günlük hedef ve uygulama ya da site başına limit uyarıları
- Kategoriler, mola hatırlatması ve haftalık özet
- İki ekran desteği: ikinci ekranda açık duranlar ayrı gösterilir, toplamı şişirmez
- Excel'e (.xlsx) aktarma
- İsteğe bağlı Chrome eklentisi: site ve YouTube kanalı bazında süre

## Kurulum

1. Bu sayfada **Code → Download ZIP** ile indir ve ZIP'i bir klasöre çıkar.
2. `Kur.bat` dosyasına çift tıkla. Masaüstüne "Ekran Süresi" kısayolu gelir ve program başlar.
3. Chrome'da site takibi istersen `chrome://extensions` sayfasını aç, **Geliştirici modu**nu etkinleştir, **Paketlenmemiş öğe yükle** ile `ChromeEklentisi` klasörünü seç.

Program dijital olarak imzalı değildir, bu yüzden Windows ilk açılışta uyarı gösterebilir. İstersen hazır `.exe` yerine kaynaktan kendin derleyebilirsin (aşağıda).

Kurulum, programı Windows açılışında başlayacak şekilde ayarlar. Bunu tepsi simgesine sağ tıklayıp kapatabilirsin.

## Kaldırma

`Kaldir.bat` programı kaldırır. Kayıtlı süreler `%LOCALAPPDATA%\EkranSuresi\veri` klasöründe kalır, istersen elle silebilirsin.

## Gizlilik

- Program internete bağlanmaz. Chrome eklentisi, bilgisayarındaki programla yalnızca `127.0.0.1` üzerinden konuşur.
- Eklenti kuruluyken gizli pencerede geçen süre kaydedilmez.

## Kaynaktan derleme

`derle.bat` dosyasını çalıştır. Windows'la gelen .NET Framework derleyicisini kullanır, başka bir şey kurman gerekmez. Kaynak kod `EkranSuresi.cs` ve `Ozellikler.cs` dosyalarındadır.

Bütün özelliklerin ayrıntılı anlatımı: [BENIOKU.txt](BENIOKU.txt)

## Lisans

[MIT](LICENSE): serbestçe kullanabilir, değiştirebilir ve paylaşabilirsin.
