"""
Sahte Gemini sunucusu (yalnızca veri üretimi için; gerçek yapay zekâ kullanılmaz).
Sınav analizi istemini okur: en düşük oranlı sorular ve çıktı açıklamalarından kısa Türkçe yorum, iyileştirme ve öneri üretir.
Ara sıra Google'ın verdiği hataları döndürür (yoğunluk 503, kota 429, iç hata 500, zaman aşımı, yarım yanıt) ki sistem
yeniden denesin ya da yedek modele geçsin; bunlar da istek kayıtlarına düşer.
"""
import http.server, json, random, re, sys, threading, time

R = random.Random(42)
LOCK = threading.Lock()
SLOW = float(sys.argv[2]) if len(sys.argv) > 2 else 8.0   # zaman aşımı benzetimi (API'nin TimeoutSeconds değerinden uzun)

ACILIS = {
    "yuksek": ["Sınıfın genel başarısı iyi düzeydedir; öğrencilerin büyük bölümü temel kavramları kavramış görünmektedir.",
               "Sonuçlar dersin hedeflerine büyük ölçüde ulaşıldığını göstermektedir.",
               "Öğrencilerin çoğunluğu sınavda beklenen düzeyde başarı göstermiştir."],
    "orta": ["Sınıfın genel başarısı orta düzeydedir.",
             "Sonuçlar öğrencilerin temel konuları kısmen kavradığını göstermektedir.",
             "Başarı düzeyi orta seviyede olup öğrenciler arasında belirgin farklar vardır."],
    "dusuk": ["Sınıfın genel başarısı beklenenin altındadır.",
              "Sonuçlar öğrencilerin önemli bir bölümünün temel konularda eksik kaldığını göstermektedir.",
              "Başarı düzeyi düşüktür; öğrencilerin önemli bir kısmı dersin temel kazanımlarına ulaşamamıştır."],
}


def trlower1(t):
    """İlk harfi Türkçeye uygun küçültür (özel adlar korunur)."""
    if not t or t.split()[0] in ("Türk", "Türkçe", "Türkiye", "Atatürk", "İngilizce", "Osmanlı", "İslam", "Kur'an", "Hz.") or t[:2].isupper():
        return t
    return t[0].replace("İ", "i").replace("I", "ı").lower() + t[1:]


def konu(desc):
    d = re.sub(r"^\s*\d+[\.\)]\s*", "", desc or "").strip().rstrip(".")
    if len(d) < 8:
        return None
    if len(d) > 70:
        cut = d[:70].rsplit(" ", 1)[0].rstrip(",;:")
        d = cut + "…"
    return "“%s”" % trlower1(d)


def analysis(prompt):
    mean = float((re.search(r"ortalama ([\d,\.]+), medyan", prompt) or [0, "55"])[1].replace(",", "."))
    lows = re.findall(r"^S(\d+) \(%([\d,\.]+)\)(?: → (.*))?$", prompt, re.M)
    qline = {int(m[0]): m[1] for m in re.findall(r"^S(\d+): (.*)$", prompt, re.M)}
    level = "yuksek" if mean >= 70 else "orta" if mean >= 50 else "dusuk"
    topics, codes = [], {}
    for no, rate, rest in lows:
        if rest and "eşleştirilmemiş" not in rest:
            first = rest.split("; ")[0]
            m = re.match(r"(\S+) \[\d\]: (.*)", first)
            if m:
                codes[int(no)] = m.group(1)
                k = konu(m.group(2))
                if k and k not in topics:
                    topics.append(k)
    distract = [n for n, l in qline.items() if "doğru şıktan fazla seçilmiş" in l]
    genel = R.choice(ACILIS[level])
    if topics:
        genel += (" Öğrenciler özellikle %s kazanımlarına yönelik sorularda zorlanmıştır." % " ve ".join(topics[:2])) if len(topics) > 1 else \
                 (" Öğrenciler özellikle %s kazanımına yönelik sorularda zorlanmıştır." % topics[0])
    else:
        genel += " En düşük oranda doğru cevaplanan sorulardaki konularda eksikler görülmektedir."
    if distract:
        genel += " Bazı sorularda çeldirici şıklar doğru cevaptan daha çok tercih edilmiştir."
    if topics:
        iyi = R.choice(["Bu kazanımlara yönelik konular derste örnek sorularla yeniden işlenecek ve ders içi alıştırmalara yer verilecektir.",
                        "Zorlanılan kazanımlarla ilgili konularda ek uygulama yapılacak ve konu sonlarında kısa değerlendirme soruları çözülecektir.",
                        "İlgili konular için ek çalışma soruları paylaşılacak ve ders saatlerinde tekrar yapılacaktır."])
    else:
        iyi = "Bu sorulardaki konular derste örneklerle tekrar edilecek ve ek çalışma soruları paylaşılacaktır."
    oner = []
    for no, rate, _ in lows[:3]:
        n, rt = int(no), float(rate.replace(",", "."))
        oner.append({"tur": "konu_tekrari", "metin": "S%d sorusunun konusu derste örneklerle yeniden ele alınmalıdır." % n,
                     "soru_nolari": [n], "oran": rt, "cikti_kodlari": [codes[n]] if n in codes else []})
    if lows:
        ns = [int(x[0]) for x in lows[:2]]
        rates = [float(x[1].replace(",", ".")) for x in lows[:2]]
        oner.append({"tur": "ornek_soru", "metin": "Benzer düzeyde ek örnek sorular hazırlanıp derste birlikte çözülmelidir.",
                     "soru_nolari": ns, "oran": round(sum(rates) / len(rates), 1), "cikti_kodlari": sorted({codes[n] for n in ns if n in codes})})
    for n in distract[:1]:
        m = re.search(r"%([\d,\.]+) doğru", qline[n])
        if m:
            oner.append({"tur": "soru_ifadesi", "metin": "S%d sorusunun kökü ve şıkları açıklık bakımından gözden geçirilmelidir." % n,
                         "soru_nolari": [n], "oran": float(m.group(1).replace(",", ".")), "cikti_kodlari": []})
    return {"genel_basari": genel[:350], "iyilestirme_onerileri": iyi[:250], "oneriler": oner}


