#!/usr/bin/env python3
"""
[YZ] Uçtan uca: birincil Gemini anahtarı hata verince yedek anahtara geçiş ve panelde seçilen modelin kullanılması.

Betik sahte bir Gemini sunucusu açar (varsayılan 127.0.0.1:5599). API bu sunucuya yönlendirilmiş olarak çalışmalıdır:
    Gemini__Endpoint=http://127.0.0.1:5599/v1beta  Gemini__ApiKey=""  (boş veritabanı)
Akış: yönetim panelinde iki anahtar eklenir (Ana, Yedek) ve sıra Ana → Yedek yapılır; model sırası Gemini 4 Hydrogen;
kabul testinin kurulumuyla bir öğretim elemanı Vize sınavını tamamlar ve "Genel değerlendirme" ister. Sahte sunucu Ana
anahtarı "API key not valid" ile reddeder, Yedek anahtara şemaya uygun yanıt verir.

Kullanım: python3 tests/yz/anahtar_yedek_testi.py --base http://localhost:5402 --api-log /tmp/api_yz.log
"""
import argparse, json, os, re, sys, threading, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "kabul"))
import kabul_testleri as K  # noqa: E402

ANA = "AIzaSy-sahte-ana-anahtar-00000000AAAA"
YEDEK = "AIzaSy-sahte-yedek-anahtar-0000BBBB"
CAGRILAR = []   # (anahtar, model)
SONUC = []


def madde(ad, kosul, ayrinti=""):
    SONUC.append((ad, bool(kosul)))
    print(("GECTI   " if kosul else "KALDI   ") + ad + ("" if kosul else "\n        %s" % (ayrinti,)))


def doldur(sema):
    """Gemini yanıt şemasına uyan örnek değer (OBJECT/ARRAY/STRING…, büyük ya da küçük harf)."""
    t = str(sema.get("type", "")).upper()
    if t == "OBJECT":
        return {k: doldur(v) for k, v in (sema.get("properties") or {}).items()}
    if t == "ARRAY":
        return [doldur(sema.get("items") or {"type": "STRING"}) for _ in range(max(1, int(sema.get("minItems", 1))))]
    if t in ("INTEGER", "NUMBER"):
        return 1
    if t == "BOOLEAN":
        return True
    if sema.get("enum"):
        return sema["enum"][0]
    return "Sınav genel olarak orta düzeyde başarıyla sonuçlanmıştır."


class SahteGemini(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def do_POST(self):
        govde = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))) or b"{}")
        anahtar = self.headers.get("x-goog-api-key", "")
        model = self.path.split("/models/")[-1].split(":")[0]
        CAGRILAR.append((anahtar, model))
        if anahtar == ANA:
            yanit, kod = {"error": {"code": 400, "message": "API key not valid. Please pass a valid API key.", "status": "INVALID_ARGUMENT",
                                     "details": [{"reason": "API_KEY_INVALID"}]}}, 400
        else:
            gc = govde.get("generationConfig", {})
            sema = gc.get("responseSchema") or gc.get("responseJsonSchema") or {"type": "OBJECT"}
            metin = json.dumps(doldur(sema), ensure_ascii=False)
            yanit, kod = {"candidates": [{"finishReason": "STOP", "content": {"parts": [{"text": metin}]}}], "modelVersion": model + "-001"}, 200
        veri = json.dumps(yanit, ensure_ascii=False).encode("utf-8")
        self.send_response(kod)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(veri)))
        self.end_headers()
        self.wfile.write(veri)


