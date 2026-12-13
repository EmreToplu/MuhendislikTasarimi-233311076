"""
B-E aşamaları: 2025-2026 Güz ve Bahar (vize, final, bütünleme, dönem raporu, iyileştirme, arşiv), 2026-2027 Güz vizeleri
(Bilgisayar Mühendisliği hariç; raporların bir kısmına revizyon). Bütün işlemler API üzerinden, rollerin kendi oturumlarıyla.
Olaylar benzetim zamanına göre sıralanır, 2 saatlik dilimlerde paralel çalıştırılır; her dilimin gerçek zaman aralığı saat.jsonl'e
yazılır (eslestir.py zamanları buna göre geçmişe taşır).

Kullanım: python3 uret.py [--only-dept 3] [--terms 1,2,3]
"""
import argparse, collections, concurrent.futures as cf, json, random, sys, threading, traceback
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *
from akis import enter_exam
from sinav import class_list, cohort

AP = argparse.ArgumentParser()
AP.add_argument("--only-dept", type=int)
AP.add_argument("--terms", default="1,2,3")
AP.add_argument("--workers", type=int, default=8)
ARGS = AP.parse_args()

R = random.Random(2025)
CLOCK = Clock(os.path.dirname(os.path.abspath(__file__)) + "/saat.jsonl")
PLAN = json.load(open(os.path.dirname(os.path.abspath(__file__)) + "/kisiler.json"))
BY_ID = {x["id"]: x for x in PLAN}
LOG = open(os.path.dirname(os.path.abspath(__file__)) + "/uret.log", "a")
LOCK = threading.Lock()
STATE = {"courses": {}, "errors": 0}

UAS = [UA.format(v=v) for v in (138, 139, 140, 141, 142)] + [
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36 Edg/141.0.0.0",
    "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.5 Safari/605.1.15",
    "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:143.0) Gecko/20100101 Firefox/143.0"]
for x in PLAN:
    x["ua"] = random.Random(x["id"]).choice(UAS)


def api_of(uid):
    x = BY_ID[uid]
    return Api(user_token(x["id"], x["fullName"], x["email"], x["sysRole"]), ua=x["ua"])


def log(*a):
    with LOCK:
        LOG.write(" ".join(str(x) for x in a) + "\n")
        LOG.flush()


HEADS = {x["dept"]: x["id"] for x in PLAN if x["role"] == "DepartmentHead"}
DEANS = {x["faculty"]: x["id"] for x in PLAN if x["role"] == "Dean"}
DEPTS = {int(i): (n, int(f)) for i, n, f in sql('select "Id","Name","FacultyId" from "Departments"')}
CATALOG = {(int(d), c): (t, int(s)) for d, c, t, s in sql('select "DepartmentId","Code","CourseType","CurriculumSemester" from "DepartmentCatalogCourses"')}

TERMS = {
    1: dict(year="2025-2026", y=2025, sem="Guz", open=tr(2025, 9, 15), vize=(tr(2025, 11, 10), 12), final=(tr(2026, 1, 5), 12),
            but=(tr(2026, 1, 26), 11), report=tr(2026, 2, 9), archive=tr(2026, 3, 2, 10, 30)),
    2: dict(year="2025-2026", y=2025, sem="Bahar", open=tr(2026, 2, 16), vize=(tr(2026, 4, 6), 12), final=(tr(2026, 6, 1), 12),
            but=(tr(2026, 6, 22), 11), report=tr(2026, 7, 6), archive=tr(2026, 9, 7, 10, 30)),
    3: dict(year="2026-2027", y=2026, sem="Guz", open=tr(2026, 9, 21), vize=(tr(2026, 11, 9), 12), final=None, but=None,
            report=None, archive=None),
}
LIMIT = tr(2026, 12, 13, 18, 0)


def workday(t, add_days):
    t = t + dt.timedelta(days=add_days)
    while t.weekday() >= 5:
        t += dt.timedelta(days=1)
    return t


def at_hour(t, r, lo=9, hi=18):
    return t.replace(hour=r.randint(lo, hi - 1), minute=r.randint(0, 59))


# ---------------------------------------------------------------------------------------------- olay kuyruğu
EVENTS = []   # (sim zamanı, sıra, anahtar, iş)
SEQ = [0]


def add(when, key, fn):
    if when > LIMIT:
        return
    SEQ[0] += 1
    EVENTS.append((when, SEQ[0], key, fn))


