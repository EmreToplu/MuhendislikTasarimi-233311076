// [ROLLER] Bölüm ders kataloğu tablosu (dekanlık "Ders kataloğu" penceresi ve Bölüm Yönetimi "Bologna'dan dersleri getir" sekmesi).
// Ders adına tıklayınca dersin Bologna öğrenim çıktıları açılır; onEdit verilirse satırda "Düzenle" düğmesi çıkar.
import { Fragment, useState } from "react";
import type { CatalogCourse, DepartmentCatalog } from "../api/rolesTypes";

/** Ders ve çıktı sayısı; altında son aktarım zamanı. showSource: kaynak adresi başka yerde yazmıyorsa (dekanlık penceresi). */
export function CatalogInfo({ catalog, showSource = false }: { catalog: DepartmentCatalog; showSource?: boolean }) {
  const outcomes = catalog.courses.reduce((n, c) => n + c.outcomes.length, 0);
  return (
    <div className="space-y-0.5 text-xs text-stone-500">
      <p>{catalog.courses.length} ders · {outcomes} öğrenim çıktısı</p>
      {catalog.syncedAt && <p>Bologna'dan son aktarım: {new Date(catalog.syncedAt).toLocaleString("tr-TR")}</p>}
      {showSource && catalog.bolognaUrl && <p className="break-all">Kaynak: <a className="underline" href={catalog.bolognaUrl} target="_blank" rel="noreferrer">{catalog.bolognaUrl}</a></p>}
    </div>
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
  const allOpen = rows.length > 0 && rows.every((r) => open.has(r.id));
  return (
    <div className="space-y-4">
      <div className="flex justify-end">
        <button className={allOpen ? "btn-primary btn-sm" : "btn btn-sm bg-stone-200 text-stone-700 hover:bg-stone-300"}
          onClick={() => setOpen(allOpen ? new Set() : new Set(rows.map((r) => r.id)))}>
          {allOpen ? "Tüm çıktıları kapat" : "Tüm çıktıları aç"}
        </button>
      </div>
      {semesters.map((s) => (
        <div key={s}>
          <div className="mb-1 text-sm font-semibold text-stone-700">{s}. dönem</div>
          <div className="card overflow-x-auto p-0">
            {/* Tüm dönem tablolarında sütunlar aynı hizada: sabit düzen + aynı sütun genişlikleri */}
            <table className="table table-fixed">
              <colgroup>
                <col className="w-[9%]" />
                <col className={onEdit ? "w-[33%]" : "w-[43%]"} />
                <col className="w-[6%]" />
                <col className="w-[9%]" />
                <col className="w-[27%]" />
                <col className="w-[6%]" />
                {onEdit && <col className="w-[10%]" />}
              </colgroup>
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
                      <td className="truncate text-xs" title={r.coordinator}>{r.coordinator}</td>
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
