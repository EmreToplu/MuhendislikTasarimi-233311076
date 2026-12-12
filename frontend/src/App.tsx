import type { ReactNode } from "react";
import { Link, Navigate, Route, Routes, useLocation } from "react-router-dom";
import { useAuth } from "./auth/AuthContext";
import type { UserRole } from "./api/types";
import Layout from "./components/Layout";
import { Spinner } from "./components/ui";
import { canSeeDepartments, canViewCourses, hasCourses, homePath, isDeanRole, isDeptHead } from "./lib/labels"; // [ROLLER]
import LoginPage from "./pages/LoginPage";
import ChangePasswordPage from "./pages/ChangePasswordPage";
import DashboardPage from "./pages/DashboardPage";
import CoursePage from "./pages/CoursePage";
import ExamWizardPage from "./pages/exam/ExamWizardPage";
import ReportPage from "./pages/ReportPage";
import TermPage from "./pages/TermPage";
import AdminPage from "./pages/admin/AdminPage";
import BolumYonetimiPage from "./pages/BolumYonetimiPage"; // [ROLLER] Bölüm Başkanı
import AuditPage from "./pages/AuditPage"; // [KAYIT]
import ImprovementPage from "./pages/ImprovementPage"; // [RAPOR]

/** Eski /bolum-raporlari adresi: rolün yönetim sayfasındaki "Bölüm raporları" bölümüne. */
function ReportsRedirect() {
  const { user } = useAuth();
  return <Navigate to={`${isDeanRole(user?.role) ? "/dekanlik" : "/bolum-yonetimi"}?s=raporlar`} replace />;
}

/** Rolüne göre başlangıç sayfası: Dekan → /dekanlik, Bölüm Başkanı → /bolum-yonetimi, diğerleri → /panel. */
function HomeRedirect() {
  const { user } = useAuth();
  return <Navigate to={homePath(user?.role)} replace />;
}

function RequireAuth({ children }: { children: ReactNode }) {
  const { user, loading } = useAuth();
  const location = useLocation();
  if (loading) return <Spinner />;
  if (!user) return <Navigate to="/giris" replace state={{ from: location.pathname }} />;
  if (user.mustChangePassword) return <Navigate to="/sifre-degistir" replace />;
  return <>{children}</>;
}

/** [YETKI] Rolün dışındaki bir sayfaya adresle girilince sessizce yönlendirmek yerine açıkça söylenir. */
function Forbidden() {
  const { user } = useAuth();
  return (
    <div className="card mx-auto mt-10 max-w-md space-y-4 p-6 text-center">
      <h2 className="text-lg font-semibold">Bu sayfayı görme yetkiniz yok.</h2>
      <Link to={homePath(user?.role)} className="btn-primary inline-block">Ana sayfaya dön</Link>
    </div>
  );
}

function RequireRole({ allow, children }: { allow: (r?: UserRole) => boolean; children: ReactNode }) {
  const { user } = useAuth();
  return allow(user?.role) ? <>{children}</> : <Forbidden />;
}

export default function App() {
  return (
    <Routes>
      <Route path="/giris" element={<LoginPage />} />
      <Route path="/sifre-degistir" element={<ChangePasswordPage />} />
      <Route
        element={
          <RequireAuth>
            <Layout />
          </RequireAuth>
        }
      >
        <Route index element={<HomeRedirect />} />
        <Route path="/panel" element={<RequireRole allow={hasCourses}><DashboardPage /></RequireRole>} />
        {/* [ROLLER] ders, dönem ve rapor sayfaları okuma için bölüm başkanı ve dekanlığa da açık; yazma yetkisini sunucu denetler */}
        <Route path="/ders/:courseId" element={<RequireRole allow={canViewCourses}><CoursePage /></RequireRole>} />
        <Route path="/ders/:courseId/donem" element={<RequireRole allow={canViewCourses}><TermPage /></RequireRole>} />
        <Route path="/ders/:courseId/iyilestirme" element={<RequireRole allow={hasCourses}><ImprovementPage /></RequireRole>} />{/* [RAPOR] */}
        <Route path="/sinav/:examId" element={<RequireRole allow={hasCourses}><ExamWizardPage /></RequireRole>} />
        <Route path="/sinav/:examId/rapor" element={<RequireRole allow={canViewCourses}><ReportPage /></RequireRole>} />
        <Route path="/islem-kayitlari" element={<RequireRole allow={(r) => !isDeanRole(r) && !isDeptHead(r)}><AuditPage /></RequireRole>} />{/* [KAYIT] */}
        <Route path="/dekanlik" element={<RequireRole allow={isDeanRole}><AdminPage /></RequireRole>} />
        <Route path="/admin" element={<Navigate to="/dekanlik" replace />} />
        <Route path="/yonetim" element={<Navigate to="/dekanlik" replace />} />
        <Route path="/bolum-yonetimi" element={<RequireRole allow={isDeptHead}><BolumYonetimiPage /></RequireRole>} />
        {/* [ROLLER] Bölüm raporları artık Bölüm Yönetimi ve Dekanlık Yönetimi sol menüsünde */}
        <Route path="/bolum-raporlari" element={<RequireRole allow={canSeeDepartments}><ReportsRedirect /></RequireRole>} />
        <Route path="/bolum" element={<RequireRole allow={canSeeDepartments}><ReportsRedirect /></RequireRole>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  );
}