def run_events():
    """Olayları zamana göre işler; aynı 2 saatlik dilimdekiler paralel (aynı anahtar sıralı)."""
    import heapq
    heap = [(w, s, k, f) for (w, s, k, f) in EVENTS]
    EVENTS.clear()
    heapq.heapify(heap)
    done = 0
    with cf.ThreadPoolExecutor(ARGS.workers) as pool:
        while heap:
            w0 = heap[0][0]
            block = w0.replace(minute=0, second=0, microsecond=0)
            block = block.replace(hour=block.hour - block.hour % 2)
            end = block + dt.timedelta(hours=2)
            batch = []
            while heap and heap[0][0] < end:
                batch.append(heapq.heappop(heap))
            groups = collections.OrderedDict()
            for e in batch:
                groups.setdefault(e[2], []).append(e)
            s0 = min(e[0] for e in batch)
            s1 = max(max(e[0] for e in batch) + dt.timedelta(minutes=25), s0 + dt.timedelta(minutes=10))
            s1 = min(s1, end + dt.timedelta(minutes=20))

            def run_group(evs):
                for (w, s, k, f) in evs:
                    try:
                        f(w)
                    except Exception as ex:
                        STATE["errors"] += 1
                        log("HATA", w.isoformat(), k, repr(ex)[:600])
                        log(traceback.format_exc()[-1500:])
            with CLOCK.slice(s0, s1):
                list(pool.map(run_group, groups.values()))
            # yeni eklenen olaylar (ör. bütünleme) yığına alınır
            for e in EVENTS:
                heapq.heappush(heap, e)
            EVENTS.clear()
            done += len(batch)
            if done % 200 < len(batch):
                print("  %s  %d olay, %d hata" % (block.strftime("%Y-%m-%d %H:%M"), done, STATE["errors"]), flush=True)


# ---------------------------------------------------------------------------------------------- ders açılışı
OUTCOME_TEMPLATES = [
    "{ad} dersinin temel kavramlarını ve terminolojisini açıklar.",
    "{ad} kapsamındaki temel yöntem ve teknikleri problemlere uygular.",
    "{ad} ile ilgili problemleri analiz eder ve uygun çözüm yolunu seçer.",
    "{ad} konularındaki bilgiyi mesleki uygulamalarla ilişkilendirir.",
    "{ad} alanındaki güncel gelişmeleri izler ve yorumlar.",
    "{ad} konusunda edindiği bilgileri yazılı ve sözlü olarak ifade eder.",
]


def tcase(name):
    w = []
    for p in name.split():
        p2 = p.replace("I", "ı").replace("İ", "i").lower()
        w.append(p2[:1].replace("i", "İ").replace("ı", "I").upper() + p2[1:] if p2 not in ("ve", "ile", "için") else p2)
    return " ".join(w)


def method_for(dept, r):
    x = r.random()
    if dept == 11:
        return "OpenEnded" if x < 0.85 else "Mixed"
    if dept == 12:
        return "MultipleChoice" if x < 0.6 else ("OpenEnded" if x < 0.88 else "Mixed")
    if dept in (6, 7):
        return "MultipleChoice" if x < 0.8 else ("Mixed" if x < 0.9 else "OpenEnded")
    return "MultipleChoice" if x < 0.84 else ("Mixed" if x < 0.92 else "OpenEnded")


