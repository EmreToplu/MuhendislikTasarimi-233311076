-- Varsayılan iki hesabı başlangıç bilgilerine döndürür.
--   admin@selcuk.edu.tr   / admin00001*
--   ogretim@selcuk.edu.tr / ogretim12345*
-- Girişten sonra yeni şifre belirlemeniz istenir.
-- Diğer kullanıcılar ve sınav verileri etkilenmez.

UPDATE "Users" SET
  "Email" = 'admin@selcuk.edu.tr',
  "StaffNo" = '00001',
  "PasswordHash" = '$2a$11$.UQS76FOuDc35bzQ6MZf0O/H3/8o2xgZyUqs.EKr.0U1mi6IEPRY.',
  "MustChangePassword" = true,
  "IsActive" = true
WHERE "Id" = 1;

UPDATE "Users" SET
  "Email" = 'ogretim@selcuk.edu.tr',
  "StaffNo" = '12345',
  "PasswordHash" = '$2a$11$iJYBGOQdpYRk8zByuSbzoupwiNNq8ep27jbUXNjAvKM/nHupA2Qd2',
  "MustChangePassword" = true,
  "IsActive" = true
WHERE "Id" = 2;

SELECT "Id", "FullName", "Email", "MustChangePassword" FROM "Users" WHERE "Id" IN (1, 2) ORDER BY "Id";
