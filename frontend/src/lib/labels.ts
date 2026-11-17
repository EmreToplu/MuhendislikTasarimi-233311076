import type { ExamMethod, ExamType, GradeRange, MatchStatus, ProjectMode, Semester, UserRole } from "../api/types";
import type { CourseRole, TermStatus } from "../api/rolesTypes"; // [ROLLER]

export const examTypeLabel: Record<ExamType, string> = {
  Vize: "Vize",
  Final: "Final",
  Butunleme: "Bütünleme",
};

export const methodLabel: Record<ExamMethod, string> = {
  MultipleChoice: "Çoktan seçmeli",
  OpenEnded: "Açık uçlu",
};

/** Kullanıcının ekranda gösterilen adı: unvan + ad soyad ("Prof. Dr. Emre Toplu"). */
export const displayName = (u?: { title?: string | null; fullName: string } | null) =>
  u ? [u.title?.trim(), u.fullName].filter(Boolean).join(" ") : "";

// [ROLLER] Arayüzde gösterilen rol adları
export const roleLabel: Record<UserRole, string> = {
  Admin: "Dekanlık Yönetimi",
  AdminInstructor: "Dekanlık Yönetimi + Öğretim Elemanı",
  Instructor: "Öğretim Elemanı",
  DepartmentHead: "Bölüm Başkanı",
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

/** Dekanlık: yönetim paneli. */
export const isAdminRole = (r?: UserRole) => r === "Admin" || r === "AdminInstructor";
/** Ders panosu (kendi dersleri): Admin hariç herkes; bölüm başkanı kendi dersi varsa kullanır. */
export const hasCourses = (r?: UserRole) => r === "Instructor" || r === "AdminInstructor" || r === "DepartmentHead";
// [ROLLER]
export const isDeptHead = (r?: UserRole) => r === "DepartmentHead";
/** Bölüm paneli (/bolum): bölüm başkanı; dekanlık raporlama amacıyla. */
export const canSeeDepartments = (r?: UserRole) => r === "DepartmentHead" || r === "Admin" || r === "AdminInstructor";
/** Ders/rapor/dönem sayfalarını (en az okuma) görebilen roller: hepsi. */
export const canViewCourses = (r?: UserRole) => r !== undefined;
/** Rolün karşılık geldiği başlangıç sayfası. */
export const homePath = (r?: UserRole) => (r === "Admin" ? "/admin" : r === "DepartmentHead" ? "/bolum" : "/panel");

export const courseRoleLabel: Record<CourseRole, string> = { Responsible: "Sorumlu", Assistant: "Yardımcı" };

export const termStatusLabel: Record<TermStatus, string> = { Open: "Açık", Closed: "Kapalı", Archived: "Arşivli" };

/** İşlem kayıtlarındaki işlem adları. */
export const auditActionLabel: Record<string, string> = {
  UserCreated: "Kullanıcı eklendi",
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
  AssistantAssigned: "Yardımcı atandı",
  AssistantRemoved: "Yardımcı yetkisi kaldırıldı",
  InstructorsAssigned: "Öğretim elemanı atandı",
  CourseUpdated: "Ders bilgisi değiştirildi",
  CourseDeleted: "Ders silindi",
  TermOpened: "Dönem açıldı",
  TermReopened: "Dönem yeniden açıldı",
  TermClosed: "Dönem kapatıldı",
  TermArchived: "Dönem arşivlendi",
  DepartmentCreated: "Bölüm eklendi",
  DepartmentUpdated: "Bölüm düzenlendi",
  DepartmentHeadAssigned: "Bölüm başkanı atandı",
  FacultyUpdated: "Fakülte düzenlendi",
};

export const auditEntityLabel: Record<string, string> = {
  User: "Kullanıcı",
  Course: "Ders",
  CourseInstructor: "Ders yetkisi",
  Department: "Bölüm",
  Faculty: "Fakülte",
  AcademicTerm: "Akademik dönem",
  Auth: "Oturum",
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
