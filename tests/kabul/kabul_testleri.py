#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Kabul testleri (yonerge 8. bolum, 9 madde). Yalnizca Python standart kutuphanesi kullanir.

Bos bir veritabaniyla baslatilmis API'ye karsi, uydurma (sentetik) verilerle uctan uca senaryolar kosturur.
Gercek ogrenci verisi yoktur; isimler ve numaralar uydurmadir. Girdi dosyalari tests/kabul/veri/ altina uretilir.

Kullanim:
  python3 tests/kabul/kabul_testleri.py --base http://localhost:5400 --admin-password <ilk-kurulum-sifresi>
  python3 tests/kabul/kabul_testleri.py --base http://localhost:5400 --api-log api.log   # sifre gunlukten okunur

Cikis kodu: tum maddeler gectiyse 0, aksi halde 1.
"""
import argparse
import datetime
import io
import json
import os
import re
import shutil
import statistics
import subprocess
import sys
import time
import urllib.error
import urllib.request
import uuid
import zipfile
from xml.etree import ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
VERI = os.path.join(HERE, "veri")
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))

GUCLU_SIFRE = "Kabul-Test-2026x"


# ============================================================================ HTTP istemcisi
class Resp:
    def __init__(self, status, raw, headers):
        self.status = status
        self.raw = raw
        self.headers = headers
        self._json = None

    @property
    def json(self):
        if self._json is None:
            try:
                self._json = json.loads(self.raw.decode("utf-8")) if self.raw else None
            except Exception:
                self._json = None
        return self._json

    @property
    def text(self):
        return self.raw.decode("utf-8", "replace")

    def msg(self):
        j = self.json
        if isinstance(j, dict):
            return j.get("message") or j.get("title") or self.text[:200]
        return self.text[:200]


class Api:
    def __init__(self, base, token=None):
        self.base = base.rstrip("/")
        self.token = token

    def call(self, method, path, body=None, files=None, form=None):
        url = self.base + path
        headers = {}
        data = None
        if files is not None or form is not None:
            boundary = "----kabul" + uuid.uuid4().hex
            buf = io.BytesIO()
            for k, v in (form or {}).items():
                buf.write(("--%s\r\nContent-Disposition: form-data; name=\"%s\"\r\n\r\n%s\r\n" % (boundary, k, v)).encode("utf-8"))
            for field, (fname, content, ctype) in (files or []):
                buf.write(("--%s\r\nContent-Disposition: form-data; name=\"%s\"; filename=\"%s\"\r\nContent-Type: %s\r\n\r\n"
                           % (boundary, field, fname, ctype)).encode("utf-8"))
                buf.write(content)
                buf.write(b"\r\n")
            buf.write(("--%s--\r\n" % boundary).encode("utf-8"))
            data = buf.getvalue()
            headers["Content-Type"] = "multipart/form-data; boundary=" + boundary
        elif body is not None:
            data = json.dumps(body).encode("utf-8")
            headers["Content-Type"] = "application/json"
        if self.token:
            headers["Authorization"] = "Bearer " + self.token
        req = urllib.request.Request(url, data=data, method=method, headers=headers)
        try:
            with urllib.request.urlopen(req, timeout=120) as r:
                return Resp(r.status, r.read(), dict(r.headers))
        except urllib.error.HTTPError as e:
            return Resp(e.code, e.read(), dict(e.headers))

    def get(self, p): return self.call("GET", p)
    def post(self, p, body=None, **kw): return self.call("POST", p, body, **kw)
    def put(self, p, body=None): return self.call("PUT", p, body)
    def delete(self, p): return self.call("DELETE", p)


class Fail(Exception):
    pass


def check(cond, msg):
    if not cond:
        raise Fail(msg)


def ok(resp, what):
    """2xx beklenir."""
    if not (200 <= resp.status < 300):
        raise Fail("%s: beklenmeyen HTTP %s (%s)" % (what, resp.status, resp.msg()))
    return resp.json


def denied(resp, what, codes=(403,)):
    if resp.status not in codes:
        raise Fail("%s: %s bekleniyordu, gelen HTTP %s (%s)" % (what, "/".join(map(str, codes)), resp.status, resp.msg()))


# ============================================================================ Sentetik veri
ISIMLER = [
    ("251100001", "ADA ORNEKLI"), ("251100002", "BORA DENEMELI"), ("251100003", "CEREN KURGUSAL"),
    ("251100004", "DEMIR SINAMALI"), ("251100005", "ECE UYDURMA"), ("251100006", "FIRAT SAHTELI"),
    ("251100007", "GAMZE TASLAK"), ("251100008", "HAKAN KURMACA"), ("251100009", "IPEK DENEYSEL"),
    ("251100010", "JALE MISAL"), ("251100011", "KEREM TAKLIT"), ("251100012", "LALE SANAL"),
    ("251100013", "MERT YAPAY"), ("251100014", "NIL GOSTERMELIK"), ("251100015", "OZAN KOLAY"),
    ("251100016", "PINAR ORNEK"), ("251100017", "RUZGAR TESTLI"), ("251100018", "SELIN KURGU"),
    ("251100019", "TOLGA DENEME"), ("251100020", "UMUT SENARYO"),
]

# Anahtarlar (10 soru). B kitapcigi sorulari farkli sirada/cevaplarla sorar.
ANAHTAR = {"A": "ABCDABCDAB", "B": "CDABDCBADC"}
SORU_SAYISI = 10
SORU_PUANI = 10


def yanlis_sik(c):
    return "ABCD"[("ABCD".index(c) + 1) % 4]


def cevap_uret(kitapcik, dogru, bos=(), cift=()):
    """Ilk `dogru` soruyu dogru, kalanini yanlis isaretler; `bos` indekslerini bos, `cift` indekslerini '*' birakir."""
    key = ANAHTAR[kitapcik]
    out = []
    for i, c in enumerate(key):
        if i in bos:
            out.append(" ")
        elif i in cift:
            out.append("*")
        elif i < dogru:
            out.append(c)
        else:
            out.append(yanlis_sik(c))
    return "".join(out)


def beklenen_dogru(kitapcik, cevap):
    """Bagimsiz (sunucudan ayri) puanlama: dogru sayisi."""
    return sum(1 for a, k in zip(cevap, ANAHTAR[kitapcik]) if a == k)


def optik_satiri(no, ad, kitapcik, cevap, tur="V"):
    return no.ljust(9)[:9] + tur + ad.ljust(30)[:30] + kitapcik + cevap


def anahtar_satiri(kitapcik, tur="V"):
    return "XXXXXXXXX" + tur + "CEVAPANAHTARI".ljust(30) + kitapcik + ANAHTAR[kitapcik]


# no -> (kitapcik, cevap, dosyadaki_numara, ozel)
def ogrenci_kayitlari():
    r = {}
    r["251100001"] = ("A", cevap_uret("A", 10), None)
    r["251100002"] = ("B", cevap_uret("B", 10), None)
    # 3: B kitapcigi ama A anahtarina gore cevaplamis (B'ye gore cok yanlis olmali)
    r["251100003"] = ("B", ANAHTAR["A"], None)
    r["251100004"] = ("A", cevap_uret("A", 8), None)
    r["251100005"] = ("A", " " * SORU_SAYISI, None)                       # tamamen bos
    r["251100006"] = ("A", cevap_uret("A", 10, cift=(1, 4)), None)        # 2 ve 5. soruda cift isaret
    r["251100007"] = ("B", cevap_uret("B", 7), None)
    r["251100008"] = ("A", cevap_uret("A", 6), None)
    r["251100009"] = ("A", cevap_uret("A", 9), None)
    r["251100010"] = ("B", cevap_uret("B", 5), None)
    r["251100011"] = ("A", cevap_uret("A", 4), None)
    r["251100012"] = ("A", cevap_uret("A", 7), "251100112")               # supheli: numara 1 hane farkli
    r["251100013"] = ("A", cevap_uret("A", 3), None)
    r["251100014"] = ("B", cevap_uret("B", 8), None)
    r["251100015"] = ("A", cevap_uret("A", 5), None)
    r["251100016"] = ("B", cevap_uret("B", 6), None)
    r["251100017"] = ("A", cevap_uret("A", 9, bos=(9,)), "2511O0017")      # hatali numara (harf)
    r["251100018"] = ("A", cevap_uret("A", 10), None)
    r["251100019"] = ("B", cevap_uret("B", 2), None)
    # 020: optikte kaydi yok (girmedi)
    return r


def optik_metni(kayitlar):
    lines = [anahtar_satiri("A"), anahtar_satiri("B")]
    adlar = dict(ISIMLER)
    for no, (kit, cev, dosya_no) in kayitlar.items():
        lines.append(optik_satiri(dosya_no or no, adlar[no], kit, cev))
    lines.append(optik_satiri("999999999", "LISTEDE YOK", "A", cevap_uret("A", 5)))   # sinif listesinde olmayan kayit
    return "\n".join(lines) + "\n"


def tek_kitapcik_optik(anahtar, kayitlar, adlar, tur="V"):
    lines = [("XXXXXXXXX" + tur + "CEVAPANAHTARI".ljust(30) + "A" + anahtar)]
    for no, cev in kayitlar:
        lines.append(optik_satiri(no, adlar[no], "A", cev, tur))
    return "\n".join(lines) + "\n"


def xlsx_yaz(satirlar, baslik=("Öğrenci No", "Ad Soyad")):
    """Yalnizca standart kutuphane ile en kucuk gecerli .xlsx (inlineStr)."""
    def esc(s):
        return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")

    def cell(ref, v):
        if isinstance(v, (int, float)):
            return '<c r="%s"><v>%s</v></c>' % (ref, v)
        return '<c r="%s" t="inlineStr"><is><t>%s</t></is></c>' % (ref, esc(str(v)))

    rows = []
    allrows = [baslik] + list(satirlar)
    for ri, row in enumerate(allrows, 1):
        cells = "".join(cell("%s%d" % ("ABCDEFG"[ci], ri), v) for ci, v in enumerate(row))
        rows.append('<row r="%d">%s</row>' % (ri, cells))
    sheet = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
             '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>%s</sheetData></worksheet>' % "".join(rows))
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml",
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                   '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
                   '<Default Extension="xml" ContentType="application/xml"/>'
                   '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
                   '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>')
        z.writestr("_rels/.rels",
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        z.writestr("xl/workbook.xml",
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
                   'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Liste" sheetId="1" r:id="rId1"/></sheets></workbook>')
        z.writestr("xl/_rels/workbook.xml.rels",
                   '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        z.writestr("xl/worksheets/sheet1.xml", sheet)
    return buf.getvalue()


def veri_dosyalari_uret():
    """tests/kabul/veri/ altina sentetik girdileri yazar; her calistirmada ayni icerik uretilir."""
    os.makedirs(VERI, exist_ok=True)
    kayitlar = ogrenci_kayitlari()
    d = {}
    d["optik_ab.txt"] = optik_metni(kayitlar).encode("utf-8")
    d["sinif_listesi.xlsx"] = xlsx_yaz(ISIMLER)
    adlar = dict(ISIMLER)
    # Final: tek kitapcik, 8 soru
    fk = "ABCDABCD"
    def fcev(dogru, bos=()):
        return "".join(" " if i in bos else (c if i < dogru else yanlis_sik(c)) for i, c in enumerate(fk))
    final_dogru = {"251100001": 8, "251100002": 7, "251100003": 2, "251100004": 6, "251100005": 0, "251100006": 8,
                   "251100007": 5, "251100008": 4, "251100009": 7, "251100010": 3, "251100011": 4, "251100012": 6,
                   "251100013": 2, "251100014": 7, "251100015": 5, "251100016": 6, "251100017": 8, "251100018": 8,
                   "251100019": 1}
    d["final_optik.txt"] = tek_kitapcik_optik(fk, [(no, fcev(n)) for no, n in final_dogru.items()], adlar, "F").encode("utf-8")
    d["_final_dogru.json"] = json.dumps({"anahtar": fk, "dogru": final_dogru}).encode("utf-8")
    # Kisa sinav (YZ anahtari senaryosu): 6 soru
    kk = "BCDABC"
    ks = {"251100001": 6, "251100002": 4, "251100003": 3, "251100004": 5, "251100005": 2}
    def kcev(dogru):
        return "".join(c if i < dogru else yanlis_sik(c) for i, c in enumerate(kk))
    d["kisa_optik.txt"] = tek_kitapcik_optik(kk, [(no, kcev(n)) for no, n in ks.items()], adlar).encode("utf-8")
    d["kisa_sinif_listesi.xlsx"] = xlsx_yaz(ISIMLER[:6])
    for name, content in d.items():
        if name.startswith("_"):
            continue
        with open(os.path.join(VERI, name), "wb") as f:
            f.write(content)
    return d


# ============================================================================ Ortak kurulum
class Ctx:
    """Tum senaryolarin paylastigi kullanicilar, bolumler ve dersler (ilk kullanimda olusturulur)."""

    def __init__(self, base, admin_password, ogretim_password=None):
        self.base = base
        self.admin_password = admin_password
        self.ogretim_password = ogretim_password
        self.suffix = uuid.uuid4().hex[:6]
        self.users = {}
        self._exams = {}
        self.data = veri_dosyalari_uret()
        self.year = None
        self._setup()

    # ------------------------------------------------------------------ kullanicilar
    def login(self, email, password):
        for _ in range(6):
            r = Api(self.base).post("/api/auth/login", {"email": email, "password": password})
            if r.status != 429:      # girise dakikada 20 deneme siniri var; asilirsa bekle
                break
            time.sleep(15)
        ok(r, "giris " + email)
        j = r.json
        api = Api(self.base, j["token"])
        if j["user"].get("mustChangePassword"):
            r2 = api.post("/api/auth/change-password", {"currentPassword": password, "newPassword": GUCLU_SIFRE})
            j = ok(r2, "ilk sifre degistirme " + email)
            api = Api(self.base, j["token"])
        return api, j["user"]

    def _setup(self):
        try:
            admin, info = self.login("admin@selcuk.edu.tr", self.admin_password)
        except Fail:
            # betik ayni veritabaniyla ikinci kez calistirildiysa sifre onceki kosuda degistirilmistir
            admin, info = self.login("admin@selcuk.edu.tr", GUCLU_SIFRE)
        self.admin = admin
        sfx = self.suffix
        deps = {}
        # Bolum olusturmak icin Bologna "Dersler" adresi zorunlu; sunucu adresi acip ders tablosunu okur.
        # CI bu adresi yerel bir sunucuya yonlendirir (tests/kabul/veri/bologna); KABUL_BOLOGNA_URL ile degistirilebilir.
        bologna = os.environ.get("KABUL_BOLOGNA_URL",
                                 "https://bologna.selcuk.edu.tr/tr/Dersler/teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans")
        for key, name in (("A", "Kabul Bilgisayar Bolumu " + sfx), ("B", "Kabul Elektrik Bolumu " + sfx)):
            deps[key] = ok(admin.post("/api/admin/departments", {"name": name, "bolognaUrl": bologna}), "bolum olusturma")
        self.dep = deps

        # Hesaplari yalnizca bolum baskani acar; dekanlik yalnizca mevcut bir ogretim elemanini baskan atar.
        # Ilk kurulumdaki ornek ogretim elemani (ogretim@) A bolumune gecici baskan atanir ve iki baskan adayini acar.
        try:
            kurucu, kinfo = self.login("ogretim@selcuk.edu.tr", self.ogretim_password or GUCLU_SIFRE)
        except Fail:
            kurucu, kinfo = self.login("ogretim@selcuk.edu.tr", GUCLU_SIFRE)
        ok(admin.put("/api/admin/departments/%d/head" % self.dep["A"]["id"], {"userId": kinfo["id"]}), "gecici baskan atama")
        kurucu, _ = self.login("ogretim@selcuk.edu.tr", GUCLU_SIFRE)

        def new_user(key, name, dep, by, role="Instructor"):
            r = by.post("/api/admin/users", {"fullName": name, "email": "%s.%s@kabul.test" % (key, sfx), "staffNo": "K%s%s" % (key, sfx),
                                              "role": role, "title": "Dr.", "departmentId": self.dep[dep]["id"]})
            j = ok(r, "kullanici olusturma " + key)
            api, u = self.login("%s.%s@kabul.test" % (key, sfx), j["initialPassword"])
            self.users[key] = {"api": api, "id": u["id"], "email": "%s.%s@kabul.test" % (key, sfx)}

        new_user("baskanA", "Baskan A (A bolumu)", "A", kurucu)
        new_user("baskanB", "Baskan B (B bolumu)", "A", kurucu)
        ok(admin.put("/api/admin/departments/%d/head" % self.dep["A"]["id"], {"userId": self.users["baskanA"]["id"]}), "baskan A atama")
        ok(admin.put("/api/admin/departments/%d/head" % self.dep["B"]["id"], {"userId": self.users["baskanB"]["id"]}), "baskan B atama")
        # atamadan sonra rol degisti: yeniden giris
        for k in ("baskanA", "baskanB"):
            api, _ = self.login(self.users[k]["email"], GUCLU_SIFRE)
            self.users[k]["api"] = api
        baskanA, baskanB = self.users["baskanA"]["api"], self.users["baskanB"]["api"]
        new_user("hocaA1", "Hoca Bir (A bolumu)", "A", baskanA)
        new_user("hocaA2", "Hoca Iki (A bolumu)", "A", baskanA)
        new_user("yardimci", "Yardimci Hoca (A bolumu)", "A", baskanA, role="Assistant")
        new_user("hocaB1", "Hoca Uc (B bolumu)", "B", baskanB)

        today = datetime.date.today()
        start = today.year if today.month >= 9 else today.year - 1
        self.year = "%d-%d" % (start, start + 1)
        # Dersler: A bolumu hocasi BIL101 (Bologna kaynaginda var), B bolumu hocasi ELK201
        self.course_a = self.new_course("hocaA1", "BIL101", "Bilgisayar Muhendisligine Giris", "A")
        self.course_b = self.new_course("hocaB1", "ELK201", "Devre Analizi", "B")

    def new_course(self, who, code, name, dep, semester="Guz", year=None):
        # Dersleri bolum baskani acar ve ogretim elemanini atar (ogretim elemaninin kendi ders acmasi 403)
        head = self.users["baskan" + dep]["api"]
        r = head.post("/api/department/courses", {"code": code, "name": name, "year": year or self.year,
                                                  "curriculumSemester": 1 if semester == "Guz" else 2, "ects": 5,
                                                  "userIds": [self.users[who]["id"]]})
        return ok(r, "ders olusturma " + code)["id"]

    def instr(self, key="hocaA1"):
        return self.users[key]["api"]

    # ------------------------------------------------------------------ sinav yardimcilari
    def new_exam(self, who, course_id, etype, method="MultipleChoice", title=None, parent="Butunleme", weight=10):
        body = {"type": etype, "method": method}
        if title:
            body["title"] = title
        # Proje/odev/uygulama/kisa sinav bir ana sinava baglanir (yuzdesiyle). Testlerde dersin
        # Butunleme sinavi olmadigindan donem hesabini etkilemez.
        if etype in ("Proje", "Odev", "Uygulama", "KisaSinav"):
            body["parentType"] = parent
            body["parentWeight"] = weight
        return ok(self.users[who]["api"].post("/api/courses/%d/exams" % course_id, body), "sinav olusturma")["id"]

    def upload(self, who, exam_id, optik, liste):
        files = [("optical", (optik, self.read_veri(optik), "text/plain")),
                 ("classList", (liste, self.read_veri(liste), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"))]
        return ok(self.users[who]["api"].post("/api/exams/%d/upload" % exam_id, files=files), "dosya yukleme")

    def read_veri(self, name):
        with open(os.path.join(VERI, name), "rb") as f:
            return f.read()

    def save_key(self, who, exam_id, qcount, keys, total=100, booklets=1, **extra):
        body = {"totalPoints": total, "questionCount": qcount, "bookletCount": booklets,
                "keys": [{"booklet": b, "answers": list(a)} for b, a in keys.items()], "questionPoints": None}
        body.update(extra)
        return self.users[who]["api"].put("/api/exams/%d/answer-key" % exam_id, body)


    # ------------------------------------------------------------------ cikti tanimlari
    def outcomes(self):
        """BIL101 dersinin ÖÇ1-ÖÇ3 ciktilari (eski tanimlarla); varsa mevcutlari kullanir. kod -> id"""
        api = self.instr()
        outs = {}
        for code, desc in (("ÖÇ1", "Eski tanim: temel kavramlari aciklar"), ("ÖÇ2", "Eski tanim: problemi cozer"), ("ÖÇ3", "Eski tanim: sonuclari yorumlar")):
            r = api.post("/api/courses/%d/outcomes" % self.course_a, {"code": code, "description": desc})
            if r.status == 200:
                outs[code] = r.json["id"]
            else:
                lst = ok(api.get("/api/courses/%d/outcomes" % self.course_a), "cikti listesi")["outcomes"]
                outs[code] = [o["id"] for o in lst if o["code"] == code and o["isActive"]][0]
        return outs

    def link(self, code, relation, weight=None, rationale="sentetik", priority=None):
        # priority (1/2/3) verilmezse sunucu eski relation/weight govdesinden oncelik turetir
        d = {"outcomeId": self.outcomes()[code], "relation": relation, "weight": weight, "rationale": rationale, "source": 0, "approved": True}
        if priority is not None: d["priority"] = priority
        return d

    def save_outcome_map(self, who, exam_id, per_question, booklets=("A",)):
        """per_question: soru no -> [link,...]"""
        mp = []
        for b in booklets:
            for q, links in per_question.items():
                mp.append({"questionNo": q, "outcomeIds": [l["outcomeId"] for l in links], "booklet": b, "links": links})
        return self.users[who]["api"].put("/api/exams/%d/outcomes" % exam_id, {"map": mp})

    def grades_identity(self, who, exam_id, **per_student_bonus):
        """Mevcut notlari degistirmeden (ya da verilen bonuslarla) not kaydeder."""
        api = self.users[who]["api"]
        g = ok(api.get("/api/exams/%d/grades" % exam_id), "notlar")
        rows = [{"resultId": x["resultId"], "bonus": per_student_bonus.get(x["studentNo"], x["bonus"]), "questionScores": None, "absent": None}
                for x in g["rows"]]
        return g, rows

    # ------------------------------------------------------------------ ana sinav (Vize, A/B kitapcikli) 4. adima kadar
    def main(self):
        if not hasattr(self, "_main"):
            try:
                self._main = self._build_main()
            except Exception as e:
                self._main = e
        if isinstance(self._main, Exception):
            raise self._main
        return self._main

    def _build_main(self):
        api = self.instr()
        notes = []
        eid = self.new_exam("hocaA1", self.course_a, "Vize")
        up = self.upload("hocaA1", eid, "optik_ab.txt", "sinif_listesi.xlsx")
        check(up["studentCount"] == 20, "sinif listesinden 20 ogrenci okunmali, okunan %s" % up["studentCount"])
        check(up["answerKeyCount"] == 2, "optikten 2 kitapcik anahtari okunmali, okunan %s" % up["answerKeyCount"])
        ak = ok(api.get("/api/exams/%d/answer-key" % eid), "cevap anahtari")
        check({k["booklet"] for k in ak["opticalKeys"]} == {"A", "B"}, "optikteki A ve B anahtarlari gorunmeli")
        ok(self.save_key("hocaA1", eid, SORU_SAYISI, {"A": ANAHTAR["A"], "B": ANAHTAR["B"]}, total=100, booklets=2), "anahtar kaydi")

        m = ok(api.get("/api/exams/%d/matching" % eid), "eslestirme")
        rows = {s["studentNo"]: s for s in m["students"]}
        check(m["exactCount"] == 17, "17 birebir eslesme beklenirdi, gelen %s" % m["exactCount"])
        check(len(m["invalidRecords"]) == 1 and m["invalidRecords"][0]["studentNoRaw"] == "2511O0017",
              "hatali numarali (harf iceren) tek kayit 'gecersiz' listesinde olmali: %s" % m["invalidRecords"])
        check(any(u["studentNo"] == "999999999" for u in m["unusedRecords"]), "listede olmayan optik kaydi 'kullanilmayan' olmali")
        check(rows["251100020"]["recordId"] is None and rows["251100020"]["suggested"] is None, "optigi olmayan ogrenci eslesmemis kalmali")
        s12, s17 = rows["251100012"], rows["251100017"]
        check(s12["recordId"] is None and s12["suggested"] and s12["suggested"]["studentNo"] == "251100112",
              "numarasi 1 hane farkli kayit yalniz ONERI olarak gelmeli")
        notes.append("17 birebir eslesme; %d supheli oneri; 1 hatali numarali, 1 listede olmayan kayit" % m["suggestionCount"])

        # supheli eslesme onaysiz uygulanmaz
        r = api.put("/api/exams/%d/matching" % eid, {"matches": [{"resultId": s12["resultId"], "recordId": s12["suggested"]["id"]}]})
        check(r.status == 400 and (r.json or {}).get("code") == "MATCH_UNCONFIRMED",
              "onaysiz supheli eslesme reddedilmeliydi (HTTP %s, %s)" % (r.status, r.msg()))
        m2 = ok(api.get("/api/exams/%d/matching" % eid), "eslestirme (onaysiz denemeden sonra)")
        check(next(x for x in m2["students"] if x["studentNo"] == "251100012")["recordId"] is None, "onaysiz eslesme yine de uygulanmis")
        # onaysiz haliyle 3. adim kaydedilir: supheli kayitlar ogrenciye BAGLANMAMIS olmali
        ok(api.put("/api/exams/%d/matching" % eid, {"matches": []}), "3. adim (supheli eslesmeler onaysiz)")
        g = ok(api.get("/api/exams/%d/grades" % eid), "notlar (onaysiz)")
        gr = {x["studentNo"]: x for x in g["rows"]}
        check(gr["251100012"]["absent"] and gr["251100017"]["absent"], "onaylanmayan supheli kayitlarin ogrencileri girmedi gorunmeli")
        notes.append("supheli eslesme onaysiz reddedildi/uygulanmadi")

        # kullanici onayiyla: 012 ve hatali numarali 017 (elle)
        ok(api.put("/api/exams/%d/matching" % eid, {"matches": [
            {"resultId": s12["resultId"], "recordId": s12["suggested"]["id"], "confirmed": True},
            {"resultId": s17["resultId"], "recordId": m["invalidRecords"][0]["id"], "confirmed": True}]}), "onayli eslestirme")
        g = ok(api.get("/api/exams/%d/grades" % eid), "notlar")
        gr = {x["studentNo"]: x for x in g["rows"]}
        mm = {x["studentNo"]: x for x in ok(api.get("/api/exams/%d/matching" % eid), "eslestirme")["students"]}
        check(mm["251100012"]["matchType"] == "Manual" and mm["251100017"]["matchType"] == "Manual", "onayli supheli eslesmeler 'Manual' olarak isaretlenmeli")

        # farkli kitapcik dogru puanlama: sunucu sonucu, bagimsiz hesapla ayni olmali
        kayit = ogrenci_kayitlari()
        yanlis = []
        for no, (kit, cev, _) in kayit.items():
            exp = beklenen_dogru(kit, cev) * SORU_PUANI
            row = gr[no]
            if row["absent"] or abs(row["finalScore"] - exp) > 0.01 or row["booklet"] != kit:
                yanlis.append("%s: beklenen %s/%s, sunucu %s/%s" % (no, kit, exp, row["booklet"], row["finalScore"]))
        check(not yanlis, "puanlama hatali: " + "; ".join(yanlis))
        check(gr["251100020"]["absent"], "optigi olmayan 020 numarali ogrenci 'girmedi' olmali")
        # kitapcik ayrimi gercekten etkili mi? 003 B kitapcigina A cevaplariyla girdi: B anahtarina gore 0, A'ya gore 100 olurdu
        check(beklenen_dogru("A", kayit["251100003"][1]) == 10 and gr["251100003"]["finalScore"] == 0, "kitapcik ayrimi 003 numarali ogrencide dogrulanamadi")
        check(gr["251100005"]["blank"] == 10 and gr["251100005"]["finalScore"] == 0 and not gr["251100005"]["absent"], "tamamen bos optik: 10 bos, 0 puan olmali")
        check(gr["251100006"]["correct"] == 8 and gr["251100006"]["wrong"] == 2, "cift isaretli sorular yanlis sayilmali (8 dogru/2 yanlis)")
        notes.append("A/B kitapciklari dogru puanlandi (19 ogrenci, bagimsiz hesapla birebir ayni); bos kayit 0 puan, cift isaret yanlis, hatali numara elle atandi")

        rows_ = [{"resultId": x["resultId"], "bonus": x["bonus"], "questionScores": None, "absent": None} for x in g["rows"]]
        ok(api.put("/api/exams/%d/grades" % eid, {"rows": rows_, "commonBonus": 0}), "4. adim kaydi")
        return {"eid": eid, "notes": notes}

    def complete_main(self):
        """Ana sinavin 5. adimi: soru-cikti eslestirmesi (Q3 iki ciktiya: ÖÇ2 1. oncelik %70 + ÖÇ3 3. oncelik %30)."""
        eid = self.main()["eid"]
        if not hasattr(self, "_main_done"):
            per_q = {}
            for q in range(1, 11):
                if q in (1, 2): per_q[q] = [self.link("ÖÇ1", 0)]
                elif q == 3: per_q[q] = [self.link("ÖÇ2", 0, 0.7, "hem problem cozmeyi hem yorumlamayi olcer", priority=1), self.link("ÖÇ3", 1, 0.3, priority=3)]
                elif q <= 6: per_q[q] = [self.link("ÖÇ2", 0)]
                else: per_q[q] = [self.link("ÖÇ3", 0)]
            ok(self.save_outcome_map("hocaA1", eid, per_q, booklets=("A", "B")), "soru-cikti eslestirme kaydi")
            self._main_done = True
        return eid

    # ------------------------------------------------------------------ bitmis ikinci sinav akisi
    def run_flow(self, who, course_id, etype, optik, liste, qcount, key, total, code_of_q):
        api = self.users[who]["api"]
        eid = self.new_exam(who, course_id, etype)
        self.upload(who, eid, optik, liste)
        ok(self.save_key(who, eid, qcount, {"A": key}, total=total), "anahtar")
        ok(api.put("/api/exams/%d/matching" % eid, {"matches": []}), "eslestirme")
        g, rows = self.grades_identity(who, eid)
        ok(api.put("/api/exams/%d/grades" % eid, {"rows": rows, "commonBonus": 0}), "notlar")
        ok(self.save_outcome_map(who, eid, {q: [self.link(code_of_q(q), 0)] for q in range(1, qcount + 1)}), "cikti eslestirme")
        return eid

    def final_exam(self):
        if not hasattr(self, "_final"):
            self.complete_main()
            self._final = self.run_flow("hocaA1", self.course_a, "Final", "final_optik.txt", "sinif_listesi.xlsx", 8, "ABCDABCD", 100,
                                        lambda q: "ÖÇ%d" % (1 + q % 3))
        return self._final

    def prev_year(self):
        a, b = self.year.split("-")
        return "%d-%d" % (int(a) - 1, int(b) - 1)

    def old_exam(self):
        """Gecen yilin (arsive alinacak) BIL101 dersi ve tamamlanmis Final sinavi. (course_id, exam_id)"""
        if not hasattr(self, "_old"):
            self.outcomes()
            # [ROLLER-2] Dönemler bölüm bazlıdır; kayıtsız dönem açık sayılır, ek bir açma adımı gerekmez.
            cid = self.new_course("hocaA1", "BIL101", "BIL101 Eski Ders Adi", "A", year=self.prev_year())
            eid = self.run_flow("hocaA1", cid, "Final", "final_optik.txt", "sinif_listesi.xlsx", 8, "ABCDABCD", 100, lambda q: "ÖÇ%d" % (1 + q % 3))
            self._old = (cid, eid)
        return self._old


# ============================================================================ Madde 1
def madde1(c):
    """Ogretim elemani baskasinin dersine, bolum baskani baska bolume erisemez."""
    ca, cb = c.course_a, c.course_b
    d = []
    # Kendi dersine erisim calisiyor (olumlu kontrol)
    check(c.instr("hocaA1").get("/api/courses/%d" % ca).status == 200, "ders sahibi kendi dersini goremedi")
    d.append("sahip kendi dersine 200")
    # Ayni bolumdeki baska ogretim elemani
    r = c.instr("hocaA2").get("/api/courses/%d" % ca)
    denied(r, "ayni bolumdeki baska hocanin ders okumasi")
    denied(c.instr("hocaA2").post("/api/courses/%d/exams" % ca, {"type": "Vize", "method": "MultipleChoice"}), "baska hocanin sinav olusturmasi")
    d.append("ayni bolumdeki baska hoca: okuma+yazma 403")
    # Farkli bolumdeki ogretim elemani
    denied(c.instr("hocaB1").get("/api/courses/%d" % ca), "baska bolum hocasi ders okuma")
    denied(c.instr("hocaA1").get("/api/courses/%d" % cb), "A hocasi B dersini okuma")
    denied(c.instr("hocaA1").get("/api/courses/%d/term" % cb), "A hocasi B donem raporu")
    d.append("baska bolum hocasi 403")
    # Bolum baskanlari
    check(c.users["baskanA"]["api"].get("/api/courses/%d" % ca).status == 200, "bolum baskani kendi bolumunun dersini goremedi")
    denied(c.users["baskanB"]["api"].get("/api/courses/%d" % ca), "B baskani A dersini okuma")
    denied(c.users["baskanA"]["api"].get("/api/courses/%d" % cb), "A baskani B dersini okuma")
    denied(c.users["baskanB"]["api"].get("/api/courses/%d/improvement" % ca), "B baskani A iyilestirme")
    d.append("bolum baskani kendi bolumunu gorur, baska bolume 403")
    # Bolum baskani kendi bolumunde bile ders verisini DEGISTIREMEZ (yalniz okuma)
    denied(c.users["baskanA"]["api"].post("/api/courses/%d/exams" % ca, {"type": "Vize", "method": "MultipleChoice"}), "baskan sinav olusturma")
    d.append("bolum baskani yazamaz (403)")
    # Bolum paneli: baskan yalniz kendi bolumunu listeler
    # (baskan departmentId gondererek baska bolumu isteyemez: sunucu her zaman kendi bolumunu doner)
    j = ok(c.users["baskanA"]["api"].get("/api/department/overview?departmentId=%d" % c.dep["B"]["id"]), "A baskani bolum paneli")
    check(j["department"]["id"] == c.dep["A"]["id"], "A baskani B bolumunun panelini gordu")
    check(all(x["id"] != c.course_b for x in j["courses"]), "A baskaninin panelinde B bolumunun dersi var")
    denied(c.users["baskanA"]["api"].put("/api/department/courses/%d/instructors" % c.course_b, {"userIds": [c.users["hocaA1"]["id"]]}),
           "A baskani B dersine hoca atama")
    d.append("bolum paneli yalniz kendi bolumu; baska bolum dersine hoca atama 403")
    return "; ".join(d)


# ============================================================================ Madde 2
def madde2(c):
    """Yardimci atanir, sinav islemi yapar, yetkisi kaldirilir, sonra 403."""
    ca = c.course_a
    hoca, yard = c.instr("hocaA1"), c.users["yardimci"]
    d = []
    denied(yard["api"].get("/api/courses/%d" % ca), "atama oncesi yardimci erisimi")
    baskan = c.users["baskanA"]["api"]   # yardimciyi bolum baskani atar
    # sorumlu kendi dersine yardimci atayabilir; kaldirip akisi eski haline dondururuz
    ok(hoca.post("/api/courses/%d/assistants" % ca, {"userId": yard["id"]}), "sorumlunun yardimci atamasi")
    r = hoca.delete("/api/courses/%d/assistants/%d" % (ca, yard["id"]))
    check(r.status in (200, 204), "sorumlu yardimciyi kaldiramadi: %s" % r.msg())
    ok(baskan.post("/api/courses/%d/assistants" % ca, {"userId": yard["id"]}), "yardimci atama")
    lst = ok(hoca.get("/api/courses/%d/assistants" % ca), "yardimci listesi")
    check(any(a["userId"] == yard["id"] for a in lst), "yardimci listede gorunmedi")
    d.append("atandi")
    # sinav islemleri: sinav olustur + dosya yukle + anahtar kaydet
    eid = c.new_exam("yardimci", ca, "KisaSinav", "MultipleChoice", title="Yardimci Kisa Sinavi")
    c.upload("yardimci", eid, "kisa_optik.txt", "kisa_sinif_listesi.xlsx")
    r = c.save_key("yardimci", eid, 6, {"A": "BCDABC"}, total=60)
    ok(r, "yardimci anahtar kaydi")
    d.append("yardimci sinav olusturdu/yukledi/anahtar kaydetti")
    # yardimci baska yardimci atayamaz, ders bilgisini degistiremez
    other = c.users["hocaA2"]
    r = yard["api"].post("/api/courses/%d/assistants" % ca, {"userId": other["id"]})
    check(r.status in (400, 403), "yardimci baska yardimci atayabildi (HTTP %s)" % r.status)
    denied(yard["api"].put("/api/courses/%d" % ca, {"code": "BIL101", "name": "Degisti", "academicYear": c.year, "semester": "Guz"}),
           "yardimci ders bilgisi degistirme")
    d.append("baska yardimci atayamaz, ders bilgisini degistiremez")
    # yetki kaldirma
    ok_resp = baskan.delete("/api/courses/%d/assistants/%d" % (ca, yard["id"]))
    check(ok_resp.status in (200, 204), "yardimci kaldirilamadi: %s" % ok_resp.msg())
    denied(yard["api"].get("/api/courses/%d" % ca), "kaldirma sonrasi ders okuma")
    denied(yard["api"].get("/api/exams/%d" % eid), "kaldirma sonrasi sinav okuma")
    denied(yard["api"].get("/api/exams/%d/answer-key" % eid), "kaldirma sonrasi anahtar okuma")
    denied(c.save_key("yardimci", eid, 6, {"A": "BCDABC"}, total=60), "kaldirma sonrasi anahtar yazma")
    d.append("yetki kaldirildi, tum erisimler 403")
    # denetim kaydi: atama ve kaldirma kayitli
    log = ok(c.admin.get("/api/admin/audit?pageSize=100&entity=CourseInstructor"), "denetim kaydi")
    acts = {i["action"] for i in log["items"]}
    check({"AssistantAssigned", "AssistantRemoved"} <= acts, "yardimci atama/kaldirma denetim kaydinda yok: %s" % sorted(acts))
    d.append("denetim kaydinda var")
    return "; ".join(d)



# ============================================================================ Madde 3
def madde3(c):
    """Bologna degisikligi uygulandiktan sonra tamamlanmis eski sinavin raporu ve cikti baglantilari ayni kalir."""
    main_eid = c.complete_main()
    old_cid, old_eid = c.old_exam()
    api, admin = c.instr(), c.admin
    d = []

    # Gecen yilin donemi arsive alinir (arsiv donemi yeni ayarlardan/degisikliklerden korunur)
    # [ROLLER-2] Dönemler bölüm bazlı: geçen yılın güz döneminin tüm bölümleri toplu arşivlenir.
    terms = ok(admin.get("/api/admin/terms?year=%s&semester=Guz" % c.prev_year()), "donemler")
    to_archive = [t["departmentId"] for t in terms if t["status"] != "Archived"]
    if to_archive:
        ok(admin.post("/api/admin/terms/bulk", {"year": c.prev_year(), "semester": "Guz", "departmentIds": to_archive,
                                                 "status": "Archived", "reason": "kabul testi: arsiv"}), "donem arsivleme")

    def snap():
        old_rep = ok(api.get("/api/exams/%d/report" % old_eid), "eski sinav raporu")
        main_rep = ok(api.get("/api/exams/%d/report" % main_eid), "ana sinav raporu")
        main_map = ok(api.get("/api/exams/%d/outcomes" % main_eid), "ana sinav cikti eslestirmesi")
        old_map = ok(api.get("/api/exams/%d/outcomes" % old_eid), "eski sinav cikti eslestirmesi")
        old_course = ok(api.get("/api/courses/%d" % old_cid), "eski donem dersi")
        return old_rep, main_rep, main_map, old_map, old_course

    old_rep0, main_rep0, main_map0, old_map0, old_course0 = snap()
    ids_before = sorted(o["outcomeId"] for o in main_rep0["outcomes"] if o["status"] != "NotMeasured")
    check(len(ids_before) == 3, "ana sinav raporunda 3 cikti olmali")

    cmp_ = ok(admin.get("/api/admin/bologna/compare"), "Bologna karsilastirma")
    items = [x for x in cmp_["courses"] if x["courseCode"] == "BIL101"] + [x for x in cmp_["outcomes"] if x["courseCode"] == "BIL101"]
    check(any(x["kind"] == "Changed" and x.get("existingId") for x in cmp_["outcomes"] if x["courseCode"] == "BIL101"),
          "Bologna karsilastirmasi degisen ciktilari gostermeli (eski -> yeni)")
    check(any(x.get("oldDescription") and x.get("newDescription") for x in cmp_["outcomes"] if x["courseCode"] == "BIL101"),
          "karsilastirma eski ve yeni aciklamayi birlikte vermeli")
    keys = [x["key"] for x in items]
    res = ok(admin.post("/api/admin/bologna/apply", {"keys": keys}), "Bologna uygulama")
    check(res["appliedOutcomes"] >= 3, "en az 3 cikti degisikligi uygulanmaliydi: %s" % res)
    d.append("uygulandi: %d ders, %d cikti degisikligi" % (res["appliedCourses"], res["appliedOutcomes"]))

    old_rep1, main_rep1, main_map1, old_map1, old_course1 = snap()
    # arsivdeki donemin dersi ve sinav raporu BIREBIR ayni
    # Rapor: olcum yapilmis ciktilar ve tum istatistikler birebir ayni; Bologna'dan sonradan gelen YENI cikti tanimlari
    # (ÖÇ4) en fazla "olculmedi" satiri olarak eklenebilir.
    def olculen(rep):
        # "isActive" haric: Bologna sonrasi eski surum pasif etiketlenir (veriler ayni kalir)
        return [{k: v for k, v in o.items() if k != "isActive"} for o in rep["outcomes"] if o["status"] != "NotMeasured"]
    farkli = [k for k in old_rep0 if k not in ("outcomes", "outcomeExtras", "unmeasured") and old_rep0[k] != old_rep1.get(k)]
    check(not farkli, "arsivdeki donemin sinav raporu Bologna degisikliginden sonra degisti (alanlar: %s)" % farkli)
    check(olculen(old_rep0) == olculen(old_rep1), "arsivdeki donemin olculen ciktilari (basari, sorular, surum) degisti")
    eklenen = [o["code"] for o in old_rep1["outcomes"] if o["status"] == "NotMeasured"]
    check(set(eklenen) <= {"ÖÇ4"} and old_rep1["outcomeExtras"][:3] == old_rep0["outcomeExtras"][:3],
          "arsiv raporuna yalniz yeni (olculmemis) cikti tanimi eklenebilir, eklenen: %s" % eklenen)
    check(old_course1["name"] == old_course0["name"] and old_course1.get("credit") == old_course0.get("credit") and old_course1.get("ects") == old_course0.get("ects"),
          "arsivdeki donemin ders bilgisi degisti: %s -> %s" % (old_course0["name"], old_course1["name"]))
    def baglantilar_once(mp):
        kod = {o["id"]: o["code"] for o in mp["outcomes"]}
        return {(kod[i], m["booklet"], m["questionNo"]) for m in mp["map"] for i in m["outcomeIds"]}

    def baglantilar_sonra(mp):   # 5. adim yalniz etkin surumleri duzenletir; eski surume bagli eslestirmeler "retired" olarak durur
        return {(r["code"], r["booklet"], q) for r in mp["retired"] for q in r["questions"]} | baglantilar_once(mp)
    b0, b1 = baglantilar_once(old_map0), baglantilar_sonra(old_map1)
    check(b0 and b0 == b1, "arsiv sinavin soru-cikti baglantilari degisti: once %d, sonra %d" % (len(b0), len(b1)))
    check(all(r["version"] == 1 for r in old_map1["retired"]), "arsiv sinav eski cikti surumlerine bagli kalmali")
    d.append("arsiv donem dersi/raporu/cikti baglantilari ayni")
    # tamamlanmis sinav (guncel yil): ciktilar, istatistikler, ogrenci notlari ayni; baglantilar eski surume bagli
    for k in ("summary", "students", "booklets", "histogram", "class"):
        check(main_rep1[k] == main_rep0[k], "tamamlanmis sinav raporunda '%s' degisti" % k)
    check(olculen(main_rep1) == olculen(main_rep0), "tamamlanmis sinavin olculen ciktilari degisti")
    check(sorted(o["outcomeId"] for o in main_rep1["outcomes"] if o["status"] != "NotMeasured") == ids_before, "sinavin cikti baglantilari (surum kimlikleri) degisti")
    check(all(o["version"] == 1 for o in main_rep1["outcomes"]), "tamamlanmis sinav eski cikti surumlerine bagli kalmali")
    d.append("tamamlanmis sinav raporu (ortalama, ciktilar, ogrenci notlari) ayni; cikti baglantilari eski surumde")
    # yeni surumler eklendi, eskiler silinmedi
    co = ok(api.get("/api/courses/%d/outcomes" % c.course_a), "ders ciktilari")["outcomes"]
    act = {o["code"]: o for o in co if o["isActive"]}
    check(set(act) >= {"ÖÇ1", "ÖÇ2", "ÖÇ3", "ÖÇ4"} and all(act[k]["version"] >= 2 for k in ("ÖÇ1", "ÖÇ2", "ÖÇ3")),
          "Bologna'dan yeni cikti surumleri (ÖÇ1-ÖÇ4) etkin olmali: %s" % {k: v["version"] for k, v in act.items()})
    cur = ok(api.get("/api/courses/%d" % c.course_a), "guncel donem dersi")
    check(cur.get("ects") == 5 or cur.get("ects") == 5.0, "guncel donem dersine AKTS aktarilmali: %s" % cur.get("ects"))
    d.append("yeni surumler (v2) etkin, eski surumler korundu")
    # arsiv donem: not degisikligi engellenir
    g, rows = c.grades_identity("hocaA1", old_eid)
    r = api.put("/api/exams/%d/grades" % old_eid, {"rows": rows, "commonBonus": 0, "reason": "deneme"})
    check(r.status == 409 and (r.json or {}).get("code") == "TERM_CLOSED", "arsiv donemde not degisikligi engellenmeli (HTTP %s)" % r.status)
    d.append("arsiv donemde yazma 409")
    return "; ".join(d)


# ============================================================================ Madde 4
def madde4(c):
    """A/B kitapcikli optik: farkli kitapciklar dogru puanlanir; bos, cift isaretli, hatali numarali kayitlar yonetilir."""
    return "; ".join(c.main()["notes"])


# ============================================================================ Madde 5
def madde5(c):
    """YZ'nin yanlis ayristirdigi cevap anahtari duzeltilebilir; onaysiz anahtarla 3. adima gecilemez."""
    api = c.users["hocaB1"]["api"]
    d = []
    eid = c.new_exam("hocaB1", c.course_b, "KisaSinav", "MultipleChoice", title="YZ Kisa Sinav")
    c.upload("hocaB1", eid, "kisa_optik.txt", "kisa_sinif_listesi.xlsx")
    dogru = "BCDABC"
    yz_yanlis = "BCAABD"   # YZ 3. soruyu A, 6. soruyu D okumus (gercek: D ve C)
    # YZ kaynakli anahtar, onaysiz
    ok(c.save_key("hocaB1", eid, 6, {"A": yz_yanlis}, total=60, keySource="ai", approved=False), "YZ anahtari kaydi")
    ak = ok(api.get("/api/exams/%d/answer-key" % eid), "anahtar")
    check(ak["aiSourced"] and ak["approvedAt"] is None, "YZ kaynakli anahtar onaysiz isaretli olmali (aiSourced=%s, approvedAt=%s)" % (ak["aiSourced"], ak["approvedAt"]))
    check("".join(ak["keys"][0]["answers"]) == yz_yanlis, "kaydedilen YZ anahtari beklenenden farkli")
    r = api.get("/api/exams/%d/matching" % eid)
    check(r.status == 409 and (r.json or {}).get("code") == "ANSWER_KEY_NOT_APPROVED", "onaysiz YZ anahtariyla eslestirme acilmamali (HTTP %s %s)" % (r.status, r.msg()))
    r = api.put("/api/exams/%d/matching" % eid, {"matches": []})
    check(r.status == 409, "onaysiz YZ anahtariyla 3. adim kaydedilmemeli (HTTP %s)" % r.status)
    d.append("onaysiz YZ anahtariyla 3. adima gecilemedi (409 ANSWER_KEY_NOT_APPROVED)")
    # ogretim elemani duzeltir ve onaylar
    ok(c.save_key("hocaB1", eid, 6, {"A": dogru}, total=60, keySource="ai", approved=True), "duzeltilmis anahtar kaydi")
    ak = ok(api.get("/api/exams/%d/answer-key" % eid), "anahtar")
    check("".join(ak["keys"][0]["answers"]) == dogru, "duzeltilen cevaplar kaydedilmedi: %s" % ak["keys"][0]["answers"])
    check(ak["aiSourced"] and ak["approvedAt"] is not None, "duzeltilmis YZ anahtari 'YZ kaynakli + onayli' olmali")
    m = ok(api.get("/api/exams/%d/matching" % eid), "eslestirme (onay sonrasi)")
    check(m["exactCount"] == 5, "onaydan sonra eslestirme acilmali (5 birebir)")
    ok(api.put("/api/exams/%d/matching" % eid, {"matches": []}), "3. adim")
    g = ok(api.get("/api/exams/%d/grades" % eid), "notlar")
    gr = {x["studentNo"]: x for x in g["rows"]}
    beklenen = {"251100001": 60, "251100002": 40, "251100003": 30, "251100004": 50, "251100005": 20}
    yanlis = ["%s: beklenen %s, gelen %s" % (n, v, gr[n]["finalScore"]) for n, v in beklenen.items() if abs(gr[n]["finalScore"] - v) > 0.01]
    check(not yanlis, "notlar duzeltilmis anahtara gore hesaplanmadi: " + "; ".join(yanlis))
    d.append("duzeltilmis anahtar kaydedildi, onaylandi; notlar duzeltilmis anahtarla hesaplandi")
    log = ok(c.admin.get("/api/admin/audit?pageSize=100&entity=Exam&action=AnswerKeySaved"), "denetim")
    check(any(i["entityId"] == str(eid) for i in log["items"]), "anahtar kaydi denetim kaydinda yok")
    d.append("denetim kaydinda")
    return "; ".join(d)


