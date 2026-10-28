import { useMemo } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { MatchingData, MatchingRow, OpticalRecord } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { useConfirm } from "../../components/feedback";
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
  const confirm = useConfirm();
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

  // Tüm optik kayıtları: başlangıçta boşta olanlar + öğrencilere bağlı olanlar.
  // Bir öğrenci "Sınava girmedi" yapılınca bağlı olduğu kayıt serbest kalır ve sahipsiz listesine döner.
  const allRecords = useMemo<OpticalRecord[]>(() => {
    if (d.allRecords?.length) return d.allRecords;
    const m = new Map<number, OpticalRecord>();
    d.unusedRecords.forEach((r) => m.set(r.id, r));
    d.students.forEach((s) => s.recordId && m.set(s.recordId, { id: s.recordId, studentNo: s.recordStudentNo ?? "", name: s.recordName ?? "", booklet: "" }));
    return [...m.values()].sort((a, b) => a.studentNo.localeCompare(b.studentNo));
  }, [d]);
  const recordsById = useMemo(() => new Map(allRecords.map((r) => [r.id, r])), [allRecords]);

  const value = (row: MatchingRow) => (row.resultId in edits ? edits[row.resultId] : row.recordId);
  const usedIds = new Set(d.students.map(value).filter((x): x is number => x != null));
  const originallyUnused = new Set(d.unusedRecords.map((r) => r.id));
  /** Seçim listelerinde sunulacak boştaki kayıtlar (şu anki seçimlere göre) */
  const pool = allRecords.filter((r) => !usedIds.has(r.id));
  /** Sahipsiz bölümünde gösterilenler: şu an boşta olanlar + başta boşta olup sonradan atananlar */
  const orphanList = allRecords.filter((r) => !usedIds.has(r.id) || originallyUnused.has(r.id));

  const unmatched = d.students.filter((s) => s.recordId == null);
  /** Kaydedilirken hiçbir öğrenciye atanmamış optik kayıtları ve kaydı olmayan (G sayılacak) öğrenciler */
  const openRecords = pool;
  const absentNow = d.students.filter((s) => value(s) == null);

  /** Atanmamış optik kaydı varsa kullanıcıya sorar; onaylarsa kaydeder. */
  const saveWithCheck = async () => {
    if (openRecords.length > 0) {
      const ok = await confirm({
        title: `${openRecords.length} optik kaydı hiçbir öğrenciyle eşleşmedi`,
        message: (
          <div className="space-y-2">
            <p>Optik dosyada aşağıdaki {openRecords.length === 1 ? "kayıt" : "kayıtlar"} var ama sınıf listesindeki bir öğrenciye atanmadı. Devam ederseniz bu cevap kağıtları <b>değerlendirmeye alınmaz</b>.</p>
            <ul className="max-h-40 space-y-1 overflow-y-auto rounded-lg bg-amber-50 p-2 text-sm text-amber-900">
              {openRecords.map((r) => (
                <li key={r.id}><span className="font-mono">{r.studentNo || "—"}</span> · {r.name || "(isimsiz)"}{r.booklet && <span className="opacity-70"> · Kit. {r.booklet}</span>}</li>
              ))}
            </ul>
            {absentNow.length > 0 && (
              <p className="text-sm">Sınıf listesinde optik kaydı olmayan <b>{absentNow.length}</b> öğrenci “sınava girmedi” (G) sayılacak. Bu kayıtlardan biri o öğrencilere ait olabilir.</p>
            )}
            <p className="text-sm text-stone-500">Devam etmek istediğinize emin misiniz?</p>
          </div>
        ),
        confirmText: "Yine de devam et",
        cancelText: "Geri dön, eşleştir",
      });
      if (!ok) return;
    }
    save.mutate();
  };

  const fuzzy = d.students.filter((s) => s.matchType === "Fuzzy" || s.matchType === "Manual");
  const matchedCount = d.totalStudents - d.unmatchedCount;
  const allGood = unmatched.length === 0 && fuzzy.length === 0;

  const renderSelect = (row: MatchingRow) => {
    const current = value(row);
    const free = [...pool, ...(current != null && recordsById.has(current) ? [recordsById.get(current)!] : [])];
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
        {orphanList.length === 0 ? (
          <p className="mt-1 text-sm text-stone-500">Yok. Optikteki her kayıt bir öğrenciyle eşleşti.</p>
        ) : (
          <>
            <p className="mb-3 mt-1 text-sm text-stone-500">
              Bu kayıtlar bir öğrenciye atanmazsa değerlendirmeye alınmaz. Atamak için yukarıdaki listeden ilgili öğrencinin kaydını seçin.
            </p>
            <div className="flex flex-wrap gap-2">
              {orphanList.map((r) => {
                const assigned = usedIds.has(r.id);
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
        <button className="btn-primary" disabled={save.isPending} onClick={() => void saveWithCheck()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}
