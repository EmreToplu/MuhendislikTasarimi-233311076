"""A aşaması (Eylül 2025): hesaplar. Panel dekan ve başkan adaylarını açar, dekanları atar; dekan başkanları atar;
başkanlar bölüm hocalarını ve asistanları açar; her kullanıcı ilk girişte şifresini ORNEK_SIFRE ortam değişkenindeki değer yapar. Kapalı katalog dersleri kapatılır."""
import json, random, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *

SIFRE = os.environ["ORNEK_SIFRE"]  # örnek hesapların ortak şifresi; depoda tutulmaz

R = random.Random(7)
CLOCK = Clock(os.path.dirname(os.path.abspath(__file__)) + "/saat.jsonl")
plan = json.load(open(os.path.dirname(os.path.abspath(__file__)) + "/kisiler.json"))
panel = Api(sysadmin_token(), ua=UA.format(v=139))
ROLE_NAME = {"Dean": "Dean", "DepartmentHead": "DepartmentHead", "Instructor": "Instructor", "Assistant": "Assistant"}


def tok(x, must=False):
    role = x.get("sysRole", "Instructor")
    return user_token(x["id"], x["fullName"], x["email"], role, must)


def create_panel(x, when):
    with CLOCK.slice(when, when + dt.timedelta(minutes=3)):
        r = panel.post("/api/sysadmin/users", {"fullName": x["fullName"], "title": x["title"], "email": x["email"], "staffNo": x["staffNo"],
                                               "role": "Instructor", "facultyId": x["faculty"], "departmentId": x["dept"]})
    x["id"], x["temp"], x["sysRole"] = r["user"]["id"], r["tempPassword"], "Instructor"


def change_pw(x, when):
    api = Api(tok(x, must=True), ua=UA.format(v=R.choice([139, 140, 141])))
    with CLOCK.slice(when, when + dt.timedelta(minutes=2)):
        api.post("/api/auth/change-password", {"currentPassword": x["temp"], "newPassword": SIFRE})
    x.pop("temp", None)


def main():
    deans = [x for x in plan if x["role"] == "Dean"]
    heads = [x for x in plan if x["role"] == "DepartmentHead"]
    # 1) Panel: dekan ve başkan adayları (1 Eylül 2025), dekan atamaları
    t = tr(2025, 9, 1, 9, 40)
    for x in deans + heads:
        create_panel(x, t)
        t += dt.timedelta(minutes=R.randint(2, 5))
    for x in deans:
        with CLOCK.slice(t, t + dt.timedelta(minutes=2)):
            panel.put("/api/sysadmin/faculties/%d/dean" % x["faculty"], {"userId": x["id"]})
        x["sysRole"] = "Dean"
        t += dt.timedelta(minutes=R.randint(2, 4))
    # 2) Dekanlar şifre değiştirir ve başkanları atar (1-2 Eylül)
    for x in deans:
        change_pw(x, tr(2025, 9, 1, 14, R.randint(0, 50)))
    for h in heads:
        dean = next(d for d in deans if d["faculty"] == h["faculty"])
        when = tr(2025, 9, 2, 9 + R.randint(0, 5), R.randint(0, 59))
        with CLOCK.slice(when, when + dt.timedelta(minutes=2)):
            Api(tok(dean)).put("/api/admin/departments/%d/head" % h["dept"], {"userId": h["id"]})
        h["sysRole"] = "DepartmentHead"
        change_pw(h, when + dt.timedelta(hours=R.randint(2, 20)))
    # 3) Başkanlar bölüm hesaplarını açar (3-9 Eylül), hocalar ilk girişte şifre değiştirir
    others = [x for x in plan if x["role"] in ("Instructor", "Assistant")]
    for x in others:
        head = next(h for h in heads if h["dept"] == x["dept"])
        when = tr(2025, 9, R.randint(3, 9), R.randint(9, 16), R.randint(0, 59))
        with CLOCK.slice(when, when + dt.timedelta(minutes=2)):
            r = Api(tok(head)).post("/api/admin/users", {"fullName": x["fullName"], "email": x["email"], "staffNo": x["staffNo"],
                                                          "role": x["role"], "title": x["title"], "departmentId": x["dept"]})
        x["id"], x["temp"], x["sysRole"] = r["user"]["id"], r["initialPassword"], x["role"]
        x["created"] = when.isoformat()
    for x in sorted(others, key=lambda x: x["created"]):
        c = dt.datetime.fromisoformat(x["created"])
        change_pw(x, c + dt.timedelta(hours=R.randint(1, 72), minutes=R.randint(0, 59)))
    json.dump(plan, open(os.path.dirname(os.path.abspath(__file__)) + "/kisiler.json", "w"), ensure_ascii=False, indent=1)

    # 4) Başkanlar Bologna'da koordinatörü olmayan katalog derslerini kapatır (8-10 Eylül)
    closed = sql('select c."Id",c."DepartmentId" from "DepartmentCatalogCourses" c where trim(c."Coordinator") in (\'\',\'-\')')
    by = {}
    for cid, d in closed:
        by.setdefault(int(d), []).append(int(cid))
    for d, ids in by.items():
        head = next(h for h in heads if h["dept"] == d)
        when = tr(2025, 9, R.randint(8, 10), R.randint(10, 15), R.randint(0, 59))
        with CLOCK.slice(when, when + dt.timedelta(minutes=3)):
            Api(tok(head)).put("/api/department/catalog/active", {"ids": ids, "isActive": False})
    print("hesaplar:", len(plan), "kapatılan katalog dersi:", len(closed))


if __name__ == "__main__":
    main()
