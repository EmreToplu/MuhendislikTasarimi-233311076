import { useMemo } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { MatchingData, MatchingRow, OpticalRecord } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";
import { useDraft } from "./draft";

export default function Step3Matching(props: StepProps) {
  const { exam } = props;
  const data = useQuery({
    queryKey: ["matching", exam.id],
    queryFn: () => api.get<MatchingData>(`/exams/${exam.id}/matching`),
    enabled: exam.method === "MultipleChoice",
  });

  if (exam.method === "OpenEnded") return <OpenEndedInfo {...props} />;
  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  return <Matching {...props} d={data.data!} />;
}

function OpenEndedInfo({ exam, onDone, onBack }: StepProps) {
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/matching`, { matches: [] }),
    onSuccess: () => onDone(),
  });
  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={3} title="Öğrenci Listesi" />
      <div className="mt-5">
        <Alert kind="success">Açık uçlu sınavda optik eşleştirme gerekmez. Öğrenciler sınıf listesinden alındı.</Alert>
      </div>
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>İleri →</button>
      </StepFooter>
    </div>
  );
}

function Matching({ exam, d, onDone, onBack }: StepProps & { d: MatchingData }) {
  const qc = useQueryClient();
  // resultId → seçilen optik kaydı (null = sınava girmedi); adımlar arası korunur
  const [edits, setEdits, clearDraft] = useDraft<Record<number, number | null>>(`${exam.id}:matching`, () => ({}));

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/matching`, {
      matches: Object.entries(edits).map(([resultId, recordId]) => ({ resultId: Number(resultId), recordId })),
    }),
    onSuccess: async () => {
      clearDraft();
      qc.removeQueries({ queryKey: ["matching", exam.id] });
      qc.removeQueries({ queryKey: ["grades", exam.id] });
      await onDone();
    },
  });

  const recordsById = useMemo(() => {
    const m = new Map<number, OpticalRecord>();
    d.unusedRecords.forEach((r) => m.set(r.id, r));
    d.students.forEach((s) => s.recordId && m.set(s.recordId, { id: s.recordId, studentNo: s.recordStudentNo ?? "", name: s.recordName ?? "", booklet: "" }));
    return m;
  }, [d]);

  const value = (row: MatchingRow) => (row.resultId in edits ? edits[row.resultId] : row.recordId);
  const usedIds = new Set(d.students.map(value).filter((x): x is number => x != null));

  const unmatched = d.students.filter((s) => s.recordId == null);
  const fuzzy = d.students.filter((s) => s.matchType === "Fuzzy" || s.matchType === "Manual");
  const freeRecords = d.unusedRecords.filter((r) => !usedIds.has(r.id));
  const matchedCount = d.totalStudents - d.unmatchedCount;
  const allGood = unmatched.length === 0 && fuzzy.length === 0;

  const renderSelect = (row: MatchingRow) => {
    const current = value(row);
    const free = d.unusedRecords.filter((r) => !usedIds.has(r.id) || r.id === current);
    const suggested = row.suggestions.filter((s) => free.some((f) => f.id === s.id));
    const rest = free.filter((f) => !suggested.some((s) => s.id === f.id));
    const currentRec = current != null ? recordsById.get(current) : undefined;
    return (
      <select className="input max-w-sm" value={current ?? ""}
        onChange={(e) => setEdits((x) => ({ ...x, [row.resultId]: e.target.value === "" ? null : Number(e.target.value) }))}>
        <option value="">— Sınava girmedi —</option>
        {currentRec && !free.some((f) => f.id === current) && (
          <option value={currentRec.id}>{currentRec.studentNo} · {currentRec.name}</option>
        )}
        {suggested.length > 0 && (
          <optgroup label="Önerilenler">
            {suggested.map((r) => <option key={r.id} value={r.id}>{r.studentNo} · {r.name}</option>)}
          </optgroup>
        )}
        {rest.length > 0 && (
          <optgroup label="Diğer optik kayıtları">
            {rest.map((r) => <option key={r.id} value={r.id}>{r.studentNo} · {r.name}</option>)}
          </optgroup>
        )}
      </select>
    );
  };

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={3} title="Veri Eşleştirme">
        Sınıf listesindeki her öğrenci, optik kaydıyla öğrenci numarasından otomatik eşleştirildi.
      </StepHeader>

      <div className="mt-6">
        {allGood ? (
          <Alert kind="success"><b>Tüm öğrenciler eşleşti ({matchedCount}/{d.totalStudents}).</b></Alert>
        ) : (
          <Alert kind="info">
            <b>{matchedCount}/{d.totalStudents}</b> öğrenci eşleşti
            {d.fuzzyCount > 0 && <> · <b>{d.fuzzyCount}</b> öğrencinin numarası optikte farklı okunmuş, otomatik düzeltildi</>}
            {unmatched.length > 0 && <> · <b>{unmatched.length}</b> öğrenci eşleşmedi</>}
          </Alert>
        )}
      </div>

      {fuzzy.length > 0 && (
        <section className="mt-8">
          <h3 className="font-semibold text-stone-900">Otomatik düzeltilen eşleşmeler</h3>
          <p className="mb-3 mt-1 text-sm text-stone-500">
            Numarası tek hane farklı (ya da bir hanesi eksik/fazla) okunan ve başka benzer adayı olmayan kayıtlar eşleştirildi. Yanlışsa değiştirin.
          </p>
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Sınıf listesi</th><th>Optikteki kayıt</th><th>Neden eşleşti?</th></tr></thead>
              <tbody>
                {fuzzy.map((row) => (
                  <tr key={row.resultId}>
                    <td><div className="font-mono text-stone-900">{row.studentNo}</div><div className="text-xs text-stone-500">{row.fullName}</div></td>
                    <td>{renderSelect(row)}</td>
                    <td className="text-sm text-stone-600">{row.matchNote ?? "Elle eşleştirildi."}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {unmatched.length > 0 && (
        <section className="mt-8">
          <h3 className="font-semibold text-stone-900">Eşleşmeyen öğrenciler</h3>
          <p className="mb-3 mt-1 text-sm text-stone-500">Optikte kaydı bulunamadı. Doğru kaydı seçin ya da “Sınava girmedi” olarak bırakın.</p>
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Öğrenci No</th><th>Ad Soyad</th><th>Optik kaydı</th></tr></thead>
              <tbody>
                {unmatched.map((row) => (
                  <tr key={row.resultId}>
                    <td className="font-mono">{row.studentNo}</td>
                    <td>{row.fullName}</td>
                    <td>{renderSelect(row)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {/* Optikte olup sınıf listesinde bulunmayan kayıtlar */}
      <section className="mt-8">
        <h3 className="font-semibold text-stone-900">Sınıf listesinde olmayan optik kayıtları</h3>
        {d.unusedRecords.length === 0 ? (
          <p className="mt-1 text-sm text-stone-500">Yok. Optikteki her kayıt bir öğrenciyle eşleşti.</p>
        ) : (
          <>
            <p className="mb-3 mt-1 text-sm text-stone-500">
              Bu kayıtlar bir öğrenciye atanmazsa değerlendirmeye alınmaz. Atamak için yukarıdaki listeden ilgili öğrencinin kaydını seçin.
            </p>
            <div className="flex flex-wrap gap-2">
              {d.unusedRecords.map((r) => {
                const assigned = !freeRecords.some((f) => f.id === r.id);
                return (
                  <span key={r.id} className={`inline-flex items-center gap-2 rounded-lg border px-3 py-1.5 text-sm ${
                    assigned ? "border-emerald-200 bg-emerald-50 text-emerald-800" : "border-amber-200 bg-amber-50 text-amber-900"
                  }`}>
                    <span className="font-mono">{r.studentNo || "—"}</span>
                    <span>{r.name || "(isimsiz)"}</span>
                    {r.booklet && <span className="text-xs opacity-70">Kit. {r.booklet}</span>}
                    {assigned && <span className="text-xs">✓ atandı</span>}
                  </span>
                );
              })}
            </div>
          </>
        )}
      </section>

      <div className="mt-4"><ErrorText error={save.error} /></div>
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}
