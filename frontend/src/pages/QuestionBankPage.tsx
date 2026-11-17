// [RAPOR] Soru bankası: tekrar kullanılan soruların dönem dönem başarısı, güçlük ve ayırt edicilik
import { useMemo, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course } from "../api/types";
import type { QuestionBank, QuestionBankItem } from "../api/raporTypes";
import { Alert, ErrorText, PageHeader, Spinner, StatTile } from "../components/ui";
import { examTypeLabel, fmt, semesterLabel } from "../lib/labels";

const BAR = "#60a5fa";
const LOW = "#dc2626";
const fixed2 = (n: number | null) => (n === null ? "—" : n.toFixed(2).replace(".", ","));

type Order = "usage" | "rate" | "recent";

export default function QuestionBankPage() {
  const { courseId } = useParams();
  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });
  const bank = useQuery({ queryKey: ["question-bank", courseId], queryFn: () => api.get<QuestionBank>(`/courses/${courseId}/question-bank`), staleTime: 0 });
  const [q, setQ] = useState("");
  const [order, setOrder] = useState<Order>("usage");
  const [onlyReused, setOnlyReused] = useState(false);
  const [open, setOpen] = useState<number | null>(null);

  const items = useMemo(() => {
    const needle = q.trim().toLocaleLowerCase("tr");
    const list = (bank.data?.items ?? []).filter((i) => (!needle || i.stem.toLocaleLowerCase("tr").includes(needle)) && (!onlyReused || i.usageCount > 1));
    return list.sort((a, b) =>
      order === "usage" ? b.usageCount - a.usageCount || b.id - a.id
      : order === "rate" ? a.averageCorrectRate - b.averageCorrectRate
      : b.id - a.id);
  }, [bank.data, q, order, onlyReused]);

  if (bank.isLoading || course.isLoading) return <Spinner />;
  if (bank.error) return <ErrorText error={bank.error} />;
  const c = course.data!;
  const b = bank.data!;

  return (
    <div>
      <Link to={`/ders/${c.id}`} className="no-print inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900"><span aria-hidden>←</span> {c.code} · {c.name}</Link>
      <PageHeader title="Soru bankası" subtitle={`${b.courseCode} · ${b.courseName} · aynı ders kodunun tüm dönemleri`} />

      <div className="mb-4">
        <Alert kind="info">
          Soru bankası yalnızca bu dersin öğretim elemanlarına açıktır; başka derslerin soruları görünmez. Sorular, "Sınav ile Otomatik Eşleştir" adımında Word dosyası yüklenen ve girişi tamamlanan sınavlardan otomatik eklenir;
          aynı soru sonraki dönemlerde tekrar kullanılırsa kullanım sayısı artar.
        </Alert>
      </div>

      <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-3">
        <StatTile label="Bankadaki soru" value={b.itemCount} />
        <StatTile label="Tekrar kullanılan" value={b.reusedCount} hint="Birden fazla sınavda yer alan" />
        <StatTile label="Toplam kullanım" value={b.items.reduce((n, i) => n + i.usageCount, 0)} />
      </div>

      {b.itemCount === 0 ? (
        <div className="card p-10 text-center text-sm text-stone-500">
          Bu ders kodu için henüz bankaya soru eklenmedi. Bir sınavın 5. adımında "Sınav ile Otomatik Eşleştir" ile soru dosyasını (.docx) yükleyip girişi tamamlayın.
        </div>
      ) : (
        <section className="card p-5">
          <div className="flex flex-wrap items-center gap-3">
            <input className="input max-w-xs" placeholder="Soru metninde ara…" value={q} onChange={(e) => setQ(e.target.value)} />
            <select className="input w-auto" value={order} onChange={(e) => setOrder(e.target.value as Order)}>
              <option value="usage">Kullanım sayısına göre</option>
              <option value="rate">Başarı oranına göre (düşükten)</option>
              <option value="recent">Son eklenene göre</option>
            </select>
            <label className="flex items-center gap-2 text-sm text-stone-600">
              <input type="checkbox" checked={onlyReused} onChange={(e) => setOnlyReused(e.target.checked)} /> Yalnızca tekrar kullanılanlar
            </label>
          </div>

          <div className="table-wrap mt-4">
            <table className="table">
              <thead>
                <tr><th>Soru</th><th className="text-right">Kullanım</th><th className="text-right">Ort. başarı</th><th>Dönem dönem başarı</th><th className="text-right">Güçlük (p)</th><th className="text-right">Ayırt edicilik (D)</th></tr>
              </thead>
              <tbody>
                {items.map((i) => <Row key={i.id} item={i} open={open === i.id} onToggle={() => setOpen(open === i.id ? null : i.id)} />)}
                {items.length === 0 && <tr><td colSpan={6} className="py-8 text-center text-stone-400">Aramanızla eşleşen soru yok.</td></tr>}
              </tbody>
            </table>
          </div>
        </section>
      )}
    </div>
  );
}

