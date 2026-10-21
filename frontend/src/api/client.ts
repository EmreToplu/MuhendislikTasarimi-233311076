// Sunucuyla konuşan küçük fetch sarmalayıcısı. Oturum anahtarı (JWT) localStorage'da tutulur.

const TOKEN_KEY = "sd_token";

export function getToken(): string | null {
  try {
    return localStorage.getItem(TOKEN_KEY);
  } catch {
    return null;
  }
}

export function setToken(token: string | null) {
  try {
    if (token) localStorage.setItem(TOKEN_KEY, token);
    else localStorage.removeItem(TOKEN_KEY);
  } catch {
    /* tarayıcı depolaması kapalı olabilir */
  }
}

export class ApiError extends Error {
  status: number;
  /** Sunucunun makinece okunabilir hata kodu (ör. GEMINI_QUOTA). */
  code?: string;
  /** Teknik ayrıntı (ham hata metni). */
  detail?: string;
  constructor(status: number, message: string, code?: string, detail?: string) {
    super(message);
    this.status = status;
    this.code = code;
    this.detail = detail;
  }
}

/** Oturum düştüğünde (401) uygulamanın haberdar olması için. */
let onUnauthorized: (() => void) | null = null;
export function setUnauthorizedHandler(fn: () => void) {
  onUnauthorized = fn;
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = {};
  const token = getToken();
  if (token) headers.Authorization = `Bearer ${token}`;

  let payload: BodyInit | undefined;
  if (body instanceof FormData) payload = body;
  else if (body !== undefined) {
    headers["Content-Type"] = "application/json";
    payload = JSON.stringify(body);
  }

  let res: Response;
  try {
    res = await fetch(`/api${url}`, { method, headers, body: payload });
  } catch (e) {
    throw new ApiError(0, "Sunucuya bağlanılamadı. İnternet bağlantınızı ve sistemin çalıştığını kontrol edin.", "NETWORK", String(e));
  }

  if (res.status === 401 && !url.startsWith("/auth/login")) onUnauthorized?.();

  if (!res.ok) {
    let message = `İşlem başarısız oldu (${res.status}).`;
    let code: string | undefined;
    let detail: string | undefined;
    try {
      const data = await res.json();
      if (data?.message) message = data.message;
      else if (data?.errors) message = Object.values(data.errors as Record<string, string[]>).flat().join(" ");
      code = data?.code ?? undefined;
      detail = data?.detail ?? undefined;
    } catch {
      if (res.status === 429) message = "Çok fazla deneme yapıldı. Lütfen bir dakika sonra tekrar deneyin.";
      else if (res.status === 413) message = "Yüklenen dosyalar çok büyük.";
      else if (res.status === 504) message = "Sunucu zamanında yanıt vermedi (zaman aşımı). Biraz sonra tekrar deneyin.";
      else if (res.status === 502) message = "Sunucuya ulaşılamadı. Sistem çalışıyor mu kontrol edin.";
    }
    throw new ApiError(res.status, message, code, detail);
  }

  if (res.status === 204) return undefined as T;
  const type = res.headers.get("content-type") ?? "";
  return (type.includes("application/json") ? res.json() : res.text()) as Promise<T>;
}

export const api = {
  get: <T>(url: string) => request<T>("GET", url),
  post: <T>(url: string, body?: unknown) => request<T>("POST", url, body),
  put: <T>(url: string, body?: unknown) => request<T>("PUT", url, body),
  del: <T>(url: string) => request<T>("DELETE", url),
};

/** Sunucudan dosya (Excel) indirir. */
export async function download(url: string, fileName: string) {
  const token = getToken();
  const res = await fetch(`/api${url}`, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
  if (!res.ok) {
    let message = "Dosya indirilemedi.";
    try {
      message = (await res.json()).message ?? message;
    } catch {
      /* yoksay */
    }
    throw new ApiError(res.status, message);
  }
  const blob = await res.blob();
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}