def open_courses(tn, dept, when):
    T = TERMS[tn]
    head = api_of(HEADS[dept])
    ov = head.get("/api/department/overview?year=%s&semester=%s" % (T["year"], T["sem"]))
    matched = [p for p in ov["pending"] if p["matchedUserId"] and not p["courseClosed"]]
    if matched:
        head.post("/api/department/catalog/open-matched", {"year": T["year"], "semester": T["sem"]})
    # koordinatörü başka fakültede kayıtlı hoca: ders açılır, sorumlu sonradan bağlanır (fakülte dışı atama arayüzde yok)
    others = [p for p in ov["pending"] if not p["matchedUserId"] and not p["courseClosed"]]
    for p in others:
        head.post("/api/department/catalog/courses/%d/open" % p["catalogCourseId"], {"year": T["year"], "semester": T["sem"], "userIds": [], "assistantUserIds": []})
        log("FAKULTE_DISI", tn, dept, p["code"], p["coordinator"])
    ov = head.get("/api/department/overview?year=%s&semester=%s" % (T["year"], T["sem"]))
    r = random.Random(tn * 1000 + dept)
    assistants = [x["id"] for x in PLAN if x["role"] == "Assistant" and x["dept"] == dept]
    for c in ov["courses"]:
        if c["academicYear"] != T["year"] or c["semester"] != T["sem"]:
            continue
        resp = [i["userId"] for i in c["instructors"] if i["role"] == "Responsible"]
        if not resp:
            with LOCK:
                STATE.setdefault("orphans", []).append((tn, dept, c["id"], c["code"]))
            continue
        asst = None
        if assistants and r.random() < 0.16:
            asst = r.choice(assistants)
            head.put("/api/department/courses/%d/instructors" % c["id"], {"userIds": resp, "assistantUserIds": [asst]})
        typ, cs = CATALOG.get((dept, c["code"]), ("Zorunlu", c.get("curriculumSemester") or 1))
        STATE["courses"][(tn, c["id"])] = dict(tn=tn, id=c["id"], code=c["code"], name=c["name"], dept=dept, resp=resp[0], asst=asst,
                                                sem=cs, elective=typ.startswith("Seç"), seed=r.randint(1, 10 ** 9))


def fix_orphans():
    """Fakülte dışındaki koordinatörü derse bağlar (SQL; arayüz fakülte dışı atamaya izin vermez)."""
    names = {x["key"]: x for x in PLAN}
    rows = []
    for tn, dept, cid, code in STATE.get("orphans", []):
        coord = sql('select "Coordinator" from "DepartmentCatalogCourses" where "DepartmentId"=%d and "Code"=\'%s\'' % (dept, code))[0][0]
        import kisiler
        _, _, raw = kisiler.parse(coord)
        p = names.get(raw.upper())
        if not p:
            log("SAHIPSIZ", cid, code, coord)
            continue
        rows.append((cid, p["id"], HEADS[dept]))
        typ, cs = CATALOG.get((dept, code), ("Zorunlu", 1))
        name = sql('select "Name" from "Courses" where "Id"=%d' % cid)[0][0]
        STATE["courses"][(tn, cid)] = dict(tn=tn, id=cid, code=code, name=name, dept=dept, resp=p["id"], asst=None, sem=cs,
                                           elective=typ.startswith("Seç"), seed=cid * 7919)
    if rows:
        sql_exec("".join('INSERT INTO "CourseInstructors"("CourseId","UserId","Role","AssignedByUserId","AssignedAt") VALUES (%d,%d,0,%d,now());\n' % r
                         for r in rows))
    STATE["orphans"] = []


# ---------------------------------------------------------------------------------------------- sınavlar
def ensure_outcomes(api, c):
    outs = api.get("/api/courses/%d/outcomes" % c["id"])["outcomes"]
    if any(o["isActive"] for o in outs):
        return outs
    r = random.Random(c["seed"])
    ad = tcase(c["name"])
    for k, t in enumerate(r.sample(OUTCOME_TEMPLATES, r.randint(4, 5)), 1):
        api.post("/api/courses/%d/outcomes" % c["id"], {"code": "D.Ö.Ç.%d" % k, "description": t.format(ad=ad)})
    return api.get("/api/courses/%d/outcomes" % c["id"])["outcomes"]


def students_of(c):
    T = TERMS[c["tn"]]
    return class_list(c["dept"], T["y"], c["sem"], c["elective"], c["seed"])


def entry_user(c, r):
    return c["asst"] if c["asst"] and r.random() < 0.55 else c["resp"]


