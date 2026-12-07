import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { DeptOverview } from "../api/rolesTypes";
import { Spinner, ErrorText, PageHeader } from "../components/ui";
import { CoursesView } from "./DepartmentPage";
import UsersTab from "./admin/UsersTab";
import PasswordRequestsTab from "./admin/PasswordRequestsTab";
import BolognaTab from "./admin/BolognaTab";
import DepartmentCatalogSection from "./admin/DepartmentCatalogSection";

type Tab = "dersler" | "hesaplar" | "sifre" | "bologna";
const TABS: { id: Tab; title: string }[] = [
  { id: "dersler", title: "Dersler ve atamalar" },
  { id: "hesaplar", title: "Öğretim elemanları ve yardımcılar" },
  { id: "sifre", title: "Şifre talepleri" },
  { id: "bologna", title: "Bologna'dan dersleri getir" },
];

/**
 * [ROLLER] Bölüm Yönetimi (/bolum-yonetimi): Bölüm Başkanlığının işleri. Bölümün derslerine öğretim elemanı ve yardımcı atama,
 * bölüm hesapları (öğretim elemanı ve Yardımcı Öğretim Elemanı), şifre sıfırlama talepleri ve Bologna'dan ders aktarımı.
 */
export default function BolumYonetimiPage() {
  const [tab, setTab] = useState<Tab>("dersler");
  const [year, setYear] = useState<string>("");

  const overview = useQuery({
    queryKey: ["dept-overview", "head", year],
    queryFn: () => api.get<DeptOverview>(`/department/overview${year ? `?year=${encodeURIComponent(year)}` : ""}`),
  });
  const o = overview.data;

  return (
    <div>
      <PageHeader
        title={o ? `Bölüm Yönetimi · ${o.department.name}` : "Bölüm Yönetimi"}
        subtitle={o ? o.facultyName : undefined}
        actions={o && tab === "dersler" && (
          <select className="input w-auto" value={o.year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
            <option value="all">Tüm yıllar</option>
            {o.years.map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
          </select>
        )}
      />

      <div className="mb-6 flex flex-wrap gap-1 rounded-xl bg-stone-200/60 p-1">
        {TABS.map((t) => (
          <button key={t.id} onClick={() => setTab(t.id)}
            className={`flex-1 rounded-lg px-4 py-2 text-sm font-medium transition ${tab === t.id ? "bg-white text-brand-dark shadow-sm" : "text-stone-600 hover:text-brand-dark"}`}>
            {t.title}
          </button>
        ))}
      </div>

      {tab === "dersler" && (overview.isLoading ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} allowAssign />)}
      {tab === "hesaplar" && <UsersTab />}
      {tab === "sifre" && <PasswordRequestsTab />}
      {tab === "bologna" && (
        <div className="space-y-10">
          <DepartmentCatalogSection />
          <div>
            <h2 className="mb-3">Ders öğrenme çıktıları (Bologna CSV karşılaştırması)</h2>
            <BolognaTab />
          </div>
        </div>
      )}
    </div>
  );
}
