# Sınav Değerlendirme Sistemi — Proje Planı

> Selçuk Üniversitesi · Bitirme Projesi
> Amaç: Öğretim üyesinin sınav sonrası değerlendirme işini (optik okuma → puanlama → harf notu → rapor) tek bir web sisteminde, sade ve anlaşılır biçimde otomatikleştirmek.

---

## 1. Teknoloji Seçimi (ne, nerede, neden)

Listedeki teknolojilerin hepsi uygun ve birbirini tamamlıyor; gereksiz olan yok. Sadece eklenecek küçük kütüphaneler belirlendi.

| Katman | Seçim | Nerede kullanılacak | Neden |
|---|---|---|---|
| Sunucu | **ASP.NET Core 8 Web API (C#)** | Tüm iş kuralları: optik ayrıştırma, puanlama, eşleştirme, harf notu, rapor | Hızlı, LTS, tip güvenli |
| ORM | **Entity Framework Core 8** (Npgsql) | Veritabanı erişimi, migration'lar | Şema kodla yönetilir |
| Veritabanı | **PostgreSQL 16** | Tüm kalıcı veri; öğrenci cevapları `jsonb` | Ücretsiz, güçlü, JSON desteği |
| Kimlik | **JWT** (access token) + **BCrypt** şifre hash | Giriş, rol kontrolü | Durumsuz, SPA ile uyumlu |
| Excel | **ClosedXML** | Sınıf listesi / proje notu okuma, rapor Excel çıktısı | MIT lisanslı, EPPlus'tan farklı olarak ücretsiz |
| Arayüz | **React 18 + TypeScript + Vite** | Tüm ekranlar | Hızlı geliştirme, tip güvenliği |
| Stil | **Tailwind CSS** | Tüm tasarım | Sade, tutarlı, hızlı |
| Sunucu verisi | **TanStack Query** | API çağrıları, önbellek, yükleme durumları | Elle state yönetimini azaltır |
| Yönlendirme | **React Router** | Sayfa geçişleri, rol bazlı korumalı rotalar | Standart |
| Grafik | **Recharts** | Puan dağılımı, soru başarı oranları | React ile doğal, hafif |
| Dağıtım | **Docker Compose + Nginx** | `db` + `api` + `web` (Nginx statik dosya + `/api` proxy) | Tek komutla ayağa kalkar |
| CI | **GitHub Actions** | Her push'ta: backend build+test, frontend lint+build | Bozuk kodun birleşmesini engeller |
| Test | **xUnit** (backend) | Optik ayrıştırıcı, puanlama, harf notu, şifre üretimi | Kritik hesaplar test güvencesinde |

**Bilerek kullanılmayanlar (sadelik için):** Redis, mesaj kuyruğu, mikroservis, SignalR, Redux. Dosyalar diske değil, ayrıştırıldıktan sonra veritabanına yazılır (ham dosya da `bytea` olarak saklanır — geçmiş dönem kaydı için).

---

## 2. Roller ve Yetki

| Rol | Kendi dersi | Diğer dersler | Yönetim paneli |
|---|---|---|---|
| **Admin (Dekanlık Yönetimi)** | Yok | — | Tümü |
| **Admin + Öğretim Elemanı** | Var | Erişemez | Tümü |
| **Öğretim Elemanı** | Var | Erişemez | Yok |
| **Bölüm Başkanı** | Kendi bölümünün dersleri (salt-okuma) | Başka bölüm: erişemez | Yok; öğretim elemanı atar |
| **Yardımcı Öğretim Elemanı** | Yalnızca atandığı ders (ders bazında) | Erişemez | Yok |

**Ders erişim kuralı (her yerde aynı):** Öğretim üyesi bir derse yalnızca `CourseInstructor` tablosunda o dersin eğitmeni olarak kayıtlıysa erişir. Bu kontrol backend'de **tek bir yetki servisi** (`ICourseAccessService.EnsureCanAccess(courseId)`) ile yapılır ve sınav/not ile ilgili tüm endpoint'ler bunu çağırır. Frontend'deki gizleme sadece kolaylıktır; asıl güvenlik backend'dedir.

> Karar: Admin sadece yönetim panelini kullanır (4 sekmenin hepsi); kendi dersi ve ders panosu yoktur.

---

## 3. Kullanıcı Akışı

```
Giriş ──► (ilk giriş / sıfırlanmış şifre?) ──► Şifre Değiştir
  │
  ├─ Admin ───────────────► Yönetim Paneli
  └─ Öğretim Üyesi ───────► Ders Panosu (akademik yıl seç)
                               └─ Ders kartı ─► Vize | Final | Bütünleme | Dönem Değerlendirme
                                                  └─ Yeni sınav: Çoktan seçmeli / Açık uçlu
                                                       └─ 5 adımlı sihirbaz ─► Sınav Sonuç Raporu
```

---

## 4. Ekranlar ve Özellikler

Her sayfanın üst çubuğunda **Selçuk Üniversitesi logosu** (`Kaynak/selcuk-logo.svg` → `web/public/selcuk-logo.svg`) bulunur; giriş ekranında büyük boy kullanılır. Ayrıca favicon olarak da kullanılır.

### 4.1 Giriş
- E-posta + şifre.
- `MustChangePassword = true` olan kullanıcı (yeni oluşturulan ya da şifresi sıfırlanan) başka hiçbir sayfaya geçemez; önce şifresini değiştirir.
- "Şifremi unuttum" → e-posta girilir → `PasswordResetRequest` (Bekliyor) oluşur.
- Rol bazlı yönlendirme: Admin → `/admin`, diğerleri → `/panel`.

### 4.2 Ders Panosu
- Akademik yıl seçici (örn. 2026-2027 Güz/Bahar). Geçmiş dönemler seçilerek eski sınavlar görüntülenir.
- Dersler kart olarak listelenir (kod, ad, girilen sınav rozetleri).
- **"Yeni Ders Ekle"**: ders kodu + ad → ders oluşur, ekleyen kişi otomatik eğitmen olur.

### 4.3 Ders Yönetimi
- 4 kart: **Vize, Final, Bütünleme, Dönem Değerlendirme**.
- Sınav kartı menüsü: *Yeni sınav girişi · Sınavı düzenle · Analiz*.
- **Dönem Değerlendirme** kilitli kalır; açılma koşulu: *Vize + Final* veya *Vize + Bütünleme* tamamlanmış olmalı.

### 4.4 Sınav Girişi — Yöntem Seçimi
- **Çoktan seçmeli:** optik dosya + cevap anahtarı ile otomatik puanlama.
- **Açık uçlu:** soru sayısı ve her sorunun puanı tanımlanır, puanlar elle girilir.

### 4.5 Sınav Girişi — 5 Adımlı Sihirbaz
Üstte adım göstergesi. Bir adım tamamlanmadan sonrakine geçilemez (backend de `Exam.CompletedStep` alanıyla bunu doğrular). Yarıda bırakılan sınav kaldığı adımdan devam eder.

| # | Adım | Çoktan seçmeli | Açık uçlu |
|---|---|---|---|
| 1 | **Dosya Yükleme** | Optik `.txt` + Sınıf listesi `.xlsx` (ikisi de zorunlu) | Sadece sınıf listesi `.xlsx` |
| 2 | **Cevap Anahtarı** | Toplam puan, kitapçık sayısı, her kitapçık için doğru şıklar; "Optikten Seç"; iptal soruda çoklu doğru şık | Soru sayısı + soru başına puan |
| 3 | **Veri Eşleştirme** | Sınıf listesi ↔ optik kaydı | Atlanır (liste zaten tek kaynak) — "Tüm öğrenciler hazır" |
| 4 | **Not Düzenleme** | Otomatik ham puan + elle düzeltme, bonus, proje notu | Soru-soru puan tablosu + bonus, proje notu |
| 5 | **Öğrenme Çıktıları** | Çıktı tanımla / Bologna'dan getir, soru×çıktı matrisi | Aynı |

**Adım 1 — Dosya Yükleme (detay)**
- Dosyalar seçilip "İleri" tıklanınca backend ayrıştırır, sonucu özet olarak gösterir (örn. "142 optik kaydı, 140 öğrenci okundu").
- **Kodlama kontrolü:** önce UTF-8 (BOM'lu/BOM'suz) denenir; geçersiz byte varsa **Windows-1254 (Türkçe)** ile okunur. Sonuç yine de bozuk görünüyorsa (`�` karakteri) kullanıcı uyarılır. (.NET'te `CodePagesEncodingProvider` kaydedilecek.)
- **Optik satırı ayrıştırma:** sütun konumları **Optik Form Ayarları**'ndan okunur, kodda sabit değer yoktur.
  - Varsayılan ayar (örnek satırla doğrulandı, 1 tabanlı):
    - Öğrenci No: 1–9 → `211100011`
    - Sınav Türü: 10 → `F`
    - Ad Soyad: 11–40 → `EMRE TOPLU`
    - Kitapçık: 41 → `A`
    - Cevaplar: 42 → satır sonu → `ABCDAABBBACBEDABCEDDAEBCDDAACB` (30 soru)
  - **Soru sayısı sabit değildir:** cevap bölümü satır sonuna kadar okunur. Sınavın soru sayısı = cevap anahtarı uzunluğu. Kısa satır → eksik sorular "boş" sayılır; boşluk karakteri → "boş"; A–H dışı karakter → "geçersiz/çift işaret" (en fazla 8 şık; şık sayısı optikteki en büyük şıkka göre algılanır).
  - **Cevap anahtarı satırları** öğrenci sayılmaz. Tanıma kuralı: öğrenci no alanı `XXXXXXXXX` **veya** isim alanı `CEVAPANAHTARI` ile başlıyor. Kitapçık harfi 41. sütundan okunur. Örnek:
    `XXXXXXXXXFCEVAPANAHTARIA                A...` → A kitapçığı anahtarı
    `XXXXXXXXXFCEVAPANAHTARIB                B...` → B kitapçığı anahtarı
    (Belirteç metni optik form ayarlarından değiştirilebilir.)
- **Sınıf listesi (.xlsx):** 1. sütun Öğrenci No, 2. sütun Ad Soyad. Başlık satırı varsa (ilk hücre sayı değilse) otomatik atlanır; boş satırlar yok sayılır.
- **Sınav türü kontrolü (uyarı, engel değil):** optikteki 10. sütun (V = Vize, F = Final, B = Bütünleme; harfler ayarlardan değiştirilebilir) seçilen sınavla uyuşmazsa sarı uyarı çıkar. Örnek:
  > ⚠ **Vize** sınavını seçtiniz ancak optik dosyada 10. sütunda **F** yazıyor. Bu dosya **Final** sınavının çıktısı gibi görünüyor. Dosyayı kontrol edin; doğruysa devam edebilirsiniz.

**Adım 2 — Cevap Anahtarı (detay)**
- Toplam puan (varsayılan 100) ve kitapçık sayısı (1–4: A, B, C, D) girilir.
- Her kitapçık için soru sayısı kadar şık seçici satırı.
- **"Optikten Seç":** optik dosyadaki `CEVAPANAHTARI` satırları okunur; her kitapçığın anahtar alanları **doldurulmuş olarak** gelir, kullanıcı yine düzenleyebilir. Kitapçık sayısı ve soru sayısı da bu satırlardan önerilir.
- **İptal soru:** bir soruya birden fazla doğru şık işaretlenebilir; "Herkese doğru say" seçeneği de olur.
- Soru başı puan = Toplam puan / soru sayısı (eşit dağılım). Yanlış doğruyu götürmez.

**Adım 3 — Veri Eşleştirme (detay)**
Eşleştirme sırası:
1. **Birebir** öğrenci no eşleşmesi.
2. **Toleranslı eşleşme:** aynı uzunlukta ve **tek hane farklı** numara (Hamming mesafesi = 1) veya baştaki/sondaki fazladan bir hane; ve aday tekil ise öneri olarak gelir. İsim benzerliği de destekleyici kanıt olarak gösterilir.
3. Eşleşmeyenler tabloda listelenir; açılır listeden elle eşleştirilir veya "Sınava girmedi" işaretlenir.
- Sorun yoksa sadece **"✓ Tüm öğrenciler eşleşti (140/140)"** yazılır.
- Sınıf listesinde olup optikte olmayanlar → "Girmedi" (G) olarak not tablosuna geçer.

**Adım 4 — Not Düzenleme (detay)**
- Ham puan otomatik hesaplanır (kitapçığa göre doğru anahtar kullanılarak).
- Tablo sütunları: No · Ad Soyad · Kitapçık · Doğru/Yanlış/Boş · Ham Puan · Düzeltme · Bonus · Proje · **Nihai Not**.
- Düzeltme: ham puan elle değiştirilebilir; değiştirilen hücre renklenir ve gerekçe notu girilebilir.
- **Bonus:** "Tüm öğrencilere" veya **"Seçili öğrencilere"** (onay kutularıyla) eklenir.
- **Proje notu ekle** butonu → açılan pencerede:
  - Excel seçilir: **1. sütun Öğrenci No, 2. sütun Ad Soyad, 3. sütun Proje Notu** (100 üzerinden). Numarayla eşleştirilir; eşleşmeyenler listelenir.
  - **Etki (puan):** örn. `30`.
  - **Yöntem:**
    - *Sınav puanının üzerine ekle* → `Nihai = Sınav + Proje × 30/100` (proje 100 üzerinden → 30 üzerine çevrilip eklenir)
    - *Sınav puanına dahil et* → `Nihai = Sınav × 70/100 + Proje × 30/100` (proje sınavın 30 puanlık kısmını kapsar)
- Nihai not = yukarıdaki sonuç + bonus; 0–100 aralığına sınırlanır, 2 haneye yuvarlanır.

**Adım 5 — Öğrenme Çıktıları (detay)**
- Ders kodu Bologna listesinde varsa çıktılar oradan getirilir; yoksa elle eklenir (ÖÇ1, ÖÇ2…). Ders bazında kaydedilir, sonraki sınavlarda hazır gelir.
- Basit matris: satırlar sorular, sütunlar çıktılar, hücreler onay kutusu.
- **"Kaydet ve Analizi Gör"** → sınav `Tamamlandı` olur, rapor açılır.

### 4.6 Sınav Sonuç Raporu
- Özet kutuları: **Ortalama · Medyan · Standart Sapma · En Düşük · En Yüksek** (+ katılan/girmeyen sayısı).
- **Puan dağılımı** grafiği (0–9, 10–19 … 90–100 aralıkları).
- **Soru analizi:** her sorunun doğru cevaplanma oranı (çubuk grafik, en düşükler kırmızı vurgulu).
- **Çeldirici analizi:** her soru için A/B/C/D/E/Boş dağılımı tablosu — yanlış şıklarda hangi seçeneğe yönelindiği görülür.
- **Öğrenme çıktısı başarı oranı:** her çıktıya bağlı soruların ortalama başarısı (AMÜDEK için).
- **Öğrenci detay:** öğrenci seçilir → soru-soru verdiği cevap / doğru cevap / sonuç.
- **Yazdır** (tarayıcı yazdırma + `@media print` sade düzen) ve **Excel indir**.

### 4.7 Dönem Değerlendirme
- Formül: `Dönem Puanı = Vize × w_vize + FinalYerine × w_final`
  - **Varsayılan kural: Bütünleme esas alınır** → bütünlemeye giren öğrencide bütünleme notu (düşük olsa bile) finalin yerine geçer.
  - Alternatif kural (yönetim panelinden seçilebilir): *Yüksek olan alınır* → `max(Final, Bütünleme)`.
- Puan tam sayıya yuvarlanır ve seçili notlandırma şemasına göre **harf notuna** çevrilir.
- **Excel çıktısı sütunları:** `Öğrenci No | Ad Soyad | Vize (Puan) | Final (Puan) | Bütünleme (Puan) | Final (Harf)`
  - "Bütünleme (Puan)" sütunu bütünleme sınavı girilmişse eklenir (girmeyen öğrencide boş kalır).
  - "Final (Harf)" sütunu yalnızca final (veya bütünleme) notu girildikten sonra hesaplanır; öncesinde boş kalır.
- Harf notu sütununun başlığında/hücrede fare ile üzerine gelince açıklama (tooltip) görünür: örn. *BA = 80–87 Çok İyi*.

### 4.8 Yönetim Paneli (4 sekme)

**1) Şifre Sıfırlama Talepleri**
- Sekmeler: **Bekleyen · Onaylanan · Reddedilen**.
- Onaylanınca 12 karakterlik rastgele geçici şifre üretilir; yönetici yalnızca bir kez görür (eski `ali12345*` kuralı kaldırıldı).
- Kullanıcının `MustChangePassword = true` olur; ilk girişte yeni şifre belirler.

**2) Kullanıcı İşlemleri** (sadece 4 işlem)
- Yeni kullanıcı ekle (ad, e-posta, personel no, rol). İlk şifre rastgele üretilir; ilk kurulumda admin şifresi API günlüğüne bir kez yazılır.
- Kullanıcı düzenle (bilgiler + derslere eğitmen atama).
- Kullanıcı sil (sınav verisi varsa pasifleştirilir — geçmiş dönem kayıtları bozulmasın diye).
- Yetkilendirme: Öğretim Üyesi ⇄ Admin + Öğretim Üyesi.

