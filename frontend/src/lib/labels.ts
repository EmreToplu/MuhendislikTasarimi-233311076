import type { ExamMethod, ExamType, GradeRange, MatchStatus, ProjectMode, Semester, UserRole } from "../api/types";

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

export const roleLabel: Record<UserRole, string> = {
  Admin: "Admin",
  AdminInstructor: "Admin + Öğretim Üyesi",
  Instructor: "Öğretim Üyesi",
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

export const isAdminRole = (r?: UserRole) => r === "Admin" || r === "AdminInstructor";
export const hasCourses = (r?: UserRole) => r === "Instructor" || r === "AdminInstructor";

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
