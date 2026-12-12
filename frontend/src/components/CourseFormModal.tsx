import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course, Semester } from "../api/types";
import type { Department } from "../api/rolesTypes"; // [ROLLER]
import { useAuth } from "../auth/AuthContext";
import { useToast } from "./feedback";
import { ErrorText, Modal } from "./ui";
import { currentAcademicYear } from "../lib/labels";

/** Seçilebilecek akademik yıllar: içinde bulunulan yılın 6 yıl öncesinden 1 yıl sonrasına (+ verilen yıl), yeniden eskiye. */
function yearOptions(extra: string[]): string[] {
  const start = Number(currentAcademicYear().slice(0, 4));
  const list = Array.from({ length: 8 }, (_, i) => `${start + 1 - i}-${start + 2 - i}`);
  return [...new Set([...list, ...extra.filter(Boolean)])].sort().reverse();
}

export const EDUCATION_TYPES = ["Normal Öğretim", "İkinci Öğretim", "Normal Öğretim / İkinci Öğretim"];
export const CLASS_LEVELS = ["1", "2", "3", "4", "Hazırlık", "Yüksek Lisans", "Doktora"];
export const TITLES = ["Prof. Dr.", "Doç. Dr.", "Dr. Öğr. Üyesi", "Öğr. Gör. Dr.", "Öğr. Gör.", "Arş. Gör. Dr.", "Arş. Gör."];

const LAST_DEPT = "sd_last_department";
const lastDept = () => {
  try {
    return localStorage.getItem(LAST_DEPT) ?? "";
  } catch {
    return "";
  }
};

