-- Temiz teslim veritabanı (14.12.2026).
-- Kaynak: kullanıcının 13.12.2026 yedeği (Bologna'dan aktarılmış 7 fakülte ve katalogları).
-- Sonuç: yalnızca Teknoloji Fakültesi, bölümleri, Bologna katalog dersleri ve öğrenme çıktıları; sınav, öğrenci, rapor, kayıt yok.
-- Hesaplar (üçü de ilk girişte şifre değiştirmek zorunda, geçici şifrelerin süresi yok):
--   Yönetim paneli : admin / admin
--   Dekan          : dekan@selcuk.edu.tr / Dekan2026
--   Bölüm başkanı  : bilgisayar.baskan@selcuk.edu.tr / Baskan2026 (Bilgisayar Mühendisliği)
-- Çalıştırma: psql -v ON_ERROR_STOP=1 -d <veritabanı> -f temiz_teslim.sql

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
  ('Teknoloji Fakültesi Dekanı', '', 'dekan@selcuk.edu.tr', '00001', crypt('Dekan2026', gen_salt('bf', 11)), 0, true, true, now(), 1, NULL, 0),
  ('Bilgisayar Mühendisliği Bölüm Başkanı', '', 'bilgisayar.baskan@selcuk.edu.tr', '00002', crypt('Baskan2026', gen_salt('bf', 11)), 3, true, true, now(), 1, 2, 0);

UPDATE "Departments" SET "HeadUserId" = (SELECT "Id" FROM "Users" WHERE "Email" = 'bilgisayar.baskan@selcuk.edu.tr')
WHERE "Id" = 2 AND "Name" = 'Bilgisayar Mühendisliği';

INSERT INTO "SystemAdmins" ("Username", "FullName", "PasswordHash", "MustChangePassword", "IsActive", "CreatedAt")
VALUES ('admin', 'Sistem Yöneticisi', crypt('admin', gen_salt('bf', 11)), true, true, now());

COMMIT;
