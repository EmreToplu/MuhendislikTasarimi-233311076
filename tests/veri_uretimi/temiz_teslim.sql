-- Temiz teslim veritabanı (14.12.2026).
-- Kaynak: Bologna'dan aktarılmış fakülte ve katalogları içeren bir yedek (güncel API ile bir kez açılıp şeması yükseltilmiş olmalı).
-- Sonuç: yalnızca Teknoloji Fakültesi, bölümleri, Bologna katalog dersleri ve öğrenme çıktıları; sınav, öğrenci, rapor, kayıt yok.
-- Hesaplar (üçü de ilk girişte şifre değiştirmek zorunda; geçici şifrelerin süresi yoktur):
--   Yönetim paneli : admin
--   Dekan          : dekan@selcuk.edu.tr (Teknoloji Fakültesi)
--   Bölüm başkanı  : bilgisayar.baskan@selcuk.edu.tr (Bilgisayar Mühendisliği)
-- İlk şifreler depoda tutulmaz; çalıştırırken verilir ve teslim notunda bildirilir:
--   psql -v ON_ERROR_STOP=1 -v admin_sifre=... -v dekan_sifre=... -v baskan_sifre=... -d <veritabanı> -f temiz_teslim.sql

CREATE EXTENSION IF NOT EXISTS pgcrypto;

BEGIN;

UPDATE "Departments" SET "HeadUserId" = NULL;

-- Sınav, ders, dönem, rapor ve bütün kayıtlar
TRUNCATE "QuestionOutcomes", "OpticalRecords", "ExamResults", "AnswerKeys", "ExamProjects", "GradeChanges",
  "ImprovementActions", "ImprovementSuggestions", "TermResultSnapshots", "CourseEvaluationPlans", "Exams",
  "CourseInstructors", "Courses", "LearningOutcomes", "OutcomeProgramMaps", "ProgramOutcomes", "AcademicTerms",
  "AuditLogs", "SecurityEvents", "ErrorLogs", "AiRequestLogs", "PasswordResetRequests", "AiApiKeys"
  RESTART IDENTITY CASCADE;

DELETE FROM "Users";
ALTER TABLE "Users" ALTER COLUMN "Id" RESTART WITH 1;
DELETE FROM "SystemAdmins";
ALTER SEQUENCE "SystemAdmins_Id_seq" RESTART WITH 1;

-- Teknoloji Fakültesi dışındaki fakülteler (bölüm, katalog ve PÇ kayıtları birlikte silinir) ve optik düzenleri
DELETE FROM "OpticalLayouts" WHERE "FacultyId" IS DISTINCT FROM 1;
DELETE FROM "Faculties" WHERE "Id" <> 1;

UPDATE "SystemSettings" SET "MaintenanceMode" = false, "MaintenanceMessage" = '', "Announcement" = '';

INSERT INTO "Users" ("FullName", "Title", "Email", "StaffNo", "PasswordHash", "Role", "MustChangePassword", "IsActive", "CreatedAt",
                     "FacultyId", "DepartmentId", "FailedLoginCount")
VALUES
  ('Teknoloji Fakültesi Dekanı', '', 'dekan@selcuk.edu.tr', '00001', crypt(:'dekan_sifre', gen_salt('bf', 11)), 0, true, true, now(), 1, NULL, 0),
  ('Bilgisayar Mühendisliği Bölüm Başkanı', '', 'bilgisayar.baskan@selcuk.edu.tr', '00002', crypt(:'baskan_sifre', gen_salt('bf', 11)), 3, true, true, now(), 1, 2, 0);

UPDATE "Departments" SET "HeadUserId" = (SELECT "Id" FROM "Users" WHERE "Email" = 'bilgisayar.baskan@selcuk.edu.tr')
WHERE "Id" = 2 AND "Name" = 'Bilgisayar Mühendisliği';

INSERT INTO "SystemAdmins" ("Username", "FullName", "PasswordHash", "MustChangePassword", "IsActive", "CreatedAt")
VALUES ('admin', 'Sistem Yöneticisi', crypt(:'admin_sifre', gen_salt('bf', 11)), true, true, now());

COMMIT;
