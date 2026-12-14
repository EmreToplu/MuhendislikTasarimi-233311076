# Sınav Değerlendirme Sistemi

Selçuk Üniversitesi Teknoloji Fakültesi, Bilgisayar Mühendisliği bitirme projesi (Emre Toplu, 233311076).

Sistem, öğretim elemanının sınav sonrası değerlendirme işini tek bir web uygulamasında toplar. Optik okuyucu dosyası ve sınıf listesi yüklenir; sistem puanları hesaplar, öğrencileri eşleştirir, soru ve madde analizini yapar, soruları dersin öğrenme çıktılarına bağlar ve sınav raporunu (ekran, PDF, Word, Excel) üretir. Dönem sonunda harf notları hesaplanır, raporlar bölüm başkanına ve dekanlığa gönderilir, sürekli iyileştirme kayıtları tutulur. Yapay zekâ (Google Gemini) cevap anahtarı önerisi, soru ile öğrenme çıktısı eşleştirmesi ve rapor yorumu için kullanılır; her öneri kullanıcının onayıyla kesinleşir.

Sistem iki depodan oluşur:

| Depo | İçerik | Adres |
|---|---|---|
| MuhendislikTasarimi-233311076 (bu depo) | API, veritabanı, akademik kullanıcıların web arayüzü | http://localhost:8080 |
| [MuhendislikTasarimiYonetimPaneli-233311076](https://github.com/EmreToplu/MuhendislikTasarimiYonetimPaneli-233311076) | Sistem yöneticisinin web arayüzü | http://localhost:8081 |

Roller: Dekan (fakülte, bölümler, dönemler, not yönetmeliği, optik form, raporlar), Bölüm Başkanı (dersler ve atamalar, hesaplar, Bologna kataloğu, raporlar, şifre talepleri), Öğretim Elemanı (ders sorumlusu) ve Asistan (atandığı derste sınav işleri). Sistem yöneticisi ayrı hesaplarla yalnızca yönetim panelini kullanır.

## İçindekiler

1. [Kullanılan teknolojiler](#1-kullanılan-teknolojiler)
2. [Kurulum ve çalıştırma (Docker)](#2-kurulum-ve-çalıştırma-docker)
3. [İlk giriş ve başlangıç hesapları](#3-ilk-giriş-ve-başlangıç-hesapları)
   - [Canlı ortam (Render + Neon)](#24-canlı-ortam-render--neon)
4. [Yapılandırma](#4-yapılandırma)
5. [Entegrasyonlar](#5-entegrasyonlar)
6. [Geliştirme ortamında çalıştırma](#6-geliştirme-ortamında-çalıştırma)
7. [Testler](#7-testler)
8. [Kullanım kılavuzları](#8-kullanım-kılavuzları)
9. [Optik dosya biçimi ve hesaplama kuralları](#9-optik-dosya-biçimi-ve-hesaplama-kuralları)
10. [Klasör yapısı](#10-klasör-yapısı)
11. [Gizli bilgiler ve kişisel veriler](#11-gizli-bilgiler-ve-kişisel-veriler)

## 1. Kullanılan teknolojiler

| Katman | Teknoloji |
|---|---|
| Sunucu | ASP.NET Core 8 (C#), Entity Framework Core 8 + Npgsql, JWT kimlik doğrulama, BCrypt şifre özeti, ASP.NET Data Protection |
| Veritabanı | PostgreSQL 16 |
| Raporlar | QuestPDF (PDF), DocumentFormat.OpenXml (Word), ClosedXML ve EPPlus (Excel) |
| Belge okuma | DocumentFormat.OpenXml (Word kitapçık), PdfPig (PDF kitapçık), HtmlAgilityPack (Bologna sayfaları) |
| Arayüz | React 18, TypeScript, Vite 5, Tailwind CSS 3, TanStack Query 5, React Router 6, Recharts |
| Yapay zekâ | Google Gemini API (REST, JSON şemalı yanıt) |
| Dağıtım | Docker Compose, Nginx, GitHub Actions (CI) |
| Test | xUnit (494 birim testi), Python betikleriyle API düzeyinde kabul, yetki, rapor, yapay zekâ ve yönetim testleri |

Ayrıntılı tasarım `PLAN.md`, geliştirme geçmişi `GECMIS.md` dosyasındadır.

## 2. Kurulum ve çalıştırma (Docker)

Gereken tek program Docker Desktop'tır (Windows, macOS ya da Linux). Docker Compose aşağıdaki konteynerleri kurar:

| Konteyner | Görevi | Port |
|---|---|---|
| `db` | PostgreSQL 16, veriler `pgdata` biriminde kalıcıdır | 127.0.0.1:5433 (yalnızca bu bilgisayar) |
| `api` | ASP.NET Core API | dışarı açık değil |
| `web` | Nginx: arayüz dosyaları ve `/api` yönlendirmesi | 8080 |
| `backup` | `yedekle.bat` için PostgreSQL araçları | yok |

### 2.1. Ana sistem

1. Depoyu indirin: `git clone https://github.com/EmreToplu/MuhendislikTasarimi-233311076.git proje`
2. `proje` klasöründe `.env.example` dosyasını `.env` adıyla kopyalayın ve değerleri doldurun (bkz. 4. bölüm). En az `DB_PASSWORD` ve `JWT_KEY` değiştirilmelidir.
3. Windows'ta `guncelle.bat` dosyasını çalıştırın. Betik Docker Desktop kapalıysa açar, kodu derler, konteynerleri arka planda başlatır ve tarayıcıda http://localhost:8080 adresini açar. Diğer sistemlerde: `docker compose up -d --build`.
4. Durdurmak için `durdur.bat` (ya da `docker compose down`). Veriler silinmez.

Kod güncellendiğinde aynı `guncelle.bat` dosyası yeniden çalıştırılır; veritabanı korunur. Veritabanı şeması API açılışında otomatik oluşturulur ve yükseltilir (`Data/SchemaUpgrade.cs`), ayrıca migration komutu gerekmez.

### 2.2. Teslim veritabanını yükleme

Teslimde verilen `sinav_20261214_temiz_teslim.dump` yedeği temiz bir başlangıç durumudur: yalnızca Teknoloji Fakültesi, Bilgisayar, Makine ve Elektrik Elektronik Mühendisliği bölümleri, Bologna'dan alınmış 319 katalog dersi ile bu derslerin 1951 öğrenme çıktısı ve 3. bölümdeki üç hesap vardır. Sınav, öğrenci, rapor ya da deneme kaydı yoktur.

1. Ana sistemi bir kez başlatın (2.1).
2. Yedek dosyasını `proje/yedekler/` klasörüne koyun.
3. `geri-yukle.bat yedekler\sinav_20261214_temiz_teslim.dump` çalıştırın. Betik onay ister, mevcut verinin güvenlik yedeğini alır, API'yi durdurur, `pg_restore --clean --if-exists` ile yedeği açar ve API'yi yeniden başlatır.

Yedek, yönetim panelinin Yedekleme > Sistem yedeği sayfasından da yüklenebilir. Yedeğin nasıl üretildiği `tests/veri_uretimi/temiz_teslim.sql` dosyasındadır.

### 2.3. Yönetim paneli

Panel ayrı depodadır ve ana sistemin Docker ağına (`sinav-degerlendirme-ag`) katılır; ana sistem çalışmadan açılmaz.

1. Panel deposunu ana sistemin yanına indirin: `git clone https://github.com/EmreToplu/MuhendislikTasarimiYonetimPaneli-233311076.git proje_yonetim`
2. `proje_yonetim` klasöründe `baslat.bat` (ya da `docker compose up -d --build`).
3. Tarayıcıda http://localhost:8081

### 2.4. Canlı ortam (Render + Neon)

Canlı kurulumda API Render'da Docker web servisi, veritabanı Neon'da PostgreSQL 16, iki ön yüz Render'da statik sitedir.

| Bileşen | Ayar |
|---|---|
| Neon | Bölge AWS eu-central-1 (Frankfurt), PostgreSQL 16. Teslim yedeği bilgisayardan yüklenir: `docker run --rm -v "${PWD}\yedekler:/y" postgres:16 pg_restore --no-owner --no-privileges -d "<Neon bağlantı adresi>" /y/<yedek>.dump` |
| Render API (Web Service) | Bu depo, Root Directory `backend`, Docker, Frankfurt. Ortam değişkenleri: `ConnectionStrings__Default` (`Host=...;Database=...;Username=...;Password=...;SSL Mode=Require`, Neon'un `-pooler` olmayan adresi), `Jwt__Key`, `ASPNETCORE_HTTP_PORTS=8080`, `PORT=8080`, isteğe bağlı `Gemini__ApiKey`. Health Check Path `/api/system/status`. |
| Render ana site (Static Site) | Root Directory `frontend`, Build `npm ci && npm run build`, Publish `dist`. Kurallar sırasıyla: `/api/sysadmin/*` Redirect `/`; `/api/*` Rewrite `https://<api-adresi>/api/*`; `/*` Rewrite `/index.html`. |
| Render panel (Static Site) | Panel deposu, Build `npm ci && npm run build`, Publish `dist`. Kurallar: `/api/sysadmin/*` Rewrite `https://<api-adresi>/api/sysadmin/*`; `/*` Rewrite `/index.html`. |

`DataProtection:KeysDirectory` verilmediğinde anahtar halkası veritabanındaki `DataProtectionKeys` tablosunda tutulur; böylece Render'ın kalıcı olmayan diskinde yeniden başlatma panelden girilen YZ anahtarlarını bozmaz. Render'ın ücretsiz servisi 15 dakika istek almazsa uykuya geçer ve ilk istekte yaklaşık bir dakikada açılır. Yedek dosyaları kalıcı diskte durmadığından panelden alınan yedek hemen indirilmelidir.

## 3. İlk giriş ve başlangıç hesapları

Teslim veritabanındaki hesaplar:

| Hesap | Giriş adresi | Kullanıcı adı |
|---|---|---|
| Sistem yöneticisi | http://localhost:8081 | `admin` |
| Teknoloji Fakültesi dekanı | http://localhost:8080 | `dekan@selcuk.edu.tr` |
| Bilgisayar Mühendisliği bölüm başkanı | http://localhost:8080 | `bilgisayar.baskan@selcuk.edu.tr` |

İlk şifreler bu depoda yazılı değildir; teslim e-postasında bildirilir. Üç hesapta da ilk girişte şifre değiştirme zorunludur ve şifre değiştirilmeden başka işlem yapılamaz. Yeni şifre şifre politikasına uymalıdır (varsayılan: en az 8 karakter, harf ve rakam, e-posta ya da personel numarasını içermez, yaygın şifre listesinde yoktur).

Sonraki hesaplar sistem içinden açılır: dekan ve bölüm başkanı adayları yönetim panelinden, öğretim elemanı ve asistanlar bölüm başkanınca. Bölüm başkanını fakültenin dekanı atar. Her yeni hesaba rastgele geçici şifre üretilir ve hesabı açan kişiye bir kez gösterilir.

Şifresini unutan kullanıcı giriş ekranındaki Şifremi unuttum bağlantısıyla talep açar; öğretim elemanı ve asistan taleplerini bölüm başkanı, dekan ve bölüm başkanı taleplerini sistem yöneticisi onaylar. Sistem yöneticisi şifresini unutursa başka bir yönetici yeni geçici şifre verir; tek yönetici varsa panel deposundaki `yonetici-sifirla.sql` kullanılır (panel README'si).

Teslim yedeği yüklenmeden boş veritabanıyla ilk kez açılan sistem şu hesapları rastgele geçici şifrelerle oluşturur ve şifreleri API günlüğüne bir kez yazar (`docker compose logs api`): `admin@selcuk.edu.tr` (dekan), `ogretim@selcuk.edu.tr` (öğretim elemanı) ve panel için `yonetici`. Günlükteki şifre kaybolursa `sifre-sifirla.sql` kullanılır.

## 4. Yapılandırma

### 4.1. `.env` dosyası (Docker)

`docker compose` proje klasöründeki `.env` dosyasını okur. Dosya `.gitignore` ile depodan dışlanmıştır; örneği `.env.example` dosyasıdır.

| Değişken | Zorunlu | Açıklama |
|---|---|---|
| `DB_PASSWORD` | evet | PostgreSQL `postgres` kullanıcısının şifresi. Verilmezse `postgres` kullanılır; gerçek kullanımda değiştirilmelidir. |
| `JWT_KEY` | evet | Oturum belirteçlerini imzalayan gizli anahtar, en az 32 karakter. Değişirse açık oturumlar kapanır. |
| `GEMINI_API_KEY` | hayır | Gemini API anahtarı. Anahtar yönetim panelinden de eklenebilir (önerilen yol, bkz. 5.1). |
| `GEMINI_MODEL` | hayır | Ana model (varsayılan `gemini-3.8-flash`). |
| `GEMINI_FALLBACK_MODELS` | hayır | Ana model yanıt veremezse sırayla denenecek modeller (varsayılan `gemini-3.6-flash,gemini-3.5-flash-lite`). |
| `GEMINI_RPM` | hayır | Anahtarın dakikalık istek sınırı (varsayılan 5). |

Docker Compose ayrıca şu klasörleri bağlar: `./yedekler` (veritabanı yedekleri) ve `./dpkeys` (panelden eklenen API anahtarlarını şifreleyen Data Protection anahtar halkası). İkisi de depoya girmez. `dpkeys` silinirse paneldeki API anahtarlarının yeniden girilmesi gerekir.

### 4.2. Uygulama ayarları (`appsettings.json`)

Docker olmadan çalışırken aynı ayarlar `backend/SinavDegerlendirme.Api/appsettings.json` dosyasından ya da çift alt çizgili ortam değişkenlerinden (`Gemini__ApiKey` gibi) okunur.

| Anahtar | Açıklama |
|---|---|
| `ConnectionStrings:Default` | PostgreSQL bağlantı cümlesi |
| `Jwt:Key`, `Jwt:Issuer`, `Jwt:ExpiresHours` | Oturum belirteci anahtarı, yayıncı adı, oturum süresi (saat, varsayılan 8) |
| `Gemini:ApiKey`, `Gemini:Model`, `Gemini:FallbackModels` | Yapay zekâ anahtarı ve model sırası |
| `Gemini:TimeoutSeconds`, `Gemini:RetryDelaySeconds`, `Gemini:TotalBudgetSeconds`, `Gemini:RequestsPerMinute` | İstek zaman aşımı (90 sn), yeniden deneme beklemesi (8 sn), iş başına toplam süre (240 sn), dakikalık istek sınırı (5) |
| `Backup:Directory` | Yedek klasörü (Docker'da `/backups`) |
| `DataProtection:KeysDirectory` | Data Protection anahtar halkası klasörü; verilmezse halka veritabanında (`DataProtectionKeys`) tutulur |

Depodaki `appsettings.json` yalnızca geliştirme için yer tutucu değerler içerir; gerçek kurulumda `.env` ile ezilir.

### 4.3. Sistem içinden değiştirilen ayarlar

Şu ayarlar veritabanında tutulur ve kod değiştirmeden arayüzden güncellenir: şifre politikası, bakım modu ve duyuru, Bologna kaynak adresi, yapay zekâ anahtarları ve model sırası, birim bazında yapay zekâ açma/kapama, otomatik yedek sıklığı (yönetim paneli); sınav ağırlıkları, bütünleme kuralı, notlandırma şeması, optik form düzeni, öğrenme çıktısı başarı eşiği (dekan).

## 5. Entegrasyonlar

### 5.1. Google Gemini (yapay zekâ)

Kullanıldığı yerler: kitapçıktan cevap anahtarı önerisi (2. adım), soruların öğrenme çıktılarıyla eşleştirilmesi (5. adım, Sınav ile Otomatik Eşleştir), metni okunamayan PDF kitapçıkların okunması ve sınav raporundaki genel değerlendirme yorumu.

Kurulum:

1. https://aistudio.google.com/apikey adresinden bir API anahtarı alın.
2. Yönetim paneli > Yapay zekâ > Anahtarlar ve model sırası > Anahtar ekle. Birden fazla anahtar eklenirse ilki birincil, diğerleri yedektir. Anahtarlar Data Protection ile şifreli saklanır, ekranda yalnızca son 4 karakter görünür.
3. Panel kullanılmıyorsa `.env` dosyasına `GEMINI_API_KEY=...` yazıp `guncelle.bat` ile yeniden başlatın.

Kurallar: bir yapay zekâ işi en fazla 5 istek gönderir (yeniden denemeler ve yedek modeller dahil) ve anahtar başına dakikada en fazla 5 istek gider; fazlası sıraya girer. Kota dolarsa (429) sıradaki modele, anahtar geçersizse yedek anahtara geçilir; yoğunluk ya da zaman aşımında bir kez yeniden denenir. Öğrenci adı ve numarası istemlere girmez. Soru okuma ve kitapçık eşleştirme önce sistemde yapılır (Word ve metinli PDF), yapay zekâya yalnızca sistemin okuyamadığı kısım gider. Yapay zekâ kapalıysa ya da anahtar yoksa bu işler elle yapılır; puan ve notlar yapay zekâdan etkilenmez. İstekler, hatalar ve süreleri panelin Yapay zekâ > Kullanım ve hatalar sayfasında izlenir.

### 5.2. Selçuk Üniversitesi Bologna Bilgi Sistemi

Fakülte, bölüm, ders kataloğu (kod, ad, yarıyıl, AKTS, tür, koordinatör), dersin öğrenme çıktıları ve program çıktısı katkıları https://bologna.selcuk.edu.tr sayfalarından HTML olarak okunur (resmî bir API yoktur).

- Sistem yöneticisi: Yönetim paneli > Kurum yapısı > Bologna'dan aktarma. Birimler sayfası taranır, seçilen fakülteler arka planda çekilir, değişiklikler incelenip onaylanınca işlenir.
- Dekan: bölüm eklerken bölümün Bologna Dersler sayfası adresini verir.
- Bölüm başkanı: Bölüm Yönetimi > Dersleri Güncelle sayfasından kataloğu yeniler. Elle düzenlenmiş dersler ("Düzenlendi") korunur, Bologna'da olmayan dersler silinmeden sorulur.

Sunucunun bologna.selcuk.edu.tr adresine HTTPS ile erişebilmesi gerekir. Erişim yoksa aktarma hata verir; mevcut katalog ve dersler etkilenmez.

bologna.selcuk.edu.tr yurt dışındaki sunuculardan gelen bağlantıları kabul etmiyor (Render'dan denendiğinde "Connection refused"). Canlı ortamda Bologna işlemleri Türkiye'deki bir bilgisayarda, yerel API canlı veritabanına bağlanarak yapılır: `.env` dosyasına `CANLI_DB=<Neon bağlantı cümlesi>` yazılır, `docker compose -f docker-compose.yml -f docker-compose.canli.yml up -d api web` çalıştırılır, http://localhost:8080 ya da yönetim paneli üzerinden aktarma yapılır, sonra `guncelle.bat` ile yerel veritabanına dönülür. Bu sırada yapay zekâ anahtarı eklenmez ve geçici şifre üretilmez (yerel anahtar halkası canlıdakinden farklıdır).

### 5.3. Yedekleme

API, yönetim panelinde ayarlanan sıklıkta (varsayılan her gün 02:30, 14 gün saklama) `pg_dump -Fc` ile `yedekler/` klasörüne yedek alır. Panelin Yedekleme > Sistem yedeği sayfasından elle yedek alınır, yedek indirilir ve geri yüklenir; geri yüklemeden önce mevcut veri otomatik yedeklenir. Komut satırından: `yedekle.bat` ve `geri-yukle.bat yedekler\dosya.dump`. `yedekler/` klasörü depoya girmez; yedekleri düzenli olarak başka bir diske kopyalayın.

### 5.4. Optik okuyucu

Optik okuyucunun ürettiği düz metin dosyası (UTF-8 ya da Windows-1254) doğrudan yüklenir. Sütun düzeni fakülte bazında dekan tarafından tanımlanır (9. bölüm).

## 6. Geliştirme ortamında çalıştırma

Gerekenler: .NET 8 SDK, Node.js 20+, PostgreSQL 16 (`postgres` kullanıcısı ve `appsettings.json` içindeki bağlantı cümlesi).

```bash
# Terminal 1: API (http://localhost:5000, Swagger: http://localhost:5000/swagger)
cd backend/SinavDegerlendirme.Api
dotnet run

# Terminal 2: arayüz (http://localhost:5173, /api istekleri 5000'e yönlendirilir)
cd frontend
npm ci
npm run dev
```

Yönetim panelini geliştirme modunda çalıştırmak için panel deposunda `npm ci` ve `API_URL=http://localhost:5000 npm run dev` (http://localhost:5174).

Gemini'yi gerçek anahtar kullanmadan denemek için `tests/veri_uretimi/sahte_gemini.py` sahte sunucusu başlatılır ve API `Gemini__Endpoint=http://127.0.0.1:5599/v1beta` ile açılır.

## 7. Testler

```bash
cd backend && dotnet test          # 494 birim testi
cd frontend && npx tsc --noEmit    # tip denetimi
```

API düzeyindeki testler boş veritabanıyla açılmış bir API'ye karşı çalışır ve yalnızca Python standart kütüphanesini kullanır:

| Betik | Kapsam |
|---|---|
| `tests/kabul/kabul_testleri.py` | 9 kabul senaryosu: yetki sınırları, asistan yetkisi, Bologna değişikliği, kitapçıklar ve şüpheli kayıtlar, YZ anahtar onayı, çoklu çıktı, not geri alma ve dönem kesinleştirme, rapor tutarlılığı |
| `tests/rapor/rapor_akisi_testi.py` | Rapor gönderme, revizyon ve indirme akışı |
| `tests/yetki/yetki_testi.py` | Her rol için 317 isteğin yetki denetimi |
| `tests/yz/anahtar_yedek_testi.py` | Yapay zekâ anahtar ve model yedekleme (sahte Gemini ile) |
| `tests/yonetim/yonetim_testi.py` | Yönetim paneli uçları ve Bologna aktarımı (sahte Bologna ile) |

Hepsini sırayla çalıştırmak için (Linux): `bash tests/araclar/hepsi.sh` (yaklaşık 8 dakika). GitHub Actions her push'ta birim testlerini, arayüz derlemesini, kabul testlerini ve Docker imajlarının derlenmesini çalıştırır.

## 8. Kullanım kılavuzları

Her rol için ekran görüntülü kullanım kılavuzu (Word ve PDF) teslimle birlikte verilir: Öğretim Elemanı, Asistan, Bölüm Başkanı, Dekan ve Sistem Yöneticisi. Kılavuzları üreten betikler ve yazım kuralları `docs/kilavuz/` klasöründedir.

## 9. Optik dosya biçimi ve hesaplama kuralları

Varsayılan optik satır düzeni (Dekanlık Yönetimi > Optik form ayarları ekranından değiştirilebilir):

```
211100011FEMRE TOPLU                    AABCDAABBBACBEDABCEDDAEBCDDAACB
1-9   öğrenci numarası
10    sınav türü (V vize, F final, B bütünleme)
11-40 ad soyad
41    kitapçık türü
42-   cevaplar (satır sonuna kadar, soru sayısı serbest)
```

Cevap anahtarı satırlarında öğrenci numarası yerine `XXXXXXXXX`, ad alanında `CEVAPANAHTARIA`, `CEVAPANAHTARIB` yazar. Dosya önce UTF-8, geçersiz bayt varsa Windows-1254 olarak okunur.

- Ham puan: doğru sayısı × (toplam puan / soru sayısı). Yanlış doğruyu götürmez. İptal edilen soru herkese doğru sayılabilir ya da birden fazla şık doğru kabul edilebilir.
- Proje notları sınav puanının üzerine eklenir (`proje × etki / 100`) ya da sınav puanının bir kısmının yerine geçer. Ortak ve kişisel bonus verilebilir; nihai not 100'ü geçmez.
- Dönem puanı: vize %40 + final %60 (dekan değiştirir). Bütünleme finalin yerine geçer; kural "bütünleme esas alınır" ya da "yüksek olan alınır".
- Harf notu (varsayılan): AA 88-100, BA 80-87, BB 73-79, CB 66-72, CC 60-65, DC 50-59, FF 0-49. Sınava girmeyen öğrencinin puanı 0 sayılır.
- Öğrenme çıktısı başarısı: soru puanı × öncelik ağırlığı × başarı oranı. Öncelik ağırlıkları: yalnız 1: 1,0; 1+2: 0,6/0,4; 1+3: 0,7/0,3; 1+2+3: 0,5/0,3/0,2. Başarı eşiği varsayılan %60.
- Madde analizi: güçlük (p), ayırt edicilik (D, üst/alt %27), nokta çift serili korelasyon; 20'den az öğrencide "Yetersiz veri".

`ornek-dosyalar/` klasöründe denemek için kurgusal optik dosyaları (vize, final, bütünleme) ve sınıf listeleri vardır.

## 10. Klasör yapısı

```
backend/
  SinavDegerlendirme.Api/
    Controllers/    HTTP uçları (Auth, Courses, Exams, Reports, ReportCenter, Department, Organization, Admin, SysAdmin...)
    Data/           DbContext, Seed (ilk kurulum), SchemaUpgrade (şema yükseltme), Seed/*.csv
    Domain/         Veritabanı varlıkları
    Dtos/           İstek ve yanıt tipleri
    Logic/          Saf hesaplar: optik okuma, puanlama, eşleştirme, madde analizi, çıktı ve dönem hesabı, erişim kuralları
    Services/       Sınav sihirbazı, raporlar (Reports/), Gemini, Bologna, yedekleme, işlem kayıtları
    Assets/         Rapor logosu ve yazı tipi
  SinavDegerlendirme.Tests/   xUnit testleri
frontend/
  src/api/          API istemcisi ve tipler
  src/components/   Ortak bileşenler, rapor merkezi, yapay zekâ pencereleri
  src/pages/        Giriş, Ders Panosu, Ders, sınav adımları (exam/), Rapor, Dönem, İyileştirme, Bölüm ve Dekanlık Yönetimi (admin/)
  nginx.conf        Arayüz sunucusu ve /api yönlendirmesi
docs/kilavuz/       Kullanım kılavuzlarının kaynakları
ornek-dosyalar/     Deneme için kurgusal optik dosyaları ve sınıf listeleri
tests/              Kabul, rapor, yetki, YZ ve yönetim testleri; araçlar; veri üretim betikleri
docker-compose.yml  .env.example  guncelle.bat  durdur.bat  yedekle.bat  geri-yukle.bat  sifre-sifirla.sql  veritabani-sifirla.sql
```

## 11. Gizli bilgiler ve kişisel veriler

Depoda API anahtarı, gerçek şifre ya da gerçek kişi ve öğrenci verisi bulunmaz.

- `.env`, `yedekler/`, `dpkeys/`, `*.dump` ve kılavuz çıktıları `.gitignore` ile dışlanmıştır.
- `appsettings.json`, `.env.example`, `docker-compose.yml` ve test betiklerindeki değerler yer tutucu ya da yalnızca yerel test veritabanına ait değerlerdir (`postgres` gibi).
- Test betiklerindeki API anahtarları "SAHTE" önekli uydurma değerlerdir; yapay zekâ testleri sahte Gemini sunucusuna gider.
- Örnek ve test dosyalarındaki öğrenci adları ve numaraları kurgusaldır.
- Teslim hesaplarının ilk şifreleri depoda yoktur; `temiz_teslim.sql` şifreleri çalıştırma sırasında parametre olarak alır.
- Uygulama şifreleri BCrypt özetiyle saklar; geçici şifreler ve yapay zekâ anahtarları Data Protection ile şifrelenir. Yapay zekâ istemlerine öğrenci adı ve numarası girmez.
