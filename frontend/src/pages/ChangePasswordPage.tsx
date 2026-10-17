import { useState, type FormEvent } from "react";
import { Navigate, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText } from "../components/ui";
import { AuthShell } from "./LoginPage";

/** İlk girişte veya şifresi sıfırlanan kullanıcı, platformu kullanmadan önce şifresini değiştirir. */
export default function ChangePasswordPage() {
  const { user, changePassword, logout } = useAuth();
  const navigate = useNavigate();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [again, setAgain] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  if (!user) return <Navigate to="/giris" replace />;

  const mismatch = again.length > 0 && next !== again;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (next !== again) return;
    setBusy(true);
    setError(null);
    try {
      await changePassword(current, next);
      navigate("/", { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthShell title="Yeni Şifre Belirleyin">
      <form onSubmit={submit} className="space-y-4">
        <Alert kind="info">
          Merhaba <b>{user.fullName}</b>. Güvenliğiniz için platformu kullanmadan önce yeni bir şifre belirlemelisiniz.
        </Alert>
        <div>
          <label className="label">Mevcut şifre</label>
          <input type="password" className="input" required value={current} onChange={(e) => setCurrent(e.target.value)} autoComplete="current-password" />
        </div>
        <div>
          <label className="label">Yeni şifre</label>
          <input type="password" className="input" required minLength={6} value={next} onChange={(e) => setNext(e.target.value)} autoComplete="new-password" />
          <p className="mt-1 text-xs text-stone-500">En az 6 karakter.</p>
        </div>
        <div>
          <label className="label">Yeni şifre (tekrar)</label>
          <input type="password" className="input" required value={again} onChange={(e) => setAgain(e.target.value)} autoComplete="new-password" />
          {mismatch && <p className="mt-1 text-xs text-red-600">Şifreler aynı değil.</p>}
        </div>
        <ErrorText error={error} />
        <button className="btn-primary w-full py-2.5" disabled={busy || mismatch}>Şifreyi Kaydet</button>
        <button type="button" onClick={logout} className="w-full text-center text-sm text-stone-600 hover:underline">
          Çıkış yap
        </button>
      </form>
    </AuthShell>
  );
}
