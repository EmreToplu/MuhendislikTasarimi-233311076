// [ROLLER] Bölüm ders kataloğu tablosu (dekanlık "Ders kataloğu" penceresi ve Bölüm Yönetimi "Bologna'dan dersleri getir" sekmesi).
// Ders adına tıklayınca dersin Bologna öğrenim çıktıları açılır; onEdit verilirse satırda "Düzenle" düğmesi çıkar.
import { Fragment, useState } from "react";
import type { CatalogCourse, DepartmentCatalog } from "../api/rolesTypes";

export function CatalogInfo({ catalog }: { catalog: DepartmentCatalog }) {
  const outcomes = catalog.courses.reduce((n, c) => n + c.outcomes.length, 0);
  return (
    <p className="text-xs text-stone-500">
      {catalog.courses.length} ders · {outcomes} öğrenim çıktısı
      {catalog.syncedAt && <> · Bologna'dan son aktarım: {new Date(catalog.syncedAt).toLocaleString("tr-TR")}</>}
      {catalog.bolognaUrl && <> · kaynak: <a className="underline" href={catalog.bolognaUrl} target="_blank" rel="noreferrer">{catalog.bolognaUrl}</a></>}
    </p>
  );
}

/** Dersleri müfredat dönemine göre gruplar. */
export function CatalogTables({ catalog, emptyText, onEdit }: { catalog: DepartmentCatalog; emptyText: string; onEdit?: (c: CatalogCourse) => void }) {
  const [open, setOpen] = useState<Set<number>>(new Set());
  const toggle = (id: number) => setOpen((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const rows = catalog.courses;
  const semesters = Array.from(new Set(rows.map((r) => r.curriculumSemester))).sort((a, b) => a - b);
  if (rows.length === 0) return <p className="py-6 text-center text-stone-500">{emptyText}</p>;
  const cols = onEdit ? 7 : 6;
  return (
    <div className="space-y-4">
      <div className="flex justify-end gap-3 text-xs">
        <button className="text-stone-500 underline hover:text-brand-dark" onClick={() => setOpen(new Set(rows.map((r) => r.id)))}>Tüm çıktıları aç</button>
        <button className="text-stone-500 underline hover:text-brand-dark" onClick={() => setOpen(new Set())}>Hepsini kapat</button>
      </div>
      {semesters.map((s) => (
        <div key={s}>
          <div className="mb-1 text-sm font-semibold text-stone-700">{s}. dönem</div>
          <div className="card overflow-x-auto p-0">
            <table className="table">
              <thead><tr><th>Kod</th><th>Ders adı</th><th>AKTS</th><th>Tür</th><th>Koordinatör</th><th>Çıktı</th>{onEdit && <th />}</tr></thead>
              <tbody>
                {rows.filter((r) => r.curriculumSemester === s).map((r) => (
                  <Fragment key={r.id}>
                    <tr>
                      <td className="font-mono text-xs">{r.code}</td>
                      <td>
                        <button className="text-left hover:underline" onClick={() => toggle(r.id)} aria-expanded={open.has(r.id)}>
                          <span className="mr-1 inline-block w-3 text-stone-400">{open.has(r.id) ? "▾" : "▸"}</span>{r.name}
                        </button>
                        {r.isEdited && <span className="badge ml-2 bg-amber-50 text-amber-700" title="Bölüm başkanı elle düzenledi; yeniden aktarımda korunur">Düzenlendi</span>}
                      </td>
                      <td>{r.ects}</td>
                      <td>{r.courseType}</td>
                      <td className="text-xs">{r.coordinator}</td>
                      <td>{r.outcomes.length > 0 ? r.outcomes.length : <span className="text-xs text-stone-400">yok</span>}</td>
                      {onEdit && <td className="text-right"><button className="btn-outline btn-sm" onClick={() => onEdit(r)}>Düzenle</button></td>}
                    </tr>
                    {open.has(r.id) && (
                      <tr>
                        <td colSpan={cols} className="bg-stone-50">
                          {r.outcomes.length === 0 ? <span className="text-xs text-stone-500">Bu ders için öğrenim çıktısı yok.</span> : (
                            <ul className="space-y-1 py-1 text-sm">
                              {r.outcomes.map((o) => (
                                <li key={o.code} className="flex gap-3">
                                  <span className="w-20 shrink-0 font-mono text-xs text-brand-dark">{o.code}</span>
                                  <span className="flex-1">{o.description}</span>
                                  {o.contribution && <span className="shrink-0 text-xs text-stone-500">{o.contribution}</span>}
                                </li>
                              ))}
                            </ul>
                          )}
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      ))}
    </div>
  );
}
