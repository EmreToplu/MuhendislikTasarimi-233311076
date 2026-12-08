-- VERİTABANINI TAMAMEN SIFIRLAR: kullanıcılar, fakülteler, bölümler, Bologna kataloğu, dersler, sınavlar, öğrenci sonuçları,
-- notlar, öğrenme çıktıları, dönemler, ayarlar, YZ anahtarları ve işlem kayıtları dahil BÜTÜN veriler silinir.
-- Kimlik numaraları 1'den yeniden başlar. Tablolar (şema) kalır; yalnızca içleri boşalır.
--
-- GERİ ALINAMAZ. Önce yedek alın: proje klasöründe yedekle.bat.
--
-- Çalıştırma (DBeaver): sinav_degerlendirme bağlantısında bu dosyayı açın, Ctrl+A ile hepsini seçip Ctrl+Enter.
-- DO bloğu tek işlemdir: bir hata olursa hiçbir şey silinmez.
--
-- Sonra API'yi yeniden başlatın (proje klasöründe: docker compose restart api). API boş veritabanında şunları yeniden kurar:
--   * varsayılan fakülte (Teknoloji Fakültesi),
--   * iki başlangıç hesabı: admin@selcuk.edu.tr (Dekanlık) ve ogretim@selcuk.edu.tr (Öğretim Elemanı);
--     rastgele geçici şifreleri bir kez API günlüğüne yazılır: docker compose logs api
--   * varsayılan not aralıkları, vize/final ağırlıkları, bütünleme kuralı, optik form düzeni.
-- Şema sürüm kayıtları ("__SchemaMarkers") silinmez; tek seferlik veri düzeltmeleri yeniden çalışmasın diye.

DO $$
DECLARE
  tables text;
BEGIN
  SELECT string_agg(format('%I.%I', schemaname, tablename), ', ')
    INTO tables
    FROM pg_tables
   WHERE schemaname = 'public' AND tablename <> '__SchemaMarkers';
  IF tables IS NULL THEN RAISE EXCEPTION 'Tablo bulunamadı. Doğru veritabanına (sinav_degerlendirme) bağlı olduğunuzu kontrol edin.'; END IF;
  EXECUTE 'TRUNCATE TABLE ' || tables || ' RESTART IDENTITY CASCADE';
END $$;

SELECT 'Users' AS "Tablo", count(*) AS "Kayıt" FROM "Users"
UNION ALL SELECT 'Faculties', count(*) FROM "Faculties"
UNION ALL SELECT 'Departments', count(*) FROM "Departments"
UNION ALL SELECT 'Courses', count(*) FROM "Courses"
UNION ALL SELECT 'Exams', count(*) FROM "Exams"
UNION ALL SELECT 'ExamResults', count(*) FROM "ExamResults"
UNION ALL SELECT 'AuditLogs', count(*) FROM "AuditLogs";
