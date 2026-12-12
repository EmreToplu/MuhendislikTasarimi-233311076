import { PageHeader } from "../../components/ui";
import { SideNav, useSideNavSelection, type IconName, type SideNavGroup } from "../../components/SideNav";
import GradingTab from "./GradingTab";
import OpticalTab from "./OpticalTab";
// [ROLLER]
import TermsTab from "./TermsTab";
import OrganizationTab from "./OrganizationTab";
import AuditTab from "./AuditTab";
import YzSettingsTab from "./YzSettingsTab"; // [YZ]
import FacultyReportTab from "./FacultyReportTab"; // [RAPOR2]
import BackupsTab from "./BackupsTab"; // [KABUL]
import { usePageTour } from "../../components/Tour";

type Section = { id: string; title: string; icon: IconName; Component: () => JSX.Element | null };
const GROUPS: { title: string; items: Section[] }[] = [
  { title: "Fakülte", items: [
    { id: "bolum", title: "Fakülte ve bölümler", icon: "building", Component: OrganizationTab },
    { id: "donem", title: "Dönemler", icon: "calendar", Component: TermsTab },
    { id: "raporlar", title: "Raporlar", icon: "chart", Component: FacultyReportTab }, // [RAPOR2] fakülte + bölüm raporları tek sayfada
  ] },
  { title: "Değerlendirme", items: [
    { id: "not", title: "Notlandırma yönetmeliği", icon: "scale", Component: GradingTab },
    { id: "optik", title: "Optik form ayarları", icon: "scan", Component: OpticalTab },
  ] },
  { title: "Sistem", items: [
    { id: "yz", title: "Yapay zekâ", icon: "spark", Component: YzSettingsTab }, // [YZ] API anahtarları burada
    { id: "islem", title: "İşlem kayıtları", icon: "list", Component: () => <AuditTab scope="dean" /> },
    { id: "yedek", title: "Yedekler", icon: "archive", Component: BackupsTab }, // [KABUL]
  ] },
];
const ALL = GROUPS.flatMap((g) => g.items);

/** [ROLLER] Dekanlık Yönetimi (/dekanlik): bölümler sol menüde. */
export default function AdminPage() {
  const [sel, select] = useSideNavSelection("sd_admin_tab", ALL.map((s) => s.id));
  const active = ALL.find((s) => s.id === sel) ?? ALL[0];
  usePageTour(`dekanlik.${active.id}`);
  const groups: SideNavGroup[] = GROUPS.map((g) => ({ title: g.title, items: g.items.map(({ id, title, icon }) => ({ id, title, icon })) }));
  const Active = active.Component;
  return (
    <div>
      <SideNav groups={groups} active={active.id} onSelect={select} />
      <PageHeader title={active.title} subtitle="Dekanlık Yönetimi" />
      <Active />
    </div>
  );
}