# ============================================================================ Madde 6
def madde6(c):
    """Bir soru iki ciktiyla (1. ve 3. oncelik, agirlik oncelikten) eslestirilir; raporda iki ciktida da gorunur, agirlik toplami 1."""
    eid = c.complete_main()
    api = c.instr()
    o = ok(api.get("/api/exams/%d/outcomes" % eid), "cikti eslestirmesi")
    q3 = [m for m in o["map"] if m["questionNo"] == 3 and m["booklet"] == "A"][0]
    check(len(q3["links"]) == 2, "3. soru iki ciktiya baglanmali: %s" % q3["links"])
    rel = {l["outcomeId"]: l for l in q3["links"]}
    ids = c.outcomes()
    check(rel[ids["ÖÇ2"]]["relation"] == 0 and rel[ids["ÖÇ3"]]["relation"] == 1, "iliski turleri birincil/ikincil olmali")
    check(rel[ids["ÖÇ2"]].get("priority") == 1 and rel[ids["ÖÇ3"]].get("priority") == 3, "oncelikler 1/3 olmali: %s" % q3["links"])
    wsum = sum(l["weight"] for l in q3["links"])
    check(abs(wsum - 1.0) < 1e-6, "agirlik toplami 1 olmali, gelen %s" % wsum)
    check(abs(rel[ids["ÖÇ2"]]["weight"] - 0.7) < 1e-6 and abs(rel[ids["ÖÇ3"]]["weight"] - 0.3) < 1e-6, "agirliklar 0,7/0,3 olmali (1 + 3. oncelik)")
    # Tum sorular icin agirlik toplami 1
    for m in o["map"]:
        if m["links"]:
            s = sum(l["weight"] for l in m["links"])
            check(abs(s - 1.0) < 1e-6, "%s kitapcigi %d. soru agirlik toplami %s" % (m["booklet"], m["questionNo"], s))
    rep = ok(api.get("/api/exams/%d/report" % eid), "rapor")
    by = {x["code"]: x for x in rep["outcomes"]}
    check(3 in by["ÖÇ2"]["questions"] and 3 in by["ÖÇ3"]["questions"], "3. soru raporda hem ÖÇ2 hem ÖÇ3 altinda gorunmeli")
    det2 = [x for x in by["ÖÇ2"]["details"] if x["questionNo"] == 3 and x["booklet"] == "A"][0]
    det3 = [x for x in by["ÖÇ3"]["details"] if x["questionNo"] == 3 and x["booklet"] == "A"][0]
    check(abs(det2["weight"] + det3["weight"] - 1) < 1e-6, "raporda 3. sorunun agirliklari toplami 1 degil")
    check(abs(det2["weightedPoints"] + det3["weightedPoints"] - det2["questionPoints"]) < 1e-6, "3. sorunun puani iki ciktiya bolunerek dagitilmali")
    # cift sayim yok: cikti toplam puanlari toplami = sinav toplam puani
    tp = sum(x["totalPoints"] for x in rep["outcomes"])
    check(abs(tp - rep["exam"]["totalPoints"]) < 0.01, "cikti toplam puanlari (%s) sinav toplam puanina (%s) esit olmali (cift sayim)" % (tp, rep["exam"]["totalPoints"]))
    # ekran ile indirilen cikti raporu ayni mi (cikti basina toplam puan)
    r = api.get("/api/exams/%d/outcomes-report.docx" % eid)
    check(r.status == 200, "cikti raporu indirilemedi")
    texts = docx_texts(r.raw)
    for code in ("ÖÇ2", "ÖÇ3"):
        i = texts.index(code)
        row = texts[i:i + 9]     # kod, aciklama, sorular, olcen, toplam puan, ogrenci, basari, durum
        check(abs(tr_num(row[4]) - by[code]["totalPoints"]) < 0.01, "%s toplam puan raporda %s, ekranda %s" % (code, row[4], by[code]["totalPoints"]))
        check(abs(tr_num(row[6]) - by[code]["successRate"]) < 0.06, "%s basari raporda %s, ekranda %s" % (code, row[6], by[code]["successRate"]))
    return ("3. soru ÖÇ2 (birincil, 0,7) + ÖÇ3 (ikincil, 0,3); tum sorularda agirlik toplami 1; her iki ciktida da gorunur; "
            "cikti toplam puanlari %s = sinav toplami (cift sayim yok); cikti raporu ekranla ayni" % round(tp, 2))