**3) Notlandırma Yönetmeliği**
- **Ağırlıklar:** Vize %40, Final %60 (varsayılan). Toplam ≠ 100 ise kaydet butonu pasif + uyarı.
- **Bütünleme ağırlığı:** pasif (salt okunur) alan; her zaman Final ağırlığını gösterir.
- **Bütünleme kuralı:** ayar olarak seçilir — *Bütünleme esas alınır* (varsayılan) veya *Yüksek olan alınır*.
- **Not şemaları:** listeden şema seçilir; yeni şema eklenebilir, aralıklar düzenlenebilir. Doğrulama: aralıklar 0–100'ü **boşluksuz ve çakışmasız** kapsamalıdır.

Hazır gelecek şemalar (her ikisi de düzenlenebilir başlangıç şablonudur):

*Şema 1 — Selçuk Varsayılan (7 harf) — seçili*

| Harf | Aralık | Açıklama | Katsayı |
|---|---|---|---|
| AA | 88–100 | Mükemmel | 4.00 |
| BA | 80–87 | Çok İyi | 3.50 |
| BB | 73–79 | İyi | 3.00 |
| CB | 66–72 | Orta | 2.50 |
| CC | 60–65 | Yeterli | 2.00 |
| DC | 50–59 | Şartlı Geçer | 1.50 |
| FF | 0–49 | Derste Başarısız | 0.00 |

