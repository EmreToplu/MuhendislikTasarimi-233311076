import { useAuth } from "../auth/AuthContext";
import { PageHeader } from "../components/ui";
import { usePageTour } from "../components/Tour";
import AuditTab from "./admin/AuditTab";

/** [KAYIT] Öğretim elemanı ve yardımcı için işlem kayıtları (/islem-kayitlari). */
export default function AuditPage() {
  const { user } = useAuth();
  usePageTour("islemkayitlari");
  const assistant = user?.role === "Assistant";
  return (
    <div>
      <PageHeader title="İşlem Kayıtları"
        subtitle={assistant ? "Kendi işlemleriniz." : "Kendi işlemleriniz ve derslerinize atadığınız yardımcıların işlemleri."} />
      <AuditTab scope={assistant ? "assistant" : "instructor"} />
    </div>
  );
}
