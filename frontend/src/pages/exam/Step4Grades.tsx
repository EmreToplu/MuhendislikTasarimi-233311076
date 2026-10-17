import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { GradeRow, GradesData, ProjectMode } from "../../api/types";
import { Alert, ErrorText, FileDrop, Modal, Spinner } from "../../components/ui";
import { fmt, parseNum, projectModeLabel } from "../../lib/labels";
import { StepFooter, type StepProps } from "./ExamWizardPage";

/** Düzenlenebilir satır (input değerleri metin olarak tutulur). */
interface EditRow {
  resultId: number;
  absent: boolean;
  manual: string;
  note: string;
  bonus: string;
  project: string;
  q: string[];
}

const toEdit = (r: GradeRow): EditRow => ({
  resultId: r.resultId,
  absent: r.absent,
  manual: r.manualScore === null ? "" : String(r.manualScore),
  note: r.manualNote ?? "",
  bonus: r.bonus ? String(r.bonus) : "",
  project: r.projectScore === null ? "" : String(r.projectScore),
  q: r.questionScores.map((x) => (x ? String(x) : "")),
});

/** Sunucudaki formülün aynısı (önizleme için). */
function finalScore(exam: number, mode: ProjectMode, weight: number, project: number | null, bonus: number) {
  const p = project ?? 0;
  let s = mode === "AddOnTop" ? exam + (p * weight) / 100 : mode === "Include" ? (exam * (100 - weight)) / 100 + (p * weight) / 100 : exam;
  s += bonus;
  return Math.round(Math.min(100, Math.max(0, s)) * 100) / 100;
}

