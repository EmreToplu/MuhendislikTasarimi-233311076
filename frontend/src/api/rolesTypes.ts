// [ROLLER] Roller, organizasyon, dönem, denetim ve bölüm paneli tipleri.
import type { ExamMethod, ExamType, Semester, UserRole } from "./types";

export type CourseRole = "Responsible" | "Assistant";
export type TermStatus = "Open" | "Closed" | "Archived";

export interface Assistant {
  userId: number;
  displayName: string;
  email: string;
  staffNo: string;
  departmentName: string | null;
  assignedAt: string;
  assignedBy: string | null;
}
export interface AssistantCandidate {
  userId: number;
  displayName: string;
  email: string;
  staffNo: string;
  departmentName: string | null;
}

export interface Faculty { id: number; name: string; code: string }
export interface Department {
  id: number;
  facultyId: number;
  name: string;
  code: string;
  headUserId: number | null;
  headName: string | null;
  courseCount: number;
  userCount: number;
  bolognaUrl?: string | null;
  /** Pasif bölümde yeni ders açılamaz; mevcut veriler korunur. */
  isActive: boolean;
  /** Arka plandaki Bologna aktarımı: "Running" sürüyor, "Failed" son aktarım başarısız, null yok. */
  syncState?: "Running" | "Failed" | null;
  syncError?: string | null;
  syncDone?: number;
  syncTotal?: number;
  /** Running iken: null ders listesi okunuyor, "outcomes" dersler yazıldı, öğrenim çıktıları çekiliyor. */
  syncPhase?: "outcomes" | null;
}
/** [ROLLER] Bologna'dan çekilen bölüm ders kataloğu satırı. */
export interface CatalogOutcome { code: string; description: string; contribution: string }
export interface CatalogCourse {
  id: number; code: string; name: string; curriculumSemester: number; ects: number; courseType: string; coordinator: string;
  isEdited: boolean; outcomes: CatalogOutcome[];
  /** Ders açık mı (kapalı ders dönem için açılamaz). */
  isActive: boolean;
  /** Son Bologna aktarımında Bologna'da bulunamadı. */
  missingFromBologna: boolean;
}
/** missing: Bologna'da bulunamayan ve hâlâ açık olan derslerin kodları (başkana kapatılsın mı diye sorulur). */
export interface CatalogSyncResult { catalog: DepartmentCatalog; added: number; keptEdited: number; outcomeFailures: string[]; missing?: string[] | null }
export interface DepartmentCatalog { departmentId: number; departmentName: string; bolognaUrl: string | null; syncedAt: string | null; courses: CatalogCourse[] }
export interface Organization { faculty: Faculty; departments: Department[] }
export interface HeadCandidate { userId: number; displayName: string; email: string; role: UserRole; departmentId: number | null }

export interface AcademicTerm {
  id: number;
  year: string;
  semester: Semester;
  status: TermStatus;
  openedAt: string;
  closedAt: string | null;
  archivedAt: string | null;
  courseCount: number;
}

export interface AuditLog {
  id: number;
  at: string;
  userId: number | null;
  userName: string;
  action: string;
  entity: string;
  entityId: string | null;
  oldValue: string | null;
  newValue: string | null;
  reason: string | null;
  ip: string | null;
  departmentId: number | null;
  courseId?: number | null;
  courseName?: string | null;
  /** Varlığın okunur adı ("BIL101 … · Vize, 2026-2027 Güz"); bilinmiyorsa null */
  entityName?: string | null;
  /** Eski/yeni değerin Türkçe etiketli satırları */
  details?: { label: string; old: string | null; new: string | null }[];
}
/** [KAYIT] İşlem kayıtları süzgeç listeleri (kullanıcının kapsamında). */
export interface AuditFilters {
  actions: { value: string; label: string }[];
  courses: { id: number; label: string }[];
  departments: { id: number; label: string }[];
}
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }

export interface DeptInstructor { userId: number; displayName: string; email: string; role: CourseRole }
export interface DeptExam {
  examId: number;
  type: ExamType;
  method: ExamMethod;
  completedStep: number;
  isCompleted: boolean;
  studentCount: number;
  average: number | null;
  /** [RAPOR] gönderim durumu; canOpenReport false ise (Taslak) rapora bağlantı verilmez */
  reportStatus?: "Draft" | "Submitted" | "RevisionRequested";
  reportSubmittedAt?: string | null;
  canOpenReport?: boolean;
}
export interface DeptCourse {
  id: number;
  code: string;
  name: string;
  academicYear: string;
  semester: Semester;
  classLevel: string;
  instructors: DeptInstructor[];
  exams: DeptExam[];
  canEvaluateTerm: boolean;
  /** Müfredat yarıyılı (1–8); eski derslerde boş olabilir. */
  curriculumSemester?: number | null;
  /** Dersin dönemi dekanlıkça kapatılmış ya da arşivlenmiş. */
  termClosed?: boolean;
  /** Katalogda kapatılmış ders. */
  courseClosed?: boolean;
}
export interface DeptPerson { userId: number; displayName: string; email: string; role: UserRole }
/** Fakültedeki öğretim elemanı (başka bölümden atama). */
export interface FacultyPerson { userId: number; displayName: string; email: string; role: UserRole; departmentId: number | null; departmentName: string }
export interface DeptOverview {
  department: Department;
  facultyName: string;
  year: string;
  years: string[];
  courses: DeptCourse[];
  people: DeptPerson[];
  canAssign: boolean;
  /** "all" ya da "Guz" / "Bahar" / "Yaz" */
  semester?: string;
  /** Bölüm başkanı: katalogda olup seçili yıl/dönemde açılmamış dersler. */
  pending?: DeptCatalogPending[];
  /** Dönem süzgeci seçenekleri (yeniden eskiye). */
  terms?: DeptTermOption[];
}
export interface DeptTermOption { year: string; semester: Semester; courseCount: number; isCurrent: boolean }
export interface DeptCatalogPending {
  catalogCourseId: number; code: string; name: string; semester: Semester; curriculumSemester: number; ects: number;
  courseType: string; coordinator: string; matchedUserId: number | null; matchedName: string | null;
  year: string; termClosed: boolean;
  /** Ders katalogda kapalı: açılamaz, yalnızca "Kapalı dersler" seçilince görünür. */
  courseClosed?: boolean;
}
export interface BolognaSyncStatus {
  state: "Idle" | "Running" | "Succeeded" | "Failed"; kind: string | null; startedAt: string | null; finishedAt: string | null;
  error: string | null; done: number; total: number; result: CatalogSyncResult | null;
  /** Running iken: null ders listesi okunuyor, "outcomes" dersler yazıldı, öğrenim çıktıları çekiliyor. */
  phase?: "outcomes" | null;
}
