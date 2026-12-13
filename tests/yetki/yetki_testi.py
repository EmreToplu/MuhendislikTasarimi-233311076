#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Yetki testi (uctan uca). Her rolun belirteciyle YETKISIZ istekler atar; her istekte
  1) yanitin 401/403 (ya da kaynak baska derse/bolume aitse 404) oldugunu,
  2) veritabaninin DEGISMEDIGINI (AuditLogs disindaki tum tablolarin icerik ozeti)
dogrular. Yalnizca Python standart kutuphanesi + `psql` komutu kullanilir.

Kurulum (dekan, iki bolum, baskanlar, ogretim elemanlari, yardimci, iki ders) kabul testlerindeki
Ctx sinifiyla yapilir; kabul maddeleri calistirilmaz.

Kullanim (bos veritabaniyla baslatilmis API'ye karsi):
  python3 tests/yetki/yetki_testi.py --base http://localhost:5491 --api-log /tmp/api.log \
      --db "host=localhost port=5432 dbname=sinav_yetki user=postgres password=postgres"

Cikis kodu: tum istekler dogru reddedildiyse 0, aksi halde 1.
"""
import argparse
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "kabul"))
import kabul_testleri as K  # noqa: E402

DB = None
SONUC = []   # (aciklama, gecti, ayrinti)


# ------------------------------------------------------------------ veritabani ozeti
def psql(sql):
    r = subprocess.run(["psql", DB, "-At", "-v", "ON_ERROR_STOP=1", "-c", sql], capture_output=True, text=True)
    if r.returncode != 0:
        raise SystemExit("psql hatasi: " + r.stderr)
    return r.stdout.strip()


_TABLES = None


def fingerprint():
    """AuditLogs, SecurityEvents ve ErrorLogs disindaki her tablonun icerik ozeti (md5). Denetim kaydi yazilmasi serbesttir."""
    global _TABLES
    if _TABLES is None:
        _TABLES = [t for t in psql("select table_name from information_schema.tables where table_schema='public' "
                                   "and table_type='BASE TABLE' order by 1").split("\n")
                   if t and t not in ("AuditLogs", "SecurityEvents", "ErrorLogs")]   # [YONETIM] guvenlik olayi/hata kaydi yazilmasi serbest
    parts = ["select '%s' || ':' || md5(coalesce(string_agg(t::text, '|' order by t::text), '')) from \"%s\" t" % (n, n)
             for n in _TABLES]
    return dict(l.split(":", 1) for l in psql(" union all ".join(parts)).split("\n"))


def diff(a, b):
    return [k for k in a if a[k] != b.get(k)]


# ------------------------------------------------------------------ istek + dogrulama
def reddet(api, method, path, aciklama, body=None, files=None, form=None, kabul=(401, 403)):
    if isinstance(files, dict):
        files = list(files.items())
    before = fingerprint()
    r = api.call(method, path, body, files=files, form=form)
    after = fingerprint()
    degisen = diff(before, after)
    gecti = r.status in kabul and not degisen
    ayr = "%d %s" % (r.status, (r.msg() or "")[:110].replace("\n", " "))
    if degisen:
        ayr += " | DEGISEN TABLO: " + ",".join(degisen)
    SONUC.append(("%s  [%s %s]" % (aciklama, method, path), gecti, ayr))
    return r


def sizinti_yok(api, path, aciklama, alan, beklenen):
    """Parametre yok sayilip kendi verisi donmeli (baska bolumun verisi sizmamali)."""
    before = fingerprint()
    r = api.get(path)
    degisen = diff(before, fingerprint())
    j = r.json if isinstance(r.json, dict) else {}
    deger = alan(j) if r.status == 200 else None
    gecti = (r.status in (401, 403) or deger == beklenen) and not degisen
    SONUC.append(("%s  [GET %s]" % (aciklama, path), gecti, "%d, donen bolum=%s (beklenen %s)" % (r.status, deger, beklenen)))


def bologna_bekle(ctx):
    """Bolum olusturunca baslayan arka plan Bologna aktarimi bitmeden veritabani ozeti sabit kalmaz."""
    for _ in range(90):
        running = False
        for k in ("baskanA", "baskanB"):
            r = ctx.users[k]["api"].get("/api/department/bologna-sync/status")
            if r.status == 200 and isinstance(r.json, dict) and r.json.get("state") == "Running":
                running = True
        if not running:
            return
        time.sleep(2)


def main():
    global DB
    ap = argparse.ArgumentParser(description="Yetki testi")
    ap.add_argument("--base", default="http://localhost:5491")
    ap.add_argument("--api-log", required=True, help="API gunlugu (ilk kurulum sifreleri buradan okunur)")
    ap.add_argument("--db", required=True, help="psql baglanti dizesi (ayni veritabani)")
    a = ap.parse_args()
    DB = a.db

    ctx = K.Ctx(a.base, K.api_log_sifresi(a.api_log), K.api_log_sifresi(a.api_log, "ogretim@selcuk.edu.tr", False))
    U = ctx.users
    dean = ctx.admin
    hocaA, hocaB = U["hocaA1"]["api"], U["hocaB1"]["api"]
    yard, baskanA = U["yardimci"]["api"], U["baskanA"]["api"]
    cA, cB = ctx.course_a, ctx.course_b
    depA, depB = ctx.dep["A"]["id"], ctx.dep["B"]["id"]

    # Yardimci A dersine atanir; her derste birer sinav
    K.ok(hocaA.post("/api/courses/%d/assistants" % cA, {"userId": U["yardimci"]["id"]}), "yardimci atama")
    exA = ctx.new_exam("hocaA1", cA, "Vize")
    exB = ctx.new_exam("hocaB1", cB, "Vize")
    term_id = int(psql('select coalesce(max("Id"),0) from "AcademicTerms"') or 0)
    # Sifresini degistirmemis kullanici (MustChangePassword)
    r = K.ok(baskanA.post("/api/admin/users", {"fullName": "Yeni Hesap", "email": "yeni.%s@kabul.test" % ctx.suffix,
                                                "staffNo": "KY" + ctx.suffix, "role": "Instructor", "departmentId": depA}), "yeni hesap")
    yeni = K.Api(a.base, K.ok(K.Api(a.base).post("/api/auth/login", {"email": "yeni.%s@kabul.test" % ctx.suffix,
                                                                     "password": r["initialPassword"]}), "yeni giris")["token"])
    bologna_bekle(ctx)
    time.sleep(1)

    anon = K.Api(a.base)
    sahte = K.Api(a.base, "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sahte")
    # Gecerli govdeler: model dogrulamasi (400) yetki denetiminden once calistigi icin govde gecerli olmali ki yetki yolu sinansin
    ders = {"code": "XX1", "name": "X", "academicYear": ctx.year, "semester": "Guz"}
    anahtar = {"totalPoints": 100, "questionCount": 1, "bookletCount": 1, "keys": [{"booklet": "A", "answers": ["A"]}], "questionPoints": None}
    dosya = {"optical": ("optik.txt", b"123 A", "text/plain")}
    xlsx = {"file": ("proje.xlsx", b"PK\x03\x04sahte", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")}

    # ---------------------------------------------------------------- oturumsuz
    for m, p, b in [("GET", "/api/courses", None), ("GET", "/api/courses/%d" % cA, None), ("GET", "/api/admin/users", None),
                    ("POST", "/api/sysadmin/backups", None), ("GET", "/api/audit", None), ("PUT", "/api/admin/yz-settings", {"outcomeThreshold": 1, "aiEnabled": True}),
                    ("GET", "/api/exams/%d/report" % exA, None), ("PUT", "/api/exams/%d/answer-key" % exA, {}),
                    ("POST", "/api/department/bologna-sync", None), ("GET", "/api/departments/%d/catalog" % depA, None),
                    ("POST", "/api/admin/terms/bulk", {"year": ctx.year, "semester": "Guz", "status": "Closed", "departmentIds": [depA]}),
                    ("GET", "/api/ai/status", None), ("GET", "/api/settings/grade-ranges", None)]:
        reddet(anon, m, p, "Oturumsuz", b, kabul=(401,))
    reddet(sahte, "GET", "/api/courses", "Sahte belirtec", kabul=(401,))
    reddet(anon, "POST", "/api/exams/%d/upload" % exA, "Oturumsuz dosya yukleme", files=dosya, kabul=(401,))

    # ---------------------------------------------------------------- ogretim elemani -> baska ders/sinav
    O = "Ogretim el. (A) baska dersin"
    reddet(hocaA, "GET", "/api/courses/%d" % cB, O + " detayi")
    reddet(hocaA, "PUT", "/api/courses/%d" % cB, O + " bilgisi", ders)
    reddet(hocaA, "DELETE", "/api/courses/%d" % cB, O + " silme")
    reddet(hocaA, "POST", "/api/courses/%d/exams" % cB, O + " sinav acma", {"type": "Final", "method": "MultipleChoice"})
    reddet(hocaA, "GET", "/api/exams/%d" % exB, O + " sinavi")
    reddet(hocaA, "DELETE", "/api/exams/%d" % exB, O + " sinav sifirlama")
    reddet(hocaA, "PUT", "/api/exams/%d/answer-key" % exB, O + " cevap anahtari", anahtar)
    reddet(hocaA, "PUT", "/api/exams/%d/grades" % exB, O + " notlari", {"rows": [], "commonBonus": 0})
    reddet(hocaA, "PUT", "/api/exams/%d/matching" % exB, O + " eslestirme", {"matches": []})
    reddet(hocaA, "PUT", "/api/exams/%d/outcomes" % exB, O + " ciktilari", {"map": []})
    reddet(hocaA, "POST", "/api/exams/%d/upload" % exB, O + " dosya yukleme", files=dosya)
    reddet(hocaA, "POST", "/api/exams/%d/projects" % exB, O + " proje yukleme", files=xlsx, form={"name": "P", "mode": "AddOnTop", "weight": "10"})
    reddet(hocaA, "POST", "/api/exams/%d/answer-key/ai-parse" % exB, O + " YZ anahtar", files={"files": ("s.pdf", b"%PDF-1.4", "application/pdf")})
    reddet(hocaA, "POST", "/api/exams/%d/auto-match/ai-pairs" % exB, O + " YZ eslestirme", {"booklets": []})
    reddet(hocaA, "POST", "/api/exams/%d/auto-match/outcomes" % exB, O + " YZ cikti", {"questions": []})
    reddet(hocaA, "POST", "/api/exams/%d/report/analysis" % exB, O + " YZ analizi")
    reddet(hocaA, "POST", "/api/exams/%d/report/submit" % exB, O + " rapor gonderme", {"note": None})
    reddet(hocaA, "PUT", "/api/exams/%d/report/exemplars" % exB, O + " ornek kagit sayilari", {"high": 1, "mid": 1, "low": 1})   # [RAPOR]
    reddet(hocaA, "GET", "/api/courses/%d/term-report/flow" % cB, O + " donem raporu durumu")
    reddet(hocaA, "POST", "/api/courses/%d/term-report/submit" % cB, O + " donem raporu gonderme", {"note": None})
    reddet(hocaA, "POST", "/api/courses/%d/term-report/request-revision" % cB, O + " donem revizyonu", {"note": "x"})
    for uc in ("inbox", "accreditation", "consistency", "curriculum", "alerts", "faculty-compare", "bottlenecks", "kpi", "accreditation.pdf"):
        reddet(hocaA, "GET", "/api/report-center/" + uc, "Ogretim el. rapor merkezi " + uc)
    reddet(hocaA, "GET", "/api/exams/%d/report" % exB, O + " raporu")
    reddet(hocaA, "POST", "/api/exams/%d/optical/reparse" % exB, O + " optik yeniden okuma")
    reddet(hocaA, "PUT", "/api/exams/%d/evaluation" % exB, O + " degerlendirmesi", {"text": "x"})
    reddet(hocaA, "PUT", "/api/courses/%d/exams/%d/parent-weight" % (cB, exB), O + " bilesen yuzdesi", {"parentWeight": 10})
    reddet(hocaA, "PUT", "/api/courses/%d/exams/%d/parent-weight" % (cA, exB), "IDOR: kendi ders id + baska sinav id", {"parentWeight": 10}, kabul=(403, 404))
    reddet(hocaA, "POST", "/api/courses/%d/outcomes" % cB, O + " cikti ekleme", {"code": "OC9", "description": "x"})
    reddet(hocaA, "PUT", "/api/courses/%d/outcome-threshold" % cB, O + " cikti esigi", {"threshold": 10})
    reddet(hocaA, "POST", "/api/courses/%d/outcomes/bologna" % cB, O + " Bologna ciktilari")
    reddet(hocaA, "PUT", "/api/courses/%d/evaluation-plan" % cB, O + " degerlendirme plani", {"weights": {"Vize": 40, "Final": 60}})
    reddet(hocaA, "DELETE", "/api/courses/%d/evaluation-plan" % cB, O + " plan sifirlama")
    reddet(hocaA, "POST", "/api/courses/%d/term/finalize" % cB, O + " donem kesinlestirme", {"reason": "x"})
    reddet(hocaA, "POST", "/api/courses/%d/improvement" % cB, O + " iyilestirme", {"problem": "x", "action": "y", "status": 0})
    reddet(hocaA, "POST", "/api/courses/%d/assistants" % cB, O + " yardimci atama", {"userId": U["yardimci"]["id"]})
    reddet(hocaA, "GET", "/api/courses/%d/term" % cB, O + " donem notlari")

    # ---------------------------------------------------------------- ogretim elemani -> yonetim uclari
    Y = "Ogretim el. yonetim"
    for m, p, b in [("GET", "/api/admin/users", None),
                    ("POST", "/api/admin/users", {"fullName": "X", "email": "x.%s@kabul.test" % ctx.suffix, "staffNo": "X1", "role": "Instructor"}),
                    ("POST", "/api/admin/users/%d/reset-password" % U["hocaA2"]["id"], None),
                    ("PUT", "/api/admin/users/%d/role" % U["hocaA2"]["id"], {"role": "Assistant"}),
                    ("PUT", "/api/admin/grading/weights", {"midtermWeight": 50, "finalWeight": 50, "makeupRule": 0}),
                    ("POST", "/api/admin/grading/schemes", {"name": "X", "ranges": []}),
                    ("POST", "/api/admin/optical-layouts", {"name": "X"}),
                    ("PUT", "/api/admin/yz-settings", {"outcomeThreshold": 1, "aiEnabled": False}),
                    ("GET", "/api/admin/rule-versions", None),
                    ("POST", "/api/admin/departments", {"name": "X", "bolognaUrl": "https://bologna.selcuk.edu.tr/tr/Dersler/x"}),
                    ("PUT", "/api/admin/departments/%d/head" % depA, {"userId": U["hocaA1"]["id"]}),
                    ("POST", "/api/admin/terms/bulk", {"year": ctx.year, "semester": "Guz", "status": "Closed", "departmentIds": [depA]}),
                    ("PUT", "/api/admin/terms/%d/status" % max(term_id, 1), {"status": "Closed"}),
                    ("POST", "/api/admin/bologna/apply", {"keys": ["x"]}),
                    ("POST", "/api/department/bologna-sync", None),
                    ("PUT", "/api/department/courses/%d/instructors" % cA, {"userIds": [U["hocaA2"]["id"]]}),
                    ("POST", "/api/department/courses", {"code": "X1", "name": "X", "curriculumSemester": 1}),
                    ("GET", "/api/departments/%d/catalog" % depA, None),
                    ("GET", "/api/department/overview", None), ("GET", "/api/faculty/report", None)]:
        reddet(hocaA, m, p, Y, b)

    # ---------------------------------------------------------------- [YONETIM] yonetim paneli uclari: ana sitenin hicbir belirteci gecmez
    sysadmin_uclari = [
        ("GET", "/api/sysadmin/auth/me", None), ("GET", "/api/sysadmin/overview", None), ("GET", "/api/sysadmin/admins", None),
        ("POST", "/api/sysadmin/admins", {"username": "kotu.yonetici", "fullName": "X"}),
        ("GET", "/api/sysadmin/users", None),
        ("POST", "/api/sysadmin/users", {"fullName": "X", "email": "y.%s@kabul.test" % ctx.suffix, "staffNo": "Y1", "role": "Dean", "facultyId": 1}),
        ("POST", "/api/sysadmin/users/%d/reset-password" % U["hocaA2"]["id"], None),
        ("POST", "/api/sysadmin/users/%d/lock" % U["hocaA2"]["id"], None),
        ("GET", "/api/sysadmin/users/%d/temp-password" % U["hocaA2"]["id"], None),
        ("GET", "/api/sysadmin/password-requests", None),
        ("POST", "/api/sysadmin/faculties", {"name": "Kotu Fakulte", "code": "KF"}),
        ("PUT", "/api/sysadmin/password-policy", {"minLength": 8, "tempPasswordHours": 1, "lockoutThreshold": 0, "extraCommonPasswords": "", "builtInCount": 0}),
        ("PUT", "/api/sysadmin/maintenance", {"maintenanceMode": True, "maintenanceMessage": "x", "announcement": "x"}),
        ("POST", "/api/sysadmin/optical-layouts?facultyId=1", {"name": "X"}),
        ("POST", "/api/sysadmin/ai/keys", {"label": "x", "key": "x" * 40}),
        ("PUT", "/api/sysadmin/ai/models", {"order": [], "retryDelaySeconds": 5}),
        ("PUT", "/api/sysadmin/ai/global", {"enabled": False}),
        ("GET", "/api/sysadmin/ai/usage", None),
        ("GET", "/api/sysadmin/backups", None), ("POST", "/api/sysadmin/backups", None),
        ("PUT", "/api/sysadmin/backups/schedule", {"intervalHours": 24, "time": "03:00", "retentionDays": 3}),
        ("POST", "/api/sysadmin/backups/sinav_20260101_1200.dump/restore", None),
        ("GET", "/api/sysadmin/errors", None), ("GET", "/api/sysadmin/security-events", None),
        ("GET", "/api/sysadmin/bologna/status", None), ("POST", "/api/sysadmin/bologna/scan", {"url": None}),
        ("POST", "/api/sysadmin/bologna/start", {"units": ["Teknoloji Fakültesi"]}), ("POST", "/api/sysadmin/bologna/apply", {}),
        ("PUT", "/api/sysadmin/faculties/1/dean", {"userId": None}), ("PUT", "/api/sysadmin/optical-layouts/all", {"name": "X"}),
        ("GET", "/api/sysadmin/audit", None)]
    for kim, api_ in [("Oturumsuz", anon), ("Dekan", dean), ("Baskan", baskanA), ("Ogretim el.", hocaA), ("Yardimci", yard)]:
        for m, p, b in sysadmin_uclari:
            reddet(api_, m, p, kim + " yonetim paneli", b, kabul=(401,))
    reddet(hocaA, "POST", "/api/sysadmin/backups/upload", "Ogretim el. yedek yukleme", files={"file": ("sinav_20260101_1200.dump", b"PGDMP", "application/octet-stream")}, form={"restore": "true"}, kabul=(401,))
    reddet(dean, "POST", "/api/admin/backups", "Dekanlikta eski yedek ucu kaldirildi", kabul=(404, 405))
    reddet(yard, "GET", "/api/audit", "Asistan islem kayitlarini goremez", kabul=(403,))
    reddet(dean, "POST", "/api/admin/ai-keys", "Dekanlikta eski YZ anahtar ucu kaldirildi", {"label": "x", "key": "x" * 40}, kabul=(404, 405))

    # ---------------------------------------------------------------- yardimci
    reddet(yard, "POST", "/api/exams/%d/report/submit" % exA, "Yardimci rapor gonderme", {"note": None})
    reddet(yard, "POST", "/api/courses/%d/term-report/submit" % cA, "Yardimci donem raporu gonderme", {"note": None})   # [RAPOR]
    reddet(yard, "POST", "/api/courses/%d/term-report/request-revision" % cA, "Yardimci donem revizyonu", {"note": "x"})
    reddet(yard, "GET", "/api/report-center/inbox", "Yardimci rapor merkezi")
    reddet(yard, "PUT", "/api/courses/%d" % cA, "Yardimci ders bilgisi duzenleme", ders)
    reddet(yard, "DELETE", "/api/courses/%d" % cA, "Yardimci ders silme")
    reddet(yard, "POST", "/api/courses/%d/assistants" % cA, "Yardimci yardimci atama", {"userId": U["hocaA2"]["id"]})
    reddet(yard, "DELETE", "/api/courses/%d/assistants/%d" % (cA, U["yardimci"]["id"]), "Yardimci yardimci kaldirma")
    reddet(yard, "PUT", "/api/courses/%d/evaluation-plan" % cA, "Yardimci degerlendirme plani", {"weights": {"Vize": 40, "Final": 60}})
    reddet(yard, "POST", "/api/courses/%d/term/finalize" % cA, "Yardimci donem kesinlestirme", {"reason": "x"})
    reddet(yard, "GET", "/api/admin/users", "Yardimci kullanici listesi")
    reddet(yard, "PUT", "/api/exams/%d/answer-key" % exB, "Yardimci baska dersin sinavi", anahtar)

    # ---------------------------------------------------------------- bolum baskani -> baska bolum
    B = "Baskan A -> B bolumu"
    reddet(baskanA, "GET", "/api/courses/%d" % cB, B + " ders detayi")
    reddet(baskanA, "PUT", "/api/department/courses/%d/instructors" % cB, B + " ogretim el. atama", {"userIds": [U["hocaA1"]["id"]]})
    reddet(baskanA, "POST", "/api/courses/%d/assistants" % cB, B + " yardimci atama", {"userId": U["yardimci"]["id"]})
    reddet(baskanA, "GET", "/api/departments/%d/catalog" % depB, B + " katalogu")
    reddet(baskanA, "POST", "/api/admin/users/%d/reset-password" % U["hocaB1"]["id"], B + " sifre sifirlama")
    reddet(baskanA, "GET", "/api/admin/users/%d/temp-password" % U["hocaB1"]["id"], B + " gecici sifre")
    reddet(baskanA, "PUT", "/api/admin/users/%d" % U["hocaB1"]["id"], B + " kullanici duzenleme", {"fullName": "X", "email": U["hocaB1"]["email"], "staffNo": "X"})
    reddet(baskanA, "PUT", "/api/admin/users/%d/courses" % U["hocaB1"]["id"], B + " kullanici dersleri", {"courseIds": []})
    reddet(baskanA, "DELETE", "/api/admin/users/%d" % U["hocaB1"]["id"], B + " kullanici silme")
    reddet(baskanA, "POST", "/api/admin/users/%d/activate" % U["hocaB1"]["id"], B + " kullanici etkinlestirme")
    reddet(baskanA, "PUT", "/api/admin/users/%d/courses" % U["hocaA1"]["id"], B + " dersini kendi hocasina atama", {"courseIds": [cA, cB]})
    reddet(baskanA, "POST", "/api/exams/%d/report/request-revision" % exB, B + " revizyon isteme", {"note": "x"})
    reddet(baskanA, "POST", "/api/courses/%d/term-report/request-revision" % cB, B + " donem revizyonu", {"note": "x"})   # [RAPOR]
    reddet(baskanA, "GET", "/api/courses/%d/term-report/flow" % cB, B + " donem raporu durumu")
    reddet(baskanA, "PUT", "/api/exams/%d/report/exemplars" % exA, "Baskan ornek kagit sayisi (salt-okuma)", {"high": 1, "mid": 1, "low": 1})
    reddet(baskanA, "POST", "/api/courses/%d/term-report/submit" % cA, "Baskan donem raporu gonderme (dersi vermiyor)", {"note": None})
    for uc in ("faculty-compare", "bottlenecks", "kpi"):
        reddet(baskanA, "GET", "/api/report-center/" + uc, "Baskan dekanliga ozel rapor " + uc)
    sizinti_yok(baskanA, "/api/report-center/accreditation?departmentId=%d" % depB, B + " akreditasyonu (parametre yok sayilmali)", lambda j: j.get("departmentId"), depA)
    reddet(baskanA, "PUT", "/api/exams/%d/answer-key" % exA, "Baskan A kendi bolum dersine yazma (salt-okuma)", anahtar)
    reddet(baskanA, "PUT", "/api/admin/grading/weights", "Baskan dekanlik ayari", {"midtermWeight": 50, "finalWeight": 50, "makeupRule": 0})
    reddet(baskanA, "POST", "/api/sysadmin/backups", "Baskan yedek alma", kabul=(401,))
    reddet(baskanA, "POST", "/api/admin/terms/bulk", "Baskan donem kapatma", {"year": ctx.year, "semester": "Guz", "status": "Closed", "departmentIds": [depA]})
    sizinti_yok(baskanA, "/api/department/overview?departmentId=%d" % depB, B + " panosu (parametre yok sayilmali)", lambda j: (j.get("department") or {}).get("id"), depA)
    sizinti_yok(baskanA, "/api/department/report?departmentId=%d" % depB, B + " raporu (parametre yok sayilmali)", lambda j: j.get("departmentId"), depA)

    # ---------------------------------------------------------------- dekan: ders islemleri ve hesap yonetimi
    reddet(dean, "POST", "/api/admin/users", "Dekan hesap acma (baskana ait)", {"fullName": "X", "email": "y.%s@kabul.test" % ctx.suffix, "staffNo": "Y1", "role": "Instructor"})
    reddet(dean, "POST", "/api/courses/%d/exams" % cA, "Dekan sinav acma", {"type": "Final", "method": "MultipleChoice"})
    reddet(dean, "GET", "/api/report-center/consistency", "Dekan tutarlilik (baskana ozel)")   # [RAPOR]
    reddet(dean, "GET", "/api/report-center/curriculum", "Dekan mufredat onerileri (baskana ozel)")
    reddet(dean, "POST", "/api/courses/%d/term-report/submit" % cA, "Dekan donem raporu gonderme", {"note": None})
    reddet(dean, "PUT", "/api/exams/%d/answer-key" % exA, "Dekan sinava yazma", anahtar)
    reddet(dean, "POST", "/api/department/courses", "Dekan ders acma (baskana ait)", {"code": "X1", "name": "X", "curriculumSemester": 1})
    reddet(dean, "GET", "/api/exams/%d/report" % exA, "Dekan taslak rapor")
    reddet(dean, "GET", "/api/sysadmin/backups/..%2F..%2Fappsettings.json/download", "Yedek adi yol gecisi", kabul=(400, 401, 404))
    reddet(dean, "POST", "/api/sysadmin/backups/..%2Fsinav_20260101_1200.dump/restore", "Yedek geri yukleme yol gecisi", kabul=(400, 401, 404, 503))

    # ---------------------------------------------------------------- sifresini degistirmemis kullanici
    reddet(yeni, "GET", "/api/courses", "Sifre degistirmemis kullanici")
    reddet(yeni, "GET", "/api/admin/users", "Sifre degistirmemis kullanici yonetim")

    # ---------------------------------------------------------------- bolum degistirme (ogretim elemani) ve iyilestirme kaydi baska derse ait
    cj = hocaA.get("/api/courses/%d" % cA).json
    ders_a = {"code": cj["code"], "name": cj["name"], "academicYear": cj["academicYear"], "semester": cj["semester"],
              "department": cj.get("department") or "", "educationType": cj.get("educationType") or "", "classLevel": cj.get("classLevel") or "", "departmentId": depB}
    r = reddet(hocaA, "PUT", "/api/courses/%d" % cA, "Ogretim elemani dersin bolumunu degistirme", ders_a, kabul=(403,))
    SONUC.append(("Bolum degistirme iletisi", "yalnızca bölüm başkanı" in (r.msg() or ""), (r.msg() or "")[:90]))
    imp = {"problem": "Sorun", "action": "Onlem", "status": 0}
    rec = K.ok(hocaA.post("/api/courses/%d/improvement" % cA, imp), "iyilestirme kaydi (A)")
    reddet(hocaB, "PUT", "/api/courses/%d/improvement/%d" % (cB, rec["id"]), "Baska dersin iyilestirme kaydini duzenleme", imp, kabul=(404,))
    reddet(hocaB, "DELETE", "/api/courses/%d/improvement/%d" % (cB, rec["id"]), "Baska dersin iyilestirme kaydini silme", kabul=(404,))
    reddet(hocaA, "PUT", "/api/courses/%d/improvement/%d" % (cA, rec["id"] + 100000), "Olmayan iyilestirme kaydi", imp, kabul=(404,))
    gorulen = [x["id"] for x in K.ok(hocaB.get("/api/courses/%d/improvement" % cB), "B iyilestirme listesi")["actions"]]
    SONUC.append(("Baska dersin iyilestirme kaydi listede gorunmez [GET improvement]", rec["id"] not in gorulen, "B listesi=%s" % gorulen))

    # ---------------------------------------------------------------- kapali donem: dersin hicbir verisi degismez
    kapat = {"year": ctx.year, "semester": cj["semester"], "departmentIds": [depA], "reason": "yetki testi"}
    K.ok(dean.post("/api/admin/terms/bulk", dict(kapat, status="Closed")), "A bolumu donemini kapatma")
    try:
        kapali = [
            (hocaA, "POST", "/api/courses/%d/term/finalize" % cA, "Kapali donem: donem notu kesinlestirme", {"reason": "x"}),
            (hocaA, "POST", "/api/courses/%d/outcomes" % cA, "Kapali donem: cikti ekleme", {"code": "ZZ1", "description": "d"}),
            (hocaA, "PUT", "/api/courses/%d/outcome-threshold" % cA, "Kapali donem: cikti esigi", {"threshold": 55}),
            (hocaA, "POST", "/api/courses/%d/outcomes/bologna" % cA, "Kapali donem: Bologna'dan cikti getirme", None),
            (hocaA, "PUT", "/api/courses/%d" % cA, "Kapali donem: ders bilgisi duzenleme", dict(ders_a, departmentId=depA)),
            (hocaA, "POST", "/api/courses/%d/improvement" % cA, "Kapali donem: iyilestirme ekleme", imp),
            (hocaA, "PUT", "/api/courses/%d/improvement/%d" % (cA, rec["id"]), "Kapali donem: iyilestirme duzenleme", imp),
            (hocaA, "DELETE", "/api/courses/%d/improvement/%d" % (cA, rec["id"]), "Kapali donem: iyilestirme silme", None),
            (hocaA, "PUT", "/api/courses/%d/evaluation-plan" % cA, "Kapali donem: degerlendirme plani", {"weights": {"Vize": 40, "Final": 60}}),
            (yard, "POST", "/api/courses/%d/outcomes" % cA, "Kapali donem: yardimci cikti ekleme", {"code": "ZZ2", "description": "d"}),
            (baskanA, "PUT", "/api/department/courses/%d/instructors" % cA, "Kapali donem: hoca atama (baskan)", {"userIds": [U["hocaA1"]["id"]]}),
            (baskanA, "PUT", "/api/admin/users/%d/courses" % U["hocaA1"]["id"], "Kapali donem: kullanici derslerini degistirme", {"courseIds": []}),
            (hocaA, "DELETE", "/api/courses/%d" % cA, "Kapali donem: ders silme", None),
        ]
        mesaj = {}
        for api, m, path, ac, body in kapali:
            r = reddet(api, m, path, ac, body, kabul=(409,))
            mesaj[ac] = r.msg() or ""
        SONUC.append(("Kapali donem iletisi (ogretim elemani)", "bölüm başkanından dönemi açtırmasını" in mesaj["Kapali donem: cikti ekleme"], mesaj["Kapali donem: cikti ekleme"][:100]))
        SONUC.append(("Kapali donem iletisi (baskan)", "dekanlıktan" in mesaj["Kapali donem: hoca atama (baskan)"], mesaj["Kapali donem: hoca atama (baskan)"][:100]))
        d = hocaA.get("/api/courses/%d" % cA).json
        SONUC.append(("Ders DTO termClosed=true", d.get("termClosed") is True, str(d.get("termClosed"))))
    finally:
        K.ok(dean.post("/api/admin/terms/bulk", dict(kapat, status="Open")), "A bolumu donemini yeniden acma")

    # ---------------------------------------------------------------- belirtecteki rol eski (veritabaninda rol degisti)
    psql('update "Users" set "Role"=2 where "Email"=\'admin@selcuk.edu.tr\'')   # dekan -> ogretim elemani (belirtec hala Dean)
    try:
        reddet(dean, "PUT", "/api/admin/grading/weights", "Eski belirtec (rol dusuruldu): not agirliklari", {"midtermWeight": 30, "finalWeight": 70, "makeupRule": 0})
        reddet(dean, "PUT", "/api/admin/yz-settings", "Eski belirtec (rol dusuruldu): cikti esigi", {"outcomeThreshold": 1, "aiEnabled": False})
        reddet(dean, "POST", "/api/admin/optical-layouts", "Eski belirtec (rol dusuruldu): optik ayar", {"name": "Z"})
        reddet(dean, "GET", "/api/admin/rule-versions", "Eski belirtec (rol dusuruldu): kural surumleri")
        reddet(dean, "POST", "/api/sysadmin/backups", "Eski belirtec (rol dusuruldu): yedek", kabul=(401,))
    finally:
        psql('update "Users" set "Role"=0 where "Email"=\'admin@selcuk.edu.tr\'')

    # ---------------------------------------------------------------- pasiflestirilen kullanicinin acik oturumu
    K.ok(baskanA.call("DELETE", "/api/admin/users/%d" % U["hocaA1"]["id"]), "hocaA1 pasiflestirme (sinavi var)")
    reddet(hocaA, "GET", "/api/courses", "Pasif hesabin eski oturumu", kabul=(401,))
    reddet(hocaA, "PUT", "/api/exams/%d/answer-key" % exA, "Pasif hesabin eski oturumuyla yazma", anahtar, kabul=(401,))

    # ---------------------------------------------------------------- ozet
    gecen = sum(1 for s in SONUC if s[1])
    for ac, g, ay in SONUC:
        if not g:
            print("KALDI  %s\n        %s" % (ac, ay))
    print("\nYetki testi: %d yetkisiz istek denendi, %d dogru reddedildi (veritabani degismedi), %d hatali." % (len(SONUC), gecen, len(SONUC) - gecen))
    return 0 if gecen == len(SONUC) else 1


if __name__ == "__main__":
    sys.exit(main())