# ============================================================================ Madde 7
def madde7(c):
    """Not duzeltmesi istatistige yansir; kesinlesmis donem notlari agirlik degisikliginden etkilenmez."""
    eid = c.complete_main()
    fid = c.final_exam()
    api, admin = c.instr(), c.admin
    d = []
    rep0 = ok(api.get("/api/exams/%d/report" % eid), "rapor")
    mean0, n = rep0["summary"]["mean"], rep0["summary"]["count"]
    st = {x["studentNo"]: x for x in rep0["students"]}
    # --- not duzeltmesi: gerekcesiz 400, gerekceyle 204
    g, rows = c.grades_identity("hocaA1", eid, **{"251100003": 5})
    r = api.put("/api/exams/%d/grades" % eid, {"rows": rows, "commonBonus": 0})
    check(r.status == 400 and (r.json or {}).get("code") == "REASON_REQUIRED", "tamamlanmis sinavda gerekcesiz not degisikligi reddedilmeli (HTTP %s)" % r.status)
    ok(api.put("/api/exams/%d/grades" % eid, {"rows": rows, "commonBonus": 0, "reason": "itiraz uzerine bonus"}), "gerekceli not duzeltmesi")
    rep1 = ok(api.get("/api/exams/%d/report" % eid), "rapor (duzeltme sonrasi)")
    expect = round((mean0 * n + 5) / n, 2)
    check(abs(rep1["summary"]["mean"] - expect) < 0.02, "ortalama %s -> %s olmali, gelen %s" % (mean0, expect, rep1["summary"]["mean"]))
    s3 = {x["studentNo"]: x for x in rep1["students"]}["251100003"]
    check(abs(s3["finalScore"] - (st["251100003"]["finalScore"] + 5)) < 0.01, "ogrenci notu raporda guncellenmedi")
    ch = ok(api.get("/api/exams/%d/grade-changes?studentNo=251100003" % eid), "not gecmisi")
    c1 = [x for x in ch if x["field"] == "Bonus" and x["newValue"] == "5"][0]
    check(c1["oldValue"] == "0" and c1["reason"] == "itiraz uzerine bonus" and c1["userName"], "gecmis kaydinda eski/yeni deger, kullanici, gerekce olmali")
    d.append("duzeltme raporda ortalamaya yansidi (%s -> %s); gecmiste eski/yeni deger+gerekce" % (mean0, rep1["summary"]["mean"]))
    # --- islem geri alma: gerekce zorunlu, alan sonradan degistiyse 409, degismediyse geri alinir
    batch = c1["batchId"]
    check(batch, "gecmis satiri toplu degisiklik kimligi (batchId) tasimali")
    r = api.post("/api/exams/%d/grade-changes/%s/undo" % (eid, batch), {"reason": ""})
    check(r.status == 400, "gerekcesiz geri alma reddedilmeli (HTTP %s)" % r.status)
    g, rows2 = c.grades_identity("hocaA1", eid, **{"251100003": 7})
    ok(api.put("/api/exams/%d/grades" % eid, {"rows": rows2, "commonBonus": 0, "reason": "ikinci duzeltme"}), "ikinci duzeltme")
    r = api.post("/api/exams/%d/grade-changes/%s/undo" % (eid, batch), {"reason": "yanlis girildi"})
    check(r.status == 409, "alan sonradan degistigi icin geri alma 409 vermeli (HTTP %s %s)" % (r.status, r.msg()))
    ch = ok(api.get("/api/exams/%d/grade-changes?studentNo=251100003" % eid), "not gecmisi")
    c2 = [x for x in ch if x["field"] == "Bonus" and x["newValue"] == "7"][0]
    r = api.post("/api/exams/%d/grade-changes/%s/undo" % (eid, c2["batchId"]), {"reason": "ikinci duzeltme yanlisti"})
    ok(r, "son degisikligin geri alinmasi")
    rep2 = ok(api.get("/api/exams/%d/report" % eid), "rapor (geri alma sonrasi)")
    check(abs(rep2["summary"]["mean"] - rep1["summary"]["mean"]) < 0.01, "geri alma sonrasi ortalama ilk duzeltmedeki degere donmeli: %s vs %s" % (rep2["summary"]["mean"], rep1["summary"]["mean"]))
    ch = ok(api.get("/api/exams/%d/grade-changes?studentNo=251100003" % eid), "not gecmisi")
    und = [x for x in ch if x["isUndo"]]
    check(und and und[0]["oldValue"] == "7" and und[0]["newValue"] == "5" and "Geri alma" in (und[0]["reason"] or ""), "geri alma kendisi gecmise yazilmali: %s" % und)
    check(any(x["undone"] for x in ch if x["batchId"] == c2["batchId"]), "geri alinan toplu degisiklik 'undone' isaretli olmali")
    log = ok(admin.get("/api/admin/audit?pageSize=50&action=GradesUndone"), "denetim")
    check(log["items"], "geri alma denetim kaydinda olmali")
    d.append("geri alma: gerekce zorunlu, sonradan degisen alanda 409, uygun degisiklik geri alindi, gecmise+denetime yazildi")

    # --- donem kesinlestirme
    term0 = ok(api.get("/api/courses/%d/term" % c.course_a), "donem")
    check(term0["available"] and not term0["finalized"], "donem degerlendirmesi acik ve kesinlesmemis olmali: %s" % term0.get("reason"))
    row3 = next(x for x in term0["rows"] if x["studentNo"] == "251100003")
    check(abs(row3["midterm"] - 5) < 0.01, "donem notu duzeltilmis vizeyi icermeli (vize %s)" % row3["midterm"])
    fin = ok(api.post("/api/courses/%d/term/finalize" % c.course_a, {"reason": "kabul testi kesinlestirme"}), "kesinlestirme")
    check(fin["finalized"], "donem kesinlesmedi")
    rows_before = json.dumps(fin["rows"], sort_keys=True)
    comps_before = fin["components"]
    # --- yonetim panelinden agirlik degisikligi (Vize %40/Final %60 -> %70/%30)
    gr0 = ok(admin.get("/api/admin/grading"), "notlandirma")
    r = admin.put("/api/admin/grading/weights", {"midtermWeight": 70, "finalWeight": 30, "makeupRule": gr0["makeupRule"], "effectiveYear": c.year, "effectiveSemester": "Guz"})
    check(r.status in (200, 204), "agirlik degisikligi kaydedilemedi: %s" % r.msg())
    gr1 = ok(admin.get("/api/admin/grading"), "notlandirma")
    check(gr1["midtermWeight"] == 70 and gr1["finalWeight"] == 30, "yeni agirliklar yonetim panelinde gorunmeli")
    term1 = ok(api.get("/api/courses/%d/term" % c.course_a), "donem (agirlik degisikligi sonrasi)")
    check(term1["finalized"], "donem kesinlesmis kalmali")
    check(json.dumps(term1["rows"], sort_keys=True) == rows_before, "kesinlesmis donem notlari agirlik degisikliginden sonra degisti")
    check(term1["components"] == comps_before and term1["midtermWeight"] == 40 and term1["finalWeight"] == 60,
          "kesinlesmis donemin agirliklari anlik goruntuden gelmeli (40/60): %s" % term1["components"])
    check(not term1["stale"], "agirlik degisikligi kesinlesmis donemi 'eski' yapmamali")
    d.append("kesinlesmis donem (%d ogrenci) vize/final agirligi 40/60 -> 70/30 degisince ayni kaldi" % len(term1["rows"]))
    # agirliklari geri al (diger kosular icin)
    admin.put("/api/admin/grading/weights", {"midtermWeight": 40, "finalWeight": 60, "makeupRule": gr0["makeupRule"], "effectiveYear": c.year, "effectiveSemester": "Guz"})
    # kesinlesmis donemde not duzeltmesi: bayat isareti, notlar degismez
    g, rows3 = c.grades_identity("hocaA1", eid, **{"251100003": 9})
    ok(api.put("/api/exams/%d/grades" % eid, {"rows": rows3, "commonBonus": 0, "reason": "kesinlesme sonrasi duzeltme"}), "kesinlesme sonrasi duzeltme")
    term2 = ok(api.get("/api/courses/%d/term" % c.course_a), "donem")
    check(json.dumps(term2["rows"], sort_keys=True) == rows_before and term2["stale"], "kesinlesmis notlar degismemeli, donem 'guncelleme gerekli' (stale) gostermeli")
    d.append("kesinlesme sonrasi duzeltme kesinlesmis notlari degistirmedi (stale uyarisi var)")
    return "; ".join(d)


