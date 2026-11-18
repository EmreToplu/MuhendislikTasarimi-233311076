import { useState } from "react";
import { PageHeader } from "../../components/ui";
import PasswordRequestsTab from "./PasswordRequestsTab";
import UsersTab from "./UsersTab";
import GradingTab from "./GradingTab";
import OpticalTab from "./OpticalTab";
// [ROLLER]
import TermsTab from "./TermsTab";
import OrganizationTab from "./OrganizationTab";
import AuditTab from "./AuditTab";
import BolognaTab from "./BolognaTab"; // [YZ]
import YzSettingsTab from "./YzSettingsTab"; // [YZ]
import FacultyReportTab from "./FacultyReportTab"; // [RAPOR2]
import BackupsTab from "./BackupsTab"; // [KABUL]

const TABS = [
  { id: "sifre", title: "Şifre Sıfırlama", Component: PasswordRequestsTab },
  { id: "kullanici", title: "Kullanıcı İşlemleri", Component: UsersTab },
  { id: "not", title: "Notlandırma Yönetmeliği", Component: GradingTab },
  { id: "optik", title: "Optik Form Ayarları", Component: OpticalTab },
  // [ROLLER]
  { id: "donem", title: "Dönemler", Component: TermsTab },
  { id: "bolum", title: "Fakülte / Bölümler", Component: OrganizationTab },
  { id: "fakulterapor", title: "Fakülte Raporu", Component: FacultyReportTab }, // [RAPOR2]
  { id: "islem", title: "İşlem Kayıtları", Component: AuditTab },
  { id: "bologna", title: "Bologna", Component: BolognaTab }, // [YZ]
  { id: "yz", title: "Yapay Zekâ", Component: YzSettingsTab }, // [YZ]
  { id: "yedek", title: "Yedekler", Component: BackupsTab }, // [KABUL]
] as const;

export default function AdminPage() {
  const [tab, setTab] = useState<string>(() => {
    try {
      return localStorage.getItem("sd_admin_tab") ?? "sifre";
    } catch {
      return "sifre";
    }
  });
  const select = (id: string) => {
    setTab(id);
    try {
      localStorage.setItem("sd_admin_tab", id);
    } catch {
      /* yoksay */
    }
  };
  const Active = (TABS.find((t) => t.id === tab) ?? TABS[0]).Component;

  return (
    <div>
      <PageHeader title="Dekanlık Yönetimi" subtitle="Dönemleri, bölümleri, kullanıcıları ve değerlendirme kurallarını teknik ekibe ihtiyaç duymadan yönetin." />
      <div className="mb-6 flex flex-wrap gap-1 rounded-xl bg-stone-200/60 p-1">
        {TABS.map((t) => (
          <button key={t.id} onClick={() => select(t.id)}
            className={`flex-1 rounded-lg px-4 py-2 text-sm font-medium transition ${
              tab === t.id ? "bg-white text-brand-dark shadow-sm" : "text-stone-600 hover:text-brand-dark"
            }`}>
            {t.title}
          </button>
        ))}
      </div>
      <Active />
    </div>
  );
}