export default function Step4Grades({ exam, onDone, onBack }: StepProps) {
  const qc = useQueryClient();
  const data = useQuery({
    queryKey: ["grades", exam.id],
    queryFn: () => api.get<GradesData>(`/exams/${exam.id}/grades`),
    staleTime: 0,
  });

  const [rows, setRows] = useState<EditRow[]>([]);
  const [mode, setMode] = useState<ProjectMode>("None");
  const [weight, setWeight] = useState("30");
  const [selected, setSelected] = useState<Set<number>>(new Set());
  const [bonusAmount, setBonusAmount] = useState("5");
  const [projectOpen, setProjectOpen] = useState(false);
  const [filter, setFilter] = useState("");

  useEffect(() => {
    if (!data.data) return;
    setRows(data.data.rows.map(toEdit));
    setMode(data.data.projectMode);
    if (data.data.projectWeight) setWeight(String(data.data.projectWeight));
  }, [data.data]);

  const d = data.data;
  const isOpen = d?.method === "OpenEnded";
  const byId = useMemo(() => new Map(d?.rows.map((r) => [r.resultId, r]) ?? []), [d]);
  const w = parseNum(weight) ?? 0;

  const computed = (e: EditRow) => {
    const src = byId.get(e.resultId)!;
    const raw = isOpen ? e.q.reduce((s, x) => s + (parseNum(x) ?? 0), 0) : src.rawScore;
    const manual = parseNum(e.manual);
    const final = e.absent ? 0 : finalScore(manual ?? raw, mode, w, parseNum(e.project), parseNum(e.bonus) ?? 0);
    return { raw: Math.round(raw * 100) / 100, final };
  };

  const update = (id: number, patch: Partial<EditRow>) => setRows((rs) => rs.map((r) => (r.resultId === id ? { ...r, ...patch } : r)));

  const applyBonus = (onlySelected: boolean) => {
    const amount = parseNum(bonusAmount) ?? 0;
    setRows((rs) => rs.map((r) => (onlySelected && !selected.has(r.resultId) ? r : { ...r, bonus: amount ? String(amount) : "" })));
  };

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/grades`, {
      projectMode: mode,
      projectWeight: mode === "None" ? 0 : w,
      rows: rows.map((e) => ({
        resultId: e.resultId,
        absent: e.absent,
        manualScore: parseNum(e.manual),
        manualNote: e.note || null,
        bonus: parseNum(e.bonus) ?? 0,
        projectScore: parseNum(e.project),
        questionScores: isOpen ? e.q.map((x) => parseNum(x) ?? 0) : null,
      })),
    }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["grades", exam.id] });
      onDone();
    },
  });

  if (data.isLoading || (d && rows.length === 0 && d.rows.length > 0)) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;

  const visible = rows.filter((r) => {
    if (!filter) return true;
    const src = byId.get(r.resultId)!;
    return src.studentNo.includes(filter) || src.fullName.toLocaleLowerCase("tr").includes(filter.toLocaleLowerCase("tr"));
  });
  const allSelected = visible.length > 0 && visible.every((r) => selected.has(r.resultId));
  const presentFinals = rows.filter((r) => !r.absent).map((r) => computed(r).final);
  const avg = presentFinals.length ? presentFinals.reduce((a, b) => a + b, 0) / presentFinals.length : 0;
  const invalidQ = isOpen && rows.some((r) => r.q.some((x, i) => { const n = parseNum(x); return n !== null && (n < 0 || n > d!.questionPoints[i]); }));

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2>4. {isOpen ? "Puan Girişi" : "Not Düzenleme"}</h2>
          <p className="mt-1 text-sm text-stone-600">
            {isOpen
              ? "Her öğrencinin her sorudan aldığı puanı girin."
              : "Ham puanlar cevap anahtarıyla otomatik hesaplandı. İtiraz veya iptal durumunda puanı elle düzeltebilirsiniz."}
          </p>
        </div>
        <div className="text-right text-sm text-stone-600">
          Sınıf ortalaması (önizleme): <b className="text-lg text-brand-dark">{fmt(avg)}</b>
        </div>
      </div>

      {/* Araç çubuğu */}
      <div className="mt-5 flex flex-wrap items-end gap-3 rounded-lg bg-stone-50 p-3">
        <div>
          <label className="label">Bonus puan</label>
          <div className="flex gap-2">
            <input className="input w-20" value={bonusAmount} onChange={(e) => setBonusAmount(e.target.value)} inputMode="decimal" />
            <button className="btn-outline" disabled={selected.size === 0} onClick={() => applyBonus(true)}>
              Seçili {selected.size > 0 ? `${selected.size} ` : ""}öğrenciye ekle
            </button>
            <button className="btn-outline" onClick={() => applyBonus(false)}>Tümüne ekle</button>
          </div>
        </div>
        <div className="ml-auto">
          <label className="label">Proje notu</label>
          <div className="flex items-center gap-2">
            {mode !== "None" && <span className="badge bg-brand-goldSoft text-brand-dark">{projectModeLabel[mode]} · etkisi {fmt(w)} puan</span>}
            <button className="btn-gold" onClick={() => setProjectOpen(true)}>+ Proje notu ekle</button>
            {mode !== "None" && <button className="btn-outline btn-sm" onClick={() => setMode("None")}>Kaldır</button>}
          </div>
        </div>
      </div>

      <div className="mt-4 flex items-center gap-3">
        <input className="input max-w-xs" placeholder="Öğrenci no veya ad ara…" value={filter} onChange={(e) => setFilter(e.target.value)} />
        <span className="text-xs text-stone-500">{rows.length} öğrenci · {rows.filter((r) => r.absent).length} girmedi</span>
      </div>

      <div className="mt-3 max-h-[60vh] overflow-auto rounded-lg border border-stone-200">
        <table className="table">
          <thead>
            <tr>
              <th className="w-8">
                <input type="checkbox" checked={allSelected} aria-label="Tümünü seç"
                  onChange={(e) => setSelected(e.target.checked ? new Set(visible.map((r) => r.resultId)) : new Set())} />
              </th>
              <th>Öğrenci No</th>
              <th>Ad Soyad</th>
              {isOpen ? (
                d!.questionPoints.map((p, i) => <th key={i} className="text-center">S{i + 1}<div className="font-normal normal-case">/{fmt(p)}</div></th>)
              ) : (
                <>
                  <th>Kit.</th>
                  <th className="text-center">D / Y / B</th>
                </>
              )}
              <th className="text-right">Ham</th>
              {!isOpen && <th>Düzeltme</th>}
              <th>Bonus</th>
              {mode !== "None" && <th>Proje</th>}
              <th className="text-right">Nihai</th>
              <th>Girmedi</th>
            </tr>
          </thead>
          <tbody>
            {visible.map((e) => {
              const src = byId.get(e.resultId)!;
              const c = computed(e);
              const manualSet = e.manual.trim() !== "";
              return (
                <tr key={e.resultId} className={e.absent ? "text-stone-400" : ""}>
                  <td>
                    <input type="checkbox" checked={selected.has(e.resultId)} aria-label="Seç"
                      onChange={(ev) => setSelected((s) => { const n = new Set(s); if (ev.target.checked) n.add(e.resultId); else n.delete(e.resultId); return n; })} />
                  </td>
                  <td className="font-mono">{src.studentNo}</td>
                  <td className="whitespace-nowrap">{src.fullName}</td>
                  {isOpen ? (
                    e.q.map((x, i) => {
                      const n = parseNum(x);
                      const bad = n !== null && (n < 0 || n > d!.questionPoints[i]);
                      return (
                        <td key={i} className="px-1">
                          <input className={`input w-14 px-1.5 text-center ${bad ? "border-red-400 bg-red-50" : ""}`} value={x} disabled={e.absent}
                            inputMode="decimal" onChange={(ev) => update(e.resultId, { q: e.q.map((y, j) => (j === i ? ev.target.value : y)) })} />
                        </td>
                      );
                    })
                  ) : (
                    <>
                      <td>{src.booklet ?? "—"}</td>
                      <td className="whitespace-nowrap text-center tabular-nums">
                        {e.absent ? "—" : <><span className="text-emerald-700">{src.correct}</span> / <span className="text-red-600">{src.wrong}</span> / {src.blank}</>}
                      </td>
                    </>
                  )}
                  <td className={`text-right tabular-nums ${manualSet ? "text-stone-400 line-through" : ""}`}>{e.absent ? "—" : fmt(c.raw)}</td>
                  {!isOpen && (
                    <td>
                      <div className="flex gap-1">
                        <input className={`input w-16 px-1.5 ${manualSet ? "border-amber-400 bg-amber-50" : ""}`} value={e.manual} disabled={e.absent}
                          inputMode="decimal" placeholder="—" onChange={(ev) => update(e.resultId, { manual: ev.target.value })} />
                        {manualSet && (
                          <input className="input w-32 px-1.5 text-xs" placeholder="Gerekçe (itiraz…)" value={e.note}
                            onChange={(ev) => update(e.resultId, { note: ev.target.value })} />
                        )}
                      </div>
                    </td>
                  )}
                  <td>
                    <input className="input w-14 px-1.5" value={e.bonus} disabled={e.absent} inputMode="decimal" placeholder="0"
                      onChange={(ev) => update(e.resultId, { bonus: ev.target.value })} />
                  </td>
                  {mode !== "None" && (
                    <td>
                      <input className="input w-16 px-1.5" value={e.project} disabled={e.absent} inputMode="decimal" placeholder="—"
                        onChange={(ev) => update(e.resultId, { project: ev.target.value })} />
                    </td>
                  )}
                  <td className="text-right text-base font-semibold tabular-nums text-brand-dark">{e.absent ? "G" : fmt(c.final)}</td>
                  <td className="text-center">
                    <input type="checkbox" checked={e.absent} aria-label="Sınava girmedi" onChange={(ev) => update(e.resultId, { absent: ev.target.checked })} />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      {mode !== "None" && (
        <p className="mt-2 text-xs text-stone-500">
          {mode === "AddOnTop"
            ? `Nihai = Sınav + Proje × ${fmt(w)}/100 + Bonus`
            : `Nihai = Sınav × ${fmt(100 - w)}/100 + Proje × ${fmt(w)}/100 + Bonus`}
          {" "}(en fazla 100)
        </p>
      )}

      <div className="mt-4 space-y-2">
        {invalidQ && <Alert kind="error">Bazı puanlar sorunun puan sınırını aşıyor (kırmızı hücreler).</Alert>}
        <ErrorText error={save.error} />
      </div>

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={save.isPending || invalidQ} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>

      <ProjectModal
        examId={exam.id}
        open={projectOpen}
        initialMode={mode === "None" ? "AddOnTop" : mode}
        initialWeight={weight}
        onClose={() => setProjectOpen(false)}
        onImported={async (m, wt) => {
          setMode(m);
          setWeight(wt);
          // Yalnızca proje notlarını tazele; ekrandaki diğer düzenlemeler korunur.
          const fresh = await api.get<GradesData>(`/exams/${exam.id}/grades`);
          const proj = new Map(fresh.rows.map((r) => [r.resultId, r.projectScore]));
          setRows((rs) => rs.map((r) => {
            const p = proj.get(r.resultId);
            return { ...r, project: p === null || p === undefined ? "" : String(p) };
          }));
        }}
      />
    </div>
  );
}

/** "Proje notu ekle": Excel (No, Ad Soyad, Proje Notu) + etki + yöntem. */
function ProjectModal({ examId, open, initialMode, initialWeight, onClose, onImported }: {
  examId: number;
  open: boolean;
  initialMode: ProjectMode;
  initialWeight: string;
  onClose: () => void;
  onImported: (mode: ProjectMode, weight: string) => void;
}) {
  const [file, setFile] = useState<File | null>(null);
  const [mode, setMode] = useState<ProjectMode>(initialMode);
  const [weight, setWeight] = useState(initialWeight);
  const [result, setResult] = useState<{ matched: number; unmatched: string[] } | null>(null);

  const w = parseNum(weight) ?? 0;
  const run = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      fd.append("file", file!);
      fd.append("mode", mode);
      fd.append("weight", String(w));
      return api.post<{ matched: number; unmatched: string[] }>(`/exams/${examId}/project-scores`, fd);
    },
    onSuccess: (r) => {
      setResult(r);
      onImported(mode, weight);
    },
  });

  const close = () => {
    setResult(null);
    setFile(null);
    onClose();
  };

  return (
    <Modal open={open} title="Proje notu ekle" onClose={close} wide
      footer={result ? <button className="btn-primary" onClick={close}>Tamam</button> : (
        <>
          <button className="btn-outline" onClick={close}>Vazgeç</button>
          <button className="btn-primary" disabled={!file || w <= 0 || w > 100 || run.isPending} onClick={() => run.mutate()}>Notları Ekle</button>
        </>
      )}>
      {result ? (
        <div className="space-y-3">
          <Alert kind="success"><b>{result.matched}</b> öğrencinin proje notu eklendi.</Alert>
          {result.unmatched.length > 0 && (
            <Alert kind="warning">Sınıf listesinde bulunamayan {result.unmatched.length} satır: {result.unmatched.join(", ")}</Alert>
          )}
        </div>
      ) : (
        <div className="space-y-5">
          <FileDrop label="Proje notları (.xlsx)" accept=".xlsx" file={file} onFile={setFile}
            hint="Sütunlar: Öğrenci No · Ad Soyad · Proje Notu (100 üzerinden)" />
          <div>
            <label className="label">Proje notunun etkisi (puan)</label>
            <input className="input w-28" value={weight} onChange={(e) => setWeight(e.target.value)} inputMode="decimal" />
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            {(["AddOnTop", "Include"] as const).map((m) => (
              <button key={m} type="button" onClick={() => setMode(m)}
                className={`rounded-xl border-2 p-4 text-left ${mode === m ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200"}`}>
                <div className="font-semibold text-brand-dark">{projectModeLabel[m]}</div>
                <div className="mt-1 text-sm text-stone-600">
                  {m === "AddOnTop"
                    ? `100 üzerinden proje notu ${fmt(w)} puana çevrilip sınav puanının üzerine eklenir. Örn: 60 + 80×${fmt(w)}/100 = ${fmt(60 + (80 * w) / 100)}`
                    : `Proje, sınavın ${fmt(w)} puanlık kısmını kapsar. Örn: 60×${fmt(100 - w)}/100 + 80×${fmt(w)}/100 = ${fmt((60 * (100 - w)) / 100 + (80 * w) / 100)}`}
                </div>
              </button>
            ))}
          </div>
          <ErrorText error={run.error} />
        </div>
      )}
    </Modal>
  );
}