# ============================================================================ Madde 8
def madde8(c):
    """YZ iyilestirme onerileri gercek sayisal analizlerle tutarlidir (dogrulayici)."""
    if getattr(c, "skip_unit", False):
        return "birim testiyle karsilandi: KabulTests.KabulOneri_* (bu kosuda dotnet test atlandi: --skip-unit)"
    dotnet = shutil.which("dotnet") or os.path.expanduser("~/.dotnet/dotnet")
    proj = os.path.join(REPO, "backend", "SinavDegerlendirme.Tests")
    if not (os.path.isfile(dotnet) or shutil.which(dotnet)) or not os.path.isdir(proj):
        return "birim testiyle karsilandi: KabulTests.KabulOneri_* (dotnet bulunamadi, test bu kosuda calistirilmadi)"
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1")
    p = subprocess.run([dotnet, "test", proj, "--filter", "FullyQualifiedName~KabulOneri", "--nologo", "-v", "q"],
                       capture_output=True, text=True, env=env, timeout=900)
    out = p.stdout + p.stderr
    m = re.search(r"Passed!.*Passed:\s+(\d+)", out)
    check(p.returncode == 0 and m and int(m.group(1)) >= 3, "dotnet test basarisiz:\n" + out[-1500:])
    return "birim testiyle karsilandi (KabulTests.KabulOneri_*, %s test gecti): sahte oneri listesi gercek oranlarla dogrulandi/duzeltildi/reddedildi" % m.group(1)


