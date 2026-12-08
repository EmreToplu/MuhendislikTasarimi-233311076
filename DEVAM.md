# Sınav Değerlendirme Sistemi — Devir Notu

Selçuk Üniversitesi bitirme projesi. Öğretim üyelerinin sınav sonrası değerlendirme işini otomatikleştiren web platformu.
Bu not yeni sohbete geçiş için hazırlandı (son güncelleme 09.12.2026: geçici şifre, çıktı tekrar deneme, kapalı dönemler, 55. madde). Ayrıntılı tasarım: `PLAN.md`, kurulum: `README.md`.
Son commit: bkz. `git log` (main). Önce **§4 Çalışma düzeni**'ni oku.

---

## 1. Mimari

```
Tarayıcı ──► Nginx (web, :8080) ──/api──► ASP.NET Core 8 API (:5000) ──► PostgreSQL 16
              React SPA (statik)                 EF Core + Npgsql
```

| Katman | Teknoloji |
|---|---|
| Sunucu | ASP.NET Core 8 Web API (C#), EF Core 8 + Npgsql, JWT, BCrypt, ClosedXML (Excel okuma), EPPlus 7.5.2 (Excel rapor yazma, grafikli) |
| Veritabanı | PostgreSQL 16. `EnsureCreated` + `SchemaUpgrade.cs` (idempotent `ALTER TABLE … IF NOT EXISTS`) — veri kaybı olmadan şema güncellenir |
| Arayüz | React 18 + TypeScript, Vite 5, Tailwind 3.4 (beyaz + turuncu tema), TanStack Query 5, React Router 6, Recharts (animasyon kapalı) |
| Dağıtım | Docker Compose (db, api, web), Nginx `/api` proxy, GitHub Actions CI (test + build + docker) |

**Roller (güncel, 07.12.2026):** Dean = Dekanlık Yönetimi (`UserRole.Dean` = 0; Yönetim Paneli'nin adı; dersi varsa Ders Panosu da görünür) · Instructor = Öğretim Elemanı (sorumlu) · DepartmentHead = Bölüm Başkanlığı (Bölüm Yönetimi `/bolum-yonetimi`, Bölüm Raporları, varsa Ders Panosu) · Assistant = Yardımcı Öğretim Elemanı (ayrı hesap; yalnızca kendisine atanan dersler, sorumlu ile aynı işlemler). AdminInstructor kaldırıldı (eski kayıtlar Dean'e geçer). Derste `CourseInstructor.Role`: Responsible ya da Assistant (yardımcı atama Sorumlu ya da bölüm başkanı tarafından; yardımcı sorumlu olamaz). Erişim kararları `Logic/AccessRules.cs`; okuma/yazma `CourseAccessService`.
**Kimlik:** JWT (`nameid`, `role`, `mcp` = şifre değiştirmeli). `MustChangePasswordMiddleware`, girişte hız sınırı (20/dk).
**Şifre kuralı (18.11.2026):** eski "e-posta öneki + personel no + *" kuralı kaldırıldı (yönerge tahmin edilebilir şifreyi yasaklıyor). Yeni kullanıcı ve onaylanan sıfırlamada 12 karakterlik rastgele geçici şifre üretilir, yöneticiye bir kez gösterilir; ilk girişte değiştirilir (en az 8 karakter, harf + rakam). Boş veritabanında ilk kurulum şifreleri API günlüğüne bir kez yazılır.

### Temel akış
Giriş → Ders panosu → Ders (Vize / Final / Bütünleme / Dönem Değerlendirme) → 5 adımlı sihirbaz → Sonuç raporu (+ Excel) → Dönem harf notları.

**Sihirbaz adımları:** 1) Dosya Yükleme (optik .txt + sınıf listesi .xlsx, sürükle-bırak) · 2) Cevap Anahtarı (kitapçık sekmeleri, "Optikten Seç") · 3) Veri Eşleştirme (bulanık eşleşme açıklamalı) · 4) Not Düzenleme (bonus, çoklu proje, sıralama, özet istatistik) · 5) Öğrenme Çıktıları (Bologna'dan getir).

### Hesaplama kuralları
- **Optik satır:** 1–9 öğrenci no, 10 sınav türü (V/F/B), 11–40 ad soyad, 41 kitapçık, 42→ satır sonu cevaplar (soru sayısı serbest; yönetim panelinden ayarlanır). Şıklar A–H (en fazla 8), şık sayısı veriden algılanır. UTF-8, olmazsa Windows-1254.
- **Cevap anahtarı satırı:** `XXXXXXXXXFCEVAPANAHTARIA …`
- **Ham puan:** doğru × (toplam/soru sayısı); yanlış doğruyu götürmez.
- **Nihai puan:** `Sınav×(100−Σdahil etkiler)/100 + Σ Proje×etki/100 + ortak bonus + kişisel bonus` → 0–100 arası, 2 hane.
- **Projeler:** birden fazla; her biri "üzerine ekle" ya da "dahil et" + etki. Devre dışı olanlar sınav tamamlanınca silinir.
- **Bonus:** ortak + kişisel üst üste eklenir.
- **Sınava girmeyen:** Ham/Nihai puanda "G", dönem hesabında 0 (bütünlemeye girmeyende final esas). Çoktan seçmeli: optikte kaydı olmayan öğrenci G. Açık uçlu: hiç puan girilmeyen öğrenci G (elle 0 girilirse 0).
- **Dönem:** Vize %40 + Final %60 (panelden değişir). Bütünleme finalin yerine geçer ("esas" ya da "yüksek olan").
- **Harf notu (varsayılan):** AA 88–100, BA 80–87, BB 73–79, CB 66–72, CC 60–65, DC 50–59, FF 0–49.
- **Öğrenci eşleştirme:** tam eşleşme → Levenshtein ≤1 (tek aday ise) → isim eşleşmesi.
- **Zorluk derecesi (Excel):** ort/maks ≥0,8→1 … <0,2→5.

---

## 2. Tamamlanan adımlar

1. **İlk sürüm** — API, veritabanı, optik ayrıştırma, puanlama, eşleştirme, rapor, dönem notu, yönetim paneli (4 sekme: Kullanıcılar, Not Aralıkları/Ağırlıklar, Optik Form, Şifre Talepleri), 5 adımlı sihirbaz, Docker, CI, 33 xUnit testi, örnek dosyalar.
2. **Giriş/şifre ekranları** yeniden tasarlandı; `sifre-sifirla.sql` eklendi.
3. **Büyük arayüz yenilemesi:**
   - Beyaz üst menü, turuncu vurgu, ortada üstte otomatik kapanan bildirimler, onay pencereleri.
   - Sihirbaz: sürükle-bırak, otomatik ilerleme, adımlar arası taslak koruma, renkli adım göstergesi.
   - 4. adım: satıra tıklayarak seçim, birleşik sıralamalar, ortak + kişisel bonus, çoklu proje notu, özet istatistikler.
   - Rapor: küçük kartlar, yan yana grafikler ("Soru bazlı başarı analizi"), şık dağılımı kartları.
   - Ders bilgileri (bölüm, öğretim türü, sınıf, unvan) ders eklerken soruluyor.
4. **Excel raporu (EPPlus)** — 3 sayfa: **Analiz** (başlık bloğu + logo, ders/sınav bilgileri, not aralıkları, öğrenim çıktıları, soru–çıktı matrisi, puan/ortalama/zorluk, 2 grafik, imza), **Liste** (puana göre sıralı, zebra), **İOK Kağıt** (yer tutucu). Yatay A4. (Sayfalama/başlık düzeni 13. maddede değişti.)
5. **Öğrenci bazında inceleme (rapor sayfası):**
   - Yatay kutu görünümü (satır başına 10 soru), en fazla 5 öğrenci.
   - Seçili öğrencilerin **hepsinin** aynı şıkkı işaretlediği sorular mor çerçeve + "=" ile işaretlenir (kitapçıktan bağımsız).
   - Altta özet: "20 sorunun 13'ünde seçili iki öğrenci aynı cevabı vermiş (bunların 1 tanesi aynı yanlış cevap)".
   - Her öğrenci için "13 Doğru · 6 Yanlış · 1 Boş" sayıları.
6. **Git geçmişi** tamamen Emre Toplu (topluemre@outlook.com) adına yeniden yazıldı; Claude ortak yazar satırları kaldırıldı.
7. **Rapor sayfası rötuşları (21.10.2026):**
   - Öğrenci bazında incelemenin altındaki renk açıklaması sadeleştirildi: yalnızca "Doğru · Yanlış · Boş" (sayı ya da "/ doğru cevap" eki yok).
   - Grafik çubuk rengi turuncudan **gök mavisine (`#60a5fa`)** çevrildi; kullanıcı 10 renk arasından seçti. Sitede: Puan dağılımı, Soru bazlı başarı, öğrenme çıktısı çubukları (`ReportPage.tsx` → `BAR`). Excel'de: "Sınıf ortalaması" ve histogram serileri (`ExcelReportService.cs` → `ChartBar`). %40 altı sorular kırmızı kalıyor. (Üst kısmı tek karta toplama denemesi kullanıcı isteğiyle geri alındı; eski StatTile görünümü duruyor.)
8. **Sihirbaz 5. adım (Öğrenme Çıktıları) yeniden tasarlandı (21.10.2026)** — kullanıcı 3 taslak arasından "çıktı kartları + soru çipleri"ni seçti:
   - Soru × çıktı onay kutusu tablosu kaldırıldı. Her çıktı bir kart: turuncu kod etiketi, açıklama, "N soru", Tümü / Temizle, çöp kutusu ikonu (silmeden önce onay penceresi).
   - Kartın altında 1…N soru çipleri; tıklayınca turuncu olur. Basılı tutup sürükleyince aynı karttaki sorular toplu seçilir/kaldırılır (ilk çipin durumuna göre).
   - Üstte "X / N soru eşleşti" sayacı ve Bologna'dan getir düğmesi; altta kesikli çerçeveli "Yeni çıktı" satırı (Enter ile eklenir). Eşleşmeyen sorular uyarısı duruyor.
   - API/veri yapısı değişmedi; yalnızca `frontend/src/pages/exam/Step5Outcomes.tsx`.
9. **Şık sayısı esnek: en fazla 8 şık (A–H) (21.10.2026):**
   - `Scoring.ValidChoices = "ABCDEFGH"`. `Scoring.DetectChoiceCount` optikteki öğrenci + anahtar satırlarında ve kayıtlı anahtarda geçen **en büyük şıkka** göre şık sayısını bulur (hiç E yoksa A–D). Veri yoksa A–E.
   - 2. adım: yeni **Şık sayısı** seçimi (2–8; varsayılan optikten algılanan, `AnswerKeyDto.DetectedChoiceCount`). Azaltılınca fazla şıklar anahtardan temizlenir; "Optikten Seç" gerekirse şık sayısını büyütür. Taslakta `choiceCount` tutulur (veritabanına yazılmaz).
   - Rapor: `ReportDto.ChoiceLetters` (ör. "ABCD"); şık dağılımı kartları ve Excel'deki "Soru Analizi" tablosu yalnızca bu şıkları gösterir.
   - Rapor sayfasında Puan dağılımı / Soru bazlı başarı analizi grafikleri yan yana 1,2 : 1,8 genişlik oranında (geniş ekranda).
   - Şık dağılımı kartındaki "Yanlış şık daha çok seçildi" yazısı kaldırıldı (kırmızı kart yeterli; satırlar artık hizalı).
   - 2 yeni xUnit testi → toplam 35 test.
10. **Performans düzeltmesi — kayıtlı sınavı açarken yavaşlık (21.10.2026):**
   - Sebep: sınav her istekte (`ExamService.IncludeAll`) 5 alt tabloyla tek JOIN sorgusunda yükleniyordu → satır sayısı anahtar × optik × sonuç × soru-çıktı × proje çarpımı kadar (kartezyen patlama); `Exam.OpticalFile` baytları da her satırda tekrarlanıyordu. Tamamlanmış (5. adımı dolu) sınavlarda en kötü hal.
   - Ölçüm (PostgreSQL 16, 20 soru, 2 çıktı): 40 öğrencide 1,6 sn → 11 ms; 100 öğrencide ~10 sn → 11 ms.
   - Çözüm: `Program.cs` → `UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)` (tüm sorgularda alt tablolar ayrı sorgularla gelir). Veri/şema değişmedi.
11. **Rapor sayfası yazdırma düzeni (21.10.2026):**
   - Özet kutuları (Sınava katılan, Ortalama, Medyan, Std. sapma, Min/Max) kağıtta tek satırda 5'li ve küçültülmüş (`StatTile` print sınıfları, `ui.tsx`).
   - Şıklara göre dağılım: ekranda yatay kaydırma aynen; yazdırmada **tüm sorular** 10'lu ızgarada küçük kartlar ("1." başlığı, 7–8 px yazı).
   - `index.css` → `print-color-adjust: exact`: tarayıcı arka plan rengini basmadığı için yüzde çubukları kağıtta görünmüyordu; artık görünüyor (grafikler ve renkli kartlar da).
12. **Dönem Değerlendirme sayfası yeniden tasarlandı (21.10.2026)** — kullanıcı 3 taslaktan A'yı (alt alta pano) seçti; yalnızca `frontend/src/pages/TermPage.tsx`:
   - Başlık altında bilgi etiketleri: ağırlıklar, yöneticinin bütünleme kuralı, harf aralıklarının panelden geldiği.
   - Özet: Toplam öğrenci · Sınıf ortalaması (dönem puanı, en düşük/en yüksek) · Dersi geçen (oran) · Dersten kalan (oran).
   - 3 grafik (gök mavisi): **Sınav ortalamaları** (Vize/Final/Bütünleme/Dönem), **Harf notu dağılımı** (kalan harfler kırmızı; çubuğa tıklayınca tablo o harfe süzülür), **Puan dağılımı** (dönem puanı, 10'luk aralıklar).
   - Tablo: harf çipleri (Tümü/AA…FF/Geçen/Kalan) ile süzme, arama, tüm sütunlarda sıralama, **Bütünleme sütunu her zaman var** (bütünlemesi esas alınan öğrencide final üstü çizili + "esas" etiketi), dönem puanı çubuğu, renkli harf rozeti, Geçti/Kaldı.
   - Geçti/kaldı artık sabit "FF/FD" değil: yöneticinin harf aralıklarında **katsayısı 0 olan harf = kaldı**.
   - Dönem puanı hücresinde yalnızca sayı (çubuk kaldırıldı).
   - **Yazdırma düzeni:** logolu baskı başlığı; 4 özet kutusu ve 3 grafik tek satırda; tablo sıkı (10 px, satırlar bölünmez, başlık her sayfada tekrar eder); filtre/arama/sıralama okları ve "tıklayın" ipuçları basılmaz. 30 öğrenci ≈ 2 A4 sayfa.
   - Recharts grafikleri ekran genişliğinde çizildiği için kağıtta kırpılıyordu: `ui.tsx` → `usePrinting()` (beforeprint + matchMedia("print"), flushSync) ile yazdırırken grafikler sabit boyutta (212×140) yeniden çizilir.
   - `index.css` print: tüm tablolar için sıkı stil (sticky başlık kapalı, nowrap, `thead` tekrar).
   - Hesaplama sunucuda değişmedi (`TermCalculator`): bütünleme kuralı (esas / yüksek olan) ve aktif harf aralıkları zaten uygulanıyor, testli.
13. **Excel raporu düzeltmeleri (21.10.2026)** — `ExcelReportService.cs`:
   - Sağ üst kutu 5 satır: **Doküman No** ve **Revizyon No** ("Sonra eklenecek"), Revizyon Tarihi, **Sayfa No**, Sınav.
   - **Sayfa No her Excel sayfasının kendi içinde**: Analiz 1/2–2/2, Liste 1/n…, İOK 1/1. Tekrar eden başlık satırı (RepeatRows) ve altbilgideki &P/&N kaldırıldı; bunun yerine her yazdırılan sayfanın başına başlık bloğu ayrı yazılır (`Header(..., r0)`), sayfa sonları elle konur.
   - Liste: ölçek sütun genişliğinden hesaplanır (sabit `Scale`), sayfa başına öğrenci sayısı buna göre; her sayfada başlık + sütun başlıkları. 60 öğrenci = 2, 150 öğrenci = 5 sayfa (LibreOffice ile PDF'e çevrilerek doğrulandı).
   - Analiz sayfasındaki iki grafik artık hücre çapasıyla yan yana (`Anchor`); piksel kaydırması yüzünden üst üste biniyordu.
   - Bölüm satırı: ders bilgisinde bölüm boşsa "(Bölüm bilgisi çekilemedi — ders bilgilerinden eklenebilir)" yazar; bölüm adı zaten "Bölümü" ile bitiyorsa tekrar eklenmez. Not: bölüm alanından önce açılmış derslerde bölüm boş — ders düzenlenerek girilmeli.
   - Analiz 1. sayfa: Ders bilgileri / Sınav bilgileri / Aralık blokları sayfa genişliğine yayılır — ilki sola, sonuncusu sağa yaslı, aradaki iki boşluk eşit (artan sütun sınav bilgilerine).
   - Öğrenim çıktıları tablosu çıktı sayısı kadar satır (boş satır yok); açıklama tek satır, sığmazsa "..." ile kesilir. "Sınavın değerlendirmesi" kutusu aynı yükseklikte (kısa tabloda "Sonra eklenecek (yapay zekâ değerlendirmesi)").
   - Boş veri: çekilmesi gereken ama boş gelen alan → soluk italik **"Veri çekilemedi"** (örn. Öğretim türü, Sınıfı); sistemde henüz olmayan alan → **"Sonra eklenecek"** (sınav tarihi, doküman/revizyon no). Sınıf "2" → "2. Sınıf".
14. **Sınav başına tek giriş (21.10.2026):** Bir derste Vize/Final/Bütünleme girişi yapıldıktan sonra yeni giriş açılamaz, yalnızca düzenlenir. Ders sayfasındaki kartta "+ Yeni sınav girişi" düğmesi yalnızca giriş yoksa görünür; sunucu (`CoursesController.CreateExam`) aynı türde sınav varsa 409 döner — eski `?replace=true` ile silip yeniden başlatma kaldırıldı.
15. **Ders sayfasında "Öğrenim çıktıları" penceresi (21.10.2026):** "Ders bilgileri" düğmesinin yanında. Pencere (`components/OutcomesModal.tsx`) ders koduna kayıtlı çıktıları getirir; satır içi düzenleme (kod + açıklama, Enter kaydeder, Esc vazgeçer), onaylı silme, alttan ekleme (kodda Tab → sıradaki ÖÇn), Bologna'dan getirme. Yeni uçlar: `GET /api/courses/{id}/outcomes`, `PUT /api/courses/{id}/outcomes/{outcomeId}` (`CourseOutcomesDto`). Değişiklik 5. adımdaki listeyi de tazeler.

16. **Kitapçık bazında öğrenme çıktısı + "Sınav ile Otomatik Eşleştir" (21.10.2026):**
   - **Veri:** `QuestionOutcome.Booklet` (A–D; PK artık ExamId+Booklet+QuestionNo+LearningOutcomeId). `SchemaUpgrade` sütunu ekleyip PK'yi yeniler; eski kayıtlar A'ya düşer (eski veritabanıyla denendi, veri kaybı yok). Cevap anahtarında kitapçık kaldırılınca o kitapçığın eşleştirmeleri silinir.
   - **5. adım:** çok kitapçıkta çıktı kartlarının üstünde "Kitapçık A 20/20 · B 0/20" sekmeleri; yalnızca çipler kitapçığa göre değişir (tasarım aynı). Diğer kitapçıkta eksik varsa bilgi uyarısı. `OutcomesDto.Booklets`, `QuestionOutcomeMapDto.Booklet`.
   - **Rapor:** çıktı başarısı her kitapçığın kendi eşleştirmesi ve soru istatistiğiyle, öğrenci sayısıyla ağırlıklı (`ReportService.OutcomeStats`); `OutcomeStatDto.BookletQuestions` → "Sorular: A: 1, 5 · B: 3, 9". Excel soru–çıktı matrisi A kitapçığına göre.
   - **Otomatik eşleştirme penceresi** (`pages/exam/AutoMatchModal.tsx`, 3 adım): (1) çoklu .docx sürükle-bırak (kitapçık başına bir dosya, ad `…_A.docx` — bkz. 18. madde); (2) okunan kitapçıklar, eşleşen sorular listesi (kaldırılabilir), açıkta kalanlar için açılır menü "A'daki karşılığı / Bağımsız soru", "Önerileri uygula", "Kalanları bağımsız say", "Yapay zekâ ile dene"; tek kitapçık ve uyarı yoksa bu adım atlanır; (3) tek Gemini isteği → sonuç tablosu (soru · ÖÇ · gerekçe), çipler hemen dolar, kaydetmek için "Kaydet ve Analizi Gör". Hatalar kod + "Teknik ayrıntı" ile gösterilir.
   - **Sunucu:** `Logic/DocxQuestionParser.cs` (zip+XML, Word otomatik numaralandırma dahil; soru başlangıcı = biçim bazında 1,2,3… en uzun zincir, DP; şık satırları ve atlanan numaralar puanlanır; "A KİTAPÇIĞI"/"Kitapçık Türü: B"/üst bilgi/dosya adı ile harf; başlık yoksa numara 1'den yeniden başlayınca böler), `Logic/QuestionMatcher.cs` (3-gram Dice, kök %70 + sırasız şıklar %30; ≥0,86 otomatik, 0,45–0,86 öneri), `Services/GeminiService.cs` (`x-goog-api-key`, `responseMimeType: application/json` + `responseSchema` (bkz. 20. madde), ÖÇ kodları `enum`; hata kodları GEMINI_KEY_MISSING/KEY_INVALID/QUOTA/TIMEOUT/NETWORK/SERVER/TRUNCATED/BAD_JSON/BLOCKED/EMPTY…), `Services/AutoMatchService.cs`. Uçlar: `POST /api/exams/{id}/auto-match/parse` (multipart `files`), `/auto-match/ai-pairs`, `/auto-match/outcomes`. `ApiException` artık `code` + `detail` da döner; `ApiError` (client.ts) bunları taşır.
   - **API anahtarı:** proje klasöründe `.env` → `GEMINI_API_KEY=...` (docker-compose `Gemini__ApiKey`'e geçirir). Docker'sız: `appsettings.json → Gemini:ApiKey`. Nginx: gövde sınırı 64 MB, okuma zaman aşımı 180 sn (Gemini 120 sn).
   - Testler: 27 yeni (Word ayrıştırma, kitapçık eşleştirme, Gemini hata durumları — sahte HTTP) → **toplam 62**. Uçtan uca: yerel PostgreSQL + sahte Gemini sunucusu + Playwright ile tüm akış ve hata ekranları denendi.

17. **Yarım kalan sınav girişini sıfırlama (21.10.2026):** Ders sayfasındaki sınav kartında, giriş tamamlanmamışsa "Girişe devam et"in altında kırmızı çerçeveli **Girişi sıfırla** düğmesi (onay penceresi). Sınav tüm alt kayıtlarıyla silinir, taslaklar temizlenir, kart "+ Yeni sınav girişi"ne döner (ör. yanlışlıkla açık uçlu seçildiyse). Uç: `DELETE /api/exams/{id}`; tamamlanmış sınavda 409 `EXAM_COMPLETED` (rapor/dönem notu bozulmasın diye).

18. **Otomatik eşleştirmede dosya adı kuralı (21.10.2026):** Her kitapçık ayrı .docx; dosya adı `…_A.docx`, `…_B.docx` ile bitmeli (tek kitapçıkta da `_A`). Harf yalnızca dosya adından (`DocxQuestionParser.LetterFromFileName`, regex `_([A-D])\.docx$`). Tek dosyada birden fazla kitapçık (farklı "X KİTAPÇIĞI" başlıkları ya da 1'den yeniden başlayan numaralar) → hata. Dosya içindeki tek başlık dosya adıyla çelişirse yalnızca uyarı. Pencerede: kurala uymayan / cevap anahtarında olmayan harfli dosya eklenmez (açıklamalı uyarı), aynı harf ikinci kez eklenirse eskisinin yerine geçer, listede "A kitapçığı" etiketi; 2. adımdaki harf seçici kaldırıldı (sabit harf rozeti). Sunucu da aynı kuralları denetler (`DOCX_BAD_NAME`, `DOCX_UNKNOWN_BOOKLET`, `DOCX_DUPLICATE_BOOKLET`). Toplam 67 test. **Şık dizilimi:** 1. adımın açıklamasında "kitapçıklarda yalnızca soruların sırası değişebilir; aynı sorunun şıkları her kitapçıkta aynı sırada olmalıdır" notu; 2. adımda eşleşen sorulardan şık sırası farklı olanlar sarı uyarıyla listelenir (ör. "A-7 ↔ B-6"), devam engellenmez.

19. **Unvan adın önünde (22.10.2026):** Kullanıcı adının gösterildiği her yerde unvan + ad ("Prof. Dr. Emre Toplu"): sağ üst menü, ders sayfası/panosundaki "Eğitmen", şifre talepleri listesi, kullanıcı ekle/düzenle/sil mesajları, Excel raporu. Sunucuda `User.DisplayName` (veritabanına yazılmaz), arayüzde `lib/labels.ts → displayName()`. Baş harf rozeti (ET) unvansız. Admin kendi kaydını düzenleyince sağ üst hemen tazelenir.

20. **Gemini modeli 3.8 Flash'a geçti (22.10.2026):** Google `gemini-2.5-flash`'ı yeni kullanıcılara kapattı (HTTP 404 "no longer available to new users"). Varsayılan model `gemini-3.8-flash` (appsettings, docker-compose `GEMINI_MODEL`, `GeminiOptions`); `.env` → `GEMINI_MODEL=...` ile değiştirilebilir. Gemini 3+ için istek: `temperature` yok, `thinkingConfig.thinkingLevel = "low"` (2.x'te eski `temperature` + `thinkingBudget`). Google bir alanı 400 ile reddederse en fazla 2 kez sade biçimle yeniden denenir: (1) yalnızca `responseMimeType` + `responseSchema`, (2) `responseJsonSchema` (küçük harfli JSON Şeması). Anahtar hatasında yeniden denenmez. 404 mesajı `.env` → `GEMINI_MODEL` yolunu gösterir. Toplam 70 test. Not: gerçek Gemini 3.8 ile `responseSchema` desteği resmi belgede doğrulanamadı; yedek biçimler bu yüzden var.

21. **Kitapçık karşılıkları kalıcı + A'dan yansıtma + rapor "Tümü" + sahipsiz optik düzeltmesi (22.10.2026):**
   - `Exam.BookletLinksJson` (SchemaUpgrade ile yeni sütun): kitapçık → (ilk kitapçık soru no → o kitapçık soru no), "Sınav ile Otomatik Eşleştir" sonucundan gelir, 5. adımda "Kaydet" ile kaydedilir (`SaveOutcomesRequest.Links`, `OutcomesDto.Links`, `ExamService.ValidLinks`). Dosya yeniden yüklenince silinir; cevap anahtarı değişince aralık dışı kalanlar ayıklanır.
   - **5. adım:** A sekmesinde çip/Tümü/Temizle/sürükleme değişiklikleri karşılığı bilinen diğer kitapçık sorularına da uygulanır; B/C/D sekmesindeki değişiklik yalnızca o kitapçığı etkiler (sekme yanında açıklama). Karşılık yoksa eskisi gibi bağımsız.
   - **Rapor:** "Soru bazlı başarı analizi" sekmelerinde en solda **Tümü** (varsayılan): A sırasıyla tüm öğrenciler; oranlar kitapçık öğrenci sayısıyla ağırlıklı, şık sayıları toplanır (`ReportService.CombinedStats`, `ReportDto.AllBooklets/AllNotes/AllMissing`). Şıklara göre dağılım kartları da seçili sekmeyi izler. Karşılığı bilinmeyen kitapçık Tümü'ne katılmaz, sarı not gösterilir. Excel değişmedi.
   - **3. adım hata düzeltmesi:** Otomatik eşleşmiş öğrenci "Sınava girmedi" yapılınca serbest kalan optik kaydı kayboluyordu (listeler yalnızca sunucunun ilk "boşta" listesinden besleniyordu). `MatchingDto.AllRecords` eklendi; seçim listeleri ve "Sınıf listesinde olmayan optik kayıtları" o anki seçimlere göre hesaplanır.
   - Toplam 72 test.

22. **Rapor "Tümü": eşleşmeyen soru 0 + soru numaralı uyarı (22.10.2026):** İlk kitapçıkta olup karşılığı olan bir kitapçıkta karşılığı bulunmayan soru "Tümü"nde analiz edilmez: grafikte 0 ve gri, üzerine gelince "eşleştirilmedi" ipucu, şık dağılımı kartlarında gösterilmez; uyarı: "A kitapçığındaki 11. soru diğer kitapçıklarla eşleştirilmediği için bu grafikte 11. sorunun analizi yapılmamıştır." Yalnızca başka kitapçıkta olan sorular için ayrı not; karşılıkları hiç kayıtlı olmayan kitapçık için eski not (yeniden eşleştirip kaydetme yönlendirmesi). `ReportDto.AllNotes` (liste) + `AllMissing`. Toplam 73 test.

23. **Sonuç raporunda "Sınav analizi" kutusu (22.10.2026):** Özet kutularının hemen altında. "Analiz oluştur" → tek Gemini isteği (`ExamAnalysisService`, `POST /api/exams/{id}/report/analysis`), JSON şema: `genel_degerlendirme` (1–2 cümle: genel performans, çeldiriciler) + `iyilestirme` (1–2 cümle: "en düşük oranda doğru cevaplanan X., Y. soruların yer aldığı … konuları derste tekrar edilecek ve ders içi performans çalışmalarına yer verilecektir"). İstem: özet istatistik, puan dağılımı, soru başına doğru oranı + en çok seçilen yanlış şık (doğru oranından fazlaysa "doğru şıktan fazla seçilmiş"), en düşük sorular ve ilgili ÖÇ açıklamaları, ÖÇ başarıları ("Tümü" varsa A sırasıyla; analiz edilmeyen sorular hariç). Sonuç sınava kaydedilir (`Exam.AiSummary/AiAction/AiGeneratedAt/AiEdited`, SchemaUpgrade), her açılışta istek atılmaz. "Düzenle" ile metin elle değiştirilebilir (`PUT …/report/analysis`). Sınav sonradan değişirse "güncel değil" uyarısı + "Yeniden oluştur". Yazdırmada görünür (analiz yoksa kutu basılmaz). **Excel "Sınavın değerlendirmesi" kutusu artık bu metinle dolar** (satır yüksekliği metne göre). Hata kutusu ortak bileşen: `ui.tsx → ErrorDetails`. Toplam 74 test.

24. **Excel değerlendirme kutusu büyür + öğrenci seçici yeniden tasarlandı (22.10.2026):**
   - Analiz metni artık kesilmez (sunucudaki 600 karakter sınırı kaldırıldı; yalnızca 2000 karakterlik güvenlik sınırı). Excel'de "Sınavın değerlendirmesi" kutusu metne göre aşağı doğru ek satırlarla uzar (çıktı tablosu satırları değişmez); satır sayısı kelime kaydırmasıyla tahmin edilir (`ExcelReportService.WrappedLines`). Metin sağdaki dar kutuya sığmayacak kadar uzunsa (≈15 satırdan fazla) kutu, çıktı tablosunun altına tam genişlikte yerleşir; sayfa düzeni (Analiz 2 sayfa) korunur.
   - Rapor sayfası "Öğrenci bazında inceleme": yerel `<select>` yerine arama kutulu açılır liste (`StudentPicker`). Numara ya da ada göre arar (Türkçe karakter duyarsız: "ayse" → AYŞE). Liste kitapçığa göre gruplu, seçilemeyen "A KİTAPÇIĞI · 13 öğrenci" başlıkları (kitapçık sayısına göre otomatik), her grupta puana göre azalan sıralı (eşitlikte numara; kullanıcı 22.10.2026'da numara sırası yerine bunu istedi), en sonda "Sınava girmeyenler"; puan rozeti (50 altı kırmızı, girmeyen "G"). Klavye: ↑/↓, Enter, Esc. Tek kitapçıkta başlık gösterilmez.

25. **Excel çıktı tablosu genişliği metne göre (22.10.2026):** Öğrenim çıktıları tablosu artık en uzun gösterilen açıklamanın (en fazla eski sınır kadar karakter, uzunsa "...") sığacağı sütunda biter (Calibri 10 ≈ 1,5 karakter/sütun birimi, en az 40 karakterlik genişlik); boşalan alan "Sınavın değerlendirmesi" kutusuna verilir (arada bir sütun boşluk). Kutu yükseklik tahmini Calibri 9 ≈ 1,6 karakter/birim ile sıkılaştırıldı. Kısa/uzun açıklama ve kısa/çok uzun analiz metniyle PDF'e çevrilip denendi; Analiz sayfası 2 sayfada kalıyor.

26. **Excel ince ayar (22.10.2026):** Gerçek Excel metni LibreOffice'ten geniş çizdiği için bazı çıktı açıklamaları sağ kenarda kesiliyordu: tablo genişliği artık Calibri 10 ≈ 1,3 karakter/birim ile hesaplanır ve sağda en az 3 karakter boşluk bırakılır; değerlendirme kutusu satır tahmini 1,45 karakter/birim. "Sınavın değerlendirmesi" metninde her paragrafın başında paragraf girintisi (5 bölünmez boşluk). Not: doğrulama LibreOffice ile yapılıyor; Excel'de metin biraz daha geniş görünür, kalibrasyon kullanıcının Excel ekran görüntüsüne göre.

27. **Excel 1. sütun genişliği içeriğe göre (22.10.2026):** Analiz sayfasının 1. sütunu (ders etiketleri, çıktı kodları, 2. sayfa satır başlıkları) artık sabit 26 değil; içindeki en uzun yazı + 3 karakter (kalın Calibri 10 ≈ 1,05 karakter/birim, logo için en az 14). Kullanıcı onayıyla 2. sayfadaki soru–çıktı tablosu etiketi de "Öğrenim Çıktısı - 1 (ÖÇ1)" yerine 1. sayfadaki gibi "1. ÖÇ1" (`OutcomeLabel`). (28. maddede yeniden düzenlendi.)

28. **Excel 1. sütun daha dar + 2. sayfa başlık genişliği (22.10.2026):** 1. sütun genişliği artık Calibri karakter ölçüleriyle hesaplanıyor (`ExcelReportService.TextWidth`, em tablosu; Excel birimi ≈ 7 px) ve yalnızca çıktı kodları + 2. sayfa satır başlıklarına göre (+3 karakter; logo için en az 13) → "1. D.Ö.Ç.1" kodlarıyla ≈ 15. Ders bilgileri etiketleri gerekirse 2. sütuna yayılır (birleşik hücre). Kullanıcı onayıyla 2. sayfadaki başlıklar kısaltıldı: "Sınıf Ortalaması" → "Sınıf Ort.", "Zorluk Derecesi *" → "Zorluk Der. *" (dipnot aynen). "SORULARIN DERS ÖĞRENİM ÇIKTILARI İLE İLİŞKİLENDİRİLMESİ" bandı artık tabloyla aynı genişlikte (mLast).

29. **Akademik yıl seçilebilir + ders panosunda dönem filtresi (22.10.2026):**
   - Ders ekle/düzenle penceresinde "Akademik yıl" artık salt okunur değil: içinde bulunulan yılın 6 yıl öncesinden 1 yıl sonrasına seçim listesi (`CourseFormModal → yearOptions`). Sunucu biçimi doğrular (`CoursesController.NormalizeYear`: "2026-2027", ikinci yıl = birinci + 1); düzenlemede de yıl değiştirilebilir. Yeni ders başka yıl/dönemdeyse pano o yıla ve döneme geçer (`onSaved`).
   - Ders panosunda "Dönem: Tümü · Güz · Bahar · Yaz" sekmeleri (ders sayılarıyla); seçim tarayıcıda hatırlanır (`sd_dashboard_semester`). Kartlar döneme, sonra ders koduna göre sıralı. Seçili dönemde ders yoksa "Tüm dönemleri göster" düğmesi.

30. **"Tüm dersler" kaldırıldı (22.10.2026):** Admin + Öğretim Üyesi rolünün panodaki "Tüm dersler" kutusu ve sunucudaki tüm derslere erişim yetkisi kaldırıldı. `CourseAccessService.CanAccessAsync`: Instructor ve AdminInstructor yalnızca `CourseInstructors`'ta eğitmeni olduğu derslere erişir (ders, sınav, rapor, dönem, Excel — hepsi bu servisten geçer). `GET /api/courses` artık `all` parametresi almaz; `GET /api/courses/years` yalnızca kullanıcının derslerinin yıllarını döner. API ile doğrulandı: AdminInstructor başka derse 403 alıyor. Yönetim panelindeki ders atama (admin) değişmedi.

31. **Açık uçluda puan girilmeyen öğrenci "G" (22.10.2026):** Eskiden açık uçlu sınavda puan girilmeyen öğrenci 0 alıyordu (ekran 0'ı boş gösterdiği için ayırt edilemiyordu). Artık: yeni açık uçlu sınavda öğrenciler "girmedi" başlar (`ExamService` yükleme: `Absent = true`); 4. adımda bir öğrencinin tüm puan kutuları boşsa G sayılır ve kaydedilirken `absent: true` gönderilir; en az bir kutu doluysa girdi sayılır (boş kutular 0). Elle girilen 0 "0" olarak görünür; G olanların kutularında soluk "G". Açıklama metni eklendi. Dönem hesabı değişmedi: bütünlemede G olan öğrencide final esas alınır (zaten böyleydi). Çoktan seçmeli zaten doğruydu (optikte eşleşmeyen = G).

32. **Gemini model sırası, yeniden deneme, süre sayacı (22.10.2026):** `GeminiService.GenerateJsonAsync` artık `GeminiResult(Json, Model, ModelName, Notes)` döner ve sırayla `gemini-3.8-flash → gemini-3.6-flash → gemini-3.5-flash-lite` dener (`Gemini:FallbackModels`, `.env` → `GEMINI_FALLBACK_MODELS`). Kurallar: 429 kota / 404 / geçersiz-bozuk yanıt → beklemeden sıradaki model; 5xx yoğunluk, zaman aşımı (deneme başı 60 sn), bağlantı hatası, boş yanıt → `RetryDelaySeconds` (8 sn) bekleyip aynı model 1 kez daha, yine olmazsa yedek; geçersiz anahtar → hemen durur. Toplam süre sınırı 240 sn (`TotalBudgetSeconds`), Nginx `proxy_read_timeout 300s`. Tüm modellerin kotası dolarsa mesaj Google'ın `retryDelay` / "retry in 19h43m" bilgisinden yenilenme süresini ve İstanbul saatini söyler. Çağıranlar yanıt biçimini `validate` ile denetler (biçim hatalıysa sıradaki model). DTO'lar: `AutoOutcomeResultDto`/`AutoAiPairResultDto` → `Model` (okunur ad, ör. "Gemini 3.6 Flash") + `Notes`; `ExamAnalysisDto` → `Model`, `Notes`; `Exams.AiModel` kolonu (SchemaUpgrade). Arayüz: `components/ai.tsx` (`useElapsed`, `AiWaiting` sayaçlı bekleme kutusu, `AiModelNote` "Bu eşleştirmede X modeli kullanıldı" + deneme notları); otomatik eşleştirme 3. adım, "Yapay zekâ ile dene" düğmesi (sayaçlı) ve rapordaki analiz kutusunda ("Gemini 3.5 Flash Lite ile oluşturuldu"). 7 yeni birim testi (kota→geçiş, 503→yeniden dene→yedek, anahtar hatası, tüm kota mesajı, biçim hatası). Sahte Gemini sunucusuyla uçtan uca ve Playwright ile doğrulandı.

33. **Bir soruya birden fazla öğrenme çıktısı (22.10.2026):** Otomatik eşleştirmede soru artık tek çıktıyla sınırlı değil. Şema `matched_lo_codes` (enum'lu STRING dizisi, `minItems: 1`), istem: "çözümde gerçekten gereken TÜM çıktılar, en güçlü önce; uzaktan ilgilileri ekleme". `AutoOutcomeItemDto`: `MatchedLoCodes` + `OutcomeIds` listeleri (eski tek-metin yanıt da kabul edilir; listede olmayan kodlar atlanır, uyarı verilir). 5. adımda soruya Gemini'nin seçtiği tüm çıktılar işaretlenir; sonuç tablosunda birden fazla rozet, başarı mesajında "(N soru birden fazla çıktıyla)". Veritabanı zaten çoklu eşleşmeyi destekliyordu.

34. **Rapor grafikleri düzeltmeleri (22.10.2026):** (a) "Tümü" notları ardışık soruları aralıkla yazar (`ReportService.Ranges`: "61–80.", "3., 61–63. ve 80."; tire kırılmasın diye U+2060) ve kısaldı: "A kitapçığındaki 61–80. sorular diğer kitapçıklarla eşleşmediği için farklı soru sayılmıştır; bu grafikte analiz edilmez." (b) Soru bazlı başarı grafiği `QuestionChart`: aynı anda en fazla 50 soru (dar ekranda soru başına en az 13 px), fazlası yatay kaydırılır; % ekseni solda sabit, kenarlarda solma, "1–50 / 80" göstergesi ve ‹ › düğmeleri; yazdırmada tümü sığar. (c) Puan dağılımı kartı artık yandaki kartla birlikte uzamıyor (`items-start`). 4 yeni test (Ranges).

35. **İptal soruların yanlış yorumlanması düzeltildi (22.10.2026):** Anahtarı "*" olan (raporda `CorrectAnswer = "Tümü"`) soru herkese doğru sayıldığı için %100 görünüyordu; analiz isteminde de "en çok seçilen yanlış şık A %75" yazdığından Gemini bunu çeldirici sandı. Artık: istemde "S13: iptal edilmiş soru — tüm öğrencilere doğru sayıldı (yorumlanmaz)", en düşük sorulara katılmaz; çok şıklı anahtar ("AC") "iptal edildi; A ve C şıkları doğru kabul edildi" diye yazılır; kural eklendi: çeldirici yorumu yalnızca "(doğru şıktan fazla seçilmiş)" notlu sorular için. Arayüz: soru grafiğinde iptal soru gri çubuk + açıklama ("iptal (herkese doğru)"), ipucunda "%100 gerçek başarıyı göstermez"; şık kartında "İptal" rozeti, çubuklar gri, kırmızı uyarı yok; "AC" gibi anahtarlarda "İptal · A/C" rozeti. 1 yeni test. Kullanıcı analizi "Yeniden oluştur" ile güncellemeli.

36. **Kullanıcı yönetimi yetkileri (22.10.2026):** Admin herkesi yönetir. Admin + Öğretim Üyesi yalnızca Öğretim Üyesi rolündeki hesapları yönetir: kullanıcı listesinde yalnızca öğretim üyeleri + kendisi görünür; yalnızca öğretim üyesi ekleyebilir (yetki seçimi gizli); düzenleme/ders atama/silme/etkinleştirme yalnızca öğretim üyelerinde (kendi bilgileri ve dersleri hariç); yetki değiştirmeyi yalnızca Admin yapar; şifre sıfırlama taleplerinde yalnızca öğretim üyelerinin talepleri görünür ve onaylanır/reddedilir. Sunucu tarafı `AdminController.CanManage/EnsureCanManage` (403 + açıklayıcı mesaj); arayüzde AI için yetki rozeti salt okunur. API ve Playwright ile doğrulandı.

37. **Optik form ayarları yeni tasarım (22.10.2026, kullanıcı 3 örnekten "etiketli şerit"i seçti):** Kayıtlı formlar sol menü yerine en üstte seçilebilir etiketler (+ Yeni form düzeni); altında form adı, Aktif yap / Sil / Kaydet. Canlı önizleme ortalanmış: üstte sütun cetveli, büyük (22 px) karakterli renkli şerit, altında alan adları (tek sütunluk alanlar ikinci sırada); altında satır yapıştırma kutusu. Alanlar ikişerli kartlar: renkli başlangıç sütunu simgesi, −/+ düğmeli başlangıç/bitiş, alanın okunan değeri; son kart cevap anahtarı belirteci ve sınav kodları. Sınav Türü rengi mavi/yeşilden ayrışsın diye koyu fuşya (`bg-fuchsia-500`, beyaz yazı).

38. **Cevap anahtarı iki sütun yukarıdan aşağı (22.10.2026):** 2. adımda sorular sol sütunda 1…⌈n/2⌉, sağ sütunda devamı (50 soruda 1–25 / 26–50; 30 soruda 1–15 / 16–30). `grid-flow-col` + `gridTemplateRows: repeat(⌈n/2⌉)`; dar ekranda tek sütun sırayla.

39. **Ders panosunda "Tüm yıllar" (28.10.2026):** Akademik yıl seçicisine "Tüm yıllar" eklendi (`GET /api/courses?year=all` yıl süzmez; yine yalnızca kullanıcının dersleri). Tüm yıllarda kartlar yeni yıl önce, sonra dönem ve kod sırasıyla. Ders kartlarının sağ üstünde akademik yıl da yazar ("2026-2027 · Güz dönemi"). Tüm yıllar seçiliyken yeni ders formu içinde bulunulan yılla açılır.

40. **100 soruluk sınavda ÖÇ eşleştirmesi başarısızlığı düzeltildi (28.10.2026):** Kullanıcının logu: 100 soru tek istekte (75.937 karakter) gitti; 3.8 Flash 503 + 60 sn zaman aşımı, 3.6 Flash zaman aşımı + 503, 3.5 Flash Lite 200 ama yalnızca 999 karakter (100 sorunun küçük bir kısmı) döndü → sorular eşleşmedi. Çözüm: (a) sorular 35'lik parçalara bölünür, parçalar aynı anda gönderilir (`AutoMatchService.ChunkSize`); (b) yanıt istenen soruların yarısından azını kapsıyorsa `GEMINI_INCOMPLETE` → sıradaki model (`ExpectCoverage`); (c) yarıdan fazlası geldiyse eksik sorular için bir tur daha istenir (süre <150 sn ise); hâlâ eksik kalanlar uyarıda soru numaralarıyla yazılır; (d) zaman aşımında aynı model yeniden denenmez, doğrudan sıradakine geçilir; deneme süresi 90 sn ve kalan toplam süreyle sınırlı (CancelAfter); (e) istemde "N sorunun her biri için, toplam N öğe" vurgusu, gerekçe ≤15 kelime; (f) başarısız denemeler ve parçalar ayrıntısıyla loglanır. Nginx 330 sn. Birden fazla model kullanıldıysa model adı "Gemini 3.8 Flash, Gemini 3.5 Flash Lite" biçiminde, notlar "2. bölüm (35 soru): …" önekli. 2 yeni test (88).

41. **3. adımda eşleşmeyen optik kaydı uyarısı (28.10.2026):** "Kaydet ve İlerle"ye basıldığında hiçbir öğrenciye atanmamış optik kaydı varsa onay penceresi açılır: kayıtların listesi (numara · ad · kitapçık), "değerlendirmeye alınmaz" uyarısı ve optik kaydı olmayan (G sayılacak) öğrenci sayısı. "Geri dön, eşleştir" / "Yine de devam et". Yalnızca `Step3Matching.tsx`.
   - **Tek seferlik veri düzeltmesi:** `SchemaUpgrade.OneTimeFixes` + `__SchemaMarkers` tablosu (her düzeltme yalnızca bir kez). "2026-10-22-open-ended-absent": açık uçlu sınavlarda puanı tamamen 0, bonusu 0, elle düzeltmesi olmayan kayıtlar G yapıldı (eski veride elle 0 ile boş ayırt edilemediğinden bilerek 0 girilenler de G olur; kullanıcı gerekirse yeniden 0 girer).

42. **Yönerge uyum çalışması (18.11.2026):** Kullanıcı `Sinav_Basarisi_Analiz_Degerlendirme_Sistemi_Yonerge.pdf`'i verdi; eksikler çıkarıldı ve 6 Sonnet alt ajanıyla (ayrı git dallarında) giderildi, dallar birleştirildi. Test: 267 xUnit + `tests/kabul/kabul_testleri.py` (yönergenin 8. bölümündeki 9 kabul kriteri, boş veritabanında 9/9 geçti). Eski sürüm veritabanı (30 öğrenci, vize + final) yeni kodla açılıp denendi: veri kaybı yok, dönem notları birebir aynı.
   - **Roller ve organizasyon:** `Faculty`, `Department`, Bölüm Başkanı rolü, yardımcı öğretim elemanı (`/api/courses/{id}/assistants`), bölüm paneli `/bolum` (dersler, tamamlanma durumu, öğretim elemanı atama, kullanıcılar, şifre talepleri, Bologna, bölüm raporu, işlem kayıtları). Akademik dönem aç/kapat/arşivle (`AcademicTerm`, yönetim paneli "Dönemler"); kapalı/arşivli dönemde yazma 409 `TERM_CLOSED` (`TermGuard`). Rastgele geçici şifreler. Denetim kaydı `AuditLog` + `AuditService` (kullanıcı/rol/şifre, yardımcı, dönem, not, cevap anahtarı, çıktı eşleştirmesi, Bologna, kesinleştirme, iyileştirme, YZ), panelde "İşlem Kayıtları".
   - **Sınav süreci:** yeni bileşenler Proje/Ödev/Uygulama/Kısa sınav (birden fazla olabilir), karma sınav (`ExamMethod.Mixed`: ilk K soru optik, kalanı açık uçlu), çoktan seçmelide soru başına puan. Şüpheli (bulanık) eşleşmeler artık onaysız uygulanmaz; hatalı numaralı optik kayıtları ayrı listelenir; eski verideki onaysız bulanık eşleşmeler tamamlanmamış sınavlarda öneriye çevrildi. Not değişikliği geçmişi `GradeChange` (eski/yeni, kullanıcı, tarih, gerekçe; tamamlanmış sınavda gerekçe zorunlu) ve toplu değişikliği geri alma (`.../grade-changes/{batchId}/undo`).
   - **Sürümlü kurallar:** derse özel değerlendirme planı (`CourseEvaluationPlan`, ders sayfasında "Değerlendirme planı"); ağırlık/harf aralığı/bütünleme kuralı `RuleVersion` ile yürürlük dönemli; dönem notlarını kesinleştirme (`TermResultSnapshot`), kesinleşmiş dönem yeni ayarlardan etkilenmez. Optik şablonun kopyası sınavda saklanır (`Exam.OpticalLayoutJson`). Dönem Excel'inde bileşen sütunları, dönem puanı, harf, Geçti/Kaldı var.
   - **YZ ve Bologna:** Bologna'dan ders (yarıyıl, kredi, AKTS) ve çıktı getirme, eski/yeni karşılaştırma ve onaylı uygulama (yönetim paneli ve bölüm paneli "Bologna"); çıktılar sürümlü (`LearningOutcome.Version/IsActive`), tamamlanmış sınavlar eski sürüme bağlı kalır. Soru–çıktı eşleştirmesinde birincil/ikincil, ağırlık (soru başına toplam 1), gerekçe, kaynak, onay; çıktı başarısı ağırlıklı (`Logic/OutcomeCalculator.cs`, çift sayım yok; bu yüzden eski sınavlarda çıktı yüzdeleri biraz değişti), ayarlanabilir eşik, "Ölçülmedi/Yetersiz veri". Soru dosyasından (PDF/Word) YZ ile cevap anahtarı çıkarma, öğretim elemanı onayı olmadan anahtar kesinleşmez. Yapılandırılmış iyileştirme önerileri gerçek istatistikle doğrulanır (`SuggestionValidator`), kabul/düzenle/reddet + "Kendi değerlendirmem". `AiRequestLog` (model ve sürüm), `Anonymizer` (YZ'ye kimlik gitmez), YZ aç/kapa (yönetim paneli "Yapay Zekâ").
   - **Analiz ve raporlar:** katılım, geçme oranı, harf dağılımı, madde analizi (p, D, r_pbis; 20 altı katılımda "Yetersiz veri"), açık uçlu puan dağılımı, öğrenci çıktı başarısı, yüksek/orta/düşük örnek kâğıtlar. PDF (QuestPDF, DejaVu font) / Word (OpenXml) / Excel indirme: sınav, öğrenci performansı (kimlik maskeli), çıktı, iyileştirme, dönem raporu, bölüm raporu, fakülte raporu (yönetim paneli "Fakülte Raporu"); değerler ekrandaki DTO'dan. Önceki dönemlerle karşılaştırma (dönem sayfası; değişen çıktı tanımları işaretli). Soru bankası (`/ders/:id/soru-bankasi`) ve MÜDEK sürekli iyileştirme kayıtları (`/ders/:id/iyilestirme`); program çıktısı tabloları ileriye dönük boş.
   - **Yedekleme:** (51. maddede yenilendi) docker-compose `backup` hizmeti (her gün 02:30, 14 gün saklar, `./yedekler`), `yedekle.bat`, `geri-yukle.bat`, yönetim paneli "Yedekler" (son yedek 36 saatten eskiyse uyarı). CI'ya `acceptance` işi eklendi.
   - Kodda alan etiketleri: `// [ROLLER]`, `[SINAV]`, `[YZ]`, `[RAPOR]`, `[RAPOR2]`, `[KABUL]`; yeni varlıklar `Domain/<Alan>Entities.cs`, DTO'lar `Dtos/<Alan>Dtos.cs`.
   - Bilinen sınırlar: arayüz Playwright ile göz kontrolünden geçti ama tüm yeni ekranlar tek tek tıklanarak denenmedi; Docker'daki `backup` hizmeti çalıştırılarak denenmedi; dönem sonu çıktı başarısına bütünleme de ayrı sınav olarak girer; bölüm/fakülte raporu çok derste yavaşlayabilir.

43. **Rol yapısı, bölüm bazlı dönemler, API anahtarları (07.12.2026):**
   - Roller: Admin → Dean (`/dekanlik`, Dekanlık Yönetimi), AdminInstructor kaldırıldı (hibrit: Dean + dersi varsa Ders Panosu, dersi yoksa Ders Panosu yine görünür), yardımcı ayrı hesap (`Assistant` = 4). Bölüm başkanı Dekanlık tarafından atanır.
   - Hesap yönetimi yalnızca Bölüm Başkanlığında (kendi bölümündeki öğretim elemanı ve yardımcılar). Dekanlıkta Kullanıcılar, Şifre Talepleri ve Bologna sekmeleri kaldırıldı; Bologna ve şifre talepleri Bölüm Yönetimi'nde.
   - Yeni sayfa `/bolum-yonetimi` (Bölüm Yönetimi): Dersler ve atamalar (sorumlu + yardımcı seçimi, `SetCourseInstructorsRequest.AssistantUserIds`), Öğretim elemanları ve yardımcılar, Şifre talepleri, Bologna'dan dersleri getir. `/bolum-raporlari` yalnızca raporlar (salt okunur).
   - Dönemler bölüm bazlı: `AcademicTerm.DepartmentId`; kayıtsız dönem açıktır. Dekanlık Dönemler sekmesinde yıl ve dönem (Güz/Bahar/Yaz) seçip bölümleri çoklu seçerek toplu aç/kapat/arşivle (`POST admin/terms/bulk`). Eski genel kayıtlar SchemaUpgrade "2026-12-donem-bolum" ile bölümlere kopyalanır.
   - Gemini API anahtarı: Yapay Zekâ sekmesinde ekle/sil (`AiApiKey`, DataProtection ile şifreli, yalnızca son 4 karakter gösterilir). En son eklenen anahtar kullanılır; silinip yenisi eklenince hemen yeni anahtarla çalışır. Anahtar halkası `dpkeys/` klasöründe (docker-compose volume).
   - Doğrulama: 267 xUnit geçiyor; frontend `tsc` + `vite build` temiz; tek seferlik SQL'ler eski veri benzeri satırlarla yerel PostgreSQL 16'da denendi; API ile dönem ve anahtar uçları denendi. Tarayıcıda ekranlar tek tek denenmedi.

44. **Bologna'dan bölüm ders kataloğu (07.12.2026):**
   - Yeni bölüm oluştururken Bologna "Dersler" sayfası adresi zorunlu (`bologna.selcuk.edu.tr` ve `/Dersler/` yolu; yanlış adres reddedilir). Sunucu sayfayı çeker, dönem tablolarını okur (kod, ad, AKTS, Zorunlu/Seçmeli, koordinatör) ve kataloğu `DepartmentCatalogCourses` tablosuna yazar; sayfa okunamazsa bölüm oluşturulmaz.
   - Bölüm düzenlenirken yeni adres girilirse katalog yeniden çekilir. Bölüm satırında "Ders kataloğu" (kod, ad, dönem, AKTS, tür, koordinatör) ve "Yenile" düğmeleri var; `POST admin/departments/{id}/bologna-sync`, `GET departments/{id}/catalog` (oturum açmış herkes).
   - `BolognaCatalogParser` (HtmlAgilityPack, saf mantık), `BolognaCatalogService` (HTTP + yazma). Mevcut dersler (`Courses`) otomatik oluşturulmaz; katalog yalnızca bölümün ders listesini tutar.
   - Doğrulama: gerçek sayfa dosyası (8 dönem, 118 ders: 44 zorunlu, 74 seçmeli) ayrıştırıldı; yerel sahte sunucuyla oluşturma, yenileme ve hatalı adres uçtan uca denendi. Canlı siteye bu sandbox'tan erişilemediği için canlı indirme ortamda ayrıca denenmeli.
   - **Hesap sıfırlama betiği** (`kullanici-sifirla.sql`, depoya girmez): tüm kullanıcıları siler; dekan, bölüm başkanı, öğretim elemanı ve yardımcı için birer hesap açar (BCrypt özetleri, düz şifre yok). Test veritabanında çalıştırılıp dört girişin rolleri doğrulandı.
   - Toplam 278 test (267 + 11 Bologna).
45. **Bologna kataloğu bölüm başkanında; kabul testleri yeni rollere göre (08.12.2026):**
   - Bölüm Yönetimi > "Bologna'dan dersleri getir" sekmesinin üstünde "Bölüm ders kataloğu": başkan düğmeyle dekanlığın kaydettiği adresten dersleri çeker (`POST api/department/bologna-sync`, yalnızca başkan, kendi bölümü); liste veritabanından okunur (`GET api/department/catalog`). Eski CSV öğrenme çıktısı karşılaştırması aynı sekmede altta kaldı.
   - Dekanlıkta bölüm satırındaki "Yenile" ve `admin/departments/{id}/bologna-sync` kaldırıldı. "Ders kataloğu" her bölümde görünür ve her açılışta veritabanından okur (`GET departments/{id}/catalog` artık bölüm adı, adres ve son aktarım zamanıyla döner). Katalog yalnızca bölüm oluşturma/adres değişikliğinde (dekan) ve başkanın düğmesiyle güncellenir.
   - CI kabul testleri 722b81d'den beri kırmızıydı: bölüm oluşturmada adres gönderilmiyordu ve dekan artık hesap açamıyor. Kurulum: ilk kurulumdaki `ogretim@` geçici başkan atanır, iki başkan adayını açar; dekan onları A/B başkanı atar; başkanlar kendi bölümlerinin hesaplarını açar (yardımcı `Assistant` rolüyle). CI'da `bologna.selcuk.edu.tr` yerel sunucuya yönlenir (`tests/kabul/veri/bologna`, 3 ders), adres `KABUL_BOLOGNA_URL` ile verilir. Yerelde 9/9 geçti.
   - Bilinen eksik: yeni bir bölüme dekan doğrudan hesap açamaz; fakültede mevcut bir öğretim elemanını başkan atar (atama onu bölüme taşır).
   - Not: CI günlüğü ilk kurulum geçici şifrelerini yazdırıyor (test veritabanı, kalıcı değil).
46. **Bologna ders öğrenim çıktıları, katalog düzenleme (08.12.2026):**
   - Dersler sayfasındaki her ders bağlantısı `sDgetir('38467')` ile ayrıntıyı yükler; ayrıntı adresi `/Home/IDersAyrinti?id=…&lang=tr&programId=…` (`BolognaCatalogParser.DetailUri`). Aktarım her dersin ayrıntısını (aynı anda en fazla 6 istek) okuyup "DERS ÖĞRENİM ÇIKTILARI" tablosunu (kod, açıklama, katkı) `DepartmentCatalogOutcomes` tablosuna yazar; program çıktısı ilişki tablosu atlanır. Okunamayan dersler sonuçta listelenir (`CatalogSyncResultDto.OutcomeFailures`).
   - Bölüm başkanı (Bölüm Yönetimi > Bologna sekmesi): kaynak adresini değiştirir (`PUT api/department/bologna-url`; sayfa okunamazsa adres değişmez), bir dersi çıktılarıyla düzenler (`PUT api/department/catalog/courses/{id}`; kod/ad/dönem/AKTS/tür/koordinatör, çıktı ekle/sil/sırala). Düzenlenen ders `IsEdited` olur ve yeniden aktarımda korunur; "Bunları da Bologna'dan yenile" (`?overwriteEdited=true`) onayla üzerine yazar.
   - Ders adına tıklayınca çıktılar açılır (başkan ve dekanın katalog penceresi).
   - Ders sayfasındaki "Bologna'dan getir" (`POST courses/{id}/outcomes/bologna`) ve sayısı artık önce dersin bölüm kataloğundan (aynı ders kodu), yoksa başka bölüm kataloğundan, o da yoksa eski CSV'den (`BolognaOutcomes`) okur (`BolognaCatalogService.OutcomesForCourseAsync`).
   - Doğrulama: gerçek Dersler sayfası (118 dersin hepsinde ayrıntı kimliği) ve gerçek MATEMATİK-1 ayrıntısı (6 çıktı) ile birim testleri (282 test); yerel sahte Bologna ile 118 ders/708 çıktı aktarımı, düzenleme, korunma, üzerine yazma, hatalı adres, ders sayfasında getirme denendi; kabul 9/9. CI örneği `tests/kabul/veri/bologna/Home/IDersAyrinti`.
47. **Arka planda Bologna aktarımı, katalogdan ders açma (08.12.2026):**
   - Başkanın aktarımı (`POST department/bologna-sync`, `PUT department/bologna-url`) artık arka plan işi (`BolognaSyncJobs`, tekil servis, bölüm başına tek iş, durum bellekte): istek hemen döner, durum `GET department/bologna-sync/status` (State Running/Succeeded/Failed, Done/Total, Error, Result). Arayüz `lib/bolognaSync.ts` ile 1,5 sn'de bir yokluyor; sekme/sayfa değişse de ilerleme çubuğu ve sekme başlığında "getiriliyor…" kalıyor; bitince bildirim. API yeniden başlarsa durum kaybolur (iş yarıda kalırsa katalog değişmez; adres ancak başarıda kaydedilir).
   - Hata mesajları: 404 (adres), 403/429 (site reddetti), 5xx (site hatası), zaman aşımı, bağlantı hatası, tablo bulunamadı ayrı yazılır; başarısız aktarımda mevcut katalog değişmez ve kalıcı kırmızı kutu gösterilir.
   - Katalog görünümü: ders/çıktı sayısı, altında son aktarım; kaynak adresi yalnızca dekan penceresinde; düğme sağda; tek "Tüm çıktıları aç" düğmesi (gri, açıkken turuncu "Tüm çıktıları kapat"); dönem tabloları `table-fixed` + aynı `colgroup` ile hizalı.
   - Dersler ve atamalar: dönem seçici (Tüm dönemler/Güz/Bahar/Yaz). Başkana katalogda olup seçili yıl/dönemde açılmamış dersler de listelenir (Güz = tek, Bahar = çift müfredat dönemi; `DeptOverviewDto.Pending`). Bologna koordinatörü bölüm hesabıyla adından eşleşirse gösterilir (`Logic/PersonNameMatcher`, unvan ve Türkçe harf farkı yok sayılır, tek aday şartı); eşleşmezse ad gri "(sisteme kayıtlı değil)" ve üstte uyarı. "Aç ve ata" (`POST department/catalog/courses/{id}/open`) dersi o dönemde açıp atar; "Hocası eşleşen N dersi aç ve ata" (`POST department/catalog/open-matched`). Kapalı dönemde açma 409. Atama doğrulaması `ApplyInstructorsAsync`'te ortak.
   - Doğrulama: 288 birim testi (6 yeni ad eşleştirme), kabul 9/9; yavaş sahte Bologna ile (ayrıntı başına 0,4–0,6 sn) aynı işin ikinci kez başlatılmaması, ilerleme, sekme değiştirip dönme, 503 hatası, ad eşleştirme, tek/toplu ders açma, yeniden açmada 409 denendi; ekranlar Playwright ile.
48. **Sol menü (tasarım B) ve dönem süzgeci (08.12.2026):** Kullanıcı 3 taslaktan B'yi seçti.
   - `components/SideNav.tsx`: Layout sol tarafta bir yer açar, sayfa menüsünü portal ile oraya çizer; başlıklı gruplar, seçili öğe turuncu dolgulu (`bg-orange-500`, beyaz yazı); üst çubukta logonun solunda aç/kapa düğmesi; kapalıyken panel tamamen gizlenir; içerik her iki durumda kalan alanda `max-w-7xl mx-auto` ile ortalanır. Açık/kapalı `sd_side_nav_open`, seçili bölüm `?s=` ve `sd_bolum_section` / `sd_admin_tab`.
   - Bölüm Yönetimi menüsü: Bölüm (Dersler ve atamalar, Öğretim elemanları ve yardımcılar, Bölüm raporları), Diğer (Şifre talepleri, Bologna'dan dersleri getir; aktarım sürerken nokta). Dekanlık menüsü: Fakülte (Fakülte ve bölümler, Dönemler, Bölüm raporları, Fakülte raporu), Değerlendirme (Notlandırma yönetmeliği, Optik form ayarları), Sistem (Yapay zekâ, İşlem kayıtları, Yedekler). Üst menüden "Bölüm Raporları" kaldırıldı; `/bolum-raporlari` rolün yönetim sayfasına `?s=raporlar` ile yönlenir (`DepartmentPage embedded`). Ders sayfasının geri bağlantısı yönetim sayfasına.
   - Dersler ve atamalar süzgeci tek liste: Tümü / "2026-2027 Güz (N ders)" … (`DeptOverviewDto.Terms`: bölümde dersi ya da dönem kaydı olan yıl/dönemler + içinde bulunulan yılın Güz ve Bahar'ı; varsayılan içinde bulunulan dönem: Eylül–Ocak Güz, Şubat–Haziran Bahar). Güzde yalnızca tek (1, 3, 5, 7), Baharda yalnızca çift yarıyıl katalog dersleri; "Tümü"de yalnızca açılmış dersler.
49. **Dersler sayfası, profil kartı, "Optikten seç", 3. adım hatası (08.12.2026):** Kullanıcı taslaklardan profil A, optik A, yeni ders A'yı seçti.
   - **Hata:** 2. adımdan sonra 3. adım (Veri Eşleştirme) beyaz ekran veriyordu: `Step3Matching.tsx`'te `invalidIds` tanımlanmadan `orphanList` içinde kullanılıyordu (TDZ). Tanım öne alındı. Ayrıca `components/ErrorBoundary.tsx` (Layout'ta her sayfanın çevresinde): hata olursa beyaz ekran yerine açıklama + yenile.
   - **Dersler (Bölüm Yönetimi):** menü adları "Dersler", "Öğretim Elemanları", "Dersleri Güncelle". Dönem listesi kaldı, yanında "Kapalı dersler" düğmesi (gri; basılınca turuncu): kapalı = açılmamış katalog dersleri + dekanlığın kapattığı/arşivlediği dönemlerin dersleri (`DeptCourseDto.TermClosed`), başta gizli. "Tümü"de açılmamış katalog dersleri içinde bulunulan yıl için gelir (`DeptCatalogPendingDto.Year`). Dönem sütunu: dönem seçiliyken "3. yarıyıl", Tümü'de "2026-2027 · 3. yarıyıl" (`DeptCourseDto.CurriculumSemester`). Ders, Dönem, Öğretim elemanları sütunları tıklanarak sıralanır. Sınav rozetlerinde adım sayısı yok; renk: gri girilmedi, sarı başlandı, yeşil tamam. Açılmamış ders uyarısı kapatılabilir (sayılar değişince yeniden görünür, `sd_pending_warn_*`).
   - **Yeni ders (yalnızca bölüm başkanı):** `POST api/department/courses` (kod, ad, yarıyıl 1–12 → tek Güz/çift Bahar, AKTS, isteğe bağlı sorumlu/yardımcı; bölüm, öğretim türü, unvan sorulmaz). `pages/admin/NewDeptCourseModal.tsx`; Güz seçiliyken yalnızca tek yarıyıllar, Tümü'de yıl da sorulur. Katalogdan "Aç ve ata" da öğretim elemanısız açılabilir (`ApplyInstructorsAsync(allowEmpty)`). Ders Panosu'ndan "Yeni Ders Ekle" kaldırıldı; `POST api/courses` artık 403 (dersleri başkan açar). Kabul testleri dersleri başkan üzerinden açar.
   - **Dersleri Güncelle (katalog):** "Tüm çıktıları aç" ve CSV karşılaştırma bölümü kaldırıldı (`BolognaTab.tsx` silindi; sunucudaki `admin/bologna/*` uçları kabul testi için duruyor). Satıra tıklayınca çıktılar açılır, birden fazla açık kalabilir, açık satır turuncu; ▸ ve altı çizgi yok. Dönem başlıkları büyük, sol turuncu çizgi ve ders sayısıyla.
   - **Üst çubuk:** menü düğmesi olmayan sayfalarda aynı genişlikte boşluk (logo her sayfada aynı yerde). Sağ üstte profil kartı (`components/ProfileMenu.tsx`): ad, e-posta, rol · bölüm (`UserInfo.DepartmentName`); Hesap bilgilerim (ad/unvan/personel no/rol/bölüm salt okunur, yalnızca e-posta değişir: `PUT api/auth/email`, mevcut şifre şart, başka hesapta varsa 409, denetim kaydı), Şifre değiştir, Çıkış. Pencereler portal ile body'ye çizilir (üst çubuktaki backdrop-blur sabit konumu bozuyordu). Ayrı çıkış simgesi kaldırıldı.
   - **Optikten seç (2. adım):** `pages/exam/OpticalPickModal.tsx` + `GET api/exams/{id}/optical-lines`. Satırlar (no, öğrenci no, ad, tür, kitapçık, cevaplar; boş "·") 20'si görünür, arama; otomatik anahtar satırları seçili (açık turuncu, "A anahtarı"); tıklanan satır kendi kitapçığının anahtarı olur, tüm kitapçıklar tek pencerede; onayda forma yazılır (eski onay soruları korunur).
   - Doğrulama: 288 birim testi, kabul 9/9; test ortamında (sahte Bologna, gerçek ders listesi) başkanla ders açma/kapalı dersler/sıralama/yeni ders, profil kartı ve e-posta değişikliği (yanlış şifre, başka hesabın adresi, geçersiz adres), örnek optikle 1–5. adımlar ve rapor sayfası Playwright ile denendi.
50. **Hata mesajları ve veritabanı sıfırlama (08.12.2026):**
   - Kullanıcı veritabanını sıfırladı (`veritabani-sifirla.sql`: `__SchemaMarkers` dışındaki tüm tabloları TRUNCATE … RESTART IDENTITY; API yeniden başlayınca Seed varsayılan fakülte, ayarlar, not aralıkları, optik düzen ve kullanıcı yoksa admin@/ogretim@ hesaplarını kurar) ve `dekan-hesabi-ekle.sql` ile "Dekan" (dekan@ogr.selcuk.edu.tr) ekledi (depoya girmez; fakülte yoksa önce onu ekler).
   - API yeniden başlatılmadığı için `SystemSettings` boştu; Yapay zekâ sekmesi 500 "Beklenmeyen bir hata" veriyordu. `Seed.SettingsAsync` satır yoksa varsayılanı oluşturur (Yz/Admin uçları).
   - `ErrorHandlingMiddleware`: beklenmeyen hatada 8 haneli hata numarası (günlükte aynı numara) + anlaşılır mesaj + `code` + teknik ayrıntı (`detail`). Eşlemeler: bağlantı kopması/08xxx/57Pxx → 503 DB_UNAVAILABLE; 23505 → 409 DB_DUPLICATE; 23503 → 409 DB_IN_USE; 23502/23514 → 400; 42P01/42703 → şema uyumsuz (guncelle.bat); zaman aşımı → 504; "Sequence contains no elements" → eksik varsayılanlar `Seed.RunAsync` ile o anda kurulur (503 DEFAULTS_RESTORED, sayfayı yenile); CryptographicException → şifreli kayıt çözülemedi; IOException → dosya hatası. İstemci kapatınca yanıt yazılmaz. Arayüzde `ErrorText`, kod/ayrıntı varsa "Teknik ayrıntı" açılır bölümüyle gösterir.
   - Doğrulama: sıfırlama + dekan betiği + API yeniden başlatılmadan Dekanlık'ın tüm bölümleri hatasız; veritabanı durdurulunca 503 mesajı, geri gelince 200; 288 birim, kabul 9/9.
51. **Yedekler sayfası yeniden (09.12.2026):** Tasarım B: solda "Şimdi yedek al", "Dosyadan geri yükle" (.dump bırakma alanı), "Otomatik yedek" (sıklık 6/12/24/48/168 saat, saat SS:dd Türkiye saati, saklama günü; "Sonraki: …"); sağda gün gün liste (Bugün/Dün/tarih), saat, tür etiketi (Otomatik, Elle, Geri yükleme öncesi, Yüklenen), boyut, indir ve "Geri yükle". Geri yükleme "GERİ YÜKLE" yazılarak onaylanır; sonra yeniden giriş istenir. Sunucu: `Services/BackupService.cs` (pg_dump/pg_restore; geri yükleme sırası: mevcut hâlin `_oncesi` yedeği → yedek geçici `<db>_geri_yukleme` veritabanına `--single-transaction --exit-on-error` ile yüklenir (hata olursa hiçbir şey değişmez) → bağlantılar kapatılıp veritabanları ad değiştirir → `SchemaUpgrade` + `Seed` (eski sürüm yedekleri bu sürüme getirilir) → eski oturumlar geçersiz: JWT'ye `iat` eklendi, `OnTokenValidated` `yedekler/.oturum-gecerlilik` zamanına bakar). Yüklenen dosya `pg_restore --list` ile doğrulanır (Users ve Exams tabloları olmalı). `BackupScheduler` (BackgroundService) dakikada bir ayara bakar; zamanlar 1.1.2026 + saat'ten itibaren her N saatte bir (`BackupLogic.LastSlotUtc/IsDue`); süresi geçen yalnızca otomatik yedekler silinir. Dosya adları `sinav_YYYYMMDD_HHMMSS_{oto|elle|oncesi|yuklenen}.dump` (eski `sinav_YYYYMMDD_HHMM.dump` otomatik sayılır). Uçlar (yalnızca dekanlık, denetime yazılır): `GET/POST api/admin/backups`, `GET {ad}/download`, `POST {ad}/restore`, `POST upload` (multipart `file`, `restore`), `PUT schedule`. `SystemSettings`: `BackupIntervalHours`, `BackupTime`, `BackupRetentionDays`. Docker: API imajına PGDG deposundan `postgresql-client-16`; `./yedekler` API'ye yazılabilir bağlanır; `backup` hizmeti artık yalnızca `yedekle.bat` için bekler (otomatik yedeği API alır); Nginx yükleme sınırı bu uç için 2 GB, zaman aşımı 1800 sn. 290 birim testi, kabul 9/9; gerçek PostgreSQL ile yedek al/indir/geri yükle/yükle/eski şema/oturum kapanması ve Playwright ile denendi. Not: API imajı sandbox'ta derlenemedi (mcr.microsoft.com erişimi yok); ilk `guncelle.bat` çalıştırmasında denenmeli.
52. **Dönem filtresi rengi, bölüm ekleme durumu, bölüm pasife alma ve silme (09.12.2026):**
   - Dekanlık > Dönemler: seçili dönem düğmesi (Güz/Bahar/Yaz) turuncu (`bg-brand-gold`, beyaz yazı) (`TermsTab.tsx`).
   - Yeni bölüm penceresindeki bekleme göstergesi 53. maddede kaldırıldı (aktarım arka plana alındı).
   - Bölümü düzenle penceresi (kullanıcı 3 taslaktan A'yı seçti): altta "Bölüm durumu" Aktif/Pasif seçici ve kırmızı çerçeveli "Bölümü sil" kutusu. `Department.IsActive` (SchemaUpgrade: `IsActive boolean NOT NULL DEFAULT true`), `DepartmentDto.IsActive`, `SaveDepartmentRequest.IsActive`. Pasif bölümde yeni ders açılamaz (`DepartmentController.NewCourseFromCatalogAsync` 409, `CoursesController.ApplyDepartmentAsync` 400); ders formu bölüm listesinde pasif bölümler gösterilmez (dersin kendi bölümü hariç); tabloda satır gri + "Pasif" rozeti. Mevcut dersler, raporlar, kullanıcılar etkilenmez.
   - Silme: `DELETE api/admin/departments/{id}` (dekanlık). Bölüme bağlı ders ya da kullanıcı varsa 409 ("… bölüm silinemez. Bölümü pasife alabilirsiniz."); arayüzde Sil düğmesi bu durumda kapalı ve sebebi yazılı. Silinince katalog (cascade) ve bölümün `AcademicTerms` kayıtları da silinir; denetime `DepartmentDeleted` ("Bölüm silindi") yazılır. Onay penceresi `useConfirm` (danger).
   - Doğrulama: `tsc --noEmit` temiz; 290 birim testi, kabul 9/9; gerçek PostgreSQL ile boş bölümü pasife alma ve silme (204), dersli/kullanıcılı bölümü silmede 409, pasif bölümde ders açmada 409, yeniden aktif etme ve denetim kayıtları denendi. (Değişiklik başka bir sohbette yapıldı; derleme, test ve commit bu sohbetten.)
53. **Bölüm kataloğu arka planda çekilir (09.12.2026):** Kullanıcı, bölüm eklerken/adres değiştirirken pencerenin beklemesini istemedi; pencere ya da site kapansa da aktarım sürmeli.
   - `OrganizationController.CreateDepartment`: adres biçimi hemen denetlenir (`BolognaCatalogParser.ValidateUrl`), bölüm kaydedilir, istek hemen döner; dersler ve öğrenim çıktıları `BolognaSyncJobs` (başkanın aktarımıyla aynı iş altyapısı, bölüm başına tek iş) ile arka planda çekilir (`StartCatalogJobAsync`, kind `create`). Düzenlemede yeni adres girilirse aynı şekilde (kind `url`); adres yalnızca aktarım başarılı olursa bölüme yazılır. Eskiden sayfa okunamazsa bölüm hiç oluşturulmuyordu; artık bölüm oluşur, satırda hata yazar, adres düzenlenip yeniden denenir.
   - Aktarım sürerken adres değiştirme ve silme 409. `DepartmentDto.SyncState` ("Running"/"Failed"/null), `SyncError`, `SyncDone`, `SyncTotal` (durum bellekte; API yeniden başlarsa sıfırlanır).
   - Arayüz (`OrganizationTab.tsx`): Kaydet'ten sonra pencere hemen kapanır ("Bölüm eklendi."). Bölüm satırında dönen simgeyle "Bilgiler çekiliyor… 12 / 118 ders"; liste 2 sn'de bir tazelenir. Bu sayfada sürerken görülen aktarım bitince tek bildirim ("… dersleri ve öğrenim çıktıları çekildi" ya da hata); başarısızsa satırda kırmızı "Dersler çekilemedi: …". Aktarım sürerken düzenle penceresinde adres alanı ve Sil kapalı.
   - Doğrulama: build 0 hata, 290 birim testi, `tsc` temiz, kabul 9/9 (yerel PostgreSQL 16 + yavaş sahte Bologna); API ile: oluşturma 0,01 sn'de döndü, durum Running → 3/3 → bitti, katalog 3 ders; sürerken silme/adres 409; 404 veren adreste Failed + eski adres korunur; geçersiz alan 400. Playwright ile pencerenin kapandığı, satırda "Bilgiler çekiliyor…" ve bitiş bildirimi görüldü.
54. **Kısa uyarılar, ileri akademik yıllar, kullanıcı formu (09.12.2026):**
   - Bölüm Yönetimi > Dersler: açılmamış katalog dersi uyarısı yalnızca "Bölüm kataloğundaki N ders bu dönem için sistemde henüz açılmamış." ("Hocası eşleşen … aç ve ata" düğmesi duruyor). "Dersi aç ve ata" / "Öğretim elemanı ve yardımcı ata" penceresindeki uzun açıklama kaldırıldı; ders bilgisi kutusu yalnızca koordinatör sistemde kayıtlı değilse: "Bu dersin öğretim elemanı Bologna'da X olarak görünüyor, ancak sistemde kayıtlı değil." (`DepartmentPage.tsx`).
   - Dekanlık > Dönemler: akademik yıl listesi içinde bulunulan yılın 3 yıl öncesinden 5 yıl sonrasına (2023-2024 … 2031-2032). Sunucu ileri yılları zaten kabul ediyordu (2031-2032 Güz kapat/aç denendi).
   - "Öğretmen ekleyemedim": API ve arayüzde ekleme çalışıyor; sebep Kaydet düğmesinin personel numarası boşken açıklamasız pasif kalmasıydı (alanın zorunlu olduğu yazmıyordu). `UsersTab.tsx`: zorunlu alanlar "*" ile işaretli, Kaydet hep basılabilir, eksikse altta kırmızı "Doldurulması gereken alan: personel numarası." / "E-posta adresi geçerli değil." yazar.
   - Hesap betiği `baskan-hesaplari-ekle.sql` (depoya girmez): Bilgisayar/Elektrik/Makine Başkan hesapları; bölüm adıyla bulunursa başkan atanır (önceki başkan Öğretim Elemanı'na döner), yoksa Öğretim Elemanı olarak eklenir; e-posta kayıtlıysa hiçbir şey eklenmez.
   - Doğrulama: build, 290 birim testi, `tsc` temiz; yerel PostgreSQL + API ile başkan girişi → kullanıcı ekleme (öğretim elemanı + yardımcı) ve ekranlar Playwright ile.
55. **Geçici şifre yeniden görüntüleme, çıktıları tekrar dene, dönem satır seçimi, kapalı dönemler (09.12.2026):**
   - Geçici şifre: `User.TempPasswordProtected` (SchemaUpgrade; DataProtection, amaç "SinavDegerlendirme.TempPasswords.v1") yeni kullanıcıda ve onaylanan şifre sıfırlamada yazılır, kullanıcı şifresini değiştirince silinir. `GET api/admin/users/{id}/temp-password` (yalnızca yönetebildiği hesaplar; her görüntüleme denetime `TempPasswordViewed`). `AdminUserDto.HasTempPassword`; Öğretim Elemanları listesinde "Şifre bekliyor" etiketi tıklanınca `TempPasswordModal` açılır. SQL betikleriyle açılan hesaplarda saklı şifre yok (etiket tıklanmaz).
   - Dersleri Güncelle: "N dersin öğrenim çıktıları okunamadı" uyarısında **Tekrar dene**. `POST api/department/bologna-sync/retry-outcomes` (`RetryOutcomesRequest.Codes`) arka plan işi (kind `retry`): yalnızca bu derslerin ayrıntı sayfası okunur, çıktıları yenilenir (`BolognaCatalogService.RetryOutcomesAsync`; ders listesi ve diğer dersler değişmez, elle düzenlenenler atlanır). Sonuçta `Added` = çıktısı getirilen ders, `OutcomeFailures` = hâlâ okunamayanlar; bildirim "3 dersin öğrenim çıktıları getirildi".
   - Dekanlık > Dönemler: onay kutuları kaldırıldı; satıra tıklayınca seçilir (turuncu zemin + sol çizgi), üstte "Tümünü seç / Seçimi kaldır".
   - Bölüm yönetimi (bölüm başkanı): dekanlığın kapattığı/arşivlediği dönemler dönem seçicide, yıl listesinde ve ders listesinde görünmez (`TermOptionsAsync(hideClosed)`); dekanlığın bölüm raporları görünümü hepsini gösterir. Yıl listesi artık dönem kayıtlarından da gelir. **Hata:** "Seçilenleri aç" kaydı olmayan (varsayılan açık) dönemde "zaten açık" deyip kayıt oluşturmuyordu, bu yüzden yeni açılan dönem (ör. 2028-2029 Güz) bölüm yönetiminde hiç çıkmıyordu; artık kayıt açılır (`TermOpened`). Bölüm sayfaları sekmeye dönüldüğünde ve dekanlık dönem değiştirince tazelenir; seçili dönem kapatılırsa içinde bulunulan döneme dönülür.
   - Doğrulama: build, 290 birim testi, `tsc`, kabul 9/9 (yerel PostgreSQL + sahte Bologna, ayrıntı sayfası isteğe göre 503 döndüren); API ile: şifreyi yeniden görme, başka bölüm başkanına 403, şifre değişince 404; çıktı tekrar deneme (site hatalıyken 0 getirilir, düzelince 3/3); dönem kapatınca başkanın seçicisinden düşmesi, 2028-2029 Güz açılınca hem dönemde hem yılda görünmesi. Ekranlar Playwright ile.
   - Bilinen: bölüm raporu "Tüm yıllar" seçiliyken sunucu kapalı dönem derslerini rapora katmaya devam eder (yalnızca seçiciler süzülüyor).

### Ertelenenler (kullanıcı sonra bakacak)
- İOK Kağıt sayfasının içeriği.
- Açık uçlu sınav değişiklikleri.
- Gerçek sınav tarihi alanı (Excel'de şimdilik "Sonra eklenecek").
- Doküman No / Revizyon No değerleri (Excel'de "Sonra eklenecek").
- Bilinen kısıt: çok kitapçıklı sınavlarda Excel'deki soru istatistikleri ve soru–çıktı matrisi A kitapçığı numaralamasına göre (rapor sayfasındaki çıktı başarısı artık kitapçık bazında).
- Gemini API anahtarı kullanıcı tarafından `.env` dosyasına girilecek (gerçek Gemini ile henüz denenmedi; sahte sunucuyla denendi).

### Kullanıcıya önerilen, cevap bekleyenler
- **DC harfi** katsayı 1,5 → "Geçti" sayılıyor; okulda "koşullu geçer" ayrı gösterilmeli mi sorulmadı/cevaplanmadı.
- **Rapor sayfası yazdırması:** Puan dağılımı + Soru bazlı başarı grafikleri kağıtta alt alta; yan yana yapma önerildi (dönem sayfasındaki `usePrinting` yöntemiyle).
- **Excel "Sınavın değerlendirmesi" kutusu:** kullanıcının "çıktı tablosu 2x ise değerlendirme 1x" isteği **aynı yükseklik** olarak yorumlandı; yarı yükseklik kastedildiyse düzeltilecek.
- **Şık dağılımı kartı kırmızı kuralı** (yanlış şık doğrudan çok seçilirse) kullanıcı onayıyla aynen kaldı; %40 altı yalnızca yüzde yazısını kırmızı yapar.

---

## 3. Dosya yapısı

```
proje/
├─ backend/
│  ├─ SinavDegerlendirme.sln
│  ├─ Dockerfile
│  ├─ SinavDegerlendirme.Api/
│  │  ├─ Program.cs                 DI, JWT, rate limit, DB hazırlama (EnsureCreated → SchemaUpgrade → Seed)
│  │  ├─ appsettings.json
│  │  ├─ Assets/selcuk-logo.png     Excel başlığındaki logo
│  │  ├─ Domain/Entities.cs         User, Course, Exam, ExamResult, ExamProject, AnswerKey, Outcome, GradeRange…
│  │  ├─ Data/
│  │  │  ├─ AppDbContext.cs
│  │  │  ├─ SchemaUpgrade.cs        Eski veritabanlarını veri kaybı olmadan günceller
│  │  │  ├─ Seed.cs                 Varsayılan hesaplar, not şemaları, optik düzen
│  │  │  └─ Seed/bologna.csv        DersKodu;ÖÇKodu;Açıklama
│  │  ├─ Dtos/Dtos.cs
│  │  ├─ Logic/                     Saf hesaplama (birim testli)
│  │  │  ├─ OpticalParser.cs  StudentMatcher.cs  Scoring.cs  DocxQuestionParser.cs  QuestionMatcher.cs
│  │  │  ├─ GradeCalculator.cs  TermCalculator.cs  Statistics.cs  PasswordRules.cs
│  │  ├─ Services/
│  │  │  ├─ ExamService.cs          Sihirbaz adımları, projeler, yeniden hesaplama
│  │  │  ├─ ReportService.cs        Rapor verisi
│  │  │  ├─ ExcelReportService.cs   Analiz/Liste/İOK Kağıt Excel'i (EPPlus)
│  │  │  ├─ ExcelService.cs         Sınıf listesi / proje Excel okuma (ClosedXML)
│  │  │  ├─ TermService.cs          Dönem notları + Excel
│  │  │  ├─ CourseAccessService.cs  Ders/sınav yetki kontrolü
│  │  │  ├─ GeminiService.cs        Gemini istemcisi (tek istek, JSON şema, hata kodları)
│  │  │  ├─ AutoMatchService.cs     Word kitapçıkları → soru eşleştirme → ÖÇ eşleştirme
│  │  │  ├─ TokenService.cs  ApiException.cs
│  │  └─ Controllers/
│  │     ├─ AuthController.cs  CoursesController.cs  ExamsController.cs
│  │     ├─ ReportsController.cs  AdminController.cs
│  └─ SinavDegerlendirme.Tests/   LogicTests.cs + AutoMatchTests.cs (+ Roles/Sinav/Yz/Rapor/Rapor2/Kabul testleri; toplam 267)
├─ frontend/
│  ├─ Dockerfile  nginx.conf  vite.config.ts  tailwind.config.js
│  ├─ public/selcuk-logo.svg
│  └─ src/
│     ├─ main.tsx  App.tsx  index.css
│     ├─ api/client.ts  api/types.ts
│     ├─ auth/AuthContext.tsx
│     ├─ lib/labels.ts
│     ├─ components/  Layout · AuthShell · ui (Alert, StatTile, FileDrop, usePrinting…) · feedback (toast/onay) · CourseFormModal · OutcomesModal
│     └─ pages/
│        ├─ LoginPage · ChangePasswordPage · DashboardPage · CoursePage · ReportPage · TermPage
│        ├─ exam/  ExamWizardPage · Step1Upload … Step5Outcomes · AutoMatchModal · draft.ts
│        └─ admin/ AdminPage · UsersTab · GradingTab · OpticalTab · PasswordRequestsTab
├─ ornek-dosyalar/        vize/final/bütünleme optik .txt, sınıf listeleri, proje_notlari.xlsx
├─ Kaynak/selcuk-logo.svg  (proje_promt.txt yalnızca yerelde, depoda yok)
├─ docker-compose.yml  .env.example
├─ guncelle.bat          Docker Desktop'ı açar, derler, başlatır, localhost:8080'i açar
├─ durdur.bat
├─ sifre-sifirla.sql
├─ PLAN.md  README.md  DEVAM.md
└─ .github/workflows/ci.yml
```

---

## 4. Çalışma düzeni (yeni sohbet için)

- **Kullanıcının bilgisayarı:** `C:\Users\Emre\Desktop\proje` (Windows, Docker Desktop kurulu). Değişiklik görmek için `guncelle.bat`.
- **Site:** http://localhost:8080 · Mevcut veritabanındaki hesaplar aynen kalır. Yeni (boş) kurulumda `admin@selcuk.edu.tr` ve `ogretim@selcuk.edu.tr` için rastgele geçici şifreler API günlüğüne bir kez yazılır (`docker compose logs api`); kaybolursa `sifre-sifirla.sql`.
- **GitHub:** https://github.com/EmreToplu/MuhendislikTasarimi-233311076 (eski ad `m-hendisliktasarimi-233311076` yönlendirir).
- **Commit kuralı:** yazar ve gönderen **yalnızca Emre Toplu <topluemre@outlook.com>**. Claude ortak yazar / oturum satırı **eklenmeyecek**.
- **Her istekten sonra commit + push zorunlu** (kullanıcı talebi, 21.10.2026). Bilgisayardaki `proje` klasörü git deposu değil (`.git` yok): depo bulutta klonlanır (`main`), klasördeki değişen dosyalar md5 ile karşılaştırılıp üzerine kopyalanır, `dotnet test` + `tsc` çalıştırılır, Emre Toplu adına commit atılıp `main`'e push edilir. `Kaynak/proje_promt.txt` ve `.exe` dosyaları depoya girmez.
- **Tasarım tercihi:** sade, modern, profesyonel; beyaz ana renk, turuncu vurgu, abartısız. Grafik çubukları gök mavisi `#60a5fa`, düşük/kalan kırmızı `#dc2626`.
- **Büyük yeniden tasarımlarda** kullanıcı önce basit kutulu **3 taslak** görüp seçmek istiyor; seçimden sonra uygulanır. Renk gibi tercihlerde seçenek sunulması beğenildi.
- **Kabul testleri:** `python tests/kabul/kabul_testleri.py --base http://localhost:5000 --api-log <api günlüğü>` (boş veritabanı ister; README'de anlatıldı).
- **Doğrulama yöntemi (bu sohbette kullanılan):** bulutta `npm ci` + `npx tsc --noEmit`; `dotnet test`; arayüz ekranları sahte veriyle (api.get'i taklit eden küçük önizleme sayfası + Vite + Playwright/Chromium) ekran görüntüsü/PDF alınarak; Excel çıktısı yerel PostgreSQL'e örnek veri yükleyip `ExcelReportService` ile üretilip LibreOffice'le PDF'e çevrilerek. Kullanıcının bilgisayarında `npm install` çalıştırılmamalı (kullanıcı durdurdu).
- **Dosya düzenleme:** kullanıcının klasöründeki dosyalar doğrudan (cihaz kabuğu) düzenlenir; Windows dosyaları LF satır sonlu.
- **Kullanıcı beklentisi:** işleri kullanıcıyı uğraştırmadan yapmak; anlaşılmayan yer varsa önce sormak.
- **Yeni sohbette çalışma ortamı (her sohbet kendi bulut ortamında başlar, araçlar kurulu gelmez):**
  1. Depo: GitHub deposunu push izniyle ekle (`EmreToplu/MuhendislikTasarimi-233311076`, izin istenince kullanıcı onaylar) ve klonla. Klasördeki dosyalar git değil; değişiklik önce depoda yapılır, sonra klasöre kopyalanır.
  2. .NET 8 SDK: `curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/di.sh && bash /tmp/di.sh --channel 8.0 --install-dir /home/claude/dotnet`, sonra `export DOTNET_ROOT=/home/claude/dotnet PATH=/home/claude/dotnet:$PATH`.
  3. PostgreSQL 16 (kabul testi ve gerçek veritabanı denemeleri için): `sudo apt-get install -y postgresql` (yoksa), `sudo service postgresql start`, `postgres` kullanıcısının şifresi `postgres`.
  4. Arayüz: `frontend` içinde `npm ci`; ekran denemesi için `npx playwright install chromium`.
  5. Her işten önce/sonra: `dotnet build`, `dotnet test backend/SinavDegerlendirme.Tests`, `npx tsc --noEmit`, gerekirse `tests/kabul/kabul_testleri.py` (boş veritabanıyla, 9/9 beklenir). Hepsi geçmeden "bitti" denmez; çalıştırılamayan adım kullanıcıya açıkça söylenir.
  6. Commit yalnızca Emre Toplu adına (`git -c user.name="Emre Toplu" -c user.email="topluemre@outlook.com" commit`), sonra `main`'e push, sonra değişen dosyalar klasöre kopyalanır ve bu dosya güncellenir.
  7. Aynı anda iki sohbet aynı klasörde çalışıyorsa: işe başlamadan klasördeki dosyaları depodakiyle karşılaştır; diğer sohbetin değişikliklerini ezme.
- **DEVAM.md:** her işten sonra gerekiyorsa güncellenecek (hem klasördeki dosya hem Claude projesindeki `claude/DEVAM.md`).
