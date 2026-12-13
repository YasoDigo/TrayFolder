<p align="center"><img src="docs/icon.png" width="96" alt="Tray Folder"></p>

<h1 align="center">Tray Folder</h1>

<p align="center">Windows 11'de gizli simgeler menüsünü (^) dolduran tray simgelerini klasörlere ayırır.<br><a href="README.md">English</a> | Türkçe</p>

<p align="center"><img src="docs/tr/panels.png" alt="Üç klasörün panelleri ve sağ tık menüsü"></p>

Her klasör görev çubuğunda kendi simgesiyle durur. Tıklayınca açılan panelde o klasördeki programların **gerçek** tray simgeleri görünür:

- **Sol tık:** programın tray simgesine sol tık. Simge ^ içinde gizli olsa bile çalışır.
- **Sağ tık:** programın kendi sağ tık menüsü, tıkladığın yerde açılır.
- **Çift tık:** programın ana penceresi.
- Kapalı bir programın karosuna tıklamak programı başlatır.

Tray simgesi olmayan uygulamalar da eklenebilir: Başlat menüsündeki uygulamalar, `.exe` dosyaları ve kısayollar.

Düzenleme penceresinin **Simgeler** sayfası her öğenin kayıtlı simgesini, şimdiki halini ve bağlı olduğu programı gösterir. Yanlış olan oradan değiştirilir (dosyadan resim, programın kendi simgesi, başka bir tray simgesi) ya da "Yanlış, yenile" ile silinip yeniden aldırılır; reddedilen program o öğeye bir daha bağlanmaz.

<p align="center">
  <img src="docs/tr/editor.png" width="420" alt="Düzenleme penceresi: klasörler">
  <img src="docs/tr/icons.png" width="420" alt="Düzenleme penceresi: simgeler">
</p>

<sub>Görüntüler örnek klasörlerle alındı.</sub>

## Kurulum

1. [Releases](../../releases) sayfasından `TrayFolder-x.y.z-setup.exe` dosyasını indirip çalıştır. Yalnızca senin hesabına kurulur, yönetici izni istemez. Yeni sürüm eskisinin üzerine kurulur, klasörlerin kalır.
2. Dosya imzalı değil, SmartScreen uyarırsa *Ek bilgi* > *Yine de çalıştır*. İstersen dosyayı `SHA256SUMS.txt` ile karşılaştır.
3. Klasör simgesi ^ içinde kalırsa görev çubuğuna sürükle. Sağ tık menüsünden klasörleri düzenle ve istersen "Windows ile başlat"ı aç.

