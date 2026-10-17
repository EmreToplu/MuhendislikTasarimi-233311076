import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { OpticalLayout } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";

const SAMPLE = "211100011FEMRE TOPLU                    AABCDAABBBACBEDABCEDDAEBCDDAACB";

type NumKey = "studentNoStart" | "studentNoEnd" | "examTypePos" | "nameStart" | "nameEnd" | "bookletPos" | "answersStart";

const FIELDS: { label: string; start: NumKey; end?: NumKey; color: string }[] = [
  { label: "Öğrenci No", start: "studentNoStart", end: "studentNoEnd", color: "bg-sky-200" },
  { label: "Sınav Türü", start: "examTypePos", color: "bg-violet-200" },
  { label: "Ad Soyad", start: "nameStart", end: "nameEnd", color: "bg-emerald-200" },
  { label: "Kitapçık", start: "bookletPos", color: "bg-amber-200" },
  { label: "Cevaplar", start: "answersStart", color: "bg-rose-200" },
];

const blank = (): OpticalLayout => ({
  id: 0, name: "Yeni optik form", isActive: false,
  studentNoStart: 1, studentNoEnd: 9, examTypePos: 10, nameStart: 11, nameEnd: 40, bookletPos: 41, answersStart: 42,
  answerKeyMarker: "CEVAPANAHTARI", midtermCode: "V", finalCode: "F", makeupCode: "B",
});