def generic(schema):
    """Başka istemler için şemaya uyan boş yanıt."""
    def fill(s):
        t = (s or {}).get("type")
        if t == "OBJECT":
            return {k: fill(v) for k, v in (s.get("properties") or {}).items()}
        if t == "ARRAY":
            return []
        if t in ("NUMBER", "INTEGER"):
            return 0
        if t == "BOOLEAN":
            return False
        return ""
    return fill(schema)


class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def _send(self, code, obj):
        b = json.dumps(obj, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(b)))
        self.end_headers()
        self.wfile.write(b)

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))) or b"{}")
        model = self.path.split("/models/")[-1].split(":")[0]
        prompt = body["contents"][0]["parts"][0]["text"]
        with LOCK:
            x = R.random()
            delay = R.uniform(0.15, 0.6)
        busy = 0.07 if model == "gemini-3.8-flash" else 0.03
        if x < busy:
            time.sleep(delay)
            return self._send(503, {"error": {"code": 503, "message": "The model is overloaded. Please try again later.", "status": "UNAVAILABLE"}})
        if x < busy + 0.015:
            return self._send(429, {"error": {"code": 429, "message": "You exceeded your current quota, please check your plan and billing details. Quota exceeded for metric: generativelanguage.googleapis.com/generate_content_free_tier_requests, limit: 10",
                                              "status": "RESOURCE_EXHAUSTED", "details": [{"@type": "type.googleapis.com/google.rpc.RetryInfo", "retryDelay": "2s"}]}})
        if x < busy + 0.022:
            return self._send(500, {"error": {"code": 500, "message": "An internal error has occurred. Please retry or report in https://developers.generativeai.google/guide/troubleshooting", "status": "INTERNAL"}})
        if x < busy + 0.03:
            time.sleep(SLOW)
        schema = (body.get("generationConfig") or {}).get("responseSchema") or {}
        props = (schema.get("properties") or {})
        out = analysis(prompt) if "genel_basari" in props else generic(schema)
        text = json.dumps(out, ensure_ascii=False)
        finish = "STOP"
        if busy + 0.03 <= x < busy + 0.036:
            text, finish = text[: len(text) // 2], "MAX_TOKENS"
        time.sleep(delay)
        self._send(200, {"candidates": [{"content": {"parts": [{"text": text}], "role": "model"}, "finishReason": finish, "index": 0}],
                         "usageMetadata": {"promptTokenCount": len(prompt) // 4, "candidatesTokenCount": len(text) // 4},
                         "modelVersion": model})

    def log_message(self, *a):
        pass


if __name__ == "__main__":
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 5599
    http.server.ThreadingHTTPServer(("127.0.0.1", port), H).serve_forever()
