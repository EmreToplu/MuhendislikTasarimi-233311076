import type { ExamMethod, ExamType, GradeRange, MatchStatus, ProjectMode, Semester, UserRole } from "../api/types";
import type { CourseRole, TermStatus } from "../api/rolesTypes"; // [ROLLER]

export const examTypeLabel: Record<ExamType, string> = {
  Vize: "Vize",
  Final: "Final",
  Butunleme: "Bütünleme",
  Proje: "Proje",
  Odev: "Ödev",
  Uygulama: "Uygulama",
  KisaSinav: "Kısa Sınav",
};

/** [SINAV] Vize/Final/Bütünleme bir derste tek; diğer bileşenler birden fazla olabilir. */
export const SINGLE_TYPES: ExamType[] = ["Vize", "Final", "Butunleme"];
export const COMPONENT_TYPES: ExamType[] = ["Proje", "Odev", "Uygulama", "KisaSinav"];
export const isSingleType = (t: ExamType) => SINGLE_TYPES.includes(t);

/** Sınavın görünen adı: bileşen adı ("Kısa Sınav 1") ya da tür adı. */
export const examName = (e: { type: ExamType; title?: string | null }) => (e.title && e.title.trim()) || examTypeLabel[e.type];

/** Başlıkta kullanılan ad: Vize/Final/Bütünleme için "Vize Sınavı", diğer bileşenler için başlığın kendisi. */
export const examHeading = (e: { type: ExamType; title?: string | null }) =>
  isSingleType(e.type) && !(e.title && e.title.trim()) ? `${examTypeLabel[e.type]} Sınavı` : examName(e);

/** Çoktan seçmeli kısmı olan (optik dosya kullanan) yöntemler. */
export const usesOptical = (m: ExamMethod) => m !== "OpenEnded";

export const methodLabel: Record<ExamMethod, string> = {
  MultipleChoice: "Çoktan seçmeli",
  OpenEnded: "Açık uçlu",
  Mixed: "Karma",
};

/** Kullanıcının ekranda gösterilen adı: unvan + ad soyad ("Prof. Dr. Emre Toplu"). */
export const displayName = (u?: { title?: string | null; fullName: string } | null) =>
  u ? [u.title?.trim(), u.fullName].filter(Boolean).join(" ") : "";

// [ROLLER] Arayüzde gösterilen rol adları
export const roleLabel: Record<UserRole, string> = {
  Dean: "Dekan",
  Instructor: "Öğretim Elemanı",
  DepartmentHead: "Bölüm Başkanı",
  Assistant: "Asistan",
};

export const semesterLabel: Record<Semester, string> = { Guz: "Güz", Bahar: "Bahar", Yaz: "Yaz" };

export const matchLabel: Record<MatchStatus, string> = {
  None: "Eşleşmedi",
  Exact: "Birebir",
  Fuzzy: "Otomatik düzeltildi",
  Manual: "Elle eşleştirildi",
};

export const projectModeLabel: Record<ProjectMode, string> = {
  None: "Proje notu yok",
  AddOnTop: "Sınav puanının üzerine ekle",
  Include: "Sınav puanına dahil et",
};

/** Dekanlık Yönetimi sayfası. */
export const isDeanRole = (r?: UserRole) => r === "Dean";
/** Ders panosu: her hesapta görünür (dekan ya da bölüm başkanının dersi olmasa da). */
export const hasCourses = (_r?: UserRole) => true;
/** Bölüm Başkanı: Bölüm Yönetimi sayfası. */
export const isDeptHead = (r?: UserRole) => r === "DepartmentHead";
/** Bölüm Raporları: dekanlık ve bölüm başkanı. */
export const canSeeDepartments = (r?: UserRole) => r === "DepartmentHead" || r === "Dean";
/** Ders/rapor/dönem sayfalarını (en az okuma) görebilen roller: hepsi. */
export const canViewCourses = (r?: UserRole) => r !== undefined;
/** Rolün karşılık geldiği başlangıç sayfası. */
/** [ROLLER] Bölüm başkanı başkasının ders sayfasını açamaz; rapor sayfalarından geri dönüş Bölüm Yönetimi > Raporlar'a. */
export const HEAD_REPORTS_PATH = "/bolum-yonetimi?s=raporlar";
export const homePath = (r?: UserRole) => (r === "Dean" ? "/dekanlik" : r === "DepartmentHead" ? "/bolum-yonetimi" : "/panel");

export const courseRoleLabel: Record<CourseRole, string> = { Responsible: "Sorumlu", Assistant: "Asistan" };

export const termStatusLabel: Record<TermStatus, string> = { Open: "Açık", Closed: "Kapalı", Archived: "Arşivli" };