*Şema 2 — Yaygın 9'lu Mutlak Sistem (DD ve FD dahil)*

| Harf | Aralık | Açıklama | Katsayı |
|---|---|---|---|
| AA | 90–100 | Mükemmel | 4.00 |
| BA | 85–89 | Pekiyi | 3.50 |
| BB | 80–84 | İyi | 3.00 |
| CB | 75–79 | Orta-İyi | 2.50 |
| CC | 70–74 | Orta | 2.00 |
| DC | 65–69 | Geçer | 1.50 |
| DD | 60–64 | Şartlı Geçer | 1.00 |
| FD | 50–59 | Başarısız | 0.50 |
| FF | 0–49 | Başarısız | 0.00 |

> Katsayılar YÖK'ün 4'lük sistemindeki standart değerlerdir. Aralıklar üniversiteden üniversiteye değiştiği için Şema 2 bir başlangıç şablonudur; kurum yönetmeliğine göre panelden güncellenir.

**4) Optik Form Ayarları**
- Alanlar için başlangıç–bitiş sütunu: Öğrenci No, Sınav Türü, Ad Soyad, Kitapçık Türü, Cevaplar (başlangıç; bitiş her zaman satır sonu).
- Cevap anahtarı belirteci (varsayılan `CEVAPANAHTARI`) ve sınav türü harfleri (V / F / B).
- **Canlı önizleme:** örnek bir satır yapıştırılır, her alan renkli vurgulanarak nasıl okunacağı gösterilir. Böylece yanlış ayar kaydedilmeden fark edilir.
- Birden fazla profil saklanabilir, biri "aktif" seçilir.

