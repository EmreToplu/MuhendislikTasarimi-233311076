# DEVAM — Sınav Değerlendirme Sistemi (güncel durum, 13.12.2026)

Yeni sohbet önce bu dosyayı okur, başka bir şey okumaz. Bir özelliğin geçmişi gerekirse `GECMIS.md`'de (1-87. maddeler) `grep` ile aranır.
Panelin kendi notu: panel deposunda `DEVAM.md`. Ayrıntılı tasarım `PLAN.md`, kurulum `README.md`.

## 0. Yeni sohbette ilk 5 dakika

1. Depoları ekle ve klonla (push izniyle): `EmreToplu/MuhendislikTasarimi-233311076` → `/home/claude/muhendisliktasarimi-233311076`,
   gerekirse `EmreToplu/MuhendislikTasarimiYonetimPaneli-233311076` → `/home/claude/muhendisliktasarimiyonetimpaneli-233311076`.
2. `bash tests/araclar/kurulum.sh` (.NET 8, PostgreSQL, sahte Bologna adı, npm ci, Playwright, iki depoda commit kimliği ve imza ayarı). İmza anahtarı yoksa betik uyarır (bkz. §5).
3. Ortam: `source tests/araclar/ortam.sh` (DOTNET_ROOT, PATH, NO_PROXY, `$DEPO`, `$PANEL`).
4. Kullanıcının bilgisayarı cihaz köprüsüyle bağlıysa: `~/mnt/proje` (= `C:\Users\Emre\Desktop\proje`), `~/mnt/proje_yonetim` (panel). Bu klasörler git değildir.
5. Klasör depoyla aynı mı: `bash tests/araclar/klasor_denetim.sh $DEPO proje` çıktısını `device_bash` ile çalıştır (DENETIM_OK beklenir).
   Farklı dosya varsa ezme, kullanıcıya sor.

## 1. Sistem nedir

Selçuk Üniversitesi bitirme projesi (Emre Toplu). Öğretim elemanının sınav sonrası işini otomatikleştirir: optik okuyucu çıktısı + sınıf listesi →
puanlama → soru/madde analizi → öğrenme çıktısı (ÖÇ) başarısı → sınav raporu (ekran, PDF, Word, Excel) → dönem harf notları → rapor gönderimi
(bölüm başkanı ve dekan görür) → sürekli iyileştirme kayıtları. Yapay zekâ (Gemini) yardımcıdır: cevap anahtarı önerir, soruları ÖÇ'lerle
eşleştirir, sınav değerlendirmesi ve öneri yazar; her öneri öğretim elemanı onayıyla kesinleşir.

**Roller** (`UserRole`, `Roles` tablosu): Dekan (0, `/dekanlik` "Dekanlık Yönetimi": fakülte, bölümler, dönemler, not şeması, optik form, raporlar),
Öğretim Elemanı (2, ders sorumlusu), Bölüm Başkanı (3, `/bolum-yonetimi`: dersler ve atama, hesaplar, Bologna, raporlar, şifre talepleri),
Asistan (4, yalnızca atandığı derste sorumluyla aynı sınav işleri). Sistem yöneticisi ayrı: yönetim paneli (ayrı depo, `api/sysadmin/*`, ayrı JWT şeması).
Erişim kuralları tek yerde: `Logic/AccessRules.cs`; denetim `Services/CourseAccessService.cs`. Bölüm başkanı başkasının ders sayfasını açamaz,
yalnızca gönderilmiş raporları görür (`CanOpenCoursePage` / `CanView`). Dekan ve başkan taslak raporu göremez.

**Akış:** Ders panosu → ders kartı (Vize/Final/Bütünleme + bileşenler: proje, ödev, uygulama, kısa sınav) → 5 adımlı sihirbaz
(1 dosya yükleme, 2 cevap anahtarı [YZ önerisi onay ister], 3 öğrenci eşleştirme, 4 not düzenleme/bonus/proje, 5 ÖÇ eşleştirme [soru ızgarası,
öncelik 1/2/3, YZ ile otomatik]) → sınav raporu → "Raporu gönder" → dönem değerlendirmesi (bütün ana sınav raporları gönderilince) → dönem raporu gönder.
Kapalı/arşivli dönemde yazma 409 `TERM_CLOSED` (`TermGuard`).

