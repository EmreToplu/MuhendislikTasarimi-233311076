# Örnek veri üretimi (13.12.2026)

Bu klasör, `sinav_20261213_hazir_veri.dump` yedeğini üreten betiklerdir. Bütün kayıtlar çalışan API üzerinden, her rolün kendi oturumuyla girilir; yapay zekâ istekleri gerçek Gemini yerine `sahte_gemini.py` (127.0.0.1:5599) tarafından yanıtlanır. Gerçek anahtar kullanılmaz.

Çalıştırma sırası (ortam: `bash tests/araclar/kurulum.sh`, kaynak yedek `YEDEK=/yol/yedek.dump`):

1. `bash hazirla.sh`: yedeği `sinav_uretim` veritabanına açar, fakülte, bölüm, katalog dersleri, öğrenme çıktıları, sistem yöneticileri ve YZ anahtarları dışındaki her şeyi siler.
2. `python3 -I kisiler.py`: Bologna koordinatörlerinden hesap planını (`kisiler.json`) çıkarır; dekan ve bölüm başkanı seçimi, sahte asistanlar, personel numaraları burada belirlenir.
3. `bash tam.sh`: API'yi sahte Gemini ile başlatır, hesapları açar (`asama_hesap.py`), iki akademik yılın sınavlarını beş adımıyla girer (`uret.py`, `akis.py`, `sinav.py`). Süre yaklaşık 2 saattir; ilerleme `/tmp/tam.log` ve `uret.log` dosyasındadır.
4. `python3 -I eslestir.py`: üretim sırasında `saat.jsonl` dosyasına yazılan gerçek saat ile benzetim saati eşlemesine göre bütün zaman damgalarını Eylül 2025 ile Aralık 2026 arasına taşır.
5. `python3 -I tamamla.py`: üretim hesaplarını siler, IP ve tarayıcı bilgilerini düzeltir, başarısız girişler, kilitlenmeler, yetkisiz istekler, hata kayıtları ve ek YZ istek kayıtları ekler.
6. `python3 -I excel.py çıktı.xlsx`: fakülte başına bir sayfa olan giriş bilgileri dosyasını yazar.
7. `pg_dump -Fc sinav_uretim` ile yedek alınır; `geri-yukle.bat` bu yedeği açar.

Örnek hesapların ortak şifresi depoda tutulmaz: 3. ve 6. adımdan önce `export ORNEK_SIFRE=...` verilir.

Temiz teslim veritabanı: Bologna kataloğu yüklü bir yedeği güncel API ile bir kez açtıktan sonra
`psql -v ON_ERROR_STOP=1 -v admin_sifre=... -v dekan_sifre=... -v baskan_sifre=... -d <veritabanı> -f temiz_teslim.sql` çalıştırılır ve `pg_dump -Fc` ile yedek alınır.
Yalnızca Teknoloji Fakültesi, bölümleri, katalog dersleri ve öğrenme çıktıları ile üç hesap kalır (ayrıntı dosyanın başında).

`saat.jsonl`, `uret.log`, `dersler.json` ve `kisiler.json` üretim çıktılarıdır ve depoya alınmaz.