---

## 5. Veri Modeli (özet)

```
User(Id, FullName, Email, StaffNo, PasswordHash, Role[Admin|AdminInstructor|Instructor], MustChangePassword, IsActive)
PasswordResetRequest(Id, UserId, Status[Pending|Approved|Rejected], CreatedAt, ResolvedAt)

Course(Id, Code, Name, AcademicYear "2026-2027", Semester[Güz|Bahar])
CourseInstructor(CourseId, UserId)                       -- erişim kuralının kaynağı

Exam(Id, CourseId, Type[Vize|Final|Bütünleme], Method[ÇoktanSeçmeli|AçıkUçlu], CompletedStep 0..5,
     TotalPoints, QuestionCount, BookletCount, QuestionPoints[], ProjectMode[Yok|ÜzerineEkle|DahilEt], ProjectWeight,
     OpticalFileName, OpticalFile bytea, ClassListFileName, ExamTypeWarning)
AnswerKey(Id, ExamId, Booklet 'A', Answers text[])      -- "A" | "AC" (iptal: çoklu doğru) | "*" (herkese doğru)
OpticalRecord(Id, ExamId, LineNo, StudentNoRaw, NameRaw, ExamTypeCode, Booklet, Answers)
ExamResult(Id, ExamId, StudentNo, FullName, OpticalRecordId?, MatchType[Yok|Birebir|Toleranslı|Elle], Absent,
           Correct, Wrong, Blank, RawScore, ManualScore?, ManualNote, Bonus, ProjectScore?, FinalScore, QuestionScores[])

LearningOutcome(Id, CourseCode, Code "ÖÇ1", Description)   -- ders koduna bağlı: sonraki yıllarda hazır gelir
QuestionOutcome(ExamId, QuestionNo, LearningOutcomeId)
BolognaOutcome(Id, CourseCode, Code, Description)         -- Bologna listesi (seed dosyasından yüklenir)

GradingScheme(Id, Name, IsActive) ; GradeRange(Id, SchemeId, Letter, Min, Max, Description, Coefficient)
SystemSettings(MidtermWeight 40, FinalWeight 60, MakeupRule[BütünlemeEsas|YüksekOlan])
OpticalLayout(Id, Name, IsActive, StudentNoStart/End, ExamTypePos, NameStart/End, BookletPos, AnswersStart,
              AnswerKeyMarker "CEVAPANAHTARI", MidtermCode "V", FinalCode "F", MakeupCode "B")
```