def do_exam(c, etype, when, studs=None):
    r = random.Random(c["seed"] + {"Vize": 1, "Final": 2, "Butunleme": 3}[etype])
    uid = entry_user(c, r)
    api = api_of(uid)
    outs = ensure_outcomes(api, c)
    studs = studs if studs is not None else students_of(c)
    if not studs:
        return
    ai_map = r.random() < 0.42
    ai_key = r.random() < 0.12
    diff = c.setdefault("diff", random.Random(c["seed"]).gauss(0, 0.45)) + {"Vize": 0, "Final": 0.15, "Butunleme": -0.1}[etype]
    res = enter_exam(api, c["id"], etype, c["method"], studs, c["seed"] * 3 + len(etype), outs, ai_map=ai_map, ai_key=ai_key,
                     difficulty=diff, absent_rate=0.05 if etype == "Vize" else 0.07 if etype == "Final" else 0.16)
    res.update(type=etype, user=uid, at=when.isoformat())
    with LOCK:
        c.setdefault("exams", {})[etype] = res
    # yapay zekâ değerlendirmesi (sahte Gemini üzerinden; sistem kendisi ister ve kaydeder)
    if r.random() < 0.55:
        try:
            api_of(c["resp"] if r.random() < 0.7 else uid).post("/api/exams/%d/report/analysis" % res["id"])
        except ApiError as ex:
            log("ANALIZ", c["id"], etype, ex.status)
    elif r.random() < 0.25:
        api.put("/api/exams/%d/report/analysis" % res["id"], {
            "genelBasari": r.choice(["Sınav sonuçları dersin genel hedefleriyle uyumludur; öğrencilerin büyük bölümü temel konuları kavramıştır.",
                                     "Öğrencilerin bir kısmı uygulama sorularında zorlanmış, kavramsal sorularda ise daha başarılı olmuştur.",
                                     "Sınıf ortalaması önceki dönemlere yakındır; zorlanılan konular derste yeniden ele alınacaktır."]),
            "iyilestirmeOnerileri": r.choice(["Zorlanılan konular için ek uygulama saatleri planlanacaktır.",
                                              "Ödev ve kısa sınavlarla konu tekrarları yapılacaktır."]), "manual": True})
    # rapor gönderimi
    sub = workday(when, r.choice([0, 0, 1, 1, 2, 3, 5]))
    sub = at_hour(sub, r) if sub.date() != when.date() else when + dt.timedelta(minutes=r.randint(20, 90))
    def submit(w, c=c, res=res, r=r):
        a = api_of(c["resp"])
        if r.random() < 0.3:
            a.put("/api/exams/%d/report/exemplars" % res["id"], {"high": r.randint(1, 3), "mid": r.randint(0, 2), "low": r.randint(1, 3)})
        a.post("/api/exams/%d/report/submit" % res["id"], {})
        with LOCK:
            res["submitted"] = w.isoformat()
        after_submit(c, etype, w)
    add(sub, "c%d" % c["id"], submit)


def after_submit(c, etype, w):
    T = TERMS[c["tn"]]
    r = random.Random(c["seed"] + 99)
    if etype == "Vize" and T["final"]:
        d0, span = T["final"]
        ex = workday(d0, r.randint(0, span))
        when = at_hour(workday(ex, r.randint(1, 6)), r)
        add(max(when, w + dt.timedelta(days=1)), "c%d" % c["id"], lambda w2, c=c: do_exam(c, "Final", w2, students_of(c)))
    elif etype == "Final":
        d0, span = T["but"]
        ex = workday(d0, r.randint(0, span))
        when = at_hour(workday(ex, r.randint(1, 6)), r)
        add(max(when, w + dt.timedelta(days=1)), "c%d" % c["id"], lambda w2, c=c: makeup(c, w2))
    elif etype == "Butunleme":
        term_close(c, w)
    elif etype == "Vize" and c["tn"] == 3:
        review_2026(c, w)


def makeup(c, when):
    api = api_of(c["resp"])
    t = api.get("/api/courses/%d/term" % c["id"])
    elig = {x["studentNo"] for x in t["rows"] if x["letter"] == "FF" or x["finalAbsent"]}
    r = random.Random(c["seed"] + 5)
    studs = [s for s in students_of(c) if s["no"] in elig and r.random() < 0.88]
    if len(studs) < 1:
        term_close(c, when)
        return
    for s in studs:
        s["theta"] += 0.25   # bütünlemeye hazırlanan öğrenci
    do_exam(c, "Butunleme", when, studs)


def term_close(c, w):
    r = random.Random(c["seed"] + 7)
    T = TERMS[c["tn"]]
    when = at_hour(workday(max(T["report"], w), r.randint(0, 8)), r)
    def fin(w2, c=c, r=r):
        a = api_of(c["resp"])
        a.post("/api/courses/%d/term/finalize" % c["id"], {"reason": None})
        improve(c, a, r)
        a.post("/api/courses/%d/term-report/submit" % c["id"], {})
        with LOCK:
            c["termSubmitted"] = w2.isoformat()
    add(when, "c%d" % c["id"], fin)


