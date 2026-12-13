#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
[YONETIM] Yonetim paneli API testi (uctan uca). Bos veritabaniyla baslatilmis API'ye karsi calisir;
ilk yonetici hesabinin gecici sifresini API gunlugunden okur (ekrana yazmaz).

  python3 tests/yonetim/yonetim_testi.py --base http://localhost:5492 --api-log /tmp/api_m.log

Sinanan maddeler: yonetici girisi ve zorunlu sifre degisimi, ana site belirtecinin panelde gecmemesi,
panel belirtecinin ana sitede gecmemesi, hesap olusturma/duzenleme/kilitleme, bolum baskani korumasi,
dekan/baskan sifre talepleri, fakulte acma/pasife alma, sifre politikasi, bakim modu, optik duzenler,
YZ birim ayari, fakulte yedegi, hata/guvenlik kayitlari, islem kayitlari.
Cikis kodu: hepsi gectiyse 0.
"""
import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

SONUC = []


class Api:
    def __init__(self, base, token=None):
        self.base, self.token = base.rstrip("/"), token

    def call(self, method, path, body=None, raw=False):
        data = None if body is None else json.dumps(body).encode()
        req = urllib.request.Request(self.base + path, data=data, method=method)
        if data is not None:
            req.add_header("Content-Type", "application/json")
        if self.token:
            req.add_header("Authorization", "Bearer " + self.token)
        try:
            with urllib.request.urlopen(req, timeout=60) as r:
                b = r.read()
                return r.status, (b if raw else (json.loads(b) if b else None))
        except urllib.error.HTTPError as e:
            b = e.read()
            try:
                return e.code, json.loads(b) if b else None
            except ValueError:
                return e.code, b.decode(errors="replace")


def madde(ad, kosul, ayrinti=""):
    SONUC.append((ad, bool(kosul), ayrinti))
    print(("GECTI   " if kosul else "KALDI   ") + ad + ("" if kosul else "   -> " + str(ayrinti)[:300]))


def ilk_sifre(log):
    with open(log, encoding="utf-8", errors="replace") as f:
        txt = f.read()
    m = re.search(r"kullanıcı adı : yonetici\s+geçici şifre\s+: (\S+)", txt)
    if not m:
        raise SystemExit("Yonetici gecici sifresi API gunlugunde bulunamadi.")
    return m.group(1)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base", required=True)
    ap.add_argument("--api-log", required=True)
    a = ap.parse_args()
    anon = Api(a.base)

    # ------------------------------------------------------------ giris
    s, r = anon.call("POST", "/api/sysadmin/auth/login", {"username": "yonetici", "password": "yanlis-sifre-1"})
    madde("Hatali yonetici sifresi 401", s == 401, (s, r))
    s, r = anon.call("POST", "/api/sysadmin/auth/login", {"username": "yonetici", "password": ilk_sifre(a.api_log)})
    madde("Ilk yonetici gecici sifreyle girer, sifre degisimi zorunlu", s == 200 and r["admin"]["mustChangePassword"], (s, r))
    y = Api(a.base, r["token"])
    s, r = y.call("GET", "/api/sysadmin/overview")
    madde("Sifre degismeden panel kullanilamaz", s == 403, (s, r))
    yeni = "Yonetim" + os.urandom(4).hex() + "7"
    time.sleep(1.1)   # oturum kapisi saniye hassasiyetinde (iat)
    s, r = y.call("POST", "/api/sysadmin/auth/change-password", {"currentPassword": ilk_sifre(a.api_log), "newPassword": yeni})
    madde("Yonetici sifresini degistirir", s == 200 and not r["admin"]["mustChangePassword"], (s, r))
    eski = Api(a.base, y.token)
    y = Api(a.base, r["token"])
    s, _ = eski.call("GET", "/api/sysadmin/auth/me")
    madde("Sifre degisince eski panel oturumu kapanir", s == 401, s)

    s, ov = y.call("GET", "/api/sysadmin/overview")
    madde("Genel bakis: veritabani saglikli, sayilar geliyor", s == 200 and ov["health"]["databaseOk"] and ov["counts"]["users"] >= 1, (s, ov))

    # ------------------------------------------------------------ belirtec ayrimi
    s, r = anon.call("POST", "/api/auth/login", {"email": "admin@selcuk.edu.tr", "password": "x"})
    s, r = y.call("GET", "/api/courses")
    madde("Panel belirteci ana sitede gecmez", s == 401, s)

    # ------------------------------------------------------------ fakulte, bolum
    s, fak = y.call("POST", "/api/sysadmin/faculties", {"name": "Deneme Fakultesi " + os.urandom(2).hex(), "code": "DF"})
    madde("Fakulte olusturulur", s == 200 and fak["isActive"], (s, fak))
    fid = fak["id"]
    s, lay = y.call("GET", "/api/sysadmin/optical-layouts?facultyId=%d" % fid)
    madde("Yeni fakulteye varsayilan optik duzen eklenir", s == 200 and len(lay) == 1 and lay[0]["isActive"], (s, lay))
    yeni_duzen = dict(lay[0], name="Ikinci duzen")
    yeni_duzen.pop("id", None)
    s, d2 = y.call("POST", "/api/sysadmin/optical-layouts?facultyId=%d" % fid, yeni_duzen)
    s2, _ = y.call("POST", "/api/sysadmin/optical-layouts/%d/activate" % d2["id"])
    s3, lay2 = y.call("GET", "/api/sysadmin/optical-layouts?facultyId=%d" % fid)
    madde("Fakulte icin optik duzen eklenir ve etkinlestirilir", s == 200 and s2 == 204 and [l["isActive"] for l in lay2] == [False, True], (s, s2, lay2))
    s, fl = y.call("GET", "/api/sysadmin/faculties")
    madde("Fakulteler listelenir", s == 200 and any(f["id"] == fid for f in fl), s)

    # ------------------------------------------------------------ kullanicilar
    sfx = os.urandom(3).hex()
    s, dekan = y.call("POST", "/api/sysadmin/users", {"fullName": "Deneme Dekan", "title": "Prof. Dr.", "email": "dekan.%s@kabul.test" % sfx,
                                                      "staffNo": "D" + sfx, "role": "Dean", "facultyId": fid})
    madde("Dekanlik hesabi olusturulur, gecici sifre doner", s == 200 and dekan["tempPassword"] and dekan["user"]["role"] == "Dean", (s, dekan))
    s, r = y.call("POST", "/api/sysadmin/users", {"fullName": "X", "email": "bas.%s@kabul.test" % sfx, "staffNo": "B" + sfx, "role": "DepartmentHead", "departmentId": 1})
    madde("Panel bolum baskani atayamaz (dekanin yetkisi)", s == 403, (s, r))
    uid = dekan["user"]["id"]
    s, r = anon.call("POST", "/api/auth/login", {"email": "dekan.%s@kabul.test" % sfx, "password": dekan["tempPassword"]})
    madde("Olusturulan dekan gecici sifreyle girer", s == 200 and r["user"]["mustChangePassword"], (s, r))
    dekan_api = Api(a.base, r["token"])
    s, r = dekan_api.call("GET", "/api/sysadmin/overview")
    madde("Dekan belirteci panelde gecmez", s in (401, 403), s)   # sifre degistirmemis ana site oturumu 403 PASSWORD_CHANGE_REQUIRED alabilir

    s, r = y.call("POST", "/api/sysadmin/users/%d/lock" % uid)
    madde("Hesap kilitlenir", s == 200 and r["locked"], (s, r))
    s, r = anon.call("POST", "/api/auth/login", {"email": "dekan.%s@kabul.test" % sfx, "password": dekan["tempPassword"]})
    madde("Kilitli hesap giris yapamaz (ACCOUNT_LOCKED)", s == 401 and isinstance(r, dict) and r.get("code") == "ACCOUNT_LOCKED", (s, r))
    s, r = y.call("GET", "/api/sysadmin/users?status=locked")
    madde("Kilitli hesaplar suzulur", s == 200 and any(u["id"] == uid for u in r["items"]), s)
    s, r = y.call("POST", "/api/sysadmin/users/%d/unlock" % uid)
    madde("Kilit acilir", s == 200 and not r["locked"], (s, r))

    # Sifre talebi (dekan) -> panelde onay
    s, r = anon.call("POST", "/api/auth/forgot-password", {"email": "dekan.%s@kabul.test" % sfx})
    s, talepler = y.call("GET", "/api/sysadmin/password-requests")
    talep = [t for t in (talepler or []) if t["userId"] == uid]
    madde("Dekanin sifre talebi panelde gorunur", s == 200 and len(talep) == 1, (s, talepler))
    if talep:
        s, r = y.call("POST", "/api/sysadmin/password-requests/%d/approve" % talep[0]["id"])
        madde("Talep onaylanir, yeni gecici sifre uretilir", s == 200 and r["tempPassword"] and r["tempPassword"] != dekan["tempPassword"], (s, r))

    # ------------------------------------------------------------ sifre politikasi
    s, pol = y.call("GET", "/api/sysadmin/password-policy")
    s, r = y.call("PUT", "/api/sysadmin/password-policy", dict(pol, minLength=7))
    madde("Gecersiz politika reddedilir", s == 400, (s, r))
    s, r = y.call("PUT", "/api/sysadmin/password-policy", dict(pol, minLength=10, extraCommonPasswords="Selcukkampus26"))
    s2, st = anon.call("GET", "/api/system/status")
    madde("Politika kaydedilir ve ana siteye yansir", s == 200 and st["passwordMinLength"] == 10, (s, r, st))
    s, r = y.call("POST", "/api/sysadmin/users/%d/reset-password" % uid)
    madde("Yeni gecici sifre politikadaki uzunluga uyar", s == 200 and len(r["tempPassword"]) >= 12, (s, r))
    y.call("PUT", "/api/sysadmin/password-policy", pol)

    # ------------------------------------------------------------ bakim modu
    s, r = y.call("PUT", "/api/sysadmin/maintenance", {"maintenanceMode": True, "maintenanceMessage": "Bakim 10 dk", "announcement": "Duyuru"})
    s2, r2 = anon.call("POST", "/api/auth/login", {"email": "admin@selcuk.edu.tr", "password": "x"})
    s3, st = anon.call("GET", "/api/system/status")
    s4, _ = y.call("GET", "/api/sysadmin/overview")
    madde("Bakim modunda ana site 503, panel calisir, durum herkese acik", s == 200 and s2 == 503 and st["maintenance"] and st["announcement"] == "Duyuru" and s4 == 200, (s, s2, st, s4))
    y.call("PUT", "/api/sysadmin/maintenance", {"maintenanceMode": False, "maintenanceMessage": "", "announcement": ""})
    s, st = anon.call("GET", "/api/system/status")
    madde("Bakim kapatilir", s == 200 and not st["maintenance"] and st["announcement"] is None, st)

    # ------------------------------------------------------------ yapay zeka
    s, units = y.call("GET", "/api/sysadmin/ai/units")
    s2, _ = y.call("PUT", "/api/sysadmin/ai/units/faculty/%d" % fid, {"enabled": False})
    s3, units2 = y.call("GET", "/api/sysadmin/ai/units")
    madde("Fakulte icin YZ kapatilir", s == 200 and s2 == 204 and any(u["kind"] == "faculty" and u["id"] == fid and not u["enabled"] for u in units2), (s, s2))
    s, r = y.call("GET", "/api/sysadmin/ai/models")
    s2, r2 = y.call("GET", "/api/sysadmin/ai/keys")
    s3, r3 = y.call("GET", "/api/sysadmin/ai/usage")
    madde("YZ model sirasi, anahtarlar, kullanim okunur", s == 200 and s2 == 200 and s3 == 200, (s, s2, s3))
    s4, r4 = y.call("GET", "/api/sysadmin/ai/usage?page=1&pageSize=25")
    madde("YZ son istekler sayfali gelir (en fazla 25, toplam sayi ile)", s4 == 200 and len(r4["recent"]) <= 25 and r4["pageSize"] == 25
          and r4["recentTotal"] >= len(r4["recent"]) and r4["page"] == 1, (s4, {k: r4.get(k) for k in ("page", "pageSize", "recentTotal")} if isinstance(r4, dict) else r4))
    s5, f5 = y.call("POST", "/api/sysadmin/faculties", {"name": "Kodsuz Fakulte " + os.urandom(2).hex(), "code": "KK"})
    madde("Fakulte kisa kodu artik kaydedilmez", s5 == 200 and (f5.get("code") or "") == "", (s5, f5))

    # ------------------------------------------------------------ dekan islem kaydi kapsami (13.12.2026)
    s, fak2 = y.call("POST", "/api/sysadmin/faculties", {"name": "Ikinci Fakulte " + os.urandom(2).hex(), "code": "IF"})
    s, d2 = y.call("POST", "/api/sysadmin/users", {"fullName": "Ikinci Dekan", "title": "Prof. Dr.", "email": "dekan2.%s@kabul.test" % sfx,
                                                   "staffNo": "E" + sfx, "role": "Dean", "facultyId": fak2["id"]})
    s, r = anon.call("POST", "/api/auth/login", {"email": "dekan2.%s@kabul.test" % sfx, "password": d2["tempPassword"]})
    d2api = Api(a.base, r["token"])
    s, r = d2api.call("POST", "/api/auth/change-password", {"currentPassword": d2["tempPassword"], "newPassword": "Kapsam" + os.urandom(3).hex() + "Qz7"})
    if s != 200:
        print("dekan2 sifre degistirme:", s, r)
    d2api = Api(a.base, r["token"])
    s, kay = d2api.call("GET", "/api/audit?pageSize=200")
    gorunen = (kay or {}).get("items", [])
    yz_genel = {"AiSettingsChanged", "AiModelsChanged", "AiKeyAdded", "AiKeyDeleted", "AiKeysReordered"}
    baska = [x for x in gorunen if x["action"] in yz_genel or (x["entity"] == "Faculty" and x["entityId"] == str(fid))
             or x["userName"].startswith("Prof. Dr. Deneme Dekan")]
    kendi = [x for x in gorunen if x["action"] == "PasswordChanged" or x["entity"] == "User"]
    madde("Dekan yalniz kendi fakultesini ilgilendiren islem kayitlarini gorur (baska fakulte ve sistem capinda YZ kayitlari yok)",
          s == 200 and not baska and len(kendi) >= 1, (s, baska[:3], len(gorunen)))

    # ------------------------------------------------------------ yedek, izleme
    s, r = y.call("GET", "/api/sysadmin/backups")
    madde("Sistem yedekleri panelden listelenir", s in (200, 503), s)
    s, r = y.call("GET", "/api/sysadmin/security-events")
    madde("Guvenlik olaylari: hatali yonetici girisi kayitli", s == 200 and any(e["type"] == "AdminLoginFailed" for e in r["items"]), s)
    s, r = y.call("GET", "/api/sysadmin/errors?q=00000000")
    madde("Hata kayitlari aranir", s == 200, s)
    s, r = y.call("GET", "/api/sysadmin/audit?adminOnly=true")
    madde("Yoneticinin kendi islem kayitlari suzulur", s == 200 and r["total"] > 0 and all(i["userName"].startswith("Sistem yöneticisi") for i in r["items"]), (s, r and r.get("total")))
    s, r = y.call("GET", "/api/sysadmin/audit/export?adminOnly=true", raw=True)
    madde("Islem kayitlari CSV olarak indirilir", s == 200 and len(r) > 10, s)

    # ------------------------------------------------------------ yonetici hesaplari
    s, r = y.call("POST", "/api/sysadmin/admins", {"username": "ikinci." + sfx, "fullName": "Ikinci Yonetici"})
    madde("Ikinci yonetici eklenir", s == 200 and r["password"], (s, r))
    s, admins = y.call("GET", "/api/sysadmin/admins")
    ben = [x for x in admins if x["username"] == "yonetici"][0]
    s, r = y.call("POST", "/api/sysadmin/admins/%d/active" % ben["id"], {"active": False})
    madde("Yonetici kendini pasife alamaz", s == 400, (s, r))

    # ------------------------------------------------------------ dekan degistirme
    s, adays = y.call("GET", "/api/sysadmin/faculties/%d/dean-candidates" % fid)
    madde("Dekan adaylari listelenir", s == 200 and any(c["id"] == uid for c in adays), (s, adays))
    s, r = y.call("PUT", "/api/sysadmin/faculties/%d/dean" % fid, {"userId": None})
    s2, us = y.call("GET", "/api/sysadmin/users?q=dekan.%s" % sfx)
    madde("Dekan kaldirilinca bolumsuz eski dekan pasife alinir", s == 200 and r["deanUserId"] is None and not us["items"][0]["isActive"], (s, r, us))

    # ------------------------------------------------------------ optik: Tumu
    s, lay = y.call("GET", "/api/sysadmin/optical-layouts?facultyId=%d" % fid)
    ortak = dict(lay[0], name="Ortak duzen " + sfx)
    s, _ = y.call("PUT", "/api/sysadmin/optical-layouts/all", ortak)
    s2, butun = y.call("GET", "/api/sysadmin/optical-layouts")
    s3, fl = y.call("GET", "/api/sysadmin/faculties")
    ortaklar = [l for l in butun if l["name"] == ortak["name"]]
    madde("Optik duzen Tumu ile butun fakultelere yazilir ve aktif olur",
          s == 204 and len(ortaklar) == len(fl) and all(l["isActive"] for l in ortaklar), (s, len(ortaklar), len(fl)))

    # ------------------------------------------------------------ Bologna'dan aktarma (sahte Bologna varsa)
    birimler = os.environ.get("BOLOGNA_BIRIMLER_URL")
    if birimler:
        s, sc = y.call("POST", "/api/sysadmin/bologna/scan", {"url": birimler})
        adlar = [u["name"] for u in (sc or {}).get("units", [])]
        madde("Bologna taramasi birimleri getirir, enstitu listelenmez",
              s == 200 and "Teknoloji Fakültesi" in adlar and not any("Enstitü" in a for a in adlar), (s, sc))
        s, st = y.call("POST", "/api/sysadmin/bologna/start", {"url": birimler, "units": adlar})
        for _ in range(120):
            time.sleep(1)
            s, st = y.call("GET", "/api/sysadmin/bologna/status")
            if st["state"] not in ("Running",):
                break
        madde("Bologna ders listeleri cekilir, onizleme ogrenim ciktilari beklenmeden hazirlanir",
              st["state"] == "Ready" and st["totals"]["units"] == len(adlar) and st.get("outcomesState") in ("Running", "Done"), st)
        s, pv = y.call("GET", "/api/sysadmin/bologna/preview")
        depts = [d for u in pv["units"] for d in u["departments"]]
        hatali = [d for d in depts if d["error"]]
        madde("Onizlemede yeni bolumler ve okunamayan program gorunur", any(d["isNew"] for d in depts) and len(hatali) >= 1, pv["totals"])
        iyi = [d for d in depts if not d["error"]][0]
        s, det = y.call("GET", "/api/sysadmin/bologna/preview/department?key=" + urllib.parse.quote(iyi["key"], safe=""))
        madde("Bolum ders listesi ders adina kadar acilir", s == 200 and len(det["courses"]) > 0 and det["courses"][0]["name"], (s, det and len(det.get("courses", []))))
        cikar = [d["key"] for d in depts if not d["error"]][-1:]
        kararlar = {}
        for d in depts:
            if d["missingCount"] and d["key"] not in cikar:
                _, dd = y.call("GET", "/api/sysadmin/bologna/preview/department?key=" + urllib.parse.quote(d["key"], safe=""))
                kararlar[d["key"]] = {m["code"]: "keep" for m in dd["missing"]}
        s, st = y.call("POST", "/api/sysadmin/bologna/apply", {"excludedPrograms": cikar, "missingCourses": kararlar, "missingDepartments": {}})
        for _ in range(120):
            time.sleep(1)
            s, st = y.call("GET", "/api/sysadmin/bologna/status")
            if st["state"] != "Applying":
                break
        uygulandi = st
        # Çıktılar onaydan sonra da gelmeye devam eder; işlenmiş bölümlere yazılması beklenir
        for _ in range(180):
            if st.get("outcomesState") != "Running":
                break
            time.sleep(1)
            s, st = y.call("GET", "/api/sysadmin/bologna/status")
        s2, rows = y.call("GET", "/api/sysadmin/bologna/faculties")
        tek = [r for r in rows if r["name"] == "Teknoloji Fakültesi"]
        madde("Onaylaninca fakulte, bolum, ders ve ogrenme ciktisi islenir; cikarilan bolum aktarilmaz",
              uygulandi["state"] == "Applied" and uygulandi["applied"]["skippedPrograms"] >= 2 and st.get("outcomesState") == "Done"
              and tek and tek[0]["catalogCourseCount"] > 0 and tek[0]["outcomeCount"] > 0, (uygulandi, st, tek))

    s, r = y.call("POST", "/api/sysadmin/faculties/%d/active" % fid, {"active": False})
    madde("Fakulte pasife alinir", s == 200 and not r["isActive"], (s, r))

    gecen = sum(1 for x in SONUC if x[1])
    print("\nYonetim paneli testi: %d/%d madde gecti." % (gecen, len(SONUC)))
    return 0 if gecen == len(SONUC) else 1


if __name__ == "__main__":
    sys.exit(main())
