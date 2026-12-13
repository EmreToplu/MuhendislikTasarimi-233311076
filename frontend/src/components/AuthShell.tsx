import { useState, type InputHTMLAttributes, type ReactNode } from "react";
import { Logo } from "./ui";
import { useSystemStatus } from "./SystemBanner"; // [YONETIM]

/**
 * Giriş ve şifre ekranlarının ortak düzeni: yumuşak renkli zeminde ortalanmış iki bölmeli kart. Solda üniversite logosu ve adı,
 * sağda başlık, açıklama ve form. Dar ekranda logo bölmesi küçülerek üste geçer.
 */
export function AuthShell({ title, subtitle, children, brandTitle = "Selçuk Üniversitesi", brandSubtitle = "Sınav Değerlendirme Sistemi" }: {
  title: string; subtitle?: ReactNode; children: ReactNode; brandTitle?: string; brandSubtitle?: ReactNode;
}) {
  const status = useSystemStatus().data;   // [YONETIM] bakım ve duyuru giriş ekranında da görünür
  return (
    <div className="flex min-h-screen items-center justify-center bg-gradient-to-br from-sky-100 via-stone-50 to-amber-50 px-4 py-10">
      <div className="grid w-full max-w-5xl overflow-hidden rounded-[28px] bg-white shadow-[0_24px_60px_-20px_rgba(15,23,42,0.18)] md:grid-cols-[0.95fr_1.05fr]">
        {/* Marka bölmesi */}
        <div className="flex flex-col items-center justify-center bg-[#fffdf6] px-8 py-10 text-center md:py-16">
          <div className="rounded-full bg-white p-2 shadow-[0_0_0_10px_rgba(251,191,36,0.08),0_12px_40px_-8px_rgba(234,88,12,0.25)]">
            <Logo size={168} />
          </div>
          <div className="mt-7 text-[22px] font-semibold tracking-tight text-stone-900">{brandTitle}</div>
          <div className="mt-1.5 max-w-[16rem] text-[15px] leading-relaxed text-stone-500">{brandSubtitle}</div>
        </div>

        {/* Form bölmesi */}
        <div className="flex flex-col justify-center px-7 py-10 sm:px-12 md:py-16 lg:px-16">
          <h1 className="text-[30px] font-bold tracking-tight text-stone-900">{title}</h1>
          {subtitle && <p className="mt-2 text-[15px] leading-relaxed text-stone-500">{subtitle}</p>}
          {status?.maintenance && (
            <div role="alert" className="mt-6 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
              {status.maintenanceMessage || "Sistem bakımda. Kısa süre sonra yeniden deneyin."}
            </div>
          )}
          {status?.announcement && (
            <div className="mt-6 rounded-xl border border-orange-200 bg-orange-50 px-4 py-3 text-sm text-orange-800">{status.announcement}</div>
          )}
          <div className="mt-8">{children}</div>
          <p className="mt-10 text-center text-xs text-stone-400">© {new Date().getFullYear()} Selçuk Üniversitesi</p>
        </div>
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ Form alanları

const icons = {
  mail: <path d="M3 6.75A1.75 1.75 0 0 1 4.75 5h14.5A1.75 1.75 0 0 1 21 6.75v10.5A1.75 1.75 0 0 1 19.25 19H4.75A1.75 1.75 0 0 1 3 17.25V6.75Zm1.6.1 7.4 5.55 7.4-5.55" />,
  lock: <path d="M7 10.5V8a5 5 0 0 1 10 0v2.5M5.75 10.5h12.5c.69 0 1.25.56 1.25 1.25v7.5c0 .69-.56 1.25-1.25 1.25H5.75c-.69 0-1.25-.56-1.25-1.25v-7.5c0-.69.56-1.25 1.25-1.25Z" />,
};

type FieldProps = InputHTMLAttributes<HTMLInputElement> & {
  label: string;
  icon: keyof typeof icons;
  hint?: ReactNode;
  error?: ReactNode;
  action?: ReactNode;
  /** Alanın sağında sabit ek (ör. "@selcuk.edu.tr"). */
  suffix?: ReactNode;
};

/** Etiketli, ikonlu giriş alanı. type="password" ise göster/gizle düğmesi eklenir. */
export function AuthField({ label, icon, hint, error, action, suffix, id, type, ...rest }: FieldProps) {
  const [visible, setVisible] = useState(false);
  const isPassword = type === "password";
  return (
    <div>
      <div className="mb-1.5 flex items-center justify-between">
        <label htmlFor={id} className="text-xs font-semibold uppercase tracking-wide text-stone-500">{label}</label>
        {action}
      </div>
      <div className={`relative flex overflow-hidden rounded-xl border bg-stone-50 transition focus-within:bg-white focus-within:ring-4 ${
        error ? "border-red-300 focus-within:border-red-400 focus-within:ring-red-100" : "border-stone-200 focus-within:border-orange-400 focus-within:ring-orange-500/10"
      }`}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.6} strokeLinecap="round" strokeLinejoin="round"
          className="pointer-events-none absolute left-4 top-1/2 h-[18px] w-[18px] -translate-y-1/2 text-stone-400">
          {icons[icon]}
        </svg>
        <input
          id={id}
          type={isPassword && visible ? "text" : type}
          className={`h-12 min-w-0 flex-1 bg-transparent pl-11 ${isPassword ? "pr-11" : "pr-3.5"} text-[15px] text-stone-900 outline-none placeholder:text-stone-400`}
          {...rest}
        />
        {suffix && <span className="flex shrink-0 items-center border-l border-stone-200 bg-white px-4 text-[15px] text-stone-600">{suffix}</span>}
        {isPassword && (
          <button type="button" onClick={() => setVisible((v) => !v)} tabIndex={-1}
            aria-label={visible ? "Şifreyi gizle" : "Şifreyi göster"}
            className="absolute right-2 top-1/2 flex h-8 w-8 -translate-y-1/2 items-center justify-center rounded-md text-stone-400 hover:bg-stone-100 hover:text-stone-600">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.6} strokeLinecap="round" strokeLinejoin="round" className="h-[18px] w-[18px]">
              {visible
                ? <path d="M3 3l18 18M10.6 10.6a2 2 0 0 0 2.8 2.8M9.9 5.1A9.8 9.8 0 0 1 12 5c5 0 8.5 4.5 9.5 7a13 13 0 0 1-2.6 3.8M6.1 6.1C4.2 7.5 3 9.4 2.5 12c1 2.5 4.5 7 9.5 7 1.7 0 3.2-.5 4.5-1.3" />
                : <><path d="M2.5 12C3.5 9.5 7 5 12 5s8.5 4.5 9.5 7c-1 2.5-4.5 7-9.5 7s-8.5-4.5-9.5-7Z" /><circle cx="12" cy="12" r="2.5" /></>}
            </svg>
          </button>
        )}
      </div>
      {error ? <p className="mt-1.5 text-xs text-red-600">{error}</p> : hint && <p className="mt-1.5 text-xs text-stone-500">{hint}</p>}
    </div>
  );
}

