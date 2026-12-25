# Lanes for Windows

Lanes'in Windows sürümü. Birden fazla Claude hesabını aynı Windows bilgisayarda yan yana açar. Her hesap Claude'u kendi klasörüyle başlatır ve görev çubuğunda kendi renkli simgesiyle ayrı bir düğme olarak durur.

## Nasıl çalışır

- **Ana hesap**, Claude'un kendi klasörünü ve `~\.claude` klasörünü kullanır. Lanes bunlara dokunmaz.
- **Diğer hesaplar** Claude'u `--user-data-dir=%APPDATA%\Claude-Lanes-<id>` ile açar. Claude Code'un klasörü `CLAUDE_CONFIG_DIR` ile `%LOCALAPPDATA%\Lanes\Profiles\<id>\ClaudeCode` olur. Claude klasörü doğrudan `%APPDATA%` altında durur, çünkü Claude'un Cowork özelliği sanal makine dosyalarını orada arıyor.
- **Görev çubuğu:** Claude pencerelerine bir AppUserModelID vermiyor. Windows bu yüzden hepsini tek düğmede topluyor. Lanes her iki saniyede bir Claude pencerelerini bulur ve her birine hesabın kimliğini, renkli simgesini ve sabitlenince Lanes üzerinden o hesabı açan komutu yazar.
- **Hesap listesi** `%LOCALAPPDATA%\Lanes\profiles.json` dosyasında durur. Biçimi Mac sürümüyle aynı, bilinmeyen alanlar olduğu gibi korunur.

Lanes, Claude'un iki kurulum türüyle de çalışır:

- **Windows paketi (MSIX).** claude.ai/download bunu kurar. Paket ailesi `Claude_pzs8sxrjxfjjc`, Microsoft Store'daki paketin ailesi `AnthropicPBC.Claude_fnn82j28hfe8t`. Lanes, paketin yerini Windows'tan öğrenir ve `app\Claude.exe` dosyasını doğrudan başlatır. Yer her güncellemede değiştiği için her açılıştan önce yeniden bakar.
- **Eski kurulum programı.** `winget install Anthropic.Claude` bunu kurar. Claude `%LOCALAPPDATA%\AnthropicClaude\claude.exe` ile başlar.

Paket türünde Claude'un dosyaları başka yerlerde durabilir. Ana hesabın verisi `%LOCALAPPDATA%\Claude-Data\<aile>` klasöründedir. Öteki hesapların klasörünü Lanes önceden oluşturur, dosyalar da orada kalır. Klasör önceden yoksa Windows dosyaları `%LOCALAPPDATA%\Packages\<aile>\LocalCache\Roaming` altına yazar. `ProfilePaths.EffectiveDesktopDataDirectory` hepsine bakar.

