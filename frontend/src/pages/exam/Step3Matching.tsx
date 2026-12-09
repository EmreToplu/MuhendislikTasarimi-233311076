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
    enabled: exam.method !== "OpenEnded",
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
      // Kullanıcının seçtiği/onayladığı her eşleşme açıkça onaylıdır; onaylanmayan öneriler hiç gönderilmez
      matches: Object.entries(edits).map(([resultId, recordId]) => ({ resultId: Number(resultId), recordId, confirmed: true })),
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
  // [SINAV] Hatalı (okunamayan/eksik/rakam dışı) numaralı optik kayıtları: elle bir öğrenciye atanır.
  // orphanList bunları dışlar; bu yüzden ondan önce tanımlanmalı (önce kullanılınca 3. adım beyaz ekran veriyordu).
  const invalidRecords = d.invalidRecords ?? [];
  const invalidIds = new Set(invalidRecords.map((r) => r.id));
  const usedIds = new Set(d.students.map(value).filter((x): x is number => x != null));
  const originallyUnused = new Set(d.unusedRecords.map((r) => r.id));
  /** Seçim listelerinde sunulacak boştaki kayıtlar (şu anki seçimlere göre) */
  const pool = allRecords.filter((r) => !usedIds.has(r.id));
  /** Sahipsiz bölümünde gösterilenler: şu an boşta olanlar + başta boşta olup sonradan atananlar */
  const orphanList = allRecords.filter((r) => (!usedIds.has(r.id) || originallyUnused.has(r.id)) && !invalidIds.has(r.id));

  // [SINAV] Şüpheli eşleşmeler öneri olarak gelir: onay kutusuyla uygulanır, onaylanmayan uygulanmaz
  const suggestionRows = d.students.filter((s) => s.recordId == null && s.suggested);
  const suggestionIds = new Set(suggestionRows.map((s) => s.resultId));
  const approved = (row: MatchingRow) => row.suggested != null && edits[row.resultId] === row.suggested.id;
  const setApproved = (row: MatchingRow, on: boolean) =>
    setEdits((x) => {
      const n = { ...x };
      if (on && row.suggested) n[row.resultId] = row.suggested.id;
      else delete n[row.resultId];
      return n;
    });
  const approveAll = () =>
    setEdits((x) => ({ ...x, ...Object.fromEntries(suggestionRows.filter((r) => !(r.resultId in x) || x[r.resultId] == null).map((r) => [r.resultId, r.suggested!.id])) }));
  const clearApprovals = () =>
    setEdits((x) => Object.fromEntries(Object.entries(x).filter(([id]) => !suggestionIds.has(Number(id)))));
  const pendingSuggestions = suggestionRows.filter((r) => !approved(r)).length;

  const ownerOf = (recordId: number) => d.students.find((st) => value(st) === recordId);
  const assignable = d.students.filter((st) => value(st) == null);
  const assignInvalid = (recordId: number, resultId: number | null) =>
    setEdits((x) => {
      const n = { ...x };
      const prev = ownerOf(recordId);
      if (prev) n[prev.resultId] = null;
      if (resultId != null) n[resultId] = recordId;
      return n;
    });

  const unmatched = d.students.filter((s) => s.recordId == null && !suggestionIds.has(s.resultId));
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
        Sınıf listesindeki her öğrenci, optik kaydıyla öğrenci numarasından otomatik eşleştirildi. Numarası birebir tutmayan (şüpheli) eşleşmeler onayınız olmadan birleştirilmez.
      </StepHeader>

      <div data-tour="eslesme" className="mt-6">
        {allGood ? (
          <Alert kind="success"><b>Tüm öğrenciler eşleşti ({matchedCount}/{d.totalStudents}).</b></Alert>
        ) : (
          <Alert kind="info">
            <b>{matchedCount}/{d.totalStudents}</b> öğrenci eşleşti
            {d.fuzzyCount > 0 && <> · <b>{d.fuzzyCount}</b> öğrencinin numarası optikte farklı okunmuş, otomatik düzeltilmişti</>}
            {suggestionRows.length > 0 && <> · <b>{suggestionRows.length}</b> şüpheli eşleşme onayınızı bekliyor</>}
            {unmatched.length > 0 && <> · <b>{unmatched.length}</b> öğrenci eşleşmedi</>}
            {invalidRecords.length > 0 && <> · <b>{invalidRecords.length}</b> optik kaydının numarası hatalı</>}
          </Alert>
        )}
      </div>

      {suggestionRows.length > 0 && (
        <section className="mt-8">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div>
              <h3 className="font-semibold text-stone-900">Şüpheli eşleşme önerileri</h3>
              <p className="mt-1 text-sm text-stone-500">
                Öğrenci numarası optikte farklı okunmuş ya da yalnızca isim tutmuş kayıtlar. Doğru olanları onaylayın; onaylanmayan öneri uygulanmaz ve öğrenci “sınava girmedi” kalır.
              </p>
            </div>
            <div className="flex gap-2">
              <button className="btn-gold btn-sm" disabled={pendingSuggestions === 0} onClick={approveAll}>Tüm önerileri onayla</button>
              <button className="btn-outline btn-sm" disabled={pendingSuggestions === suggestionRows.length} onClick={clearApprovals}>Onayları kaldır</button>
            </div>
          </div>
          <div className="table-wrap mt-3">
            <table className="table">
              <thead><tr><th className="w-24 text-center">Onayla</th><th>Sınıf listesi</th><th>Önerilen optik kaydı</th><th>Neden önerildi?</th></tr></thead>
              <tbody>
                {suggestionRows.map((row) => (
                  <tr key={row.resultId} className={approved(row) ? "bg-emerald-50/50" : ""}>
                    <td className="text-center">
                      <input type="checkbox" className="h-4 w-4 accent-orange-500" checked={approved(row)} onChange={(e) => setApproved(row, e.target.checked)}
                        aria-label={`${row.studentNo} önerisini onayla`} />
                    </td>
                    <td><div className="font-mono text-stone-900">{row.studentNo}</div><div className="text-xs text-stone-500">{row.fullName}</div></td>
                    <td><div className="font-mono text-stone-900">{row.suggested!.studentNo || "—"}</div><div className="text-xs text-stone-500">{row.suggested!.name || "(isimsiz)"}{row.suggested!.booklet && ` · Kit. ${row.suggested!.booklet}`}</div></td>
                    <td className="text-sm text-stone-600">{row.suggestedNote}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {fuzzy.length > 0 && (
        <section className="mt-8">
          <h3 className="font-semibold text-stone-900">Onaylanan / otomatik düzeltilen eşleşmeler</h3>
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

      {/* [SINAV] Hatalı numaralı kayıtlar: ayrı listelenir, elle bir öğrenciye atanabilir */}
      {invalidRecords.length > 0 && (
        <section className="mt-8">
          <h3 className="font-semibold text-stone-900">Hatalı numaralı optik kayıtları</h3>
          <p className="mb-3 mt-1 text-sm text-stone-500">
            Öğrenci numarası okunamamış, eksik ya da rakam dışı karakter içeren kayıtlar. Cevap kağıdının kime ait olduğunu belirleyip bir öğrenciye atayın; atanmazsa değerlendirmeye alınmaz.
          </p>
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Okunan numara</th><th>Ad (optik)</th><th>Kit.</th><th>Sorun</th><th>Öğrenciye ata</th></tr></thead>
              <tbody>
                {invalidRecords.map((r) => {
                  const owner = ownerOf(r.id);
                  return (
                    <tr key={r.id}>
                      <td className="font-mono text-red-700">{r.studentNoRaw ? r.studentNoRaw.replace(/ /g, "·") : "—"}</td>
                      <td>{r.name || "(isimsiz)"}</td>
                      <td className="text-center">{r.booklet || "—"}</td>
                      <td className="text-sm text-stone-600">{r.reason}</td>
                      <td>
                        <select className="input max-w-xs" value={owner?.resultId ?? ""}
                          onChange={(e) => assignInvalid(r.id, e.target.value === "" ? null : Number(e.target.value))}>
                          <option value="">— Atanmadı —</option>
                          {owner && <option value={owner.resultId}>{owner.studentNo} · {owner.fullName}</option>}
                          {assignable.map((st) => <option key={st.resultId} value={st.resultId}>{st.studentNo} · {st.fullName}</option>)}
                        </select>
                      </td>
                    </tr>
                  );
                })}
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
