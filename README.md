# Sınav Değerlendirme Sistemi

Selçuk Üniversitesi · Bitirme Projesi

Öğretim üyelerinin sınav sonrası değerlendirme işini tek bir web sisteminde yapmasını sağlar. Akış şöyledir: optik okuyucu dosyası → cevap anahtarı → öğrenci eşleştirme → not düzenleme → öğrenme çıktıları → sonuç raporu → dönem sonu harf notu.

| Katman | Teknoloji |
|---|---|
| Sunucu | ASP.NET Core 8 (C#), Entity Framework Core, PostgreSQL, JWT, ClosedXML (Excel) |
| Arayüz | React 18 + TypeScript, Vite, Tailwind CSS, TanStack Query, Recharts |
| Dağıtım | Docker Compose + Nginx, GitHub Actions (CI) |

Ayrıntılı tasarım için `PLAN.md` dosyasına bakın.

---

## 1. Hızlı başlangıç (Docker ile — önerilen)

Bilgisayarınızda yalnızca **Docker Desktop** kurulu olmalıdır.

**En kolayı:** proje klasöründeki **`guncelle.bat`** dosyasına çift tıklayın. Docker Desktop kapalıysa açar, güncel kodu derler, sistemi arka planda başlatır ve tarayıcıda siteyi açar. Kod her güncellendiğinde aynı dosyayı çalıştırmanız yeterlidir; veriler silinmez. Durdurmak için `durdur.bat`.

Elle çalıştırmak isterseniz:

```bash
cd proje
docker compose up --build
```

Ardından tarayıcıda **http://localhost:8080** adresini açın.

Veritabanı ilk açılışta otomatik oluşturulur ve varsayılan veriler eklenir.

> Gerçek kullanıma geçmeden önce `.env.example` dosyasını `.env` adıyla kopyalayın ve `DB_PASSWORD` ile `JWT_KEY` değerlerini değiştirin.

---

## 2. Geliştirme ortamında çalıştırma (Docker olmadan, Windows)

Gerekenler:
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 20+](https://nodejs.org)
- [PostgreSQL 16](https://www.postgresql.org/download/windows/). Kurulumda `postgres` kullanıcısının şifresini `postgres` yapın ya da `backend/SinavDegerlendirme.Api/appsettings.json` içindeki bağlantı cümlesini kendi şifrenize göre düzenleyin.

İki ayrı terminal açın.

**Terminal 1 — Sunucu (API):**
```bash
cd proje/backend/SinavDegerlendirme.Api
dotnet run
```
API `http://localhost:5000` adresinde çalışır. API belgeleri `http://localhost:5000/swagger` adresindedir.

**Terminal 2 — Arayüz:**
```bash
cd proje/frontend
npm install
npm run dev
```
Tarayıcıda **http://localhost:5173** adresini açın. `/api` istekleri otomatik olarak 5000 portuna yönlendirilir.

---

## 3. Varsayılan hesaplar

İlk kurulumda (veritabanında hiç kullanıcı yokken) iki hesap oluşturulur: `admin@selcuk.edu.tr` (Dekanlık Yönetimi) ve `ogretim@selcuk.edu.tr` (örnek Öğretim Elemanı). Tahmin edilebilir varsayılan şifre kullanılmaz: şifreler **rastgele üretilir ve API günlüğüne yalnızca bir kez yazılır** (`docker compose logs api` ya da API'nin çalıştığı terminal). İlk girişte yeni şifre belirlemeniz istenir.

Yeni kullanıcı eklendiğinde ve şifre sıfırlama talebi onaylandığında da rastgele geçici şifre üretilir; onaylayan kişi bu şifreyi kullanıcıya iletir. Şifre kuralları (en kısa uzunluk, geçici şifre süresi, hesap kilitleme eşiği, kuruma özgü yaygın şifre listesi) sistem yönetim panelinden ayarlanır; varsayılanlar: en az 8 karakter, harf ve rakam, geçici şifre 72 saat, 5 hatalı denemede kilit. Öğretim elemanı ve yardımcı taleplerini bölüm başkanı, dekanlık ve bölüm başkanı taleplerini sistem yöneticisi onaylar. Günlükteki şifre kaybolursa `sifre-sifirla.sql` dosyasındaki yönergeyi izleyin.

İlk kurulumda ayrıca yönetim paneli için `yonetici` adlı sistem yöneticisi hesabı oluşturulur; geçici şifresi aynı şekilde API günlüğüne bir kez yazılır (bkz. 12. bölüm).

**Roller:** Dekanlık Yönetimi (Admin; yalnızca yönetim paneli), Admin + Öğretim Elemanı, Öğretim Elemanı, Bölüm Başkanı (kendi bölümünü salt-okuma görür, öğretim elemanı atar) ve ders bazında Yardımcı Öğretim Elemanı (yetkisi atanan derste sınav işlemi yapar). Bir derse yalnızca o dersin eğitmeni ya da atanmış yardımcısı erişir; yetki arka uçta denetlenir.

---

## 4. Örnek dosyalarla deneme

`ornek-dosyalar/` klasöründe sistemi denemek için hazır dosyalar var:

| Dosya | İçerik |
|---|---|
| `vize_optik.txt` | 20 soru, A/B kitapçığı, **Windows-1254** kodlamalı. Bir öğrencinin numarası farklı yazılmış, 2 öğrenci sınava girmemiş. |
| `final_optik.txt` | 30 soru, UTF-8 |
| `butunleme_optik.txt` | 25 soru, 8 öğrenci |
| `sinif_listesi.xlsx` | 30 öğrenci (1. sütun Öğrenci No, 2. sütun Ad Soyad) |
| `butunleme_sinif_listesi.xlsx` | Bütünlemeye giren 8 öğrenci |
| `proje_notlari.xlsx` | Öğrenci No, Ad Soyad, Proje Notu |

Önerilen deneme sırası:
1. `ogretim@selcuk.edu.tr` ile giriş yapın ve şifrenizi değiştirin.
2. **Yeni Ders Ekle** ile `BIL203 – Veri Yapıları` dersini oluşturun. Bu ders kodu Bologna listesinde de tanımlı.
3. **Vize → Yeni sınav girişi → Çoktan seçmeli** yolunu izleyin. `vize_optik.txt` ve `sinif_listesi.xlsx` dosyalarını yükleyin. 2. adımda **Optikten Seç** düğmesine basın.
4. Aynı adımları Final ve Bütünleme için de yapın. Ardından **Dönem Değerlendirme** kartı açılır.

> Deneme: Vize sınavına `final_optik.txt` dosyasını yükleyin. Sistem şu uyarıyı verir: *"Vize sınavını seçtiniz ancak optik dosyada 10. sütunda "F" yazıyor…"*

---

## 5. Optik dosya biçimi

Varsayılan sütunlar aşağıdaki gibidir. **Yönetim Paneli → Optik Form Ayarları** ekranından kod değiştirmeden güncellenebilir.

```
211100011FEMRE TOPLU                    AABCDAABBBACBEDABCEDDAEBCDDAACB
│        ││                             ││
│        ││                             │└ 42 → satır sonu: cevaplar (soru sayısı serbest)
│        ││                             └ 41: kitapçık türü
│        │└ 11–40: ad soyad
│        └ 10: sınav türü (V = Vize, F = Final, B = Bütünleme)
└ 1–9: öğrenci numarası
```

Cevap anahtarı satırlarında öğrenci numarası `XXXXXXXXX`, isim alanında `CEVAPANAHTARIA`, `CEVAPANAHTARIB` … yazar:
```
XXXXXXXXXFCEVAPANAHTARIA                A...
XXXXXXXXXFCEVAPANAHTARIB                B...
```

Dosya önce UTF-8 olarak okunur. Geçersiz bayt varsa Türkçe Windows-1254 kodlamasıyla yeniden okunur.

---

## 6. Hesaplama kuralları

- **Ham puan:** doğru sayısı × (toplam puan / soru sayısı). Yanlış doğruyu götürmez. İptal edilen soruda birden fazla şık doğru sayılabilir ya da soru herkese doğru sayılabilir.
- **Proje notları** (birden fazla eklenebilir; her biri 100 üzerinden, kendi yöntemi ve etkisiyle):
  - *Sınav puanının üzerine ekle:* proje notu etkisi kadar puana çevrilip eklenir (`Proje × etki/100`).
  - *Sınav puanına dahil et:* sınav puanının etkisi kadar kısmının yerine geçer.
  - Örnek: Sınav 60, P1 dahil 20 (80), P2 üzerine 10 (90) → `60×0,80 + 80×0,20 + 90×0,10 = 73`
  - Devre dışı bırakılan proje notu saklanır; sınav girişi tamamlanırken hâlâ devre dışıysa silinir.
- **Bonus:** "Herkese ekle" ortak bonus verir; "Seçililere ekle" seçili öğrencilere bunun üzerine ek bonus verir (üst üste eklenir). Negatif bonus da verilebilir. Nihai not en fazla 100 olur.
- **Dönem puanı:** `Vize × %40 + Final × %60`. Ağırlıklar yönetim panelinden değiştirilebilir, toplamları 100 olmalıdır.
- **Bütünleme:** finalin yerine geçer ve aynı ağırlığı taşır. Varsayılan kural *bütünleme esas alınır* şeklindedir. Yönetim panelinden *yüksek olan alınır* kuralına çevrilebilir.
- **Harf notu:** dönem puanı tam sayıya yuvarlanır ve seçili şemaya göre harfe çevrilir. Varsayılan şema: AA 88–100, BA 80–87, BB 73–79, CB 66–72, CC 60–65, DC 50–59, FF 0–49.
- **Sınava girmeyen (G):** ilgili sınav puanı 0 kabul edilir.

---

## 7. Excel raporu

Sınav sonuç raporundaki **Excel indir**, "Sınav Başarısı Analiz ve Değerlendirme Formu"nu üretir:

- **Analiz:** ders ve sınav bilgileri, not aralıkları, öğrenim çıktıları, soru–çıktı tablosu, soru puanı / sınıf ortalaması / zorluk derecesi, iki grafik ve öğretim elemanı.
- **Liste:** öğrenci no, ad soyad, puan ve soru soru puanlar (puana göre sıralı, satırlar dönüşümlü renkli).
- **İOK Kağıt:** daha sonra eklenecek.

Tüm sayfalar yatay A4 genişliğine sığar; logo ve başlık bloğu her basılı sayfada tekrar eder. Başlıktaki bölüm, öğretim türü, sınıf ve unvan bilgileri ders eklenirken (veya **Ders bilgileri** düğmesinden) girilir.

## 8. Klasör yapısı

```
proje/
├─ backend/
│  ├─ SinavDegerlendirme.Api/
│  │  ├─ Domain/        Veritabanı varlıkları (Entity)
│  │  ├─ Data/          DbContext, başlangıç verileri, Seed/bologna.csv
│  │  ├─ Logic/         Saf hesaplama: OpticalParser, StudentMatcher, Scoring, GradeCalculator, TermCalculator, Statistics
│  │  ├─ Services/      Sihirbaz adımları, rapor, dönem, Excel, JWT, ders erişim kontrolü
│  │  ├─ Controllers/   Auth, Courses, Exams, Reports, Admin
│  │  └─ Program.cs
│  └─ SinavDegerlendirme.Tests/   xUnit birim testleri
├─ frontend/
│  ├─ public/selcuk-logo.svg
│  ├─ src/
│  │  ├─ api/           Sunucu istemcisi ve tipler
│  │  ├─ auth/          Oturum yönetimi
│  │  ├─ components/    Ortak bileşenler (Layout, Modal, Alert…)
│  │  └─ pages/         Giriş, Ders Panosu, Ders, Sihirbaz (exam/), Rapor, Dönem, Yönetim (admin/)
│  └─ nginx.conf
├─ ornek-dosyalar/
├─ docker-compose.yml
└─ .github/workflows/ci.yml
```

---

## 9. Testler

```bash
cd backend
dotnet test
```

Testler optik ayrıştırma (kodlama, değişken soru sayısı, cevap anahtarı satırları), Word soru ayrıştırma ve kitapçık eşleştirme, Gemini hata durumları, puanlama, öğrenci eşleştirme, harf notu sınırları, bütünleme kuralı ve istatistikleri kapsar. Her push'ta GitHub Actions üç işi çalıştırır: backend testleri, frontend derlemesi ve Docker imajlarının derlenmesi.

### Kabul testleri

`tests/kabul/kabul_testleri.py` (yalnızca Python standart kütüphanesi) çalışan bir API'ye karşı 9 senaryoyu sentetik verilerle denetler: yetki sınırları, yardımcı yetkisi, Bologna değişikliği, kitapçıklar ve şüpheli kayıtlar, YZ anahtar onayı, çoklu çıktı, not geri alma ve dönem kesinleştirme, rapor tutarlılığı. **Boş** bir veritabanıyla başlatılmış API gerekir:

```bash
python3 tests/kabul/kabul_testleri.py --base http://localhost:5400 --api-log api.log
# ya da: --admin-password <ilk kurulum şifresi>
```

Her madde için GEÇTİ/KALDI ve kısa açıklama yazar; biri kalırsa çıkış kodu 1'dir. `--only 3,7` seçili maddeleri çalıştırır, `--skip-unit` xUnit adımını (madde 8) atlar. CI'daki `acceptance` işi bunu otomatik çalıştırır.

---

## 9a. Yedekleme ve geri yükleme

`docker compose up` ile `backup` servisi de açılır: her gün 02:30'da (Europe/Istanbul) `pg_dump -Fc` ile `yedekler/sinav_YYYYMMDD_HHMM.dump` yazar ve 14 günden eski yedekleri siler. `yedekler/` git'e girmez; düzenli olarak başka bir diske ya da buluta kopyalayın.

- Elle yedek: `yedekle.bat`
- Geri yükleme: `geri-yukle.bat yedekler\sinav_20261118_0230.dump` (onay ister, güvenlik yedeği alır, API'yi durdurur, `pg_restore --clean --if-exists` çalıştırır, API'yi başlatır)
- Sistem yönetim paneli > **Yedekleme > Sistem yedeği** sayfası yedekleri listeler, elle yedek alır, otomatik yedek aralığını ayarlar ve geri yükler; en yeni yedek gecikmişse uyarır. Aynı bölümde fakülte bazında ZIP dışa aktarma vardır.

## 9b. Yeni özellikler (kısa)

- Not değişikliklerini **geri alma**: not geçmişinde "Geri al", gerekçe zorunlu; alan sonradan değiştiyse 409; proje notu değişiklikleri geri alınamaz.
- Eski sürümün onaysız uyguladığı **bulanık (Fuzzy) eşleşmeler**, bitmemiş sınavlarda 3. adımda öneri olarak onay bekler (açılışta bir kez dönüştürülür).
- Otomatik yedekleme, `yedekle.bat` / `geri-yukle.bat`, yönetim panelinde Sistem yedeği sayfası.
- Kabul testi betiği ve CI `acceptance` işi.
- Çıktı raporunda ağırlıklı (birincil/ikincil) toplam puan düzeltmesi.

---

## 10. Bologna öğrenme çıktıları

**Bologna'dan getir** düğmesi, `backend/SinavDegerlendirme.Api/Data/Seed/bologna.csv` dosyasındaki listeyi kullanır. Dosya biçimi: `DersKodu;ÖÇKodu;Açıklama`. Bu dosya yalnızca veritabanı ilk kez oluşturulurken okunur. Yeni dersler eklemek için dosyayı güncelleyin ve veritabanını sıfırlayın, ya da çıktıları sınav girişinin 5. adımında elle ekleyin.

---

## 11. Sınav ile otomatik eşleştirme (Word + Gemini)

5. adımdaki **Sınav ile Otomatik Eşleştir** düğmesi 3 adımlı bir pencere açar:

1. **Dosyalar** — her kitapçık **ayrı** bir Word (`.docx`) dosyası olarak yüklenir; tüm kitapçıklar tek dosyada olamaz. Dosya adı kitapçık harfiyle bitmelidir: `…_A.docx`, `…_B.docx` (tek kitapçıklı sınavda da `…_A.docx`). Harf yalnızca dosya adından alınır; kurala uymayan, cevap anahtarında olmayan kitapçığa ait ya da içinde birden fazla kitapçık bulunan dosya reddedilir. Kitapçıklarda yalnızca soruların sırası değişebilir; aynı sorunun şıkları her kitapçıkta aynı sırada olmalıdır (farklıysa 2. adımda uyarı çıkar). Sorular `1.`, `1)`, `Soru 1` biçiminde ya da Word'ün numaralı listesiyle numaralanmış olmalıdır; soru metninin içinde geçen numaralı satırlar soru sayılmaz.
2. **Kitapçık eşleştirme** — kitapçıklardaki aynı sorular metin benzerliğiyle bulunur (API kullanılmaz). Açıkta kalan sorular elle bağlanır ya da "bağımsız soru" işaretlenir; istenirse yalnızca açıkta kalanlar için Gemini'ye tek istek gönderilir.
3. **Öğrenme çıktıları** — benzersiz sorular ve dersin tüm çıktıları **tek istekte** Gemini modeline (varsayılan sıra: `gemini-3.8-flash` → `gemini-3.6-flash` → `gemini-3.5-flash-lite`; `.env` → `GEMINI_MODEL` / `GEMINI_FALLBACK_MODELS` ile değiştirilebilir) gönderilir (yanıt `application/json` şemasıyla alınır). Her soru ölçtüğü bir ya da daha fazla çıktıya bağlanır (yalnızca çözümde gerçekten gereken çıktılar; yanıt şemasında `matched_lo_codes` listesi) ve sonuç 5. adımdaki seçimlere işlenir; kalıcı olması için **Kaydet ve Analizi Gör** gerekir.

Çok kitapçıklı sınavlarda çıktı eşleştirmesi her kitapçık için ayrı tutulur (5. adımdaki **Kitapçık** sekmeleri). Rapordaki çıktı başarısı her öğrencinin kendi kitapçığındaki eşleştirmeyle hesaplanır.

**API anahtarı:** sistem yöneticisi anahtarı yönetim panelindeki **Yapay zekâ > Anahtarlar ve model sırası** sayfasından ekler (şifreli saklanır). Panel kullanılmıyorsa proje klasöründe `.env` dosyası oluşturup içine şu satırı yazın, sonra `guncelle.bat` ile yeniden başlatın:

```
GEMINI_API_KEY=buraya-anahtarınız
```

Anahtar `.gitignore` sayesinde depoya girmez. Docker olmadan çalıştırırken `appsettings.json → Gemini:ApiKey` ya da `Gemini__ApiKey` ortam değişkeni kullanılır. **Model sırası:** bir modelin kotası dolarsa (429) beklemeden sıradakine geçilir; yoğunluk (5xx) ya da zaman aşımında 8 sn sonra aynı model bir kez daha denenir, yine olmazsa yedek modele geçilir. Geçersiz anahtarda diğer modeller denenmez. İşlem bitince hangi modelin kullanıldığı ve yapılan denemeler arayüzde gösterilir; bekleme sırasında geçen süre sayacı görünür. Hiçbir model yanıt veremezse hatalar (anahtar yok/geçersiz, kota — tüm modellerin hakkı dolduysa yenilenme saatiyle —, zaman aşımı, yarım yanıt…) pencerede kodu ve teknik ayrıntısıyla gösterilir ve API günlüğüne yazılır.

---

## 12. Sistem yönetim paneli

Teknik sistem yönetimi ayrı bir uygulamadır: https://github.com/EmreToplu/MuhendislikTasarimiYonetimPaneli-233311076 (kurulum o deponun README'sinde). Panel kendi adresinden (varsayılan http://localhost:8081) çalışır ve bu sistemin ağına (`sinav-degerlendirme-ag`) katılır; arka uç uçları bu API'de `/api/sysadmin/*` altındadır. Bu sitenin nginx'i `/api/sysadmin` yolunu 404 ile kapatır.

- Ayrı hesaplar: `SystemAdmins` tablosu, ayrı JWT şeması (`SysAdmin`); ana sitenin belirteci panelde, panelin belirteci ana sitede geçmez. İlk yönetici `yonetici`; şifre kurtarma için panel deposundaki `yonetici-sifirla.sql`.
- Panelin yaptıkları: bütün rollerin hesapları (bölüm başkanı ataması hariç, o dekanda kalır), bütün hesapların şifre talepleri, hesap kilitleme/açma, fakülte açma/pasife alma ve dekan değiştirme, bütün bölümlerin listesi, Bologna Birimler sayfasından fakülte/bölüm/ders/öğrenme çıktısı aktarma, şifre politikası, optik formlar (bütün fakülteler ya da tek fakülte), bakım modu ve duyuru, YZ anahtarları ve model sırası, YZ kullanım/hata kayıtları, fakülte ve bölüm bazında YZ açma/kapama, sistem yedeği, sistem sağlığı, 8 haneli numarayla aranan hata kayıtları, güvenlik olayları, bütün işlem kayıtları (salt okunur).
- Panelin sınav, not, rapor ve ders ataması üzerinde yetkisi yoktur.
- Ana sitede: Dekanlık Yönetimi'ndeki Yapay zekâ ve Yedekler sekmeleri panele taşındı (çıktı başarı eşiği dekanlıkta kaldı); optik formlar fakülte bazındadır (dekan kendi fakültesininkini düzenler); bakım uyarısı ve duyuru bandı `GET /api/system/status` ile gösterilir; kilitli hesap girişte `ACCOUNT_LOCKED` alır; asistanlar işlem kayıtlarını görmez.
- Test: `python3 tests/yonetim/yonetim_testi.py --base http://localhost:5492 --api-log api.log` (boş veritabanı). `BOLOGNA_BIRIMLER_URL` verilirse Bologna aktarımı da denenir.
