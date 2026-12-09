import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { OpticalLayout } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";

const SAMPLE = "211100011FEMRE TOPLU                    AABCDAABBBACBEDABCEDDAEBCDDAACB";

type NumKey = "studentNoStart" | "studentNoEnd" | "examTypePos" | "nameStart" | "nameEnd" | "bookletPos" | "answersStart";

interface Field {
  key: string;
  label: string;
  hint: string;
  start: NumKey;
  end?: NumKey;
  endText?: string;
  cell: string;   // önizleme hücresi
  chip: string;   // kart simgesi
  text: string;   // etiket yazısı
  line: string;   // etiket çizgisi
  soft: string;   // okunan değer zemini
}

/** Alan renkleri: komşu alanlar birbirinden kolay ayırt edilsin diye sınav türü koyu fuşya. */
const FIELDS: Field[] = [
  { key: "no", label: "Öğrenci No", hint: "Öğrencinin numarası", start: "studentNoStart", end: "studentNoEnd",
    cell: "bg-sky-200 text-stone-900", chip: "bg-sky-200 text-sky-800", text: "text-sky-800", line: "border-sky-300", soft: "bg-sky-50 text-sky-800" },
  { key: "tur", label: "Sınav Türü", hint: "Vize / Final / Bütünleme harfi", start: "examTypePos", endText: "tek sütun",
    cell: "bg-fuchsia-500 text-white", chip: "bg-fuchsia-500 text-white", text: "text-fuchsia-700", line: "border-fuchsia-400", soft: "bg-fuchsia-50 text-fuchsia-700" },
  { key: "ad", label: "Ad Soyad", hint: "Öğrencinin adı", start: "nameStart", end: "nameEnd",
    cell: "bg-emerald-200 text-stone-900", chip: "bg-emerald-200 text-emerald-800", text: "text-emerald-800", line: "border-emerald-300", soft: "bg-emerald-50 text-emerald-800" },
  { key: "kit", label: "Kitapçık", hint: "A / B / C / D", start: "bookletPos", endText: "tek sütun",
    cell: "bg-amber-300 text-stone-900", chip: "bg-amber-200 text-amber-800", text: "text-amber-800", line: "border-amber-400", soft: "bg-amber-50 text-amber-800" },
  { key: "cvp", label: "Cevaplar", hint: "Satır sonuna kadar okunur; soru sayısı sabit değildir", start: "answersStart", endText: "satır sonu",
    cell: "bg-rose-200 text-stone-900", chip: "bg-rose-200 text-rose-800", text: "text-rose-800", line: "border-rose-300", soft: "bg-rose-50 text-rose-800" },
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
  // Önizleme satırı formun parçasıdır: Kaydet ile saklanır, form yeniden açıldığında kayıtlı satır gelir
  const sample = form.sampleLine ?? SAMPLE;
  const setSample = (v: string) => set({ sampleLine: v });
  const setNum = (k: NumKey, v: number) => set({ [k]: Math.max(1, Math.round(v) || 1) } as Partial<OpticalLayout>);

  // Önizleme: her karakter hangi alana düşüyor?
  const fieldAt = (pos: number) => FIELDS.find((f) =>
    f.end ? pos >= form[f.start] && pos <= form[f.end] : f.start === "answersStart" ? pos >= form.answersStart : pos === form[f.start]);
  const valueOf = (f: Field) => {
    if (f.start === "answersStart") return sample.length >= form.answersStart ? sample.substring(form.answersStart - 1).trimEnd() : "";
    const e = f.end ? form[f.end] : form[f.start];
    return sample.substring(form[f.start] - 1, Math.min(e, sample.length)).trim();
  };
  const chars = sample.split("");
  const total = Math.max(1, chars.length);

  // Etiketler için ardışık alan blokları
  const blocks: { f?: Field; from: number; to: number }[] = [];
  chars.forEach((_, i) => {
    const f = fieldAt(i + 1);
    const last = blocks[blocks.length - 1];
    if (last && last.f === f) last.to = i;
    else blocks.push({ f, from: i, to: i });
  });
  const answerCount = valueOf(FIELDS[4]).length;

  return (
    <div className="space-y-5">
      {/* Kayıtlı formlar + form adı */}
      <section data-tour="optik-formlar" className="card p-6">
        <div className="flex flex-wrap items-center gap-2">
          <span className="mr-1 text-xs font-medium text-stone-500">Kayıtlı formlar:</span>
          {layouts.data!.map((l) => (
            <button key={l.id} onClick={() => { setForm(l); setSaved(false); }}
              className={`rounded-full px-3 py-1 text-sm ring-1 transition ${form.id === l.id ? "bg-brand-goldSoft font-medium text-stone-900 ring-orange-300" : "text-stone-600 ring-stone-200 hover:bg-stone-50"}`}>
              {l.name}{l.isActive && <span className="ml-1.5 text-xs text-orange-600">● aktif</span>}
            </button>
          ))}
          <button onClick={() => { setForm(blank()); setSaved(false); }}
            className={`rounded-full px-3 py-1 text-sm ring-1 ${form.id === 0 ? "bg-brand-goldSoft font-medium text-orange-700 ring-orange-300" : "text-orange-600 ring-orange-200 hover:bg-orange-50"}`}>
            + Yeni form düzeni
          </button>
        </div>

        <div className="mt-5 flex flex-wrap items-end justify-between gap-4">
          <div className="min-w-0 max-w-md flex-1">
            <label className="label">Form adı</label>
            <input className="input text-base font-semibold" value={form.name} onChange={(e) => set({ name: e.target.value })} />
          </div>
          <div className="flex flex-wrap items-center gap-2">
            {form.isActive && <span className="badge bg-emerald-100 text-emerald-800">● Aktif form</span>}
            {form.id > 0 && !form.isActive && (
              <>
                <button className="btn-outline" disabled={activate.isPending} onClick={() => activate.mutate(form.id)}>Aktif yap</button>
                <button className="btn-danger" disabled={remove.isPending} onClick={() => remove.mutate(form.id)}>Sil</button>
              </>
            )}
            <button data-tour="optik-kaydet" className="btn-primary" disabled={save.isPending} onClick={() => save.mutate()}>{save.isPending ? "Kaydediliyor…" : "Kaydet"}</button>
          </div>
        </div>
        {(saved || save.error || activate.error || remove.error) && (
          <div className="mt-4 space-y-2">
            {saved && <Alert kind="success">Ayarlar kaydedildi.</Alert>}
            <ErrorText error={save.error || activate.error || remove.error} />
          </div>
        )}
      </section>

      {/* Canlı önizleme */}
      <section data-tour="optik-onizleme" className="card p-6">
        <div className="text-center">
          <h3 className="text-lg font-semibold text-brand-dark">Canlı önizleme</h3>
          <p className="text-sm text-stone-500">
            Ayarları değiştirdikçe satırın hangi kısmının hangi alana düştüğü anında görünür
            {chars.length > 0 && <> · {chars.length} karakter, {answerCount} cevap</>}.
          </p>
        </div>

        {chars.length > 0 && (
          <div className="mt-6 overflow-x-auto pb-2 [scrollbar-width:thin]">
            <div style={{ minWidth: Math.max(640, chars.length * 13) }}>
              {/* sütun cetveli */}
              <div className="flex font-mono text-[10px] text-stone-400" aria-hidden>
                {chars.map((_, i) => (
                  <span key={i} className="flex-1 text-center">{(i + 1) % 10 === 0 || i === 0 ? i + 1 : (i + 1) % 5 === 0 ? "|" : ""}</span>
                ))}
              </div>
              {/* şerit */}
              <div className="flex overflow-hidden rounded-xl border border-stone-200 font-mono text-[22px] font-semibold leading-none">
                {chars.map((ch, i) => {
                  const f = fieldAt(i + 1);
                  return (
                    <span key={i} title={`${i + 1}. sütun${f ? " · " + f.label : ""}`}
                      className={`inline-flex h-14 flex-1 items-center justify-center whitespace-pre border-r border-white/60 last:border-r-0 ${f ? f.cell : "bg-stone-100 text-stone-400"}`}>
                      {ch}
                    </span>
                  );
                })}
              </div>
              {/* etiketler: geniş alanlar 1. sırada, tek sütunluk alanlar 2. sırada */}
              {[false, true].map((narrowRow) => (
                <div key={String(narrowRow)} className={`relative ${narrowRow ? "h-9" : "h-6"}`}>
                  {blocks.filter((b) => b.f && (b.to - b.from + 1 <= 2) === narrowRow).map((b) => {
                    const f = b.f!;
                    const left = (b.from / total) * 100, width = ((b.to - b.from + 1) / total) * 100;
                    return narrowRow ? (
                      <div key={f.key + b.from} className="absolute top-0 flex -translate-x-1/2 flex-col items-center" style={{ left: `${left + width / 2}%` }}>
                        <span className={`h-3 border-l ${f.line}`} />
                        <span className={`whitespace-nowrap rounded px-1.5 text-[11px] font-semibold ${f.soft}`}>{f.label}</span>
                      </div>
                    ) : (
                      <div key={f.key + b.from} className={`absolute top-1 border-t-2 pt-0.5 text-center ${f.line}`}
                        style={{ left: `calc(${left}% + 2px)`, width: `calc(${width}% - 4px)` }}>
                        <span className={`whitespace-nowrap text-[11px] font-semibold ${f.text}`}>{f.label}</span>
                      </div>
                    );
                  })}
                </div>
              ))}
            </div>
          </div>
        )}

        <div className="mx-auto mt-5 max-w-3xl rounded-xl border border-dashed border-stone-300 bg-stone-50 p-3">
          <label className="mb-1 block text-center text-xs font-medium text-stone-500" htmlFor="optical-sample">Optik dosyasından bir satır yapıştırın</label>
          <input id="optical-sample" className="input text-center font-mono text-sm" value={sample} onChange={(e) => setSample(e.target.value)}
            placeholder="ör. 211100011FAD SOYAD … ABCDA…" />
        </div>
      </section>

      {/* Alanlar */}
      <section data-tour="optik-alanlar">
        <div className="mb-3 px-1">
          <h3 className="font-semibold text-brand-dark">Alanlar</h3>
          <p className="text-xs text-stone-500">Sütun numaraları 1'den başlar; başlangıç ve bitiş dahildir. Kurum farklı bir optik form kullanmaya başlarsa yalnızca bu ayarlar güncellenir.</p>
        </div>
        <div className="grid gap-4 md:grid-cols-2">
          {FIELDS.map((f) => (
            <div key={f.key} className="card p-5">
              <div className="flex items-start gap-3">
                <span className={`flex h-10 min-w-10 shrink-0 items-center justify-center rounded-xl px-2 font-mono text-sm font-bold ${f.chip}`}
                  title="Başlangıç sütunu">{form[f.start]}</span>
                <div className="min-w-0 flex-1">
                  <h4 className="font-semibold text-stone-900">{f.label}</h4>
                  <p className="text-xs text-stone-500">{f.hint}</p>
                </div>
              </div>
              <div className="mt-4 flex items-end gap-3">
                <Stepper label="Başlangıç" value={form[f.start]} onChange={(v) => setNum(f.start, v)} />
                <span className="pb-2.5 text-stone-300" aria-hidden>→</span>
                {f.end
                  ? <Stepper label="Bitiş" value={form[f.end]} onChange={(v) => setNum(f.end!, v)} />
                  : <div className="flex-1"><span className="label">Bitiş</span><div className="input flex h-[42px] items-center bg-stone-50 text-stone-400">{f.endText}</div></div>}
              </div>
              <div className={`mt-4 truncate rounded-lg px-3 py-2 font-mono text-sm font-semibold ${f.soft}`} title={valueOf(f)}>
                {valueOf(f) || <span className="font-sans font-normal opacity-60">Bu sütunlarda veri yok</span>}
              </div>
            </div>
          ))}

          <div className="card p-5">
            <h4 className="font-semibold text-stone-900">Cevap anahtarı ve sınav kodları</h4>
            <p className="mt-0.5 text-xs text-stone-500">
              Öğrenci no alanı “XXXXXXXXX” olan ya da ad alanı belirteçle başlayan satırlar cevap anahtarı sayılır (örn. CEVAPANAHTARIA, CEVAPANAHTARIB).
            </p>
            <div className="mt-3 grid grid-cols-3 gap-3 sm:grid-cols-6">
              <div className="col-span-3">
                <label className="label">Cevap anahtarı belirteci</label>
                <input className="input font-mono uppercase" value={form.answerKeyMarker} onChange={(e) => set({ answerKeyMarker: e.target.value })} />
              </div>
              <div><label className="label">Vize</label><input className="input text-center font-mono uppercase" maxLength={1} value={form.midtermCode} onChange={(e) => set({ midtermCode: e.target.value })} /></div>
              <div><label className="label">Final</label><input className="input text-center font-mono uppercase" maxLength={1} value={form.finalCode} onChange={(e) => set({ finalCode: e.target.value })} /></div>
              <div><label className="label">Büt.</label><input className="input text-center font-mono uppercase" maxLength={1} value={form.makeupCode} onChange={(e) => set({ makeupCode: e.target.value })} /></div>
            </div>
          </div>
        </div>
      </section>
    </div>
  );
}

/** − / + düğmeli sayı kutusu. */
function Stepper({ label, value, onChange }: { label: string; value: number; onChange: (v: number) => void }) {
  return (
    <div className="min-w-0 flex-1">
      <span className="label">{label}</span>
      <div className="input flex h-[42px] items-stretch overflow-hidden !p-0">
        <button type="button" className="w-9 shrink-0 bg-stone-50 text-stone-500 hover:bg-stone-100 disabled:opacity-40" disabled={value <= 1}
          onClick={() => onChange(value - 1)} aria-label={`${label} azalt`}>−</button>
        <input className="w-full min-w-0 border-x border-stone-200 text-center font-mono outline-none" type="number" min={1} value={value}
          onChange={(e) => onChange(Number(e.target.value))} aria-label={label} />
        <button type="button" className="w-9 shrink-0 bg-stone-50 text-stone-500 hover:bg-stone-100"
          onClick={() => onChange(value + 1)} aria-label={`${label} artır`}>+</button>
      </div>
    </div>
  );
}
