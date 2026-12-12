-- Şifre kurtarma: yönetici (Id 1) ve örnek öğretim üyesi (Id 2) hesaplarına
-- her çalıştırmada RASTGELE, ayrı birer geçici şifre atar.
--
--   * Şifreler bu dosyada yazılı değildir; her çalıştırmada yeniden üretilir.
--   * Şifreler yalnızca bu betiği çalıştıran kişiye RAISE NOTICE ile gösterilir;
--     veritabanına açık metin olarak yazılmaz (yalnızca BCrypt özeti saklanır).
--   * Geçici şifre 72 saat geçerlidir.
--   * İlk girişte yeni şifre belirlenmesi zorunludur (MustChangePassword = true).
--   * Çalıştırma (şifreler çıktıdaki NOTICE satırlarında görünür):
--       docker compose exec -T db psql -U postgres -d sinav < sifre-sifirla.sql
-- Diğer kullanıcılar ve sınav verileri etkilenmez.

CREATE EXTENSION IF NOT EXISTS pgcrypto;

DO $$
DECLARE
  -- 56 karakter. Bayt değeri 224 (= 56 * 4) altındaysa karakter eşit olasılıkla seçilir.
  karakterler constant text := 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789';
  hedef record;
  sifre text;
  bayt int;
  n int;
BEGIN
  FOR hedef IN
    SELECT * FROM (VALUES
      (1, 'admin@selcuk.edu.tr', '00001'),
      (2, 'ogretim@selcuk.edu.tr', '12345')
    ) AS v(id, email, staff_no)
  LOOP
    -- En az bir büyük harf, bir küçük harf ve bir rakam içerene kadar üret.
    LOOP
      sifre := '';
      n := 0;
      WHILE n < 12 LOOP
        bayt := get_byte(gen_random_bytes(1), 0);
        IF bayt < 224 THEN
          sifre := sifre || substr(karakterler, (bayt % 56) + 1, 1);
          n := n + 1;
        END IF;
      END LOOP;
      EXIT WHEN sifre ~ '[ABCDEFGHJKLMNPQRSTUVWXYZ]'
            AND sifre ~ '[abcdefghijkmnopqrstuvwxyz]'
            AND sifre ~ '[23456789]';
    END LOOP;

    UPDATE "Users" SET
      "Email" = hedef.email,
      "StaffNo" = hedef.staff_no,
      "PasswordHash" = crypt(sifre, gen_salt('bf', 11)),
      "MustChangePassword" = true,
      "IsActive" = true,
      "TempPasswordExpiresAt" = now() + interval '72 hours',
      "SessionsValidAfter" = now(),
      "TempPasswordProtected" = NULL
    WHERE "Id" = hedef.id;

    RAISE NOTICE '% geçici şifre: %', hedef.email, sifre;
  END LOOP;
END
$$;

SELECT "Id", "FullName", "Email", "MustChangePassword", "TempPasswordExpiresAt"
FROM "Users" WHERE "Id" IN (1, 2) ORDER BY "Id";
