import { useState } from "react";

/** [YZ] Soru dosyaları bırakma alanı (kitapçık başına bir PDF ya da Word). 1. ve 2. adımda kullanılır; dosyalar veritabanına yazılmaz. */
export default function QuestionFilesDrop({ files, onChange, optional = true, hint }: {
  files: File[]; onChange: (f: File[]) => void; optional?: boolean; hint?: string;
}) {
  const [over, setOver] = useState(false);
  const ok = (f: File) => /\.(pdf|docx)$/i.test(f.name);
  const add = (list: FileList | null) => {
    const next = [...files];
    Array.from(list ?? []).filter(ok).forEach((f) => {
      const i = next.findIndex((x) => x.name === f.name);
      if (i >= 0) next[i] = f; else next.push(f);
    });
    onChange(next);
  };
  return (
    <div>
      <label
        onDragOver={(e) => { e.preventDefault(); setOver(true); }}
        onDragLeave={() => setOver(false)}
        onDrop={(e) => { e.preventDefault(); setOver(false); add(e.dataTransfer.files); }}
        className={`group flex cursor-pointer items-center gap-4 rounded-2xl border-2 border-dashed px-5 py-4 transition ${
          over ? "border-orange-400 bg-orange-50" : "border-stone-300 bg-stone-50/50 hover:border-orange-300 hover:bg-orange-50/40"}`}>
        <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-white text-stone-400 shadow-sm ring-1 ring-stone-200 group-hover:text-orange-500">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-5 w-5" aria-hidden>
            <path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8zM14 3v5h5M9 13h6M9 17h4" />
          </svg>
        </span>
        <span className="min-w-0 flex-1">
          <span className="flex items-center gap-2">
            <span className="text-sm font-semibold text-stone-900">Soru dosyaları</span>
            {optional && <span className="rounded-full bg-stone-100 px-2 py-0.5 text-[11px] font-medium text-stone-500">isteğe bağlı</span>}
          </span>
          <span className="mt-0.5 block text-xs text-stone-500">
            {hint ?? "Cevap anahtarını yapay zekâyla çıkarmak için."} Kitapçık başına bir PDF ya da Word; ad kitapçıkla bitmeli: sinav_A.pdf, sinav_B.docx
          </span>
        </span>
        <span className="shrink-0 text-xs font-medium text-orange-700">Dosya seç</span>
        <input type="file" multiple accept=".pdf,.docx" className="sr-only" onChange={(e) => { add(e.target.files); e.target.value = ""; }} />
      </label>
      {files.length > 0 && (
        <div className="mt-2 flex flex-wrap gap-2">
          {files.map((f) => (
            <span key={f.name} className="inline-flex items-center gap-1.5 rounded-full bg-orange-50 py-1 pl-3 pr-1.5 text-xs text-orange-800 ring-1 ring-orange-200">
              {f.name}
              <button type="button" aria-label={`${f.name} kaldır`} onClick={() => onChange(files.filter((x) => x !== f))}
                className="rounded-full p-0.5 text-orange-500 hover:bg-orange-100 hover:text-orange-700">
                <svg viewBox="0 0 20 20" fill="currentColor" className="h-3.5 w-3.5"><path d="M6.28 5.22a.75.75 0 0 0-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 1 0 1.06 1.06L10 11.06l3.72 3.72a.75.75 0 1 0 1.06-1.06L11.06 10l3.72-3.72a.75.75 0 0 0-1.06-1.06L10 8.94z" /></svg>
              </button>
            </span>
          ))}
        </div>
      )}
      <p className="mt-1.5 text-[11px] text-stone-400">Soru dosyaları kaydedilmez; yalnızca bu sınav girişi sırasında kullanılır.</p>
    </div>
  );
}
