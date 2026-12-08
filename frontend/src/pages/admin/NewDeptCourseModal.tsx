// [ROLLER] Bölüm başkanının elle ders açması (tasarım A: tek sayfa). Bölüm, öğretim türü ve unvan sorulmaz; dönem yarıyıldan çıkar
// (tek yarıyıl Güz, çift Bahar). Öğretim elemanı ve yardımcı isteğe bağlıdır.
import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { DeptOverview } from "../../api/rolesTypes";
import type { Semester } from "../../api/types";
import { ErrorText, Modal } from "../../components/ui";
import { useToast } from "../../components/feedback";
import { semesterLabel } from "../../lib/labels";

export default function NewDeptCourseModal({ overview, year: fixedYear, semester, onClose }:
  { overview: DeptOverview; year: string | null; semester: Semester | null; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const years = Array.from(new Set([...(overview.terms ?? []).map((t) => t.year), ...overview.years])).sort().reverse();
  const [year, setYear] = useState(fixedYear ?? years[0] ?? "");
  // Seçili dönem Güz ise yalnızca tek, Bahar ise yalnızca çift yarıyıllar
  const options = [1, 2, 3, 4, 5, 6, 7, 8].filter((n) => semester === "Guz" ? n % 2 === 1 : semester === "Bahar" ? n % 2 === 0 : true);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [yy, setYy] = useState(options[0]);
  const [ects, setEcts] = useState("");
  const [resp, setResp] = useState<string>("");
  const [asst, setAsst] = useState<string>("");
  const instructors = overview.people.filter((p) => p.role === "Instructor" || p.role === "DepartmentHead");
  const assistants = overview.people.filter((p) => p.role === "Assistant");
  const ectsNum = ects.trim() === "" ? null : Number(ects.replace(",", "."));
  const valid = code.trim() && name.trim() && year && (ectsNum === null || (Number.isFinite(ectsNum) && ectsNum >= 0 && ectsNum <= 60));

  const save = useMutation({
    mutationFn: () => api.post("/department/courses", {
      year, code: code.trim(), name: name.trim(), curriculumSemester: yy, ects: ectsNum,
      userIds: resp ? [Number(resp)] : [], assistantUserIds: asst ? [Number(asst)] : [],
    }),
    onSuccess: () => {
      toast.success(`${code.trim().toUpperCase()} dersi ${year} ${semesterLabel[yy % 2 === 1 ? "Guz" : "Bahar"]} döneminde açıldı.`);
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      onClose();
    },
  });

  return (
    <Modal open title={`Yeni ders${fixedYear && semester ? ` · ${fixedYear} ${semesterLabel[semester]}` : ""}`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Dersi ekle</button>
      </>}>
      <div className="space-y-4">
        {!fixedYear && (
          <div>
            <label className="label">Akademik yıl</label>
            <select className="input" value={year} onChange={(e) => setYear(e.target.value)}>
              {years.map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </div>
        )}
        <div className="grid gap-3 sm:grid-cols-3">
          <div><label className="label">Ders kodu</label><input className="input font-mono uppercase" value={code} onChange={(e) => setCode(e.target.value)} placeholder="3301999" /></div>
          <div className="sm:col-span-2"><label className="label">Ders adı</label><input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Yapay Zekâya Giriş" /></div>
        </div>
        <div className="grid gap-3 sm:grid-cols-2">
          <div>
            <label className="label">Yarıyıl</label>
            <select className="input" value={yy} onChange={(e) => setYy(Number(e.target.value))}>
              {options.map((n) => <option key={n} value={n}>{n}. yarıyıl ({semesterLabel[n % 2 === 1 ? "Guz" : "Bahar"]})</option>)}
            </select>
          </div>
          <div><label className="label">AKTS (isteğe bağlı)</label><input className="input" inputMode="decimal" value={ects} onChange={(e) => setEcts(e.target.value)} placeholder="5" /></div>
        </div>
        <div>
          <label className="label">Sorumlu öğretim elemanı (isteğe bağlı)</label>
          <select className="input" value={resp} onChange={(e) => setResp(e.target.value)}>
            <option value="">Seçilmedi</option>
            {instructors.map((p) => <option key={p.userId} value={p.userId}>{p.displayName}</option>)}
          </select>
        </div>
        <div>
          <label className="label">Yardımcı (isteğe bağlı)</label>
          <select className="input" value={asst} onChange={(e) => setAsst(e.target.value)}>
            <option value="">Seçilmedi</option>
            {assistants.map((p) => <option key={p.userId} value={p.userId}>{p.displayName}</option>)}
          </select>
        </div>
        <p className="text-xs text-stone-500">Öğretim elemanı seçmeden de ekleyebilirsiniz; ders "Öğretim elemanı atanmamış" görünür ve sonra atanabilir.</p>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
