# Sınav Değerlendirme Sistemi — Devir Notu

Selçuk Üniversitesi bitirme projesi. Öğretim üyelerinin sınav sonrası değerlendirme işini otomatikleştiren web platformu.
Bu not yeni sohbete geçiş için hazırlandı (21.10.2026). Ayrıntılı tasarım: `PLAN.md`, kurulum: `README.md`.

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

**Roller:** Admin (yalnızca yönetim paneli) · AdminInstructor (tüm dersler + panel) · Instructor (kendi dersleri).
**Kimlik:** JWT (`nameid`, `role`, `mcp` = şifre değiştirmeli). `MustChangePasswordMiddleware`, girişte hız sınırı (20/dk).
**Şifre kuralı:** e-posta @ öncesi + personel no + `*` (ilk şifre ve sıfırlama).

### Temel akış
Giriş → Ders panosu → Ders (Vize / Final / Bütünleme / Dönem Değerlendirme) → 5 adımlı sihirbaz → Sonuç raporu (+ Excel) → Dönem harf notları.

**Sihirbaz adımları:** 1) Dosya Yükleme (optik .txt + sınıf listesi .xlsx, sürükle-bırak) · 2) Cevap Anahtarı (kitapçık sekmeleri, "Optikten Seç") · 3) Veri Eşleştirme (bulanık eşleşme açıklamalı) · 4) Not Düzenleme (bonus, çoklu proje, sıralama, özet istatistik) · 5) Öğrenme Çıktıları (Bologna'dan getir).

### Hesaplama kuralları
- **Optik satır:** 1–9 öğrenci no, 10 sınav türü (V/F/B), 11–40 ad soyad, 41 kitapçık, 42→ satır sonu cevaplar (soru sayısı serbest; yönetim panelinden ayarlanır). UTF-8, olmazsa Windows-1254.
- **Cevap anahtarı satırı:** `XXXXXXXXXFCEVAPANAHTARIA …`
- **Ham puan:** doğru × (toplam/soru sayısı); yanlış doğruyu götürmez.
- **Nihai puan:** `Sınav×(100−Σdahil etkiler)/100 + Σ Proje×etki/100 + ortak bonus + kişisel bonus` → 0–100 arası, 2 hane.
- **Projeler:** birden fazla; her biri "üzerine ekle" ya da "dahil et" + etki. Devre dışı olanlar sınav tamamlanınca silinir.
- **Bonus:** ortak + kişisel üst üste eklenir.
- **Sınava girmeyen:** Ham/Nihai puanda "G", dönem hesabında 0.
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
4. **Excel raporu (EPPlus)** — 3 sayfa: **Analiz** (başlık bloğu + logo, ders/sınav bilgileri, not aralıkları, öğrenim çıktıları, soru–çıktı matrisi, puan/ortalama/zorluk, 2 grafik, imza), **Liste** (puana göre sıralı, zebra), **İOK Kağıt** (yer tutucu). Yatay A4, başlık her sayfada tekrar eder.
5. **Öğrenci bazında inceleme (rapor sayfası):**
   - Yatay kutu görünümü (satır başına 10 soru), en fazla 5 öğrenci.
   - Seçili öğrencilerin **hepsinin** aynı şıkkı işaretlediği sorular mor çerçeve + "=" ile işaretlenir (kitapçıktan bağımsız).
   - Altta özet: "20 sorunun 13'ünde seçili iki öğrenci aynı cevabı vermiş (bunların 1 tanesi aynı yanlış cevap)".
   - Her öğrenci için "13 Doğru · 6 Yanlış · 1 Boş" sayıları.
6. **Git geçmişi** tamamen Emre Toplu (topluemre@outlook.com) adına yeniden yazıldı; Claude ortak yazar satırları kaldırıldı.

### Ertelenenler (kullanıcı sonra bakacak)
- Excel'deki "Sınavın değerlendirmesi" kutusu için yapay zekâ analizi.
- İOK Kağıt sayfasının içeriği.
- Açık uçlu sınav değişiklikleri.
- Gerçek sınav tarihi alanı (şimdilik `XX-XX-XXXX`).
- Bilinen kısıt: çok kitapçıklı sınavlarda soru istatistikleri A kitapçığı numaralamasına göre.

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
│  │  │  ├─ OpticalParser.cs  StudentMatcher.cs  Scoring.cs
│  │  │  ├─ GradeCalculator.cs  TermCalculator.cs  Statistics.cs  PasswordRules.cs
│  │  ├─ Services/
│  │  │  ├─ ExamService.cs          Sihirbaz adımları, projeler, yeniden hesaplama
│  │  │  ├─ ReportService.cs        Rapor verisi
│  │  │  ├─ ExcelReportService.cs   Analiz/Liste/İOK Kağıt Excel'i (EPPlus)
│  │  │  ├─ ExcelService.cs         Sınıf listesi / proje Excel okuma (ClosedXML)
│  │  │  ├─ TermService.cs          Dönem notları + Excel
│  │  │  ├─ CourseAccessService.cs  Ders/sınav yetki kontrolü
│  │  │  ├─ TokenService.cs  ApiException.cs
│  │  └─ Controllers/
│  │     ├─ AuthController.cs  CoursesController.cs  ExamsController.cs
│  │     ├─ ReportsController.cs  AdminController.cs
│  └─ SinavDegerlendirme.Tests/LogicTests.cs   33 xUnit testi
├─ frontend/
│  ├─ Dockerfile  nginx.conf  vite.config.ts  tailwind.config.js
│  ├─ public/selcuk-logo.svg
│  └─ src/
│     ├─ main.tsx  App.tsx  index.css
│     ├─ api/client.ts  api/types.ts
│     ├─ auth/AuthContext.tsx
│     ├─ lib/labels.ts
│     ├─ components/  Layout · AuthShell · ui (Alert, StatTile, FileDrop…) · feedback (toast/onay) · CourseFormModal
│     └─ pages/
│        ├─ LoginPage · ChangePasswordPage · DashboardPage · CoursePage · ReportPage · TermPage
│        ├─ exam/  ExamWizardPage · Step1Upload … Step5Outcomes · draft.ts
│        └─ admin/ AdminPage · UsersTab · GradingTab · OpticalTab · PasswordRequestsTab
├─ ornek-dosyalar/        vize/final/bütünleme optik .txt, sınıf listeleri, proje_notlari.xlsx
├─ Kaynak/selcuk-logo.svg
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
- **Site:** http://localhost:8080 · Varsayılan hesaplar: `admin@selcuk.edu.tr` / `admin00001*`, `ogretim@selcuk.edu.tr` / `ogretim12345*` (ilk girişte şifre değiştirilir).
- **GitHub:** https://github.com/EmreToplu/MuhendislikTasarimi-233311076 (eski ad `m-hendisliktasarimi-233311076` yönlendirir).
- **Commit kuralı:** yazar ve gönderen **yalnızca Emre Toplu <topluemre@outlook.com>**. Claude ortak yazar / oturum satırı **eklenmeyecek**.
- **Tasarım tercihi:** sade, modern, profesyonel; beyaz ana renk, turuncu vurgu, abartısız.
- **Kullanıcı beklentisi:** işleri kullanıcıyı uğraştırmadan yapmak; anlaşılmayan yer varsa önce sormak.
