// [ROLLER] Bölüm ders kataloğu tablosu (dekanlık "Ders kataloğu" penceresi ve Bölüm Yönetimi "Bologna'dan dersleri getir" sekmesi).
import type { DepartmentCatalog } from "../api/rolesTypes";

export function CatalogInfo({ catalog }: { catalog: DepartmentCatalog }) {
  return (
    <p className="text-xs text-stone-500">
      {catalog.courses.length} ders
      {catalog.syncedAt && <> · Bologna'dan son aktarım: {new Date(catalog.syncedAt).toLocaleString("tr-TR")}</>}
      {catalog.bolognaUrl && <> · kaynak: <a className="underline" href={catalog.bolognaUrl} target="_blank" rel="noreferrer">{catalog.bolognaUrl}</a></>}
    </p>
  );
}

/** Dersleri müfredat dönemine göre gruplar. */
export function CatalogTables({ catalog, emptyText }: { catalog: DepartmentCatalog; emptyText: string }) {
  const rows = catalog.courses;
  const semesters = Array.from(new Set(rows.map((r) => r.curriculumSemester))).sort((a, b) => a - b);
  if (rows.length === 0) return <p className="py-6 text-center text-stone-500">{emptyText}</p>;
  return (
    <div className="space-y-4">
      {semesters.map((s) => (
        <div key={s}>
          <div className="mb-1 text-sm font-semibold text-stone-700">{s}. dönem</div>
          <div className="card overflow-x-auto p-0">
            <table className="table">
              <thead><tr><th>Kod</th><th>Ders adı</th><th>AKTS</th><th>Tür</th><th>Koordinatör</th></tr></thead>
              <tbody>
                {rows.filter((r) => r.curriculumSemester === s).map((r) => (
                  <tr key={r.code}>
                    <td className="font-mono text-xs">{r.code}</td>
                    <td>{r.name}</td>
                    <td>{r.ects}</td>
                    <td>{r.courseType}</td>
                    <td className="text-xs">{r.coordinator}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      ))}
    </div>
  );
}