## 2. Mimari ve önemli dosyalar

Tarayıcı → Nginx (:8080) → ASP.NET Core 8 API (:5000 dev, konteynerde 8080) → PostgreSQL 16. Panel: ayrı Nginx (:8081), yalnızca `/api/sysadmin/`.
Şema: `EnsureCreated` + `Data/SchemaUpgrade.cs` (idempotent `ALTER TABLE … IF NOT EXISTS`; yeni sütun buraya eklenir, migration yok).
Arayüz: React 18 + TS + Vite + Tailwind (beyaz + turuncu), TanStack Query, Recharts. Raporlar: QuestPDF (PDF), OpenXml (Word), ClosedXML (tablo Excel),
EPPlus (resmî sınav Excel'i `report.xlsx`).

- `Logic/` saf hesaplar (birim testli): OpticalParser, Scoring, StudentMatcher, ItemAnalysis, OutcomeCalculator/OutcomeWeights, TermCalculator,
  GradeCalculator, EvaluationFacts, ReportAccess (role göre kırpma), ReportFlow (gönderim kuralları), DocxQuestionParser (Word soru/şekil okuma), QuestionMatcher.
- `Services/` : ExamService (sihirbaz), ReportService (rapor DTO), ReportFlowService, TermService/TermReportService, ImprovementService,
  ReportCenterService (başkan/dekan merkezi), GeminiService (tüm YZ istekleri), AutoMatchService (ÖÇ eşleştirme), AnswerKeyAiService, ExamAnalysisService,
  Bologna* (katalog, PÇ, aktarım işleri), Reports/ (ReportBuilders + Pdf/Word/Excel yazıcıları, ReportExportService).
- `Controllers/`: Courses, Exams, Sinav (plan, dönem), Reports, ReportExport (indirme), Rapor2 (dönem raporu), ReportCenter, Department, Organization,
  Admin, Yz, Audit, Backup, SysAdminControllers (panel).
- Arayüz: `pages/` (Dashboard, Course, exam/Step1-5 + AutoMatchModal, Report + report/, Term, Improvement, BolumYonetimi, Department, admin/),
  `components/` (ReportCenter, ReportFlow, Layout, SideNav, Tour, ui, ai/yz), `lib/labels.ts`, `lib/outcomePriority.ts`, `api/types.ts`.
- Testler: `backend/SinavDegerlendirme.Tests` (494), `tests/kabul` (9 madde), `tests/rapor` (62), `tests/yetki` (317 istek), `tests/yz` (7), `tests/yonetim` (47),
  araçlar `tests/araclar/`.

## 3. Kurallar (hesap ve YZ)

- Optik satır: 1-9 öğrenci no, 10 sınav türü, 11-40 ad, 41 kitapçık, 42→ cevaplar (A-H). Anahtar satırı `XXXXXXXXXFCEVAPANAHTARIA…`. Düzen panelden değişir.
- Puan: doğru × (toplam/soru); yanlış götürmez. Nihai = sınav×(100−Σdahil etki)/100 + Σ proje×etki/100 + ortak + kişisel bonus (0-100).
  Girmeyen "G" (dönemde 0). Dönem: vize %40 + final %60 (ayarlanır); bütünleme finalin yerine. Harf: AA 88, BA 80, BB 73, CB 66, CC 60, DC 50, FF 0.
- ÖÇ başarısı: soru puanı × öncelik ağırlığı × başarı oranı (1 → 1,0; 1+2 → 0,6/0,4; 1+3 → 0,7/0,3; 1+2+3 → 0,5/0,3/0,2); kitapçık bazında, öğrenci sayısıyla ağırlıklı.
  Başarı hedefi ders başına (varsayılan %60). PÇ ilişkisi Bologna kataloğundan.
- Madde analizi: p, D (üst/alt %27), r_pbis; 20 öğrenciden azsa "Yetersiz veri".
- YZ: her iş en fazla 5 istek (`AiRequestBudget`; yeniden denemeler ve yedek modeller dahil), anahtar başına dakikada 5 (`AiRateGate`, `GEMINI_RPM`).
  Anahtar sırası ve model sırası panelden; yedek anahtara/modele geçiş otomatik. Öğrenci adı/numarası istemden temizlenir (`Anonymizer`).
  Soru okuma ve kitapçık eşleştirme YZ'siz (Word: DocxQuestionParser, PDF: PdfPig; yalnızca metni okunamayan PDF YZ'ye gider; kitapçıklar QuestionMatcher);
  ÖÇ isteği benzersiz sorularla bir kez gider, sonuç kitapçık karşılıklarına uygulanır. ÖÇ eşleştirmede güven 0-100; %70 altı 5. adımda turuncu ünlem, toplu kabule girmez. Word şekilleri (PNG/JPEG/WEBP) görsel olarak, PDF kitapçık dosyanın kendisi olarak gider.
