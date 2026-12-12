import { useState, type InputHTMLAttributes, type ReactNode } from "react";
import { Logo } from "./ui";
import { useSystemStatus } from "./SystemBanner"; // [YONETIM]

/**
 * Giriş ve şifre ekranlarının ortak düzeni:
 * solda beyaz zeminde sade form, sağda (geniş ekranda) marka paneli.
 */
export function AuthShell({ title, subtitle, children }: { title: string; subtitle?: ReactNode; children: ReactNode }) {
  const status = useSystemStatus().data;   // [YONETIM] bakım ve duyuru giriş ekranında da görünür
  return (
    <div className="flex min-h-screen bg-white">
      {/* Form */}
      <div className="flex w-full flex-col px-6 py-8 sm:px-12 lg:w-[46%] lg:px-16 xl:px-24">
        <div className="flex items-center gap-3">
          <Logo size={40} />
          <div className="leading-tight">
            <div className="text-sm font-semibold text-stone-900">Selçuk Üniversitesi</div>
            <div className="text-xs text-stone-500">Sınav Değerlendirme Sistemi</div>
          </div>
        </div>

        <div className="mx-auto flex w-full max-w-sm flex-1 flex-col justify-center py-12">
          <h1 className="text-[28px] font-semibold tracking-tight text-stone-900">{title}</h1>
          {subtitle && <p className="mt-2 text-[15px] leading-relaxed text-stone-500">{subtitle}</p>}
          {status?.maintenance && (
            <div role="alert" className="mt-6 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
              {status.maintenanceMessage || "Sistem bakımda. Kısa süre sonra yeniden deneyin."}
            </div>
          )}
          {status?.announcement && (
            <div className="mt-6 rounded-lg border border-orange-200 bg-orange-50 px-4 py-3 text-sm text-orange-800">{status.announcement}</div>
          )}
          <div className="mt-8">{children}</div>
        </div>

        <p className="text-xs text-stone-400">© {new Date().getFullYear()} Selçuk Üniversitesi</p>
      </div>

      {/* Marka paneli: sade */}
      <aside className="relative hidden flex-1 overflow-hidden bg-gradient-to-br from-orange-500 to-orange-600 lg:flex">
        <img src="/selcuk-logo.svg" alt="" aria-hidden
          className="pointer-events-none absolute -bottom-28 -right-28 h-[480px] w-[480px] opacity-[0.12] mix-blend-luminosity" />
        <div className="relative z-10 flex w-full flex-col justify-center p-14 xl:p-20">
          <h2 className="max-w-md text-4xl font-semibold leading-[1.15] tracking-tight text-white xl:text-[42px]">
            Sınav değerlendirmesi, tek bir platformda.
          </h2>
          <p className="mt-5 max-w-md text-base leading-relaxed text-orange-50/90">
            Optik okumadan harf notuna kadar tüm süreç, baştan sona otomatik.
          </p>
        </div>
      </aside>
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
};

/** Etiketli, ikonlu giriş alanı. type="password" ise göster/gizle düğmesi eklenir. */
export function AuthField({ label, icon, hint, error, action, id, type, ...rest }: FieldProps) {
  const [visible, setVisible] = useState(false);
  const isPassword = type === "password";
  return (
    <div>
      <div className="mb-1.5 flex items-center justify-between">
        <label htmlFor={id} className="text-sm font-medium text-stone-700">{label}</label>
        {action}
      </div>
      <div className="relative">
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.6} strokeLinecap="round" strokeLinejoin="round"
          className="pointer-events-none absolute left-3.5 top-1/2 h-[18px] w-[18px] -translate-y-1/2 text-stone-400">
          {icons[icon]}
        </svg>
        <input
          id={id}
          type={isPassword && visible ? "text" : type}
          className={`h-11 w-full rounded-lg border bg-white pl-10 ${isPassword ? "pr-11" : "pr-3.5"} text-[15px] text-stone-900 shadow-sm outline-none transition placeholder:text-stone-400 focus:ring-4 ${
            error ? "border-red-300 focus:border-red-400 focus:ring-red-100" : "border-stone-300 focus:border-orange-400 focus:ring-orange-500/10"
          }`}
          {...rest}
        />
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
      className="flex h-11 w-full items-center justify-center gap-2 rounded-lg bg-orange-500 text-[15px] font-medium text-white shadow-sm transition hover:bg-orange-600 focus:outline-none focus:ring-4 focus:ring-orange-500/25 disabled:cursor-not-allowed disabled:bg-stone-200 disabled:text-stone-400">
      {busy && <span className="h-4 w-4 animate-spin rounded-full border-2 border-white/30 border-t-white" />}
      {children}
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
