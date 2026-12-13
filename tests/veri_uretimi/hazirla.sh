#!/bin/bash
# Yedeği sinav_uretim veritabanına açar ve fakülte/bölüm/katalog/çıktı/ayar dışındaki her şeyi siler.
set -e
export PGPASSWORD=postgres
P="psql -h localhost -U postgres -v ON_ERROR_STOP=1 -q"
$P -c "DROP DATABASE IF EXISTS sinav_uretim WITH (FORCE);" -c "CREATE DATABASE sinav_uretim;"
pg_restore -h localhost -U postgres -d sinav_uretim --no-owner --no-privileges "${YEDEK:-/tmp/yedek/orijinal.dump}"
$P -d sinav_uretim <<'SQL'
BEGIN;
UPDATE "Departments" SET "HeadUserId" = NULL;
TRUNCATE "QuestionOutcomes","OpticalRecords","ExamResults","AnswerKeys","ExamProjects","GradeChanges","ImprovementActions",
  "ImprovementSuggestions","TermResultSnapshots","CourseEvaluationPlans","Exams","CourseInstructors","Courses","AcademicTerms",
  "AuditLogs","SecurityEvents","ErrorLogs","AiRequestLogs","PasswordResetRequests","OutcomeProgramMaps","ProgramOutcomes" RESTART IDENTITY CASCADE;
DELETE FROM "Users";
ALTER TABLE "Users" ALTER COLUMN "Id" RESTART WITH 1;
COMMIT;
SQL
$P -d sinav_uretim -tAc 'select count(*) from "Users"; select count(*) from "DepartmentCatalogCourses"; select count(*) from "LearningOutcomes"'