PROBLEMS = ["{code} çıktısının başarısı hedefin altında kaldı (%{rate}).",
            "{code} çıktısına bağlı sorularda öğrencilerin çoğu zorlandı; başarı %{rate}.",
            "{code} çıktısı için ulaşma oranı %{rate} ile hedefin gerisinde."]
ACTIONS = ["İlgili konular için haftalık ek uygulama saati açılacak ve çözümlü örnekler paylaşılacak.",
           "Konu anlatımı somut örneklerle zenginleştirilecek; dönem içinde kısa sınavlarla izlenecek.",
           "Ders planında bu konulara ayrılan süre artırılacak ve laboratuvar/uygulama etkinlikleri eklenecek.",
           "Ödevler bu çıktıya yönelik yeniden düzenlenecek ve geri bildirim süresi kısaltılacak."]


def improve(c, api, r):
    final = c.get("exams", {}).get("Final")
    if not final:
        return
    rep = api.get("/api/exams/%d/report" % final["id"])
    weak = [o for o in rep["outcomes"] if o.get("successRate") is not None and o["successRate"] < (rep.get("outcomeThreshold") or 60)]
    for o in weak[: r.choice([1, 1, 2])]:
        rate = round(o["successRate"], 1)
        api.post("/api/courses/%d/improvement" % c["id"], {
            "examId": final["id"], "outcomeCode": o["code"],
            "problem": r.choice(PROBLEMS).format(code=o["code"], rate=str(rate).replace(".", ",")),
            "action": r.choice(ACTIONS), "status": r.choice([0, 0, 1]), "effectNote": None, "baselineRate": rate, "followUpRate": None})


REV_NOTES = ["Madde analizinde ayırt ediciliği düşük sorular için açıklama ekleyiniz.",
             "Öğrenme çıktısı eşleştirmesinde bazı sorular tek çıktıya bağlanmış; ikincil çıktıları gözden geçiriniz.",
             "Sınav değerlendirmesi bölümüne zorlanılan konular için alınacak önlemleri yazınız.",
             "Girmeyen öğrenci sayısı yüksek görünüyor; sınıf listesini kontrol ediniz.",
             "Ortak ek puanın gerekçesini rapora ekleyiniz."]


def review_2026(c, w):
    """2026-2027: başkanların bir kısmı raporlardan revizyon ister; öğretim elemanlarının çoğu düzeltip yeniden gönderir."""
    r = random.Random(c["seed"] + 11)
    vize = c["exams"]["Vize"]
    if r.random() < 0.13:
        when = at_hour(workday(w, r.randint(1, 6)), r)
        def ask(w2, c=c, vize=vize, r=r):
            reviewer = HEADS[c["dept"]] if r.random() < 0.8 else DEANS[DEPTS[c["dept"]][1]]
            api_of(reviewer).post("/api/exams/%d/report/request-revision" % vize["id"], {"note": r.choice(REV_NOTES)})
            with LOCK:
                vize["revision"] = w2.isoformat()
            if r.random() < 0.6:
                fix = at_hour(workday(w2, r.randint(1, 4)), r)
                def resub(w3, c=c, vize=vize, r=r):
                    a = api_of(c["resp"])
                    if r.random() < 0.35:
                        g = a.get("/api/exams/%d/grades" % vize["id"])
                        rows = [{"resultId": x["resultId"], "bonus": x["bonus"], "questionScores": None, "absent": None} for x in g["rows"]]
                        tgt = r.choice([x for x in rows if not g["rows"][rows.index(x)]["absent"]] or rows)
                        tgt["bonus"] = (tgt["bonus"] or 0) + r.choice([2, 3, 5])
                        a.put("/api/exams/%d/grades" % vize["id"], {"rows": rows, "commonBonus": g.get("commonBonus") or 0,
                                                                     "reason": r.choice(["Öğrenci itirazı üzerine yeniden değerlendirme", "Maddi hata düzeltmesi"])})
                    a.post("/api/exams/%d/report/submit" % vize["id"], {"note": "İstenen düzeltmeler yapıldı."})
                add(fix, "c%d" % c["id"], resub)
        add(when, "c%d" % c["id"], ask)


