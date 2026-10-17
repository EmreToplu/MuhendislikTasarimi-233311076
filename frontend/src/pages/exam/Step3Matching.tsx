import { useMemo, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { MatchingData, MatchingRow, OpticalRecord } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { matchLabel } from "../../lib/labels";
import { StepFooter, type StepProps } from "./ExamWizardPage";

export default function Step3Matching({ exam, onDone, onBack }: StepProps) {
  const data = useQuery({
    queryKey: ["matching", exam.id],
    queryFn: () => api.get<MatchingData>(`/exams/${exam.id}/matching`),
    staleTime: 0,
  });
  // resultId → seçilen optik kaydı (null = sınava girmedi)
  const [edits, setEdits] = useState<Record<number, number | null>>({});

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/matching`, {
      matches: Object.entries(edits).map(([resultId, recordId]) => ({ resultId: Number(resultId), recordId })),
    }),
    onSuccess: onDone,
  });

  const d = data.data;
  const recordsById = useMemo(() => {
    const m = new Map<number, OpticalRecord>();
    d?.unusedRecords.forEach((r) => m.set(r.id, r));
    d?.students.forEach((s) => s.recordId && m.set(s.recordId, { id: s.recordId, studentNo: s.recordStudentNo ?? "", name: s.recordName ?? "", booklet: "" }));
    return m;
  }, [d]);

  if (exam.method === "OpenEnded") {
    return (
      <div className="card p-6">
        <h2>3. Öğrenci Listesi</h2>
        <div className="mt-4">
          <Alert kind="success">Açık uçlu sınavda optik eşleştirme gerekmez. Öğrenciler sınıf listesinden alındı.</Alert>
        </div>
        <StepFooter onBack={onBack}>
          <button className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>İleri →</button>
        </StepFooter>
      </div>
    );
  }

  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;

  const value = (row: MatchingRow) => (row.resultId in edits ? edits[row.resultId] : row.recordId);
  const usedIds = new Set(d!.students.map(value).filter((x): x is number => x != null));

  const unmatched = d!.students.filter((s) => s.recordId == null);
  const fuzzy = d!.students.filter((s) => s.matchType === "Fuzzy" || s.matchType === "Manual");
  const allGood = unmatched.length === 0 && fuzzy.length === 0;
  const matchedCount = d!.totalStudents - d!.unmatchedCount;

  const options = (row: MatchingRow) => {
    const current = value(row);
    const free = d!.unusedRecords.filter((r) => !usedIds.has(r.id) || r.id === current);
    const suggested = row.suggestions.filter((s) => free.some((f) => f.id === s.id));
    const rest = free.filter((f) => !suggested.some((s) => s.id === f.id));
    return { suggested, rest };
  };

  const renderSelect = (row: MatchingRow) => {
    const { suggested, rest } = options(row);
    const current = value(row);
    const currentRec = current != null ? recordsById.get(current) : undefined;
    return (
      <select className="input max-w-sm" value={current ?? ""}
        onChange={(e) => setEdits((x) => ({ ...x, [row.resultId]: e.target.value === "" ? null : Number(e.target.value) }))}>
        <option value="">— Sınava girmedi —</option>
        {currentRec && !suggested.some((s) => s.id === current) && !rest.some((r) => r.id === current) && (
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
    <div className="card p-6">
      <h2>3. Veri Eşleştirme</h2>
      <p className="mt-1 text-sm text-stone-600">
        Sınıf listesindeki her öğrenci, optik kaydıyla öğrenci numarasından otomatik eşleştirildi.
      </p>

      <div className="mt-5">
        {allGood ? (
          <Alert kind="success">
            <b>Tüm öğrenciler eşleşti ({matchedCount}/{d!.totalStudents}).</b>
          </Alert>
        ) : (
          <Alert kind="info">
            {matchedCount}/{d!.totalStudents} öğrenci eşleşti
            {d!.fuzzyCount > 0 && <> · <b>{d!.fuzzyCount}</b> öğrencinin numarası farklı yazılmış, otomatik düzeltildi</>}
            {unmatched.length > 0 && <> · <b>{unmatched.length}</b> öğrenci eşleşmedi</>}
          </Alert>
        )}
      </div>

      {fuzzy.length > 0 && (
        <section className="mt-6">
          <h3 className="mb-2 font-semibold text-brand-dark">Otomatik düzeltilen eşleşmeler — kontrol edin</h3>
          <div className="overflow-x-auto rounded-lg border border-stone-200">
            <table className="table">
              <thead><tr><th>Sınıf listesi</th><th>Optikteki kayıt</th><th>Durum</th></tr></thead>
              <tbody>
                {fuzzy.map((row) => (
                  <tr key={row.resultId}>
                    <td><div className="font-mono">{row.studentNo}</div><div className="text-xs text-stone-500">{row.fullName}</div></td>
                    <td>{renderSelect(row)}</td>
                    <td><span className="badge bg-sky-100 text-sky-800">{matchLabel[row.matchType]}</span></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {unmatched.length > 0 && (
        <section className="mt-6">
          <h3 className="mb-2 font-semibold text-brand-dark">Eşleşmeyen öğrenciler</h3>
          <p className="mb-2 text-sm text-stone-600">Optikte kaydı bulunamadı. Doğru kaydı seçin ya da “Sınava girmedi” olarak bırakın.</p>
          <div className="overflow-x-auto rounded-lg border border-stone-200">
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

      {d!.unusedRecords.length > 0 && (
        <div className="mt-6">
          <Alert kind="warning">
            Optikte olup sınıf listesinde bulunmayan {d!.unusedRecords.length} kayıt var:{" "}
            {d!.unusedRecords.slice(0, 6).map((r) => `${r.studentNo} (${r.name})`).join(", ")}
            {d!.unusedRecords.length > 6 && "…"}. Bu kayıtlar bir öğrenciye atanmazsa değerlendirmeye alınmaz.
          </Alert>
        </div>
      )}

      <div className="mt-4"><ErrorText error={save.error} /></div>
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}
