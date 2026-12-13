"""Bologna koordinatörlerinden kişi planı (kisiler.json): ad, unvan, e-posta, personel no, ana bölüm, rol; uydurma asistanlar."""
import collections, json, random, re, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import sql

R = random.Random(20250901)

TITLES = [  # (Bologna yazımı, sistemdeki unvan, kıdem)
    (r"PROF\.\s*DR\.", "Prof. Dr.", 1),
    (r"DOÇ\.\s*DR\.", "Doç. Dr.", 2),
    (r"DR\.\s*ÖĞRETİM\s*ÜYESİ|DR\.\s*ÖĞR\.\s*ÜYESİ", "Dr. Öğr. Üyesi", 3),
    (r"ARŞ\.\s*GÖR\.\s*DR\.", "Arş. Gör. Dr.", 5),
    (r"ÖĞR\.\s*GÖR\.\s*DR\.", "Öğr. Gör. Dr.", 4),
    (r"ÖĞR\.\s*GÖR\.", "Öğr. Gör.", 6),
    (r"ARŞ\.\s*GÖR\.", "Arş. Gör.", 7),
]

LOWER = str.maketrans({"I": "ı", "İ": "i"})
UPPER1 = {"i": "İ", "ı": "I"}


def tr_cap(w):
    w = w.translate(LOWER).lower()
    return (UPPER1.get(w[0], w[0].upper()) + w[1:]) if w else w


ASCII = str.maketrans("çğıöşüÇĞİÖŞÜâîûÂÎÛ", "cgiosuCGIOSUaiuAIU")


def fold(s):
    return s.translate(ASCII).lower()


def parse(coord):
    c = re.sub(r"\s+", " ", coord.strip())
    for pat, title, rank in TITLES:
        m = re.match(r"^(%s)\s*" % pat, c, re.I)
        if m:
            return title, rank, c[m.end():].strip()
    return "Öğr. Gör.", 6, c


def build():
    deps = {int(i): (n, int(f)) for i, n, f in sql('select "Id","Name","FacultyId" from "Departments"')}
    facs = {int(i): n for i, n in sql('select "Id","Name" from "Faculties"')}
    rows = sql('select c."Id",c."DepartmentId",c."Code",c."Name",c."CurriculumSemester",c."Coordinator" from "DepartmentCatalogCourses" c')
    people = {}
    for cid, dep, code, name, sem, coord in rows:
        if coord.strip() in ("", "-"):
            continue
        title, rank, raw = parse(coord)
        key = raw.upper()
        p = people.setdefault(key, {"raw": raw, "title": title, "rank": rank, "deps": collections.Counter(), "courses": []})
        if rank < p["rank"]:
            p["title"], p["rank"] = title, rank
        p["deps"][int(dep)] += 1
        p["courses"].append(int(cid))
    plan = []
    for key, p in people.items():
        words = [tr_cap(w) for w in p["raw"].split()]
        home = sorted(p["deps"].items(), key=lambda kv: (-kv[1], kv[0]))[0][0]
        plan.append({"key": key, "fullName": " ".join(words), "given": words[:-1], "surname": words[-1], "title": p["title"],
                     "rank": p["rank"], "dept": home, "faculty": deps[home][1], "courses": len(p["courses"]),
                     "otherDepts": sorted(d for d in p["deps"] if d != home), "role": "Instructor"})
    # ---------------------------------------------------------------- dekan ve başkanlar (aynı kişi olamaz)
    for f in sorted(facs):
        cands = sorted([x for x in plan if x["faculty"] == f], key=lambda x: (x["rank"], -x["courses"], x["fullName"]))
        fdeps = sorted(d for d, (_, ff) in deps.items() if ff == f)
        heads = {}
        for d in fdeps:
            dc = [x for x in cands if x["dept"] == d]
            profs = [x for x in dc if x["rank"] == 1] or [x for x in dc if x["rank"] == 2] or dc
            heads[d] = profs[0] if profs else None
        taken = {id(h) for h in heads.values() if h}
        dean_pool = [x for x in cands if x["rank"] == 1 and id(x) not in taken] or [x for x in cands if x["rank"] <= 2 and id(x) not in taken]
        dean = dean_pool[min(1, len(dean_pool) - 1)] if dean_pool else None
        if dean:
            dean["role"] = "Dean"
        for d, h in heads.items():
            if h is None or h is dean:
                continue
            h["role"] = "DepartmentHead"
    # ---------------------------------------------------------------- uydurma asistanlar (bölüm başına 1-3)
    first = ["Elif", "Zeynep", "Merve", "Büşra", "Esra", "Ayşe", "Fatma", "Kübra", "Sena", "Gizem", "Ahmet", "Mehmet", "Mustafa",
             "Emre", "Burak", "Furkan", "Yusuf", "Ömer", "Enes", "Kaan", "Oğuzhan", "Serkan", "Hüseyin", "İbrahim", "Tuğba", "Rabia"]
    last = ["Yıldız", "Aydın", "Öztürk", "Kılıç", "Arslan", "Doğan", "Kaya", "Çelik", "Şahin", "Yılmaz", "Koç", "Kurt", "Özdemir",
            "Erdoğan", "Polat", "Aksoy", "Korkmaz", "Güneş", "Karaca", "Tekin", "Bulut", "Avcı", "Uçar", "Ateş", "Sarı", "Taş"]
    used = {x["fullName"] for x in plan}
    for d in sorted(deps):
        for _ in range(R.choice([1, 2, 2, 3])):
            while True:
                fn, ln = R.choice(first), R.choice(last)
                if fn + " " + ln not in used:
                    break
            used.add(fn + " " + ln)
            plan.append({"key": (fn + " " + ln).upper(), "fullName": fn + " " + ln, "given": [fn], "surname": ln, "title": "Arş. Gör.",
                         "rank": 7, "dept": d, "faculty": deps[d][1], "courses": 0, "otherDepts": [], "role": "Assistant"})
    # ---------------------------------------------------------------- e-posta ve personel no
    emails = set()
    for x in plan:
        g = [fold(w) for w in x["given"]] or ["hoca"]
        s = fold(x["surname"])
        for cand in [g[0] + "." + s] + (["".join(g) + "." + s] if len(g) > 1 else []) + [g[0] + "." + s + str(i) for i in range(2, 9)]:
            cand = re.sub(r"[^a-z0-9.]", "", cand) + "@emre.edu.tr"
            if cand not in emails:
                emails.add(cand)
                x["email"] = cand
                break
    plan.sort(key=lambda x: (x["faculty"], x["dept"], {"Dean": 0, "DepartmentHead": 1, "Instructor": 2, "Assistant": 3}[x["role"]], x["fullName"]))
    for i, x in enumerate(plan):
        x["staffNo"] = str(10000000 + i)
    return plan, deps, facs


if __name__ == "__main__":
    plan, deps, facs = build()
    json.dump(plan, open(os.path.dirname(os.path.abspath(__file__)) + "/kisiler.json", "w"), ensure_ascii=False, indent=1)
    c = collections.Counter(x["role"] for x in plan)
    print(len(plan), dict(c))
    for x in plan:
        if x["role"] in ("Dean", "DepartmentHead"):
            print(x["role"], facs[x["faculty"]], deps[x["dept"]][0], x["title"], x["fullName"], x["email"], x["staffNo"])
    print("çapraz fakülte:", [(x["fullName"], x["otherDepts"]) for x in plan if any(deps[d][1] != x["faculty"] for d in x["otherDepts"])])