- Öğrenciler sınav bazında (sınıf listesinden) tutulur; dönem değerlendirmesinde sınavlar **öğrenci numarası** ile birleştirilir.
- Geçmiş dönem bulguları: sınavlar silinmez; ders panosundaki akademik yıl seçiciyle her zaman açılabilir.
- Veritabanı şeması ilk açılışta otomatik oluşturulur (`EnsureCreated`) ve varsayılan veriler (admin, şemalar, optik ayar) eklenir.

---

## 6. API (ana uçlar)

```
POST /api/auth/login · /api/auth/change-password · /api/auth/forgot-password · GET /api/auth/me
GET  /api/courses?year=&all= · POST /api/courses · GET /api/courses/{id}
POST /api/courses/{id}/exams                                  (tür + yöntem; aynı tür varsa yeniden başlatır)
GET  /api/exams/{id}
POST /api/exams/{id}/upload            (1) multipart: optik + sınıf listesi
GET/PUT /api/exams/{id}/answer-key     (2)
GET/PUT /api/exams/{id}/matching       (3)
GET/PUT /api/exams/{id}/grades         (4) · POST /api/exams/{id}/project-scores (xlsx + yöntem + etki)
GET/PUT /api/exams/{id}/outcomes       (5) · POST/DELETE /api/courses/{id}/outcomes · POST /api/courses/{id}/outcomes/bologna
GET  /api/exams/{id}/report · /api/exams/{id}/report.xlsx
GET  /api/courses/{id}/term · /api/courses/{id}/term.xlsx
/api/admin/password-requests · /api/admin/users · /api/admin/courses · /api/admin/grading · /api/admin/optical-layouts
```

