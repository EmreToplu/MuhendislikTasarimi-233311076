import { useCallback, useEffect, useRef, useState } from "react";

/**
 * Sihirbaz adımlarındaki kaydedilmemiş değişiklikleri adımlar arasında gezinirken korur.
 * Bir adımdan çıkıp geri dönüldüğünde form, bırakıldığı hâliyle açılır.
 * Bellekte tutulur, sayfa yenilemeye karşı da sessionStorage'a yazılır.
 */
const memory = new Map<string, unknown>();
const PREFIX = "sd_draft:";

function read<T>(key: string): T | undefined {
  if (memory.has(key)) return memory.get(key) as T;
  try {
    const raw = sessionStorage.getItem(PREFIX + key);
    if (raw) return JSON.parse(raw) as T;
  } catch {
    /* depolama kapalı olabilir */
  }
  return undefined;
}

function write(key: string, value: unknown) {
  memory.set(key, value);
  try {
    sessionStorage.setItem(PREFIX + key, JSON.stringify(value));
  } catch {
    /* yoksay */
  }
}

export function clearDraft(key: string) {
  memory.delete(key);
  try {
    sessionStorage.removeItem(PREFIX + key);
  } catch {
    /* yoksay */
  }
}

export function useDraft<T>(key: string, init: () => T): [T, (v: T | ((prev: T) => T)) => void, () => void] {
  const [value, setValue] = useState<T>(() => read<T>(key) ?? init());
  const first = useRef(true);

  useEffect(() => {
    if (first.current) {
      first.current = false;
      return; // ilk değer sunucudan geldiyse taslak olarak yazma
    }
    write(key, value);
  }, [key, value]);

  const clear = useCallback(() => clearDraft(key), [key]);
  return [value, setValue, clear];
}

export function hasDraft(key: string) {
  return read(key) !== undefined;
}