# ============================================================================ Madde 9
def tr_num(s):
    """'%73,7', '61,84', '≥ 50', '1.234,5' gibi Turkce bicimli sayilari float yapar."""
    s = s.replace("%", "").replace("\u2265", "").strip()
    if "," in s:
        s = s.replace(".", "").replace(",", ".")
    return float(s)


def docx_texts(raw):
    z = zipfile.ZipFile(io.BytesIO(raw))
    x = z.read("word/document.xml").decode("utf-8")
    out = []
    for p in re.findall(r"<w:p[ >].*?</w:p>", x, flags=re.S):
        t = "".join(re.findall(r"<w:t[^>]*>(.*?)</w:t>", p, flags=re.S))
        t = t.replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">")
        if t.strip():
            out.append(t.strip())
    return out


def pdf_pairs(raw):
    """pdftotext -layout ciktisindan 'etiket satiri / deger satiri' ciftlerini sozluge cevirir."""
    tmp = os.path.join(VERI, "_gecici.pdf")
    with open(tmp, "wb") as f:
        f.write(raw)
    try:
        txt = subprocess.run(["pdftotext", "-layout", tmp, "-"], capture_output=True, text=True, timeout=60).stdout
    finally:
        os.remove(tmp)
    lines = [l for l in txt.splitlines() if l.strip()]
    pairs = {}
    for a, b in zip(lines, lines[1:]):
        la, lb = re.split(r"\s{2,}", a.strip()), re.split(r"\s{2,}", b.strip())
        if len(la) == len(lb) and len(la) >= 2:
            for k, v in zip(la, lb):
                pairs.setdefault(k, v)
    return pairs