Kurmak istemezsen `TrayFolder-x.y.z-win-x64.zip` içinde aynı program var: yazma iznin olan bir klasöre çıkar (`Program Files` olmasın: ayarlar exe'nin yanına yazılır) ve `TrayFolder.exe`yi çalıştır.

.NET exe'nin içinde gelir, başka bir şey gerekmez. Uygulama internete bağlanmaz. Arayüz Türkçe ve İngilizcedir: Windows'un dilini izler, sağ tık menüsündeki *Dil*den de seçilebilir.

## Nasıl çalışır

- **Gizli ^ menüsü:** Panelden gizli bir simgeye tıklayınca ^ menüsü görünmez şekilde açılır (UI Automation), simge orada tıklanır, menü sonra odağı almadan kapatılır; böylece programın açtığı pencere ya da menü önde kalır. Sağ tıklamada simgeye klavye odağı verilir ve menü tuşu gönderilir. Uygulamanın açtığı menü, panelde tıkladığın yere taşınır. Menü açılırken fare kısa bir an yerinde tutulur, böylece gizli simgeye doğru zıplamaz.
- **Simgeleri eşleme:** Windows her tray simgesi için `HKCU\Control Panel\NotifyIconSettings` altında bir kayıt tutar. Bu kayıtta programın yolu, *ilk* ipucu metni ve simgenin bir resmi bulunur. Canlı simgeyle eşleme sırasıyla şunlara bakar:
  1. ipucu metninin baş kelimeleri,
  2. program adının ilk parçası,
  3. ad hiçbir şey söylemiyorsa simgenin dış hatlarının biçimi (renk değil; dolu/boş pil gibi değişen simgeler de eşleşir).

  Hiçbir programa özel kural yoktur.
- **Yarıda kalırsa:** Uygulama ^ görünmezken kapanırsa, yanında bekleyen küçük koruma süreci (`--guard`) menüyü yeniden görünür yapar.
- **Açık mı:** Programın tray simgesi görüldüyse, bir penceresi varsa ya da çalışıyorsa ve Windows'ta kayıtlı bir tray simgesi varsa "açık" sayılır.
- **Bildirim işaretleri:** Bildirim Merkezi'ndeki yeni bildirimler, ipucundaki okunmamış sayısı ("WhatsApp (3)") ya da normal halinden farklılaşan tray simgesi.
- **Oyun ve tam ekran:** Gizli menüyü okumak bir anlığına odağı alır. Bu yüzden ekranı tamamen kaplayan bir pencere (oyun, video), kilit ekranı ya da sunum modu varken arka plan işleri tamamen durur (video başka ekranda tam ekransa da). Bu işler yalnızca fare ve klavyeye bir dakika dokunulmadığında ve oyun kolu boştayken yapılır; o sırada fareye ya da klavyeye dokunulursa hemen bırakılır. Canlı duvar kâğıtları ve masaüstü araçları tam ekran sayılmaz.

## Derleme

.NET 10 SDK ve Windows 10 19041+ gerekir.

```powershell
.\build.ps1        # → .\build\TrayFolder.exe
.\pack.ps1         # → .\dist\ (setup.exe, NSIS ister, ve zip)
.\release.ps1      # → ..\TrayFolder-release\ (günlük kullanılan kopya ve paketler)
```

Sürüm yayınlamak için `TrayFolder.csproj` içindeki sürümle aynı etiketi gönder (`git tag v0.8.0`, `git push --tags`); GitHub Actions kurulum dosyasını ve zip'i derleyip taslak bir release açar.

Ayarlar (`settings.json`, bir önceki hali `settings.json.bak`) ve günlük (`log.txt`) exe'nin yanında tutulur; git'e girmezler. Bozuk bir ayar dosyası silinmez, `.broken-<tarih>` adıyla saklanır.

Kaynaklar: `App` (uygulama akışı), `Model` (klasörler, eşleme, ayarlar), `Shell` (Windows ile konuşan kısım), `Editor`, `Ui`, `Checks` (testler).

Uygulama simgesi `tools/make_icon.py` ile çizilir (Pillow). Üç dosya üretir: koyu zemin için beyaz klasör, açık zemin için koyu klasör ve exe için ince kenarlı beyaz klasör. Görev çubuğundaki simgeler Windows teması değişince kendiliğinden döner:

```powershell
python tools\make_icon.py src\TrayFolder
```

## Kontrol modları

| Komut | Ne yapar |
|---|---|
| `TrayFolder.exe --selftest` | Eşleme, açıklık ve ayar testleri; sonuç `log.txt` içinde |
| `TrayFolder.exe --quit` | Çalışan uygulamayı düzgünce kapatır (kurulum bunu kullanır) |
| `TrayFolder.exe --menu OUT.png` | Tray menüsünü ekrana getirmeden resim olarak çizer |
| `TrayFolder.exe --preview DIR` | Panellerin ve düzenleme penceresinin resimleri (`--only-folders`: klasörlerde olmayan simgeler görünmez, `--lang en` ya da `tr`: dil) |
| `TrayFolder.exe --marks OUT.png [klasör]` | Açık uygulama işaretinin bütün stilleri yan yana |
| `TrayFolder.exe --notes` | Bildirim Merkezi'nden okunanlar |

Bu modlar ayar dosyasına hiçbir şey yazmaz.

## Sınırlar

- Windows 11'in yeni görev çubuğu için yazıldı (XAML tray). Windows 10'da gizli menünün yapısı farklıdır.
- Simgesi ne adıyla ne de biçimiyle ayırt edilebilen bir program, simgesi görülene kadar eşlenmez. Panelde tıklayınca yine o anda aranır.
- Çift tık sırayla şunları dener: programın Başlat menüsündeki kaydı, açık penceresi, tray simgesi. Betik çalıştıran programlar (AutoHotkey gibi) ve Windows'un parçaları tek başına başlatılmaz.

## Lisans

[MIT](LICENSE)