---

## 7. Klasör Yapısı

```
proje/
├─ Kaynak/                          (verilen dosyalar: logo, şartname)
├─ backend/
│  ├─ SinavDegerlendirme.sln
│  ├─ SinavDegerlendirme.Api/
│  │  ├─ Domain/          Entity'ler ve enum'lar
│  │  ├─ Data/            AppDbContext, Seed
│  │  ├─ Logic/           Saf hesaplama: OpticalParser, StudentMatcher, Scoring, GradeCalculator, TermCalculator, Statistics, PasswordRules
│  │  ├─ Services/        Excel okuma/yazma, Token, Ders erişim kontrolü
│  │  ├─ Controllers/     Auth, Courses, Exams, Reports, Admin
│  │  └─ Program.cs
│  └─ SinavDegerlendirme.Tests/     xUnit (Logic klasörünün testleri)
├─ frontend/
│  ├─ public/selcuk-logo.svg
│  └─ src/  api/ auth/ components/ pages/ (exam/, admin/) lib/
├─ ornek-dosyalar/                  Deneme için örnek optik .txt ve sınıf listesi .xlsx
├─ docker-compose.yml
├─ frontend/nginx.conf             (Nginx: statik dosyalar + /api yönlendirmesi)
├─ .github/workflows/ci.yml
└─ README.md
```

Sadelik için backend tek proje + test projesi olarak tutuldu. Hesaplama mantığı `Logic/` klasöründe veritabanından bağımsızdır; bu yüzden kolayca test edilir.

---

## 8. Geliştirme Aşamaları