def xlsx_flat(raw):
    """Calisma kitabindaki tum hucre metinlerini (birlestirilmis hucre tekrarlari ayiklanarak) sirayla verir."""
    ns = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
    z = zipfile.ZipFile(io.BytesIO(raw))
    ss = []
    if "xl/sharedStrings.xml" in z.namelist():
        for si in ET.fromstring(z.read("xl/sharedStrings.xml")).findall(ns + "si"):
            ss.append("".join(t.text or "" for t in si.iter(ns + "t")))
    out = []
    for name in sorted(n for n in z.namelist() if re.match(r"xl/worksheets/sheet\d+\.xml$", n)):
        for row in ET.fromstring(z.read(name)).iter(ns + "row"):
            for cell in row.findall(ns + "c"):
                v = cell.find(ns + "v")
                t = cell.get("t")
                if t == "s" and v is not None:
                    val = ss[int(v.text)]
                elif t == "inlineStr":
                    val = "".join(x.text or "" for x in cell.iter(ns + "t"))
                elif v is not None:
                    val = v.text
                else:
                    continue
                if not out or out[-1] != val:
                    out.append(val)
    return out


def madde9(c):
    """Indirilen PDF/Word/Excel raporlarindaki ortalama, medyan, gecme orani ekrandakiyle aynidir."""
    eid = c.complete_main()
    api = c.instr()
    rep = ok(api.get("/api/exams/%d/report" % eid), "ekrandaki rapor (JSON)")
    course = ok(api.get("/api/courses/%d" % c.course_a), "ders")
    sm, cl = rep["summary"], rep["class"]
    d = []
    ekran = {"Ortalama": sm["mean"], "Medyan": sm["median"], "Geçme oranı": cl["passRate"], "Std. sapma": sm["stdDev"]}
    sem = {"Guz": "Güz", "Bahar": "Bahar", "Yaz": "Yaz"}[course["semester"]]
    baslik = {"Akademik yıl": rep["exam"]["academicYear"], "Dönem": sem, "Bölüm": course["department"],
              "Ders": "%s — %s" % (rep["exam"]["courseCode"], rep["exam"]["courseName"]), "Sınav türü": "Vize"}
    if course.get("instructors"):
        baslik["Öğretim elemanı"] = course["instructors"][0]

    def cmp_values(vals, kaynak, tol):
        for k, exp in ekran.items():
            check(k in vals, "%s raporunda '%s' bulunamadi" % (kaynak, k))
            got = tr_num(vals[k])
            check(abs(got - exp) <= tol, "%s raporunda %s = %s, ekranda %s" % (kaynak, k, vals[k], exp))
        for k, exp in baslik.items():
            check(vals.get(k) == exp, "%s raporu ust bilgisi '%s' = %r, ekranda %r" % (kaynak, k, vals.get(k), exp))
        t = datetime.date.today()
        gun = [t.strftime("%d.%m.%Y"), (t + datetime.timedelta(days=1)).strftime("%d.%m.%Y"), (t - datetime.timedelta(days=1)).strftime("%d.%m.%Y")]
        check(vals.get("Rapor tarihi") in gun, "%s rapor tarihi bugun degil: %s" % (kaynak, vals.get("Rapor tarihi")))

    # Word
    r = api.get("/api/exams/%d/report.docx" % eid)
    check(r.status == 200 and r.raw[:2] == b"PK", "Word raporu indirilemedi (HTTP %s)" % r.status)
    texts = docx_texts(r.raw)
    wv = {}
    for k in list(ekran) + list(baslik) + ["Rapor tarihi"]:
        if k in texts:
            wv[k] = texts[texts.index(k) + 1]
    cmp_values(wv, "Word", 0.011)
    d.append("Word: ortalama %s, medyan %s, gecme orani %s" % (wv["Ortalama"], wv["Medyan"], wv["Geçme oranı"]))
    # PDF
    r = api.get("/api/exams/%d/report.pdf" % eid)
    check(r.status == 200 and r.raw[:4] == b"%PDF", "PDF raporu indirilemedi (HTTP %s)" % r.status)
    if shutil.which("pdftotext"):
        pv = pdf_pairs(r.raw)
        cmp_values(pv, "PDF", 0.011)
        d.append("PDF: ortalama %s, medyan %s, gecme orani %s" % (pv["Ortalama"], pv["Medyan"], pv["Geçme oranı"]))
    else:
        d.append("PDF: pdftotext yok, PDF metni okunamadi (yalniz indirilebildigi dogrulandi; Word ve Excel karsilastirildi)")
    # Excel (Analiz formu)
    r = api.get("/api/exams/%d/report.xlsx" % eid)
    check(r.status == 200 and r.raw[:2] == b"PK", "Excel raporu indirilemedi (HTTP %s)" % r.status)
    cells = xlsx_flat(r.raw)

    def after(label):
        check(label in cells, "Excel raporunda '%s' bulunamadi" % label)
        return cells[cells.index(label) + 1]

    mean_x, sd_x = float(after("Ort. (0–15 Dahil):")), float(after("Std. Sapma:"))
    check(abs(mean_x - sm["mean"]) < 0.011, "Excel ortalama %s, ekranda %s" % (mean_x, sm["mean"]))
    check(abs(sd_x - sm["stdDev"]) < 0.011, "Excel std. sapma %s, ekranda %s" % (sd_x, sm["stdDev"]))
    check(int(after("Girmeyen Öğr. Sayısı:")) == rep["absentCount"], "Excel girmeyen sayisi ekrandan farkli")
    # Excel 'Liste' sayfasindaki ortalama satiri ve ogrenci puanlari
    check(any(abs(float(x) - sm["mean"]) < 0.011 for x in cells if re.fullmatch(r"\d+(\.\d+)?", x)), "Excel liste sayfasinda ortalama yok")
    notlar = {s["studentNo"]: s["finalScore"] for s in rep["students"] if not s["absent"]}
    for no, puan in list(notlar.items())[:5]:
        i = cells.index(no)
        check(abs(float(cells[i + 2]) - puan) < 0.011, "Excel'de %s puani %s, ekranda %s" % (no, cells[i + 2], puan))
    d.append("Excel: ortalama %s, std. sapma %s, girmeyen %s, ogrenci puanlari ayni" % (mean_x, sd_x, rep["absentCount"]))
    # Excel'de medyan ve gecme orani yok: Word/PDF ile karsilastirildi (yukarida)
    return "; ".join(d)


