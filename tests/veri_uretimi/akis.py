"""Sihirbaz akışı: bir sınavın 5 adımını API üzerinden yapar. Dönüş: sınav bilgisi (kim girdi, kimin notu ne)."""
import json, random, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *
from sinav import *

XLSX = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"

RATIONALE = [
    "Soru, çıktıda tanımlanan kavramın doğrudan uygulanmasını ölçüyor.",
    "Sorunun çözümü bu çıktıdaki bilgi ve becerinin kullanılmasını gerektiriyor.",
    "Soru kökü ve şıklar bu çıktının kapsamındaki konuyu yokluyor.",
    "Soru, konunun yorumlanmasını ve ilgili yöntemin seçilmesini istiyor.",
    "Soru temel tanım ve ilkeleri sorguluyor; çıktının bilgi boyutuyla örtüşüyor.",
    "Hesaplama adımları bu çıktıdaki analiz becerisini gerektiriyor.",
    "Soru, ikinci çıktının uygulama boyutuna da kısmen dokunuyor.",
]


def plan_exam(r, method, size):
    """Yönteme göre soru sayısı, kitapçık, şık sayısı."""
    if method == "MultipleChoice":
        n = r.choice([10, 15, 20, 20, 20, 25, 25, 30, 40])
        bk = 1 if size < 30 and r.random() < 0.6 else r.choice([1, 2, 2, 2, 4] if size >= 40 else [1, 2, 2])
        return dict(n=n, booklets=bk, options=r.choice([5, 5, 5, 4]), mc=n)
    if method == "Mixed":
        mc = r.choice([10, 15, 20])
        return dict(n=mc + r.choice([2, 3, 4]), booklets=r.choice([1, 2]), options=5, mc=mc)
    return dict(n=r.choice([4, 5, 5, 6, 8]), booklets=1, options=5, mc=0)