function Row({ item, open, onToggle }: { item: QuestionBankItem; open: boolean; onToggle: () => void }) {
  const last = item.usages[item.usages.length - 1];
  const stem = item.stem.length > 140 ? item.stem.slice(0, 140) + "…" : item.stem;
  return (
    <>
      <tr className="cursor-pointer" onClick={onToggle}>
        <td className="max-w-md">
          <div className="flex items-start gap-2">
            <span className={`mt-1 text-[10px] text-stone-400 transition ${open ? "rotate-90" : ""}`}>▶</span>
            <span className="whitespace-normal text-stone-800">{stem}</span>
          </div>
        </td>
        <td className="text-right tabular-nums">{item.usageCount}</td>
        <td className="text-right tabular-nums font-medium">%{fmt(item.averageCorrectRate, 1)}</td>
        <td>
          <div className="flex flex-wrap gap-1">
            {item.usages.map((u) => (
              <span key={u.examId} className="rounded bg-stone-100 px-1.5 py-0.5 text-[11px] tabular-nums text-stone-600"
                title={`${u.academicYear} ${semesterLabel[u.semester]} ${examTypeLabel[u.examType]} · ${u.questionNo}. soru`}>
                {u.academicYear.slice(2, 4)}/{u.academicYear.slice(7)} {semesterLabel[u.semester][0]} {examTypeLabel[u.examType][0]}{" "}
                <b style={{ color: u.correctRate < 40 ? LOW : undefined }}>%{fmt(u.correctRate, 0)}</b>
              </span>
            ))}
          </div>
        </td>
        <td className="text-right tabular-nums">{fixed2(last?.difficulty ?? null)}</td>
        <td className="text-right tabular-nums">{fixed2(last?.discrimination ?? null)}</td>
      </tr>
      {open && (
        <tr>
          <td colSpan={6} className="bg-stone-50/60">
            <div className="space-y-3 px-2 py-2">
              <p className="whitespace-pre-wrap text-sm text-stone-800">{item.stem}</p>
              {item.options.length > 0 && (
                <ul className="space-y-0.5 text-sm text-stone-600">{item.options.map((o, k) => <li key={k}>{o}</li>)}</ul>
              )}
              <div className="table-wrap bg-white">
                <table className="table tabular-nums">
                  <thead><tr><th>Akademik yıl</th><th>Dönem</th><th>Sınav</th><th className="text-right">Soru no</th><th className="text-right">Doğru %</th><th className="text-right">p</th><th className="text-right">D</th><th>Çıktı</th></tr></thead>
                  <tbody>
                    {item.usages.map((u) => (
                      <tr key={u.examId}>
                        <td>{u.academicYear}</td><td>{semesterLabel[u.semester]}</td><td>{examTypeLabel[u.examType]}</td>
                        <td className="text-right">{u.questionNo}{u.booklet && ` (${u.booklet})`}</td>
                        <td className="text-right">
                          <span className="inline-block h-1.5 w-10 rounded-full bg-stone-100 align-middle"><span className="block h-1.5 rounded-full" style={{ width: `${Math.min(100, u.correctRate)}%`, background: u.correctRate < 40 ? LOW : BAR }} /></span>{" "}
                          {fmt(u.correctRate, 1)}
                        </td>
                        <td className="text-right">{fixed2(u.difficulty)}</td><td className="text-right">{fixed2(u.discrimination)}</td>
                        <td>{u.outcomeCodes.join(", ") || "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="text-[11px] text-stone-400">p ve D, katılan öğrenci sayısı 20 ve üzeri olan sınavlarda hesaplanır; aksi halde "—" gösterilir.</p>
            </div>
          </td>
        </tr>
      )}
    </>
  );
}