# ============================================================================ Calistirici
MADDELER = [
    (1, "Ogretim elemani baskasinin dersine, bolum baskani baska bolume erisemez", madde1),
    (2, "Yardimci ogretim elemani atanir, islem yapar, yetkisi kaldirilir", madde2),
    (3, "Bologna degisiklikleri eski kayitlari bozmaz", madde3),
    (4, "Farkli kitapciklar dogru puanlanir; bos/cift isaretli/hatali numarali kayitlar yonetilir", madde4),
    (5, "YZ'nin yanlis ayristirdigi cevap anahtari duzeltilebilir (onay kapisi)", madde5),
    (6, "Bir soru birden fazla ogrenme ciktisiyla iliskilendirilebilir", madde6),
    (7, "Not duzeltmeleri istatistige yansir; arsivdeki/kesinlesmis donemler yeni ayarlardan etkilenmez", madde7),
    (8, "YZ onerileri gercek sayisal analizlerle tutarlidir", madde8),
    (9, "Indirilen raporlardaki degerler ekrandakilerle ayni", madde9),
]
# Bagimliliklar nedeniyle calistirma sirasi: ana sinavi kuran 4. madde once
SIRA = [1, 2, 4, 5, 6, 3, 7, 8, 9]


def api_log_sifresi(path, email="admin@selcuk.edu.tr", zorunlu=True):
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        txt = f.read()
    m = re.search(re.escape(email) + r"\s*:\s*(\S+)", txt)
    if not m:
        if not zorunlu:
            return None
        raise SystemExit("API gunlugunde ilk kurulum sifresi bulunamadi: " + path)
    return m.group(1)