| Aşama | İçerik | Çıktı |
|---|---|---|
| **0. Altyapı** | Solution + Vite projesi, Docker Compose (Postgres), EF migration, CI iskeleti, Tailwind tema, logo'lu ana düzen | `docker compose up` ile boş uygulama açılır |
| **1. Kimlik & Roller** | Giriş, JWT, zorunlu şifre değişimi, şifremi unuttum talebi, rol bazlı yönlendirme, seed admin | Rollerle giriş çalışır |
| **2. Yönetim Paneli** | 4 sekme: şifre talepleri, kullanıcılar, notlandırma (şemalar + ağırlık doğrulama), optik form (canlı önizleme) | Admin sistemi yönetebilir |
| **3. Ders Panosu** | Dönem seçici, ders kartları, yeni ders, ders yönetimi 4 kart, erişim kontrolü servisi | Öğretim üyesi derslerini görür |
| **4. Sihirbaz (Çoktan seçmeli)** | Adım 1–5: ayrıştırma + kodlama, cevap anahtarı + optikten seç, eşleştirme, not düzenleme, öğrenme çıktıları | Uçtan uca sınav girişi |
| **5. Rapor** | İstatistikler, grafikler, soru/çeldirici analizi, öğrenci detay, yazdır, Excel | Sınav sonuç raporu |
| **6. Açık uçlu yol** | Sihirbazın açık uçlu varyantı | İki yöntem de çalışır |
| **7. Dönem Değerlendirme** | Kilit koşulu, bütünleme kuralı, harf notu + tooltip, istenen Excel çıktısı | Dönem sonu notları |
| **8. Cila & Test** | Birim testleri, örnek verilerle uçtan uca deneme, hata mesajları, responsive kontrol, README | Teslime hazır sürüm |

---

## 9. Sınırlar (kapsam dışı / varsayımlar)

- **Bologna entegrasyonu:** Üniversitenin Bologna sistemine canlı bağlantı varsayılmıyor. Ders öğrenme çıktıları `backend/.../Data/Seed/bologna.csv` dosyasından (`DersKodu;ÖÇKodu;Açıklama`) yerel tabloya yüklenir; "Bologna'dan getir" bu tablodan okur. Dosya güncellenerek yeni dersler eklenebilir.
- **AMÜDEK belgeleri:** İlk sürümde rapor ekranı + Excel çıktısı (öğrenme çıktısı başarı oranları dahil). Belirli bir resmi şablon (Word/PDF) verilirse ayrıca eklenir.
- **E-posta gönderimi yok:** Şifre sıfırlama tamamen admin onayı ile; kullanıcıya mail atılmaz (kural belli olduğu için gerek yok).
- **Bağıl değerlendirme yok:** Harf notu yalnızca mutlak aralıklarla hesaplanır.
- **Puanlama:** Yanlış doğruyu götürmez; sorular eşit puanlı (çoktan seçmeli).
- **Optik dosya:** Sabit genişlikli düz metin (.txt); her satır bir öğrenci. Diğer formatlar (CSV, .dat) kapsam dışı.
- **Tek kurum:** Çoklu üniversite/fakülte yapısı yok.
- **Dil:** Arayüz yalnızca Türkçe.
- **Güvenlik:** Şifre kuralı tahmin edilebilir olduğu için (artık kullanılmıyor), sıfırlama sonrası şifre değişimi **zorunlu** tutulur; giriş denemelerine basit hız sınırı konur.

---

## 10. Netleşen Kararlar

| Konu | Karar |
|---|---|
| Admin yetkisi | Admin sadece yönetim panelini (4 sekme) kullanır; dersi yoktur. |
| Optikten Seç | `XXXXXXXXXFCEVAPANAHTARIA ... A...` biçimindeki satırlar cevap anahtarıdır; kitapçık harfi 41. sütunda. |
| Proje notu | "Proje notu ekle" → Excel (No, Ad Soyad, Proje Notu) + etki puanı (örn. 30) + yöntem: *üzerine ekle* veya *sınava dahil et*. |
| Bütünleme | Varsayılan: bütünleme esas alınır. Yönetim panelinden "yüksek olan" kuralına çevrilebilir. |
| Dönem Excel'i | Bütünleme girilmişse ayrı **Bütünleme (Puan)** sütunu eklenir. |
| Sınav türü uyuşmazlığı | Engel değil, açıklayıcı uyarı: "Vize sınavını seçtiniz ancak optikte 10. sütunda F yazıyor; bu Final sınavının çıktısı gibi görünüyor." |
