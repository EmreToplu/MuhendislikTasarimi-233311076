import { useEffect, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AnswerKeyData, BookletKey } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { fmt, parseNum } from "../../lib/labels";
import { StepFooter, type StepProps } from "./ExamWizardPage";

const CHOICES = ["A", "B", "C", "D", "E"];
const BOOKLETS = ["A", "B", "C", "D"];

export default function Step2AnswerKey(props: StepProps) {
  const { exam } = props;
  const data = useQuery({
    queryKey: ["answer-key", exam.id],
    queryFn: () => api.get<AnswerKeyData>(`/exams/${exam.id}/answer-key`),
    staleTime: 0,
  });
  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  return exam.method === "MultipleChoice"
    ? <McAnswerKey {...props} data={data.data!} />
    : <OpenEndedQuestions {...props} data={data.data!} />;
}

// ===================================================================== Çoktan seçmeli

function resize(arr: string[], n: number) {
  return Array.from({ length: n }, (_, i) => arr[i] ?? "");
}

function McAnswerKey({ exam, data, onDone, onBack }: StepProps & { data: AnswerKeyData }) {
  const [totalPoints, setTotalPoints] = useState(String(data.totalPoints || 100));
  const [questionCount, setQuestionCount] = useState(data.questionCount || data.detectedQuestionCount || 20);
  const [bookletCount, setBookletCount] = useState(Math.max(1, data.bookletCount));
  const [keys, setKeys] = useState<BookletKey[]>(data.keys);
  const [active, setActive] = useState("A");
  const [fromOptical, setFromOptical] = useState(false);

  // Kitapçık / soru sayısı değişince anahtar dizilerini uyarla
  useEffect(() => {
    setKeys((prev) =>
      BOOKLETS.slice(0, bookletCount).map((b) => ({
        booklet: b,
        answers: resize(prev.find((k) => k.booklet === b)?.answers ?? [], questionCount),
      })),
    );
    if (BOOKLETS.indexOf(active) >= bookletCount) setActive("A");
  }, [bookletCount, questionCount]);

  /** "Optikten Seç": optikteki CEVAPANAHTARI satırlarını forma doldurur (sonra elle düzenlenebilir). */
  const fillFromOptical = () => {
    const ok = data.opticalKeys;
    const qc = Math.max(...ok.map((k) => k.answers.length));
    const bc = Math.min(4, Math.max(1, ok.length));
    setQuestionCount(qc);
    setBookletCount(bc);
    setKeys(BOOKLETS.slice(0, bc).map((b, i) => ({
      booklet: b,
      answers: resize((ok.find((k) => k.booklet === b) ?? ok[i])?.answers ?? [], qc),
    })));
    setFromOptical(true);
  };

  const setAnswer = (q: number, value: string) =>
    setKeys((prev) => prev.map((k) => (k.booklet === active ? { ...k, answers: k.answers.map((a, i) => (i === q ? value : a)) } : k)));

  const current = keys.find((k) => k.booklet === active) ?? keys[0];
  const missing = keys.flatMap((k) => k.answers.map((a, i) => (a === "" ? `${k.booklet}${i + 1}` : null)).filter(Boolean));
  const tp = parseNum(totalPoints);

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/answer-key`, { totalPoints: tp, questionCount, bookletCount, keys }),
    onSuccess: onDone,
  });

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2>2. Cevap Anahtarı</h2>
          <p className="mt-1 text-sm text-stone-600">Her kitapçık için doğru şıkları girin. İptal edilen soruda birden fazla şık doğru kabul edilebilir.</p>
        </div>
        <button className="btn-gold" onClick={fillFromOptical} disabled={data.opticalKeys.length === 0}
          title={data.opticalKeys.length === 0 ? "Optik dosyada cevap anahtarı satırı bulunamadı" : ""}>
          ⤓ Optikten Seç
        </button>
      </div>

      {fromOptical && (
        <div className="mt-4">
          <Alert kind="success">Optikteki {data.opticalKeys.length} cevap anahtarı forma dolduruldu. Kontrol edip gerekirse düzenleyin.</Alert>
        </div>
      )}

      <div className="mt-5 grid max-w-2xl grid-cols-3 gap-4">
        <div>
          <label className="label">Toplam puan</label>
          <input className="input" value={totalPoints} onChange={(e) => setTotalPoints(e.target.value)} inputMode="decimal" />
        </div>
        <div>
          <label className="label">Soru sayısı</label>
          <input className="input" type="number" min={1} max={200} value={questionCount}
            onChange={(e) => setQuestionCount(Math.max(1, Math.min(200, Number(e.target.value) || 1)))} />
        </div>
        <div>
          <label className="label">Kitapçık sayısı</label>
          <select className="input" value={bookletCount} onChange={(e) => setBookletCount(Number(e.target.value))}>
            {[1, 2, 3, 4].map((n) => <option key={n} value={n}>{n} ({BOOKLETS.slice(0, n).join(", ")})</option>)}
          </select>
        </div>
      </div>
      {tp !== null && tp > 0 && (
        <p className="mt-2 text-xs text-stone-500">Soru başına {fmt(tp / questionCount)} puan · Yanlış doğruyu götürmez.</p>
      )}

      {/* Kitapçık sekmeleri */}
      <div className="mt-6 flex gap-1 border-b border-stone-200">
        {keys.map((k) => {
          const empty = k.answers.filter((a) => a === "").length;
          return (
            <button key={k.booklet} onClick={() => setActive(k.booklet)}
              className={`-mb-px rounded-t-lg border px-4 py-2 text-sm font-medium ${
                active === k.booklet ? "border-stone-200 border-b-white bg-white text-brand-dark" : "border-transparent text-stone-500 hover:text-brand-dark"
              }`}>
              {k.booklet} Kitapçığı {empty > 0 && <span className="ml-1 text-xs text-amber-700">({empty} boş)</span>}
            </button>
          );
        })}
      </div>

      {current && (
        <>
          <QuickEntry key={`${active}-${current.answers.join(",")}`} answers={current.answers}
            onApply={(arr) => setKeys((prev) => prev.map((k) => (k.booklet === active ? { ...k, answers: resize(arr, questionCount) } : k)))} />
          <div className="mt-3 grid gap-x-8 gap-y-1 md:grid-cols-2">
            {current.answers.map((a, i) => (
              <QuestionRow key={`${active}-${i}`} no={i + 1} value={a} onChange={(v) => setAnswer(i, v)} />
            ))}
          </div>
        </>
      )}

      <div className="mt-5 space-y-2">
        {missing.length > 0 && (
          <Alert kind="info">{missing.length} soru için doğru cevap seçilmedi ({missing.slice(0, 8).join(", ")}{missing.length > 8 ? "…" : ""}).</Alert>
        )}
        <ErrorText error={save.error} />
      </div>

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={missing.length > 0 || !tp || tp <= 0 || save.isPending} onClick={() => save.mutate()}>
          Kaydet ve İlerle →
        </button>
      </StepFooter>
    </div>
  );
}

/** Tek soru: A–E düğmeleri + iptal (çoklu doğru / herkese doğru). */
function QuestionRow({ no, value, onChange }: { no: number; value: string; onChange: (v: string) => void }) {
  const [cancelled, setCancelled] = useState(value.length > 1 || value === "*");
  const all = value === "*";

  const click = (c: string) => {
    if (!cancelled) return onChange(value === c ? "" : c);
    const set = new Set(all ? [] : value.split(""));
    if (set.has(c)) set.delete(c);
    else set.add(c);
    onChange(CHOICES.filter((x) => set.has(x)).join(""));
  };

  const toggleCancel = () => {
    if (cancelled) onChange(all ? "" : value.slice(0, 1));
    setCancelled(!cancelled);
  };

  return (
    <div className={`flex items-center gap-2 rounded-md px-2 py-1 ${value === "" ? "bg-amber-50" : ""}`}>
      <span className="w-8 text-right text-sm font-semibold tabular-nums text-stone-500">{no}.</span>
      <div className="flex gap-1">
        {CHOICES.map((c) => {
          const on = all || value.includes(c);
          return (
            <button key={c} type="button" onClick={() => click(c)} disabled={all}
              className={`h-8 w-8 rounded-full border text-sm font-semibold transition ${
                on ? "border-brand-dark bg-brand-dark text-white" : "border-stone-300 bg-white text-stone-600 hover:border-brand-goldDark"
              } ${all ? "opacity-60" : ""}`}>
              {c}
            </button>
          );
        })}
      </div>
      <label className="ml-2 flex items-center gap-1 text-xs text-stone-500" title="İptal edilen soru: birden fazla şık doğru kabul edilir">
        <input type="checkbox" checked={cancelled} onChange={toggleCancel} /> İptal
      </label>
      {cancelled && (
        <label className="flex items-center gap-1 text-xs text-stone-500">
          <input type="checkbox" checked={all} onChange={(e) => onChange(e.target.checked ? "*" : "")} /> Herkese doğru
        </label>
      )}
    </div>
  );
}

/** Anahtarı tek satırda yazıp yapıştırmak için: "ABCDA EBC…" */
function QuickEntry({ answers, onApply }: { answers: string[]; onApply: (a: string[]) => void }) {
  const [text, setText] = useState(answers.map((a) => (a.length === 1 ? a : a === "" ? " " : "?")).join("").trimEnd());
  return (
    <div className="mt-4 flex flex-wrap items-center gap-2">
      <label className="text-sm text-stone-600">Hızlı giriş:</label>
      <input className="input max-w-md font-mono uppercase tracking-widest" value={text} placeholder="ABCDAEBC…"
        onChange={(e) => setText(e.target.value.toUpperCase())} />
      <button className="btn-outline btn-sm" type="button"
        onClick={() => onApply(text.split("").map((c) => (CHOICES.includes(c) ? c : "")))}>
        Uygula
      </button>
    </div>
  );
}

// ===================================================================== Açık uçlu

function OpenEndedQuestions({ exam, data, onDone, onBack }: StepProps & { data: AnswerKeyData }) {
  const [count, setCount] = useState(data.questionCount || 5);
  const [points, setPoints] = useState<string[]>(
    data.questionPoints.length ? data.questionPoints.map(String) : Array.from({ length: count }, () => "20"),
  );

  useEffect(() => {
    setPoints((p) => Array.from({ length: count }, (_, i) => p[i] ?? ""));
  }, [count]);

  const nums = points.map(parseNum);
  const valid = nums.every((n) => n !== null && n > 0);
  const total = nums.reduce<number>((s, n) => s + (n ?? 0), 0);

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/answer-key`, {
      totalPoints: total, questionCount: count, bookletCount: 1, keys: [], questionPoints: nums,
    }),
    onSuccess: onDone,
  });

  const distribute = () => setPoints(Array.from({ length: count }, () => String(Math.round((100 / count) * 100) / 100)));

  return (
    <div className="card p-6">
      <h2>2. Sorular</h2>
      <p className="mt-1 text-sm text-stone-600">Soru sayısını ve her sorunun kaç puan olduğunu girin.</p>
      <div className="mt-5 flex flex-wrap items-end gap-4">
        <div className="w-40">
          <label className="label">Soru sayısı</label>
          <input className="input" type="number" min={1} max={50} value={count}
            onChange={(e) => setCount(Math.max(1, Math.min(50, Number(e.target.value) || 1)))} />
        </div>
        <button className="btn-outline" type="button" onClick={distribute}>100 puanı eşit dağıt</button>
        <div className={`text-sm ${Math.abs(total - 100) < 0.01 ? "text-emerald-700" : "text-amber-700"}`}>
          Toplam: <b>{fmt(total)}</b> puan
        </div>
      </div>
      <div className="mt-5 grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-6">
        {points.map((p, i) => (
          <div key={i}>
            <label className="label">{i + 1}. soru</label>
            <input className="input" inputMode="decimal" value={p}
              onChange={(e) => setPoints((arr) => arr.map((x, j) => (j === i ? e.target.value : x)))} />
          </div>
        ))}
      </div>
      <div className="mt-4"><ErrorText error={save.error} /></div>
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}