- Raporlar: sınav raporu (yönetici özeti ilk sayfa, madde/çeldirici analizi, imza, Ek-n'de şık dağılımı ve yöntem), öğrenci performans raporu
  (kimlikli yalnız ders verene, paylaşım biçimi maskeli), ÖÇ raporu (PÇ, karşılaştırma, soru-çıktı matrisi), iyileştirme raporu (tespit, önlem, önceki dönem etkisi).
  Tablo 15 satıra kadar bölünmez; büyükse ilk sayfada en az %10 (en az 3 satır) kalmazsa yeni sayfada başlar.

## 4. Kullanıcı ve yazım tercihleri

- Her zaman Türkçe. Dolgu yok, uzun tire yok, gereksiz kalın yok, "X değil Y" yok, emoji yok, düz paragraf, liste yalnızca gerekince,
  tahmin yok, "İster misiniz?" yok, sonda özet yok.
- Büyük yeniden tasarımda önce 3 basit taslak gösterilir, kullanıcı seçer (seçimler kalıcıdır; GECMIS'te kayıtlı). Tasarım: sade, beyaz + turuncu.
- Kullanıcıyı uğraştırmadan iş bitirilir; belirsizlikte önce sorulur. Kullanıcının bilgisayarında `npm install` çalıştırılmaz.
- Yönetim paneli işlerinde alt ajan kullanılmaz. Panel değişikliği ana sistemi etkiliyorsa ana sistem de düzeltilir.

## 5. Her istekten sonra (zorunlu sıra)

1. Doğrula: `dotnet build` + `dotnet test`, `cd frontend && npx tsc --noEmit`; davranış değiştiyse `(nohup bash tests/araclar/hepsi.sh > /tmp/hepsi.log 2>&1 &)`
   (≈8 dk; sonuç: `grep -E "Passed!|Failed!|Ozet|madde gecti|reddedildi|KALDI" /tmp/hepsi.log`). Arayüz değiştiyse Playwright ile ekran görüntüsü.
   Geçmeyen ya da çalıştırılamayan adım kullanıcıya açıkça söylenir.
2. Commit: yazar ve gönderen yalnızca `Emre Toplu <topluemre@outlook.com>`, Claude ortak yazar satırı yok, SSH imzalı
   (`/root/.ssh/imza_emretoplu`; kurulum.sh git ayarını yapar). Anahtar yoksa yeni üret, açık anahtarı kullanıcıya ver (GitHub > SSH and GPG keys > Signing Key).
   `.env` ve sırlar commit'lenmez. `.github/workflows/ci.yml` değiştirilmez/push edilmez. Sonra `git push` (main).
3. Klasöre kopya: `bash tests/araclar/kopya_hazirla.sh $DEPO proje` → çıkan denetim komutunu `device_bash` ile çalıştır (DENETIM_OK = klasör önceki commit'le aynı),
   sonra çıkan JSON ile `device_commit_files` (force: true, 50'şer). Panel değiştiyse aynısı `$PANEL proje_yonetim`. Silinen dosya varsa kullanıcıya söylenir.
4. Bu dosyanın §7'sine bir satır ekle (gerekirse §1-3'ü güncelle), panel değiştiyse panel `DEVAM.md`. Sonra Claude projesindeki `claude/DEVAM.md`'yi
   `project_write` (local_path ile) güncelle. Kabul testi `tests/kabul/veri/*.xlsx` dosyalarını yeniden üretir; hepsi.sh geri alır, commit öncesi `git status`'a bak.

Dosya düzenleme yardımcısı: `python3 -c "import sys; sys.dont_write_bytecode=True; sys.path.insert(0,'tests/araclar'); from ed import apply; apply(yol, [(eski, yeni)])"` (eski metin tam bir kez geçmeli).
Ekran görüntüsü için: API'yi `bash tests/araclar/api.sh <db> 5000 /tmp/api.log`, `cd frontend && npx vite --port 5173` (5000'e proxy), Playwright'ta
`localStorage.setItem('sd_token', token)` ve `sd_tour_seen`. Kabul testinden sonra veritabanında hazır hesaplar: `hocaa1.<ek>@kabul.test`,
`baskana.<ek>@kabul.test`, `admin@selcuk.edu.tr`, şifre `Kabul-Test-2026x` (ek her çalıştırmada değişir: `SELECT "Email" FROM "Users"`).

## 6. Açık işler

- Ertelenen: İOK Kağıt sayfası içeriği; açık uçlu sınav değişiklikleri; gerçek sınav tarihi alanı; doküman/revizyon no; çok kitapçıkta Excel soru istatistikleri A numaralamasıyla.
- Cevap bekleyen: DC (katsayı 1,5) "koşullu geçer" ayrı gösterilsin mi; rapor sayfası yazdırmada grafikler yan yana mı; Excel değerlendirme kutusu yüksekliği.
- Bilinen: termin/sorumlu alanı yok (iyileştirme raporunda karar veren ve durum yazılır); rapor gönderildikten sonra değerlendirme kaydetmek raporu taslağa döndürür;
  Word çizim araçlarıyla çizilmiş şekiller YZ'ye gitmez (PDF önerilir); gerçek Gemini anahtarıyla uçtan uca deneme yapılmadı (sahte sunucuyla denendi).

## 7. Son değişiklikler (en yeni altta; ayrıntı GECMIS.md)

- 73: Rapor gönderimi (sınav raporları ayrı, dönem raporu en son), başkan/dekan sekmeli rapor merkezi, PÇ verisi Bologna'dan, kritik uyarılar, örnek kâğıt sayısı.
- 74: Genel değerlendirme kartı (sayıları sistem hesaplar, YZ yalnızca Yorum + İyileştirme yazar; `EvaluationFacts`).
- 75: İndirilen dört rapor yeniden düzenlendi (yönetici özeti, imza, ekler, kimlikli/paylaşım öğrenci raporu, PÇ ve karşılaştırma, PUKÖ iyileştirme) + tablo sayfa bölme kuralı.
- 76: Bölüm başkanı başkasının ders sayfasını açamaz; ÖÇ eşleştirmede güven puanı, şekilli sorular görsel olarak, iş başına en fazla 5 istek ve dakikalık sıra.
- 77: DEVAM.md kısaltıldı (eski hâli GECMIS.md); test ve kopya araçları depoya taşındı (`tests/araclar/`: kurulum, ortam, api, hepsi, kopya_hazirla, klasor_denetim, ed, bologna_yavas;
  yönetim testinin sahte Bologna verisi `tests/yonetim/veri/bologna`).
- 78: Kitapçıktan cevap anahtarı ayrıştırmada DbContext eşzamanlılık hatası: GeminiService'in anahtar/model okumaları kilitle sıraya girer, etkin anahtar çağrıya özel (`YzEszamanliTests`).
- 79: Sınav ile Otomatik Eşleştir: PDF soruları önce sistemde (PdfPig), eksikse YZ (eşzamanlı, sonuç önbellekte); pencere iş sürerken kapatılır, 5. adımda durum şeridi ve "Pencereyi aç".
- 80: Sınav ile Otomatik Eşleştir penceresine Word'ün yanında PDF kitapçık da yüklenebilir (`ParseAsync`, `accept=".docx,.pdf"`).
- 81: Katalog dersi açma/kapama (başkan, Dersleri Güncelle; kapalı ders döneme açılamaz, Bologna'da olmayan ders silinmez, sorulur);
  başkan fakültedeki her öğretim elemanını derse atayabilir (`GET api/department/faculty-people`); Karma sınav madde analizi hatası düzeltildi;
  örnek veri yedeği `sinav_20261213_hazir_veri.dump` (227 hesap, ortak şifre `ORNEK_SIFRE` ile verilir, depoda yok; alan adı emre.edu.tr) ve üretim betikleri `tests/veri_uretimi/`.
- 82: Fakülte kısa kodu kaldırıldı (sütun boş kalır); katalog durumu Aktif/Pasif, pasif ders Dersler sekmesinde hiç görünmez; Dersler tablosu yıl blokları
  ve müfredat dönemi tabloları (dönem sütunu yok); bölüm raporu ve gelen raporlar (başkan, dekan) açılır dönem satırları (`TermAccordion`, dekanda bölüm bölüm);
  panelde YZ birim ayarı açılır fakülte satırları, son YZ istekleri 25'li sayfa (`ai/usage?page=&pageSize=`).
- 83: Dekanlık > Raporlar > Gelen raporlar: başta yalnızca bölüm adları (açılır satır, özetiyle); bölüm açılınca o bölümün dönem satırları, dönem açılınca tablo.
  Ortak bileşen `Accordion` (`OrgReportParts`), `TermAccordion` onun dönem hâli.
- 84: Beş rol için kullanım kılavuzu (Word + PDF; klasörde `kilavuzlar/`, kaynak `docs/kilavuz/`, kurallar `KURALLAR.md`). Giriş ekranı
  Şifremi unuttum metni düzeltildi: onayda rastgele geçici şifre üretilir (eski metin "varsayılan sistem şifresi" diyordu).
- 85: Temiz teslim yedeği `sinav_20261214_temiz_teslim.dump` (`tests/veri_uretimi/temiz_teslim.sql`): yalnızca Teknoloji Fakültesi, 3 bölüm, 319 katalog dersi ve
  1951 öğrenme çıktısı; hesaplar panel admin, dekan@selcuk.edu.tr, bilgisayar.baskan@selcuk.edu.tr (ilk şifreler teslim notunda, depoda yok; üçü de ilk girişte şifre değiştirir).
- 86: README baştan yazıldı (teknolojiler, Docker kurulumu, teslim yedeği, hesaplar, .env ve appsettings, Gemini/Bologna/yedekleme, testler, gizli bilgi kuralı);
  depoda şifre ve gerçek görünümlü anahtar bırakılmadı (örnek şifre `ORNEK_SIFRE`, teslim şifreleri psql `-v` parametresi, test anahtarları "SAHTE" önekli). Git geçmişi değiştirilmedi.
- 87: Canlı ortam: Render (API Docker + iki statik site) ve Neon (PostgreSQL 16, proje `soft-mode-28358663`, Frankfurt). `DataProtection:KeysDirectory` yoksa anahtar halkası
  veritabanında (`Services/DbXmlRepository.cs`, tablo `DataProtectionKeys`). README 2.4 bölümü.
  Bologna Render'dan erişilemiyor (Connection refused, yurt dışı IP); Bologna işleri yerelde `docker-compose.canli.yml` ile canlı veritabanına yapılır (README 5.2).