Paketin 2.42304 dolaylarındaki sürümleri `--user-data-dir` ayarını yok sayıyordu ([anthropics/claude-code#103068](https://github.com/anthropics/claude-code/issues/103068)). Sonraki sürümler ayara yeniden uyuyor.

## Özellikler

- **Hesaplar:** renk, harf, not, arşiv, görev çubuğundan gizleme, günlük süre sınırı, kullanılmayınca kapatma, Claude Code'un açılabileceği klasörler, bağlı klasörler, beklenen e-posta alan adları.
- **Oturumlar:** Claude Code oturumlarını sürdürme, başka bir hesaba taşıma (Code sekmesi kaydı dahil) ve taşımayı geri alma.
- **Bağlantılar:** `claude://` bağlantılarını türe, kaynağa ve saate göre hesaba yönlendirme. Claude her açılışta kendini yeniden varsayılan yapar; Lanes iki saniyede bir denetleyip geri alır. Paket türünde bağlantıları Windows doğrudan Claude'a verir. Lanes bu durumda kendini Windows'a bir seçenek olarak tanıtır (`HKCU\Software\RegisteredApplications`) ve kullanıcıdan Windows ayarlarında bir kez Lanes'i seçmesini ister. Giriş ve bağlayıcı dönüşleri, son on dakikada öndeki Lanes hesabına gider.
- **Sahneler, zaman çizelgesi, kısayollar, komut paleti, tek pencere, tanıtım turu.**
- **Claude Code bildirimleri:** Lanes, açtığı oturumlara `--settings` ile küçük bir kanca dosyası verir. Kanca `Lanes.exe --hook <id> done|waiting` olarak çalışır ve yalnız bir olay dosyası bırakır.
- **Chrome/Edge eklentisi:** `lanes-browser-host.exe`, Mac'teki yardımcıyla aynı iletileri konuşur. Oturumlar `%LOCALAPPDATA%\Lanes\BrowserVault` altında DPAPI ile mühürlenir. Kayıt anahtarları `HKCU\Software\<tarayıcı>\NativeMessagingHosts\com.umutkdev.lanes`.
- **`lanes://`:** `lanes://open?account=<ad>` ve `lanes://show?page=<sayfa>`.

## Arayüz

Görünüm Windows 11'i örnek alır: Mica zemin, solda gezinme, kartlar, açık ve koyu tema, yüksek karşıtlık. Bütün arayüz C# koduyla kurulur. Renkler, yazı stilleri ve düğmeler `Lanes.App/Theme` klasöründe, ortak parçalar `Views/Ui.cs` dosyasında durur. Yazı tipleri (Inter ve Geist Mono) uygulamayla gelir, bu yüzden Windows 10'da da aynı görünür.

Bir değişikliğin nasıl göründüğüne hesap açmadan bakabilirsin. Lanes bu komutla uydurma hesaplarla her sayfayı ve pencereyi çizer:

```powershell
Lanes.exe --preview resimler --theme dark --lang en --size 960x700 --only overview,links*
```

Yalnız klasör zorunlu. Seçenekleri yazmazsan bütün ekranlar açık ve koyu temada Türkçe çizilir.

## Derleme

Gerekenler: .NET 10 SDK. Kurulum dosyası için Inno Setup 6.

```powershell
dotnet test LanesWindows/Lanes.Core.Tests
foreach ($p in 'Lanes.App', 'Lanes.BrowserHost') {
  dotnet publish LanesWindows/$p -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/win-x64
}
iscc /DAppVersion=<sürüm> /DArch=x64 LanesWindows/installer/Lanes.iss
```

Çekirdek kitaplık (`Lanes.Core`) Windows API'si kullanmaz, Linux ve macOS'ta da derlenir ve test edilir. Uygulama da `EnableWindowsTargeting` sayesinde her yerde derlenir, ama yalnız Windows'ta çalışır.

## Uçtan uca sınama

GitHub Actions'taki **Windows** iş akışı her değişiklikte şunları gerçek bir Windows makinesinde yapar:

- Kurulum dosyasını sessizce kurar, dosyaları ve Başlat menüsü kısayolunu denetler, sonra kaldırır.
- Kancayı çalıştırıp olay dosyasını, tarayıcı yardımcısıyla `hello` ve kasa gidiş dönüşünü denetler (kasa dosyasında düz metin olmamalı).
- Lanes'i yönlendirme açıkken başlatır, `claude://` anahtarını aldığını ve bir bağlantıyı Claude'a ilettiğini, kaldırma temizliğinin anahtarı geri verdiğini denetler.
- `Lanes.exe --self-test <klasör>` ile gerçek Claude'da üç hesap açar; görev çubuğu kimliğini, simgeyi, klasörleri ve yeniden açmanın yeni kopya başlatmadığını denetler. Sayfaları klavyeyle gezer, bir iletişim kutusuna ve başka bir programın üstünde açılan aramaya yazı yazar, tek pencerenin gerçek bir Claude'u yerine oturttuğuna bakar.
- Aynı üç hesabı ve bağlantıları, ikinci bir makinede Claude'un paket türüyle de dener.
- `--preview` ile bütün ekranları çizer ve resimleri iş akışının çıktısına ekler.

`tools/probe.ps1`, Claude'un yeni bir sürümünün ayrı klasörlü kopyaları hâlâ açıp açmadığını Lanes olmadan denetler.

## Sürüm çıkarma

**Windows Release** iş akışı (elle çalıştırılır) kurulum dosyalarını yapar, `publish` seçiliyse `windows-v<sürüm>` etiketli bir GitHub sürümü açar. Lanes güncellemeleri bu sürümlerden alır. Sürüm numarası `Directory.Build.props` içinde, notlar `release-notes/<sürüm>.md` dosyasında durur. `WINDOWS_CERT_PFX` (base64) ve `WINDOWS_CERT_PASSWORD` sırları varsa programlar ve kurulum dosyaları imzalanır.

## Yapı

| Klasör | İçerik |
| ------ | ------ |
| `Lanes.Core` | Hesaplar, sahneler, bağlantı kuralları, süre kayıtları, oturum taşıma, kancalar, tarayıcı yardımcısının iletileri, ayarlar |
| `Lanes.Core.Tests` | xUnit testleri |
| `Lanes.App` | WPF uygulaması: bildirim alanı simgesi, ana pencere ve sayfalar, komut paleti, tek pencere |
| `Lanes.App/Platform` | Windows ile konuşan katman: Claude süreçleri, pencere özellikleri, kayıt defteri, kısayollar, simgeler, Terminal |
| `Lanes.BrowserHost` | Chrome/Edge eklentisinin konuştuğu `lanes-browser-host.exe` |
| `installer` | Inno Setup betiği |
| `tools` | Claude'un davranışını sınayan betik |

## Bilinen sınırlar

- Kod imzalama sertifikası henüz yok; imzasız kurulum dosyasında Windows SmartScreen uyarı gösterir.
- Claude paket türündeyken `claude://` bağlantılarının Lanes'e gelmesi için Windows ayarlarında bir kez Lanes'in seçilmesi gerekir. Windows bu seçimi programlara bırakmıyor.
- Tek pencere modu Claude penceresini Lanes'in içine gömmez, üstüne yerleştirir; Claude'un başlık çubuğu görünür kalır.
