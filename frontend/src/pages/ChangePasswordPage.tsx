import { useState, type FormEvent } from "react";
import { Navigate, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { AuthButton, AuthError, AuthField, AuthShell } from "../components/AuthShell";
import { useSystemStatus } from "../components/SystemBanner"; // [YONETIM] en az uzunluk şifre politikasından

/** İlk girişte veya şifresi sıfırlanan kullanıcı, platformu kullanmadan önce şifresini değiştirir. */
export default function ChangePasswordPage() {
  const { user, changePassword, logout } = useAuth();
  const navigate = useNavigate();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [again, setAgain] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const min = useSystemStatus().data?.passwordMinLength ?? 8;

  if (!user) return <Navigate to="/giris" replace />;

  const mismatch = again.length > 0 && next !== again;
  // [ROLLER] şifre kuralı: en az N karakter (yönetim panelindeki şifre politikası), harf + rakam (yaygın şifre, e-posta/personel no içermez: sunucu denetler)
  const weak = next.length > 0 && (next.length < min || !/\p{L}/u.test(next) || !/\d/.test(next));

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
    <AuthShell
      title="Yeni şifre belirleyin"
      subtitle={<>Merhaba <span className="font-medium text-stone-700">{user.fullName}</span>. Güvenliğiniz için devam etmeden önce kendinize ait bir şifre belirleyin.</>}
    >
      <form onSubmit={submit} className="space-y-5">
        <AuthField id="current" label="Mevcut şifre" icon="lock" type="password" required autoFocus
          value={current} onChange={(e) => setCurrent(e.target.value)} autoComplete="current-password" />
        <AuthField id="next" label="Yeni şifre" icon="lock" type="password" required minLength={8}
          value={next} onChange={(e) => setNext(e.target.value)} autoComplete="new-password" error={weak ? `Şifre en az ${min} karakter olmalı; harf ve rakam içermelidir.` : undefined} hint={`En az ${min} karakter, harf ve rakam içermeli; yaygın bir şifre olmamalı, e-posta adresinizi ya da personel numaranızı içermemeli.`} />
        <AuthField id="again" label="Yeni şifre (tekrar)" icon="lock" type="password" required
          value={again} onChange={(e) => setAgain(e.target.value)} autoComplete="new-password"
          error={mismatch ? "Şifreler aynı değil." : undefined} />
        <AuthError error={error} />
        <div className="pt-1">
          <AuthButton busy={busy} disabled={mismatch || weak}>Şifreyi kaydet</AuthButton>
        </div>
      </form>
      <button type="button" onClick={logout} className="mt-6 text-sm font-medium text-stone-500 transition hover:text-stone-900">
        ← Farklı bir hesapla giriş yap
      </button>
    </AuthShell>
  );
}