/** Optik form ayarları: sütun yerleri koda dokunmadan tanımlanır; canlı önizleme ile kontrol edilir. */
export default function OpticalTab() {
  const qc = useQueryClient();
  const layouts = useQuery({ queryKey: ["layouts"], queryFn: () => api.get<OpticalLayout[]>("/admin/optical-layouts") });
  const [form, setForm] = useState<OpticalLayout | null>(null);
  const [sample, setSample] = useState(SAMPLE);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    if (layouts.data && !form) setForm(layouts.data.find((l) => l.isActive) ?? layouts.data[0] ?? blank());
  }, [layouts.data, form]);

  const refresh = () => qc.invalidateQueries({ queryKey: ["layouts"] });
  const save = useMutation({
    mutationFn: () => (form!.id ? api.put<OpticalLayout>(`/admin/optical-layouts/${form!.id}`, form) : api.post<OpticalLayout>("/admin/optical-layouts", form)),
    onSuccess: (l) => { setForm(l); setSaved(true); refresh(); },
  });
  const activate = useMutation({ mutationFn: (id: number) => api.post(`/admin/optical-layouts/${id}/activate`), onSuccess: () => { refresh(); setForm((f) => f && { ...f, isActive: true }); } });
  const remove = useMutation({ mutationFn: (id: number) => api.del(`/admin/optical-layouts/${id}`), onSuccess: () => { setForm(null); refresh(); } });

  if (layouts.isLoading || !form) return <Spinner />;

  const set = (patch: Partial<OpticalLayout>) => { setForm({ ...form, ...patch }); setSaved(false); };
  const num = (k: NumKey) => (
    <input className="input w-20" type="number" min={1} value={form[k]} onChange={(e) => set({ [k]: Number(e.target.value) } as Partial<OpticalLayout>)} />
  );

  // Önizleme: her karakter hangi alana düşüyor?
  const fieldAt = (pos: number) => FIELDS.find((f) => (f.end ? pos >= form[f.start] && pos <= form[f.end] : f.start === "answersStart" ? pos >= form.answersStart : pos === form[f.start]));
  const slice = (s: number, e: number) => sample.substring(s - 1, Math.min(e, sample.length));
  const answers = sample.length >= form.answersStart ? sample.substring(form.answersStart - 1).trimEnd() : "";

  return (
    <div className="grid grid-cols-1 gap-6 lg:grid-cols-[16rem_minmax(0,1fr)]">
      <aside className="card h-fit p-4">
        <h3 className="mb-2 text-sm font-semibold text-stone-600">Kayıtlı optik formlar</h3>
        <ul className="space-y-1">
          {layouts.data!.map((l) => (
            <li key={l.id}>
              <button onClick={() => { setForm(l); setSaved(false); }}
                className={`w-full rounded-lg px-3 py-2 text-left text-sm ${form.id === l.id ? "bg-brand-goldSoft font-medium" : "hover:bg-stone-100"}`}>
                {l.name} {l.isActive && <span className="badge ml-1 bg-brand-gold text-brand-dark">Aktif</span>}
              </button>
            </li>
          ))}
        </ul>
        <button className="btn-outline btn-sm mt-3 w-full" onClick={() => { setForm(blank()); setSaved(false); }}>+ Yeni form düzeni</button>
      </aside>

      <section className="card min-w-0 p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2>Optik form ayarları</h2>
          <div className="flex gap-2">
            {form.id > 0 && !form.isActive && (
              <>
                <button className="btn-outline btn-sm" onClick={() => activate.mutate(form.id)}>Aktif yap</button>
                <button className="btn-danger btn-sm" onClick={() => remove.mutate(form.id)}>Sil</button>
              </>
            )}
          </div>
        </div>
        <p className="mt-1 text-sm text-stone-600">
          Optik okuyucu dosyasında alanların hangi sütunlarda olduğunu girin (1'den başlar, başlangıç ve bitiş dahil).
          Kurum farklı bir optik form kullanmaya başlarsa sadece bu ayarlar güncellenir. Soru sayısı sabit değildir; cevaplar satır sonuna kadar okunur.
        </p>

        <div className="mt-4 max-w-sm">
          <label className="label">Form adı</label>
          <input className="input" value={form.name} onChange={(e) => set({ name: e.target.value })} />
        </div>

        <div className="mt-4 max-w-xl overflow-x-auto">
        <table className="table">
          <thead><tr><th>Alan</th><th>Başlangıç</th><th>Bitiş</th></tr></thead>
          <tbody>
            <tr><td><Dot c="bg-sky-200" />Öğrenci No</td><td>{num("studentNoStart")}</td><td>{num("studentNoEnd")}</td></tr>
            <tr><td><Dot c="bg-violet-200" />Sınav Türü</td><td>{num("examTypePos")}</td><td className="text-stone-400">tek sütun</td></tr>
            <tr><td><Dot c="bg-emerald-200" />Ad Soyad</td><td>{num("nameStart")}</td><td>{num("nameEnd")}</td></tr>
            <tr><td><Dot c="bg-amber-200" />Kitapçık Türü</td><td>{num("bookletPos")}</td><td className="text-stone-400">tek sütun</td></tr>
            <tr><td><Dot c="bg-rose-200" />Cevaplar</td><td>{num("answersStart")}</td><td className="text-stone-400">satır sonu</td></tr>
          </tbody>
        </table>
        </div>

        <div className="mt-5 grid max-w-xl grid-cols-2 gap-4 sm:grid-cols-4">
          <div className="col-span-2">
            <label className="label">Cevap anahtarı belirteci</label>
            <input className="input font-mono uppercase" value={form.answerKeyMarker} onChange={(e) => set({ answerKeyMarker: e.target.value })} />
          </div>
          <div className="col-span-2 grid grid-cols-3 gap-2">
            <div><label className="label">Vize</label><input className="input font-mono uppercase" maxLength={1} value={form.midtermCode} onChange={(e) => set({ midtermCode: e.target.value })} /></div>
            <div><label className="label">Final</label><input className="input font-mono uppercase" maxLength={1} value={form.finalCode} onChange={(e) => set({ finalCode: e.target.value })} /></div>
            <div><label className="label">Büt.</label><input className="input font-mono uppercase" maxLength={1} value={form.makeupCode} onChange={(e) => set({ makeupCode: e.target.value })} /></div>
          </div>
        </div>
        <p className="mt-1 text-xs text-stone-500">
          Cevap anahtarı satırları: öğrenci no alanı “XXXXXXXXX” ya da isim alanı belirteçle başlayan satırlar (örn. CEVAPANAHTARIA, CEVAPANAHTARIB).
        </p>

        {/* Canlı önizleme */}
        <div className="mt-6">
          <h3 className="font-semibold text-brand-dark">Canlı önizleme</h3>
          <p className="text-sm text-stone-500">Optik dosyasından bir satır yapıştırın; her alan renkli olarak gösterilir.</p>
          <input className="input mt-2 font-mono text-xs" value={sample} onChange={(e) => setSample(e.target.value)} />
          <div className="mt-3 overflow-x-auto rounded-lg border border-stone-200 bg-white p-3">
            <div className="flex font-mono text-sm">
              {sample.split("").map((ch, i) => {
                const f = fieldAt(i + 1);
                return (
                  <span key={i} title={`${i + 1}. sütun${f ? " · " + f.label : ""}`}
                    className={`inline-block w-[1ch] whitespace-pre text-center ${f?.color ?? "bg-stone-100 text-stone-400"}`}>
                    {ch}
                  </span>
                );
              })}
            </div>
          </div>
          <dl className="mt-3 grid gap-2 text-sm sm:grid-cols-2">
            <Out label="Öğrenci No" v={slice(form.studentNoStart, form.studentNoEnd).trim()} c="bg-sky-200" />
            <Out label="Sınav Türü" v={slice(form.examTypePos, form.examTypePos)} c="bg-violet-200" />
            <Out label="Ad Soyad" v={slice(form.nameStart, form.nameEnd).trim()} c="bg-emerald-200" />
            <Out label="Kitapçık" v={slice(form.bookletPos, form.bookletPos)} c="bg-amber-200" />
            <div className="sm:col-span-2"><Out label={`Cevaplar (${answers.length} soru)`} v={answers} c="bg-rose-200" /></div>
          </dl>
        </div>

        <div className="mt-5 space-y-2">
          {saved && <Alert kind="success">Ayarlar kaydedildi.</Alert>}
          <ErrorText error={save.error || activate.error || remove.error} />
        </div>
        <div className="mt-4 flex gap-2">
          <button className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>Kaydet</button>
        </div>
      </section>
    </div>
  );
}

const Dot = ({ c }: { c: string }) => <span className={`mr-2 inline-block h-3 w-3 rounded-sm align-middle ${c}`} />;

function Out({ label, v, c }: { label: string; v: string; c: string }) {
  return (
    <div className="flex items-center gap-2">
      <Dot c={c} />
      <dt className="text-stone-500">{label}:</dt>
      <dd className="break-all font-mono font-semibold">{v || "—"}</dd>
    </div>
  );
}