/** Ders ekleme / düzenleme. Bölüm, öğretim türü, sınıf ve unvan Excel raporlarının başlığında kullanılır. */
export function CourseFormModal({ open, onClose, year, course, onSaved }: {
  open: boolean;
  onClose: () => void;
  year: string;
  course?: Course;
  /** Kaydedilen ders (panoda yeni dersin yılına/dönemine geçmek için). */
  onSaved?: (c: Course) => void;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const { user, refreshUser } = useAuth();
  const edit = Boolean(course);

  const init = () => ({
    code: course?.code ?? "",
    academicYear: course?.academicYear ?? year,
    name: course?.name ?? "",
    semester: (course?.semester ?? (new Date().getMonth() >= 1 && new Date().getMonth() <= 6 ? "Bahar" : "Guz")) as Semester,
    department: course?.department || lastDept(),
    departmentId: course?.departmentId ? String(course.departmentId) : "", // [ROLLER] "" = seçilmedi, "other" = listede yok
    educationType: course?.educationType || EDUCATION_TYPES[0],
    classLevel: course?.classLevel || "1",
    title: user?.title || "",
  });
  const [f, setF] = useState(init);
  useEffect(() => {
    if (open) setF(init());
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps

  const set = (patch: Partial<typeof f>) => setF((p) => ({ ...p, ...patch }));

  // [ROLLER] Bölüm listesi (fakülte tanımlı bölümler). Yeni derste kullanıcının bölümü / son kullanılan bölüm varsayılan seçilir.
  const depts = useQuery({ queryKey: ["org-departments"], queryFn: () => api.get<Department[]>("/organization/departments"), enabled: open });
  // Pasif bölümler yeni ders için listelenmez; düzenlenen dersin kendi bölümü pasif olsa da görünür.
  const deptList = (depts.data ?? []).filter((d) => d.isActive !== false || String(d.id) === f.departmentId);
  useEffect(() => {
    if (!open || !depts.data || f.departmentId) return;
    const key = (x: string) => x.trim().toLocaleLowerCase("tr");
    const byText = depts.data.find((d) => key(d.name) === key(f.department));
    const mine = depts.data.find((d) => d.id === user?.departmentId);
    const pick = byText ?? (edit ? undefined : mine);
    if (pick) setF((p) => ({ ...p, departmentId: String(pick.id), department: pick.name }));
    else if (edit && f.department) setF((p) => ({ ...p, departmentId: "other" }));
  }, [open, depts.data]); // eslint-disable-line react-hooks/exhaustive-deps
  const valid = f.code.trim() && f.name.trim() && f.department.trim() && f.title.trim();
  const useList = deptList.length > 0;
  // [ROLLER] Dersin bölümünü yalnızca bölüm başkanı değiştirir. Bölümü olan derste öğretim elemanı için salt okunur;
  // bölümü boş eski derste yalnızca kendi bölümü seçilebilir.
  const isHead = user?.role === "DepartmentHead";
  const deptLocked = edit && !isHead && Boolean(course?.departmentId);
  const deptOptions = edit && !isHead && !course?.departmentId ? deptList.filter((d) => d.id === user?.departmentId) : deptList;

  const save = useMutation({
    mutationFn: () => {
      const { departmentId, ...rest } = f;
      const id = departmentId && departmentId !== "other" ? Number(departmentId) : null;
      const body = { ...rest, departmentId: id };
      return edit ? api.put<Course>(`/courses/${course!.id}`, body) : api.post<Course>("/courses", body);
    },
    onSuccess: async (saved) => {
      try {
        localStorage.setItem(LAST_DEPT, f.department.trim());
      } catch {
        /* yoksay */
      }
      qc.invalidateQueries({ queryKey: ["courses"] });
      qc.invalidateQueries({ queryKey: ["years"] });
      if (course) qc.invalidateQueries({ queryKey: ["course", String(course.id)] });
      await refreshUser();
      toast.success(edit ? "Ders bilgileri güncellendi." : `${f.code.toUpperCase()} dersi oluşturuldu.`);
      onSaved?.(saved);
      onClose();
    },
  });

  return (
    <Modal open={open} title={edit ? "Ders bilgileri" : "Yeni Ders Ekle"} onClose={onClose} wide
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>
            {edit ? "Kaydet" : "Dersi Oluştur"}
          </button>
        </>
      }>
      <div className="space-y-5">
        <div className="grid grid-cols-3 gap-3">
          <div>
            <label className="label">Ders kodu</label>
            <input className="input uppercase" value={f.code} onChange={(e) => set({ code: e.target.value })} placeholder="BIL203" autoFocus={!edit} />
          </div>
          <div className="col-span-2">
            <label className="label">Ders adı</label>
            <input className="input" value={f.name} onChange={(e) => set({ name: e.target.value })} placeholder="Veri Yapıları" />
          </div>
        </div>
        <div className="grid grid-cols-3 gap-3">
          <div>
            <label className="label">Akademik yıl</label>
            <select className="input" value={f.academicYear} onChange={(e) => set({ academicYear: e.target.value })}>
              {yearOptions([f.academicYear, year]).map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </div>
          <div>
            <label className="label">Dönem</label>
            <select className="input" value={f.semester} onChange={(e) => set({ semester: e.target.value as Semester })}>
              <option value="Guz">Güz</option>
              <option value="Bahar">Bahar</option>
              <option value="Yaz">Yaz</option>
            </select>
          </div>
          <div>
            <label className="label">Sınıf</label>
            <select className="input" value={f.classLevel} onChange={(e) => set({ classLevel: e.target.value })}>
              {CLASS_LEVELS.map((c) => <option key={c} value={c}>{/^\d$/.test(c) ? `${c}. sınıf` : c}</option>)}
            </select>
          </div>
        </div>

        <div className="rounded-xl border border-stone-200 bg-stone-50/60 p-4">
          <p className="mb-3 text-xs text-stone-500">Bu bilgiler sınav analiz raporlarının (Excel) başlığında kullanılır.</p>
          <div className="grid gap-3 sm:grid-cols-2">
            <div className="sm:col-span-2">
              <label className="label">Bölüm</label>
              {deptLocked ? (
                <>
                  <input className="input bg-stone-100" value={f.department} readOnly disabled />
                  <p className="mt-1 text-xs text-stone-500">Dersin bölümünü yalnızca bölüm başkanı değiştirebilir.</p>
                </>
              ) : useList ? (
                <>
                  <select className="input" value={f.departmentId}
                    onChange={(e) => {
                      const v = e.target.value;
                      const d = deptList.find((x) => String(x.id) === v);
                      set({ departmentId: v, department: d ? d.name : v === "other" ? "" : f.department });
                    }}>
                    <option value="">Bölüm seçin…</option>
                    {deptOptions.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
                    {(!edit || isHead || Boolean(course?.departmentId)) && <option value="other">Listede yok (elle yaz)</option>}
                  </select>
                  {f.departmentId === "other" && (
                    <input className="input mt-2" value={f.department} onChange={(e) => set({ department: e.target.value })} placeholder="Bölüm adı" />
                  )}
                </>
              ) : (
                <input className="input" value={f.department} onChange={(e) => set({ department: e.target.value })} placeholder="Bilgisayar Mühendisliği" />
              )}
            </div>
            <div>
              <label className="label">Öğretim türü</label>
              <select className="input" value={f.educationType} onChange={(e) => set({ educationType: e.target.value })}>
                {EDUCATION_TYPES.map((t) => <option key={t}>{t}</option>)}
              </select>
            </div>
            <div>
              <label className="label">Unvanınız</label>
              <select className="input" value={f.title} onChange={(e) => set({ title: e.target.value })}>
                <option value="">Seçin…</option>
                {TITLES.map((t) => <option key={t}>{t}</option>)}
              </select>
            </div>
          </div>
        </div>
        {/* [YZ] Bologna'dan gelen ders bilgisi (salt okunur; yönetim panelindeki Bologna sekmesinden güncellenir) */}
        {edit && (course?.credit != null || course?.ects != null || course?.curriculumSemester != null) && (
          <div className="rounded-xl border border-stone-200 bg-stone-50/60 p-3 text-sm text-stone-600">
            <span className="mr-4">Kredi: <b>{course?.credit ?? "—"}</b></span>
            <span className="mr-4">AKTS: <b>{course?.ects ?? "—"}</b></span>
            <span>Müfredat dönemi: <b>{course?.curriculumSemester ?? "—"}</b></span>
          </div>
        )}
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