def enter_exam(api, course_id, etype, method, students, seed, outcomes, ai_map=False, ai_key=False, difficulty=0.0, absent_rate=0.07):
    """Sınavı oluşturur ve 5 adımı tamamlar. students: [{no,name,theta}] sınıf listesi. Dönüş: dict."""
    r = random.Random(seed)
    for s in students:
        s["_t"] = s["theta"] + r.gauss(0, 0.45)
    present = [s for s in students if r.random() > absent_rate]
    if len(present) < 3:
        present = students[:]
    pe = plan_exam(r, method, len(students))
    d = Design(r, method, pe["n"], pe["booklets"], pe["options"], mc_count=pe["mc"], difficulty=difficulty)
    e = api.post("/api/courses/%d/exams" % course_id, {"type": etype, "method": method})
    eid = e["id"]
    typos = {}
    if d.mc and r.random() < 0.3 and len(present) > 5:
        s = r.choice(present)
        no = s["no"]
        # sınıfta olamayacak numara (sıra 9xxx) ya da rakam yerine harf (geçersiz kayıt)
        typos[no] = (no[:-4] + "9" + no[-3:]) if r.random() < 0.7 else (no[:4] + "O" + no[5:])
    files = [("classList", ("%s_sinif_listesi.xlsx" % TYPE_FILE[etype], xlsx([(s["no"], s["name"]) for s in students]), XLSX))]
    if d.mc:
        files.insert(0, ("optical", ("%s_optik.txt" % TYPE_FILE[etype], optical_text(d, present, etype, r, typos), "text/plain")))
    api.post("/api/exams/%d/upload" % eid, files=files)

    # 2) cevap anahtarı
    keys = [{"booklet": bk, "answers": list(d.booklet_key(bk))} for bk in d.order] if d.mc else []
    body = {"totalPoints": 100, "questionCount": d.n, "bookletCount": d.booklets if d.mc else 1, "keys": keys,
            "questionPoints": d.points}
    if method == "Mixed":
        body["mcQuestionCount"] = d.mc
    if ai_key and d.mc:
        body.update(keySource="ai", approved=True)
    api.put("/api/exams/%d/answer-key" % eid, body)

    # 3) eşleştirme: hatalı numaralı kayıt elle bağlanır
    m = api.get("/api/exams/%d/matching" % eid)
    matches = []
    if typos:
        byno = {x["studentNo"]: x for x in m["students"]}
        recs = {(x.get("studentNo") or x.get("studentNoRaw")): x for x in m["unusedRecords"] + m["invalidRecords"]}
        for good, bad in typos.items():
            if good in byno and bad in recs and byno[good]["recordId"] is None:
                matches.append({"resultId": byno[good]["resultId"], "recordId": recs[bad]["id"], "confirmed": True})
    for x in m["students"]:
        if x.get("suggested") and x["recordId"] is None and not any(mm["resultId"] == x["resultId"] for mm in matches):
            matches.append({"resultId": x["resultId"], "recordId": x["suggested"]["id"], "confirmed": True})
    api.put("/api/exams/%d/matching" % eid, {"matches": matches})

    # 4) notlar: açık uçlu puanlar, birkaç kişisel ek puan
    g = api.get("/api/exams/%d/grades" % eid)
    byno = {s["no"]: s for s in students}
    pres = {s["no"] for s in present}
    rows = []
    for x in g["rows"]:
        s = byno.get(x["studentNo"])
        qs = None
        absent = None
        if d.mc == 0:
            if s is None or s["no"] not in pres:
                absent = True
            else:
                qs = d.open_scores(r, s["_t"])
                absent = False
        elif method == "Mixed" and not x["absent"]:
            qs = d.open_scores(r, s["_t"]) if s else None
        bonus = x["bonus"]
        if not x["absent"] and r.random() < 0.03:
            bonus = r.choice([2, 3, 5])
        rows.append({"resultId": x["resultId"], "bonus": bonus, "questionScores": qs, "absent": absent})
    common = r.choice([0] * 12 + [2, 3, 5]) if etype != "Butunleme" else 0
    api.put("/api/exams/%d/grades" % eid, {"rows": rows, "commonBonus": common})

    # 5) soru-çıktı eşleştirmesi (A kitapçığı + kitapçık karşılıkları)
    act = [o for o in outcomes if o["isActive"]]
    per_q = {}
    for q in range(1, d.n + 1):
        prim = act[(q - 1) * len(act) // d.n] if r.random() < 0.7 else r.choice(act)
        links = [prim]
        if len(act) > 1 and r.random() < 0.28:
            links.append(r.choice([o for o in act if o is not prim]))
        if len(act) > 2 and len(links) == 2 and r.random() < 0.3:
            links.append(r.choice([o for o in act if o not in links]))
        per_q[q] = links
    def link(o, pr):
        d_ = {"outcomeId": o["id"], "relation": 0 if pr == 1 else 1, "weight": None, "rationale": "", "source": 0, "approved": True, "priority": pr}
        if ai_map:
            d_.update(source=1, confidence=int(max(38, min(99, r.gauss(82, 11)))), rationale=r.choice(RATIONALE))
        return d_
    L, O = d.links() if d.mc and d.booklets > 1 else ({}, {})
    mp = []
    for bk in (list(d.order) if d.mc else ["A"]):
        for q, links in per_q.items():
            qn = q if bk == "A" or q > d.mc else L[bk][str(q)]
            lk = [link(o, i + 1) for i, o in enumerate(links)]
            mp.append({"questionNo": qn, "outcomeIds": [x["outcomeId"] for x in lk], "booklet": bk, "links": lk})
    body = {"map": mp}
    if L:
        body["links"] = {bk: {k: v for k, v in m_.items()} for bk, m_ in L.items()}
        body["optionMaps"] = O
    api.put("/api/exams/%d/outcomes" % eid, body)
    return {"id": eid, "n": d.n, "booklets": d.booklets if d.mc else 1, "method": method, "present": len(present), "ai_map": ai_map, "ai_key": ai_key,
            "promptChars": 900 + 160 * d.n + 120 * len(act)}