# ---------------------------------------------------------------------------------------------- başkan ve dekan görüntülemeleri
def browse(when, uid, kind, ref):
    a = api_of(uid)
    if kind == "exam":
        a.get("/api/exams/%d/report" % ref)
        if random.Random(ref).random() < 0.35:
            a.call("GET", "/api/exams/%d/report.pdf" % ref, expect=(200,), raw=True)
    elif kind == "term":
        a.get("/api/courses/%d/term-report" % ref)
    elif kind == "inbox":
        a.get("/api/report-center/inbox?year=%s" % ref)


# ---------------------------------------------------------------------------------------------- ana akış
def schedule_term(tn):
    T = TERMS[tn]
    depts = [ARGS.only_dept] if ARGS.only_dept else sorted(DEPTS)
    for d in depts:
        r = random.Random(tn * 77 + d)
        add(at_hour(workday(T["open"], r.randint(0, 4)), r, 9, 16), "open%d" % d, lambda w, d=d: open_courses(tn, d, w))


def schedule_exams(tn):
    T = TERMS[tn]
    for key, c in list(STATE["courses"].items()):
        if c["tn"] != tn or c.get("scheduled"):
            continue
        c["scheduled"] = True
        r = random.Random(c["seed"])
        c["method"] = method_for(c["dept"], r)
        if tn == 3 and c["dept"] == 2:
            continue   # Bilgisayar Mühendisliği 2026-2027 Güz vizeleri henüz girilmedi
        d0, span = T["vize"]
        ex = workday(d0, r.randint(0, span))
        when = at_hour(workday(ex, r.choice([1, 1, 2, 2, 3, 4, 5, 6, 8])), r)
        add(when, "c%d" % c["id"], lambda w, c=c: do_exam(c, "Vize", w))


def archive(tn):
    T = TERMS[tn]
    for f, dean in DEANS.items():
        deps = [d for d, (_, ff) in DEPTS.items() if ff == f]
        r = random.Random(tn * 13 + f)
        when = T["archive"] + dt.timedelta(minutes=r.randint(0, 200))
        def go(w, dean=dean, deps=deps):
            api_of(dean).post("/api/admin/terms/bulk", {"year": T["year"], "semester": T["sem"], "departmentIds": deps, "status": "Archived",
                                                          "reason": "%s %s dönemi notları kesinleşti" % (T["year"], "Güz" if T["sem"] == "Guz" else "Bahar")})
        add(when, "arsiv%d" % f, go)


def browsing(tn):
    """Rapor gönderiminden sonra başkan ve dekanların raporları açması (işlem kayıtlarına düşer)."""
    r = random.Random(tn * 991)
    for c in [c for c in STATE["courses"].values() if c["tn"] == tn]:
        for et, e in (c.get("exams") or {}).items():
            if e.get("submitted") and r.random() < 0.3:
                t = dt.datetime.fromisoformat(e["submitted"])
                viewer = HEADS[c["dept"]] if r.random() < 0.75 else DEANS[DEPTS[c["dept"]][1]]
                add(at_hour(workday(t, r.randint(1, 7)), r), "v%d" % viewer, lambda w, v=viewer, i=e["id"]: browse(w, v, "exam", i))
        if c.get("termSubmitted") and r.random() < 0.35:
            t = dt.datetime.fromisoformat(c["termSubmitted"])
            viewer = HEADS[c["dept"]] if r.random() < 0.6 else DEANS[DEPTS[c["dept"]][1]]
            add(at_hour(workday(t, r.randint(1, 9)), r), "v%d" % viewer, lambda w, v=viewer, i=c["id"]: browse(w, v, "term", i))


def main():
    terms = [int(x) for x in ARGS.terms.split(",")]
    for tn in terms:
        print("dönem", tn, TERMS[tn]["year"], TERMS[tn]["sem"], flush=True)
        schedule_term(tn)
        run_events()
        fix_orphans()
        schedule_exams(tn)
        print("  ders:", sum(1 for c in STATE["courses"].values() if c["tn"] == tn), flush=True)
        run_events()
        browsing(tn)
        run_events()
        if TERMS[tn]["archive"]:
            archive(tn)
            run_events()
    json.dump({"%d:%d" % k: v for k, v in STATE["courses"].items()}, open(os.path.dirname(os.path.abspath(__file__)) + "/dersler.json", "w"), ensure_ascii=False, default=str)
    print("bitti; hata:", STATE["errors"], flush=True)


if __name__ == "__main__":
    main()