/** İşlem kayıtlarındaki işlem adları. */
export const auditActionLabel: Record<string, string> = {
  GradesUndone: "Not değişikliği geri alındı", // [KABUL]
  ReportSubmitted: "Rapor bölüm başkanlığına gönderildi", // [RAPOR]
  ReportRevisionRequested: "Rapordan revizyon istendi",
  ReportReturnedToDraft: "Rapor değişiklik nedeniyle taslağa döndü",
  TempPasswordReset: "Yeni geçici şifre üretildi",
  ExamEvaluationEdited: "Sınav değerlendirmesi düzenlendi",
  TermFinalized: "Dönem notları kesinleştirildi",
  TermRefinalized: "Dönem notları yeniden kesinleştirildi",
  ComponentWeightChanged: "Bileşenin payı değiştirildi",
  UserCreated: "Kullanıcı eklendi",
  TempPasswordViewed: "Geçici şifre görüntülendi",
  UserUpdated: "Kullanıcı düzenlendi",
  UserDeleted: "Kullanıcı silindi",
  UserDeactivated: "Kullanıcı pasifleştirildi",
  UserActivated: "Kullanıcı etkinleştirildi",
  UserRoleChanged: "Rol değiştirildi",
  UserCoursesChanged: "Kullanıcının dersleri değiştirildi",
  PasswordResetApproved: "Şifre sıfırlama onaylandı",
  PasswordResetRejected: "Şifre sıfırlama reddedildi",
  PasswordChanged: "Şifre değiştirildi",
  LoginFailed: "Başarısız giriş denemesi",
  AssistantAssigned: "Asistan atandı",
  AssistantRemoved: "Asistan yetkisi kaldırıldı",
  InstructorsAssigned: "Öğretim elemanı atandı",
  CourseUpdated: "Ders bilgisi değiştirildi",
  CourseDeleted: "Ders silindi",
  TermOpened: "Dönem açıldı",
  TermReopened: "Dönem yeniden açıldı",
  TermClosed: "Dönem kapatıldı",
  TermArchived: "Dönem arşivlendi",
  DepartmentCreated: "Bölüm eklendi",
  DepartmentUpdated: "Bölüm düzenlendi",
  DepartmentDeleted: "Bölüm silindi",
  DepartmentHeadAssigned: "Bölüm başkanı atandı",
  FacultyUpdated: "Fakülte düzenlendi",
  BackupCreated: "Yedek alındı",
  BackupUploaded: "Yedek dosyası yüklendi",
  BackupRestored: "Yedek geri yüklendi",
  BackupScheduleChanged: "Otomatik yedek ayarı değişti",
  AnswerKeySaved: "Cevap anahtarı kaydedildi",
  GradesChanged: "Not değiştirildi",
  ProjectScoresChanged: "Bileşen notları değiştirildi",
  OutcomeMappingSaved: "Soru–çıktı eşleştirmesi kaydedildi",
  OutcomeVersioned: "Öğrenme çıktısı güncellendi",
  EvaluationPlanChanged: "Değerlendirme planı değiştirildi",
  BolognaApplied: "Bologna değişiklikleri uygulandı",
  ImprovementCreated: "İyileştirme kaydı eklendi",
  ImprovementUpdated: "İyileştirme kaydı düzenlendi",
  ImprovementDeleted: "İyileştirme kaydı silindi",
  SuggestionDecided: "YZ önerisi karara bağlandı",
  AiAnalysisGenerated: "YZ analizi oluşturuldu",
  AiSettingsChanged: "YZ ayarları değiştirildi",
  AiModelsChanged: "Yapay zekâ model sırası değiştirildi",
  AiKeyAdded: "YZ API anahtarı eklendi",
  AiKeyDeleted: "YZ API anahtarı silindi",
  ExamCreated: "Sınav girişi oluşturuldu", // [KAYIT]
  ExamFilesUploaded: "Sınav dosyaları yüklendi",
  StudentMatchingSaved: "Öğrenci eşleştirmesi kaydedildi",
  GradesSaved: "Notlar kaydedildi",
  ExamCompleted: "Sınav tamamlandı",
  ExamReset: "Sınav girişi sıfırlandı",
  ReportDownloaded: "Rapor indirildi",
  AuditExported: "İşlem kayıtları indirildi",
};

export const auditEntityLabel: Record<string, string> = {
  User: "Kullanıcı",
  Course: "Ders",
  CourseInstructor: "Derse atama",
  Department: "Bölüm",
  Faculty: "Fakülte",
  Backup: "Yedek",
  AcademicTerm: "Akademik dönem",
  Auth: "Oturum",
  Exam: "Sınav",
  DepartmentCatalogCourse: "Katalog dersi",
  LearningOutcome: "Öğrenme çıktısı",
  ImprovementAction: "İyileştirme kaydı",
  ImprovementSuggestion: "YZ önerisi",
  AiApiKey: "YZ API anahtarı",
  SystemSettings: "Sistem ayarları",
  Bologna: "Bologna",
  AuditLog: "İşlem kayıtları",
};

/** Harf notunun açıklaması: "BA = 80–87 Çok İyi" */
export function letterTooltip(letter: string | null | undefined, ranges: GradeRange[]): string {
  const r = ranges.find((x) => x.letter === letter);
  return r ? `${r.letter} = ${r.min}–${r.max} ${r.description}` : "";
}

/** Sayıyı Türkçe biçimde gösterir (virgüllü ondalık). */
export function fmt(n: number | null | undefined, digits = 2): string {
  if (n === null || n === undefined || Number.isNaN(n)) return "—";
  return n.toLocaleString("tr-TR", { maximumFractionDigits: digits });
}

/** Kullanıcının girdiği "12,5" ya da "12.5" değerini sayıya çevirir. */
export function parseNum(s: string): number | null {
  const t = s.trim().replace(",", ".");
  if (t === "") return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : null;
}

/** Şu anki akademik yıl (Eylül'den itibaren yeni yıl). */
export function currentAcademicYear(): string {
  const d = new Date();
  const start = d.getMonth() >= 8 ? d.getFullYear() : d.getFullYear() - 1;
  return `${start}-${start + 1}`;
}