/** Formun ana düğmesi (yükleniyor göstergeli). */
export function AuthButton({ busy, children, disabled }: { busy?: boolean; children: ReactNode; disabled?: boolean }) {
  return (
    <button type="submit" disabled={busy || disabled}
      className="flex h-12 w-full items-center justify-center gap-2 rounded-xl bg-orange-500 text-base font-semibold text-white shadow-sm transition hover:bg-orange-600 focus:outline-none focus:ring-4 focus:ring-orange-500/25 disabled:cursor-not-allowed disabled:bg-stone-200 disabled:text-stone-400">
      {busy && <span className="h-4 w-4 animate-spin rounded-full border-2 border-white/30 border-t-white" />}
      {children}
      {!busy && <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" className="h-[18px] w-[18px]" aria-hidden><path d="M5 12h14M13 6l6 6-6 6" /></svg>}
    </button>
  );
}

/** Form içi hata kutusu. */
export function AuthError({ error }: { error: unknown }) {
  if (!error) return null;
  const msg = error instanceof Error ? error.message : String(error);
  return (
    <div role="alert" className="flex items-start gap-2.5 rounded-lg border border-red-200 bg-red-50 px-3.5 py-3 text-sm text-red-700">
      <svg viewBox="0 0 20 20" fill="currentColor" className="mt-0.5 h-4 w-4 shrink-0"><path fillRule="evenodd" d="M10 18a8 8 0 1 0 0-16 8 8 0 0 0 0 16Zm-.75-11.5a.75.75 0 0 1 1.5 0v4a.75.75 0 0 1-1.5 0v-4ZM10 14.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z" clipRule="evenodd" /></svg>
      {msg}
    </div>
  );
}