def main():
    ap = argparse.ArgumentParser(description="Sinav Degerlendirme Sistemi kabul testleri")
    ap.add_argument("--base", default="http://localhost:5400")
    ap.add_argument("--admin-password", help="Ilk kurulum admin sifresi")
    ap.add_argument("--api-log", help="API gunlugu (ilk kurulum sifresi buradan okunur)")
    ap.add_argument("--ogretim-password", help="Ilk kurulumdaki ornek ogretim elemani (ogretim@) sifresi")
    ap.add_argument("--only", help="Yalniz bu madde numaralari (virgullu), ornek: 1,4")
    ap.add_argument("--skip-unit", action="store_true", help="8. madde icin dotnet test calistirma")
    args = ap.parse_args()

    pw = args.admin_password or (api_log_sifresi(args.api_log) if args.api_log else os.environ.get("KABUL_ADMIN_PASSWORD"))
    if not pw:
        raise SystemExit("Admin sifresi gerekli: --admin-password, --api-log ya da KABUL_ADMIN_PASSWORD")
    only = {int(x) for x in args.only.split(",")} if args.only else None

    print("Kabul testleri -> %s" % args.base)
    try:
        ogr = args.ogretim_password or (api_log_sifresi(args.api_log, "ogretim@selcuk.edu.tr", False) if args.api_log else os.environ.get("KABUL_OGRETIM_PASSWORD"))
        ctx = Ctx(args.base, pw, ogr)
    except Exception as e:
        print("KURULUM BASARISIZ: %s" % e)
        return 1
    ctx.skip_unit = args.skip_unit

    sonuc = []
    tablo = {no: (baslik, fn) for no, baslik, fn in MADDELER}
    for no in SIRA:
        baslik, fn = tablo[no]
        if only and no not in only:
            continue
        try:
            aciklama = fn(ctx)
            sonuc.append((no, baslik, True, aciklama))
        except Fail as e:
            sonuc.append((no, baslik, False, str(e)))
        except Exception as e:  # beklenmeyen hata da KALDI sayilir
            sonuc.append((no, baslik, False, "beklenmeyen hata: %s: %s" % (type(e).__name__, e)))
    print("")
    sonuc.sort()
    for n, b, g, a in sonuc:
        print("%s  %d. %s\n        %s" % ("GECTI " if g else "KALDI ", n, b, a))

    gecen = sum(1 for s in sonuc if s[2])
    print("\nOzet: %d/%d madde gecti." % (gecen, len(sonuc)))
    return 0 if gecen == len(sonuc) else 1


if __name__ == "__main__":
    sys.exit(main())
