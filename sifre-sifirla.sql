-- Şifre kurtarma: yönetici (ve örnek öğretim üyesi) hesabını, aşağıda yazılı BİLİNEN GEÇİCİ şifreye döndürür.
--
--   Geçici şifre : Gecici2026Sifre
--   (aşağıdaki "PasswordHash" değeri bu şifrenin BCrypt özetidir; şifre veritabanında açık metin tutulmaz)
--
-- ÖNEMLİ — güvenlik:
--   * Bu şifre bu dosyada herkesçe okunabilir olduğu için YALNIZCA kurtarma anında, kısa süre kullanılır.
--     "MustChangePassword" = true olduğundan ilk girişte yeni şifre belirlemeniz zorunlu tutulur
--     (yeni şifre en az 8 karakter, en az bir harf ve bir rakam içermelidir).
--   * Dosyayı çalıştırdıktan sonra hemen giriş yapıp şifreyi değiştirin; hesabı geçici şifreyle açık bırakmayın.
--   * Kendi geçici şifrenizi kullanmak isterseniz yeni bir BCrypt özeti üretip aşağıdaki iki
--     "PasswordHash" değerini değiştirin (örn. https://bcrypt-generator.com, maliyet 11, "$2a$" ile başlayan çıktı).
--   * Yeni kurulumda hesapların ilk şifresi rastgele üretilir ve API günlüğüne (docker compose logs api) bir kez yazılır;
--     bu betik yalnızca o şifre kaybolduysa gerekir.
-- Diğer kullanıcılar ve sınav verileri etkilenmez.

UPDATE "Users" SET
  "Email" = 'admin@selcuk.edu.tr',
  "StaffNo" = '00001',
  "PasswordHash" = '$2a$11$KgOtJEedOk.o9sjJ6oFOTOuoX583Prt0JEJoA0Busg2Ky55Xn.tLW',
  "MustChangePassword" = true,
  "IsActive" = true
WHERE "Id" = 1;

UPDATE "Users" SET
  "Email" = 'ogretim@selcuk.edu.tr',
  "StaffNo" = '12345',
  "PasswordHash" = '$2a$11$KgOtJEedOk.o9sjJ6oFOTOuoX583Prt0JEJoA0Busg2Ky55Xn.tLW',
  "MustChangePassword" = true,
  "IsActive" = true
WHERE "Id" = 2;

SELECT "Id", "FullName", "Email", "MustChangePassword" FROM "Users" WHERE "Id" IN (1, 2) ORDER BY "Id";