class Panel:
    def __init__(self, base):
        self.base, self.token = base, None

    def call(self, method, path, body=None):
        req = urllib.request.Request(self.base + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + self.token} if self.token else {})})
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                raw = r.read()
                return r.status, json.loads(raw) if raw else None
        except urllib.error.HTTPError as e:
            raw = e.read()
            try:
                return e.code, json.loads(raw)
            except Exception:
                return e.code, raw.decode("utf-8", "replace")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base", default="http://localhost:5402")
    ap.add_argument("--api-log", required=True)
    ap.add_argument("--gemini-port", type=int, default=5599)
    a = ap.parse_args()

    srv = ThreadingHTTPServer(("127.0.0.1", a.gemini_port), SahteGemini)
    threading.Thread(target=srv.serve_forever, daemon=True).start()

    # Yönetim paneli: giriş, iki anahtar, sıra, model
    log = open(a.api_log, encoding="utf-8", errors="replace").read()
    ilk = re.search(r"kullanıcı adı : yonetici\s+geçici şifre\s+: (\S+)", log).group(1)
    p = Panel(a.base)
    s, r = p.call("POST", "/api/sysadmin/auth/login", {"username": "yonetici", "password": ilk})
    p.token = r["token"]
    yeni = "YzTest" + os.urandom(3).hex() + "9a"
    s, r = p.call("POST", "/api/sysadmin/auth/change-password", {"currentPassword": ilk, "newPassword": yeni})
    p.token = r["token"]

    s, yed = p.call("POST", "/api/sysadmin/ai/keys", {"label": "Yedek", "key": YEDEK})
    s, ana = p.call("POST", "/api/sysadmin/ai/keys", {"label": "Ana", "key": ANA})
    s, lst = p.call("GET", "/api/sysadmin/ai/keys")
    madde("Son eklenen anahtar birincil olur, oncekiler yedege iner",
          [k["label"] for k in lst] == ["Ana", "Yedek"] and lst[0]["active"] and lst[1]["order"] == 2, lst)
    s, lst2 = p.call("PUT", "/api/sysadmin/ai/keys/order", {"ids": [yed["id"], ana["id"]]})
    madde("Anahtar sirasi degistirilebilir (Yedek birincil yapildi)", s == 200 and [k["label"] for k in lst2] == ["Yedek", "Ana"], (s, lst2))
    s, _ = p.call("PUT", "/api/sysadmin/ai/keys/order", {"ids": [ana["id"], yed["id"]]})
    s, m = p.call("PUT", "/api/sysadmin/ai/models", {"order": [{"model": "gemini-4-hydrogen", "enabled": True},
                                                              {"model": "gemini-3.8-flash", "enabled": False}], "retryDelaySeconds": 0})
    madde("Model sirasi Gemini 4 Hydrogen olarak kaydedilir", s == 200 and m["order"][0]["model"] == "gemini-4-hydrogen", (s, m))

    # Öğretim elemanı: sınavı tamamlar, genel değerlendirme ister
    pw = K.api_log_sifresi(a.api_log)
    ogr = K.api_log_sifresi(a.api_log, "ogretim@selcuk.edu.tr", False)
    ctx = K.Ctx(a.base, pw, ogr)
    eid = ctx.complete_main()
    CAGRILAR.clear()
    r = ctx.instr("hocaA1").post("/api/exams/%d/report/analysis" % eid, {})
    j = r.json if r.status == 200 else None
    madde("Ogretim elemaninin YZ istegi birincil anahtar hata verince yedekle tamamlanir", r.status == 200 and j, (r.status, r.text[:500]))
    madde("Istek once birincil, sonra yedek anahtarla ve secilen modelle gitti",
          CAGRILAR[:2] == [(ANA, "gemini-4-hydrogen"), (YEDEK, "gemini-4-hydrogen")], CAGRILAR)
    notlar = " ".join((j or {}).get("notes") or [])
    madde("Kullaniciya yedek anahtara gecildigi bildirilir", "yedek anahtar" in notlar.lower(), notlar)

    s, u = p.call("GET", "/api/sysadmin/ai/usage")
    son = [x for x in u["recent"] if x["requestPath"] and "report/analysis" in x["requestPath"]][:2]
    madde("Yonetim panelindeki kullanim kaydinda hangi anahtarin kullanildigi gorunur",
          len(son) == 2 and son[0]["success"] and "yedek" in (son[0]["apiKey"] or "").lower()
          and not son[1]["success"] and "birincil" in (son[1]["apiKey"] or "").lower() and son[0]["model"] == "Gemini 4 Hydrogen", son)

    srv.shutdown()
    gecen = sum(1 for _, g in SONUC if g)
    print("\nAnahtar yedek testi: %d/%d madde gecti." % (gecen, len(SONUC)))
    return 0 if gecen == len(SONUC) else 1


if __name__ == "__main__":
    sys.exit(main())
