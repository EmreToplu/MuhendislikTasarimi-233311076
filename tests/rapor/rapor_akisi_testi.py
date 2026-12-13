#!/usr/bin/env python3
"""
[RAPOR] Uçtan uca: sınav raporlarının ayrı ayrı, dönem değerlendirmesi raporunun en son gönderilmesi; revizyon; örnek kâğıt
sayıları; rol bazlı rapor erişimi (öğretim elemanı / bölüm başkanı / dekan); rapor merkezi (gelen raporlar, MÜDEK kanıt dosyası
ve PÇ başarımı, tutarlılık, müfredat önerileri, uyarılar, bölüm karşılaştırma, darboğaz, takvim).

Kabul testinin kurulumunu (tests/kabul/kabul_testleri.py: Ctx) ve sahte Bologna sunucusunu (tests/kabul/veri/bologna) kullanır.
Kullanım: KABUL_BOLOGNA_URL=... python3 tests/rapor/rapor_akisi_testi.py --base http://localhost:5403 --api-log /tmp/api_r.log
"""
import argparse, os, sys, time

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "kabul"))
import kabul_testleri as K  # noqa: E402

SONUC = []


def madde(ad, kosul, ayrinti=""):
    SONUC.append((ad, bool(kosul)))
    print(("GECTI   " if kosul else "KALDI   ") + ad + ("" if kosul else "\n        %s" % (str(ayrinti)[:600],)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base", default="http://localhost:5403")
    ap.add_argument("--api-log", required=True)
    a = ap.parse_args()

    pw = K.api_log_sifresi(a.api_log)
    ogr = K.api_log_sifresi(a.api_log, "ogretim@selcuk.edu.tr", False)
    c = K.Ctx(a.base, pw, ogr)
    hoca, bas, dekan = c.instr("hocaA1"), c.users["baskanA"]["api"], c.admin
    basB = c.users["baskanB"]["api"]
    cid = c.course_a

    vize = c.complete_main()
    final = c.final_exam()

    # ------------------------------------------------------------------ gönderim öncesi
    r = bas.get("/api/exams/%d/report" % vize)
    madde("Gonderilmemis sinav raporunu bolum baskani goremez", r.status in (400, 403) and "REPORT_NOT_SUBMITTED" in r.text, (r.status, r.text[:200]))
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Sinav raporlari gonderilmeden donem raporu gonderilemez", not f["canSubmit"] and "gönderilmedi" in (f["blockReason"] or ""), f)
    madde("Donem akisinda sinav rozetleri gelir (Vize, Final)", sorted(e["type"] for e in f["exams"]) == ["Final", "Vize"], f["exams"])
    r = hoca.post("/api/courses/%d/term-report/submit" % cid, {})
    madde("Erken donem raporu gonderimi reddedilir", r.status == 400, (r.status, r.text[:200]))

    # ------------------------------------------------------------------ örnek kâğıt sayıları
    r = hoca.put("/api/exams/%d/report/exemplars" % vize, {"high": 3, "mid": 0, "low": 1})
    madde("Ornek kagit sayilari kaydedilir", r.status == 200, (r.status, r.text[:200]))
    rep = K.ok(hoca.get("/api/exams/%d/report" % vize), "rapor")
    ex = rep["exemplars"]
    madde("Ornek kagitlar secilen sayilarla gelir (3 yuksek, 0 orta, 1 dusuk)",
          len(ex["highList"]) == 3 and len(ex["midList"]) == 0 and len(ex["lowList"]) == 1 and ex["highCount"] == 3 and ex["midCount"] == 0, ex)
    madde("Ders veren tam raporu gorur (ogrenci listesi, viewer Writer)", rep["viewer"] == "Writer" and len(rep["students"]) > 0, rep.get("viewer"))
    madde("Raporda kritik anomali listesi gelir", isinstance(rep.get("anomalies"), list), rep.get("anomalies"))
    r = hoca.put("/api/exams/%d/report/exemplars" % vize, {"high": 6, "mid": 0, "low": 0})
    madde("Ornek kagit sayisi 5'i asamaz", r.status == 400, r.status)
    r = bas.put("/api/exams/%d/report/exemplars" % vize, {"high": 1, "mid": 1, "low": 1})
    madde("Bolum baskani ornek kagit sayisini degistiremez", r.status == 403, r.status)

    # ------------------------------------------------------------------ sınav raporları ayrı ayrı
    K.ok(hoca.post("/api/exams/%d/report/submit" % vize, {}), "vize gonderimi")
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Yalniz vize gonderildiginde donem raporu hala kilitli", not f["canSubmit"], f)
    K.ok(hoca.post("/api/exams/%d/report/submit" % final, {}), "final gonderimi")
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Vize ve final gonderilince donem raporu gonderilebilir", f["canSubmit"] and f["blockReason"] is None, f)
    t = K.ok(bas.get("/api/courses/%d/term" % cid), "donem (baskan)")
    madde("Donem raporu gonderilmeden baskan donem notlarini goremez", t["available"] is False, t)
    r = bas.get("/api/courses/%d/term-report" % cid)
    madde("Donem raporu gonderilmeden baskan donem raporunu acamaz", r.status == 400, r.status)

    # ------------------------------------------------------------------ rol bazlı sınav raporu
    rb = K.ok(bas.get("/api/exams/%d/report" % vize), "rapor (baskan)")
    items = [i for b in rb["booklets"] for i in (b.get("items") or [])]
    madde("Baskan ogrenci bazli listeyi ve ornek kagitlari gormez", rb["viewer"] == "DepartmentHead" and rb["students"] == [] and rb["exemplars"] is None, rb["viewer"])
    madde("Baskan madde analizinde yalniz sorunlu sorulari gorur",
          all(i["dLabel"] in ("Zayıf", "Düzeltilmeli") or i["pLabel"] == "Çok zor" or (i["rPbis"] or 0) < 0 for i in items), items[:3])
    madde("Baskan DOC basarimini ve puan dagilimini tam gorur", len(rb["outcomes"]) > 0 and len(rb["histogram"]) > 0, len(rb["outcomes"]))
    rd = K.ok(dekan.get("/api/exams/%d/report" % vize), "rapor (dekan)")
    madde("Dekan ozet gorur: madde analizi, DOC ve dagilim grafigi yok",
          rd["viewer"] == "Dean" and rd["booklets"] == [] and rd["outcomes"] == [] and rd["histogram"] == [] and rd["students"] == [] and rd["class"] is not None, rd["viewer"])

    def st(api, path):
        return api.get(path).status
    madde("Ogrenci performans raporu yalniz ders verene acik",
          st(hoca, "/api/exams/%d/students-report.pdf" % vize) == 200 and st(bas, "/api/exams/%d/students-report.pdf" % vize) == 403
          and st(dekan, "/api/exams/%d/students-report.xlsx" % vize) == 403)
    madde("Kimlikli ogrenci raporu yalniz ders verene; outcomes ve iyilestirme raporu uretilir",
          st(hoca, "/api/exams/%d/students-report.docx?kimlik=1" % vize) == 200 and st(bas, "/api/exams/%d/students-report.pdf?kimlik=1" % vize) == 403
          and st(hoca, "/api/exams/%d/outcomes-report.pdf" % vize) == 200 and st(hoca, "/api/exams/%d/report.docx" % vize) == 200)
    madde("Excel analiz formu (ogrenci listesi) baskana ve dekana kapali",
          st(bas, "/api/exams/%d/report.xlsx" % vize) == 403 and st(dekan, "/api/exams/%d/report.xlsx" % vize) == 403)
    madde("DOC raporu baskana acik, dekana kapali",
          st(bas, "/api/exams/%d/outcomes-report.pdf" % vize) == 200 and st(dekan, "/api/exams/%d/outcomes-report.pdf" % vize) == 403)
    madde("Sinav raporu PDF'i baskan ve dekan icin kirpilmis olarak iner",
          st(bas, "/api/exams/%d/report.pdf" % vize) == 200 and st(dekan, "/api/exams/%d/report.docx" % vize) == 200)

    # ------------------------------------------------------------------ dönem raporu
    K.ok(hoca.post("/api/courses/%d/term-report/submit" % cid, {}), "donem raporu gonderimi")
    t = K.ok(bas.get("/api/courses/%d/term" % cid), "donem (baskan)")
    madde("Donem raporu gonderilince baskan donem ozetini gorur, ogrenci satirlari gelmez", t["available"] and t["rows"] == [] and len(t["letterCounts"]) > 0, t.get("reason"))
    tr = K.ok(bas.get("/api/courses/%d/term-report" % cid), "donem raporu (baskan)")
    madde("Baskan donem raporunda DOC basarimini gorur", tr["viewer"] == "DepartmentHead" and len(tr["outcomes"]) > 0 and tr["term"]["rows"] == [], tr["viewer"])
    td = K.ok(dekan.get("/api/courses/%d/term-report" % cid), "donem raporu (dekan)")
    madde("Dekan donem raporunda DOC ayrintisini gormez", td["viewer"] == "Dean" and td["outcomes"] == [] and td["comparison"]["outcomes"] == [], td["viewer"])
    madde("Donem notlari Excel'i baskana kapali", st(bas, "/api/courses/%d/term.xlsx" % cid) == 403 and st(hoca, "/api/courses/%d/term.xlsx" % cid) == 200)
    madde("Donem raporu PDF'i baskan ve dekan icin iner",
          st(bas, "/api/courses/%d/term-report.pdf" % cid) == 200 and st(dekan, "/api/courses/%d/term-report.docx" % cid) == 200)

    # ------------------------------------------------------------------ gelen raporlar
    inbox = K.ok(bas.get("/api/report-center/inbox?year=%s" % c.year), "gelen raporlar (baskan)")
    kinds = sorted((i["kind"], i["label"]) for i in inbox["items"] if i["courseId"] == cid)
    madde("Baskanin gelen raporlarinda vize, final ve donem raporu ayri satirlardir",
          kinds == [("Exam", "Final"), ("Exam", "Vize"), ("Term", "Dönem değerlendirmesi")], kinds)
    ib = K.ok(basB.get("/api/report-center/inbox?year=%s" % c.year), "gelen raporlar (B baskani)")
    madde("Baska bolumun baskani bu raporlari gormez", all(i["courseId"] != cid for i in ib["items"]), len(ib["items"]))
    idn = K.ok(dekan.get("/api/report-center/inbox?year=%s" % c.year), "gelen raporlar (dekan)")
    madde("Dekan fakultedeki gonderilmis raporlari gorur", any(i["courseId"] == cid and i["kind"] == "Term" for i in idn["items"]))
    madde("Ogretim elemani rapor merkezine giremez", hoca.get("/api/report-center/inbox").status == 403)

    # ------------------------------------------------------------------ revizyon ve geri dönüşler
    r = K.ok(bas.post("/api/courses/%d/term-report/request-revision" % cid, {"note": "Harf dagilimini aciklayin."}), "donem revizyonu")
    madde("Baskan donem raporundan revizyon isteyebilir", r["status"] == "RevisionRequested", r)
    madde("Notsuz revizyon istegi reddedilir", bas.post("/api/courses/%d/term-report/request-revision" % cid, {"note": ""}).status == 400)
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Ogretim elemani revizyon notunu gorur ve yeniden gonderebilir", f["canSubmit"] and f["reviewNote"] == "Harf dagilimini aciklayin.", f)
    K.ok(dekan.post("/api/exams/%d/report/request-revision" % vize, {"note": "Vize raporunu duzeltin."}), "vize revizyonu (dekan)")
    r = hoca.post("/api/courses/%d/term-report/submit" % cid, {})
    madde("Revizyondaki sinav raporu varken donem raporu gonderilemez", r.status == 400 and "revizyon" in r.text, (r.status, r.text[:200]))
    K.ok(hoca.post("/api/exams/%d/report/submit" % vize, {}), "vize yeniden gonderimi")
    K.ok(hoca.post("/api/courses/%d/term-report/submit" % cid, {}), "donem yeniden gonderimi")
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Duzeltilen raporlar yeniden gonderilir", f["status"] == "Submitted", f["status"])

    g, rows = c.grades_identity("hocaA1", final)
    rows[0]["bonus"] = (rows[0]["bonus"] or 0) + 1
    K.ok(hoca.put("/api/exams/%d/grades" % final, {"rows": rows, "commonBonus": 0, "reason": "itiraz uzerine duzeltme"}), "final not degisikligi")
    f = K.ok(hoca.get("/api/courses/%d/term-report/flow" % cid), "donem akisi")
    madde("Gonderilmis sinavin notu degisince sinav ve donem raporu taslaga doner",
          f["status"] == "Draft" and next(e for e in f["exams"] if e["type"] == "Final")["status"] == "Draft", f)
    t = K.ok(bas.get("/api/courses/%d/term" % cid), "donem (baskan)")
    madde("Taslaga donen donem raporu baskandan gizlenir", t["available"] is False)
    K.ok(hoca.post("/api/exams/%d/report/submit" % final, {}), "final yeniden")
    K.ok(hoca.post("/api/courses/%d/term-report/submit" % cid, {}), "donem yeniden")

    # ------------------------------------------------------------------ PÇ: katalogdaki ders (Matematik-1, DÖÇ-PÇ ilişkili)
    dep = c.dep["A"]["id"]
    for _ in range(60):
        acc = K.ok(bas.get("/api/report-center/accreditation?year=%s" % c.year), "akreditasyon")
        if acc["hasProgramOutcomes"]:
            break
        time.sleep(1)
    madde("Bologna'dan program ciktilari (PC 1-3) aktarilir", [p["code"] for p in acc["programs"]] == ["P.Ç. 1", "P.Ç. 2", "P.Ç. 3"], acc["programs"])
    mat = c.new_course("hocaA1", "3301151", "Matematik-1", "A")
    outs = K.ok(hoca.get("/api/courses/%d/outcomes" % mat), "matematik ciktilari")["outcomes"]
    ids = {o["code"]: o["id"] for o in outs if o["isActive"]}
    madde("Katalogdaki dersin ciktilari Bologna'dan gelir", sorted(ids) == ["D.Ö.Ç.1", "D.Ö.Ç.2"], ids)
    eid = c.new_exam("hocaA1", mat, "Vize")
    c.upload("hocaA1", eid, "final_optik.txt", "sinif_listesi.xlsx")
    K.ok(c.save_key("hocaA1", eid, 8, {"A": "ABCDABCD"}, total=100), "anahtar")
    K.ok(hoca.put("/api/exams/%d/matching" % eid, {"matches": []}), "eslestirme")
    _, rows = c.grades_identity("hocaA1", eid)
    K.ok(hoca.put("/api/exams/%d/grades" % eid, {"rows": rows, "commonBonus": 0}), "notlar")

    def ln(code):
        return {"outcomeId": ids[code], "relation": 0, "weight": None, "rationale": "test", "source": 0, "approved": True}
    K.ok(c.save_outcome_map("hocaA1", eid, {q: [ln("D.Ö.Ç.1" if q <= 4 else "D.Ö.Ç.2")] for q in range(1, 9)}), "cikti eslestirme")
    K.ok(hoca.post("/api/exams/%d/report/submit" % eid, {}), "matematik vize gonderimi")
    rep = K.ok(hoca.get("/api/exams/%d/report" % eid), "matematik raporu")
    rate = {o["code"]: o["successRate"] for o in rep["outcomes"]}
    acc = K.ok(bas.get("/api/report-center/accreditation?year=%s" % c.year), "akreditasyon")
    pc = {p["no"]: p["rate"] for p in acc["programs"]}
    mc = next((x for x in acc["courses"] if x["courseId"] == mat), None)
    madde("Dersin DOC-PC iliskisi katalogdan gelir (DOC1: PC1, PC2; DOC2: PC2)",
          mc is not None and [o["programOutcomes"] for o in mc["outcomes"]] == [[1, 2], [2]], mc and mc["outcomes"])
    exp2 = round((rate["D.Ö.Ç.1"] + rate["D.Ö.Ç.2"]) / 2, 1)
    madde("PC basarimi iliskili DOC basarilarinin ortalamasidir",
          abs((pc[1] or 0) - round(rate["D.Ö.Ç.1"], 1)) < 0.11 and abs((pc[2] or 0) - exp2) < 0.11 and pc[3] is None, (pc, rate))
    ad = K.ok(dekan.get("/api/report-center/accreditation?departmentId=%d&year=%s" % (dep, c.year)), "akreditasyon (dekan)")
    madde("Dekan PC ozetini gorur, ders bazli DOC listesini gormez", len(ad["programs"]) == 3 and ad["courses"] == [], len(ad["courses"]))
    madde("Akreditasyon kanit dosyasi PDF/Word/Excel iner",
          all(st(bas, "/api/report-center/accreditation.%s?year=%s" % (x, c.year)) == 200 for x in ("pdf", "docx", "xlsx")))

    # ------------------------------------------------------------------ diğer sekmeler ve rol sınırları
    madde("Tutarlilik ve mufredat onerileri baskana acik",
          st(bas, "/api/report-center/consistency?year=%s" % c.year) == 200 and st(bas, "/api/report-center/curriculum") == 200)
    madde("Tutarlilik dekana kapali (bolum baskanina ozel)", st(dekan, "/api/report-center/consistency") == 403)
    al = K.ok(bas.get("/api/report-center/alerts?year=%s" % c.year), "uyarilar")
    madde("Uyarilar sekmesi gonderilmis raporlardan uretilir", isinstance(al["items"], list))
    fc = K.ok(dekan.get("/api/report-center/faculty-compare?year=%s" % c.year), "bolum karsilastirma")
    ra = next((d for d in fc["departments"] if d["departmentId"] == dep), None)
    madde("Dekan bolum karsilastirmasinda GNO ve FF oranini gorur", ra is not None and ra["gno"] is not None and ra["failRate"] is not None, ra)
    madde("Bolum karsilastirma, darbogaz ve takvim baskana kapali",
          st(bas, "/api/report-center/faculty-compare") == 403 and st(bas, "/api/report-center/bottlenecks") == 403 and st(bas, "/api/report-center/kpi") == 403)
    bo = K.ok(dekan.get("/api/report-center/bottlenecks?year=%s&threshold=0" % c.year), "darbogaz")
    madde("Darbogaz listesi esige gore suzulur (esik 0: kalani olan dersler)", all((x["failRate"] or 0) > 0 for x in bo["items"]), bo)
    madde("Gecersiz esik reddedilir", dekan.get("/api/report-center/bottlenecks?threshold=150").status == 400)
    kp = K.ok(dekan.get("/api/report-center/kpi?year=%s" % c.year), "takvim")
    ka = next(d for d in kp["departments"] if d["departmentId"] == dep)
    row = next(x for x in ka["items"] if x["courseId"] == cid)
    madde("Takvim: donem raporu gonderilen ders 'Zamaninda' sayilir (donem acik)", row["timeliness"] == "Zamanında" and ka["termReportsSent"] >= 1, row)
    madde("Dekan baska fakultenin bolumunu secemez", dekan.get("/api/report-center/inbox?departmentId=999999").status == 403)

    # ------------------------------------------------------------------ 13.12.2026: fakülte geneli atama, ders açma/kapama
    fp = K.ok(bas.get("/api/department/faculty-people"), "fakultedeki ogretim elemanlari")
    madde("Baskan fakultedeki baska bolumun hocasini listede gorur", any(p["userId"] == c.users["hocaB1"]["id"] for p in fp), len(fp))
    madde("Ogretim elemani fakulte listesini goremez", hoca.get("/api/department/faculty-people").status == 403)
    r = bas.put("/api/department/courses/%d/instructors" % mat, {"userIds": [c.users["hocaA1"]["id"], c.users["hocaB1"]["id"]]})
    madde("Baskan fakultedeki baska bolumun hocasini derse sorumlu atar", r.status == 200, (r.status, r.text[:200]))
    madde("Baska bolumden atanan hoca dersi acar", c.instr("hocaB1").get("/api/courses/%d" % mat).status == 200)
    cat = K.ok(bas.get("/api/department/catalog"), "katalog")["courses"]
    target = next((x for x in cat if x["code"] != "3301151"), None)
    if target:
        cl = K.ok(bas.put("/api/department/catalog/active", {"ids": [target["id"]], "isActive": False}), "ders kapatma")
        madde("Baskan katalog dersini kapatir", any(x["id"] == target["id"] and x["isActive"] is False for x in cl["courses"]))
        ov = K.ok(bas.get("/api/department/overview?year=%s" % c.year), "bolum dersleri")
        pend = [p for p in ov["pending"] if p["catalogCourseId"] == target["id"]]
        madde("Kapali ders 'kapali' olarak isaretli gelir", all(p["courseClosed"] for p in pend) and len(pend) > 0, pend[:1])
        if pend:
            r = bas.post("/api/department/catalog/courses/%d/open" % target["id"], {"year": c.year, "semester": pend[0]["semester"], "userIds": []})
            madde("Kapali ders donem icin acilamaz", r.status == 409 and "kapalı" in r.text, (r.status, r.text[:200]))
        K.ok(bas.put("/api/department/catalog/active", {"ids": [target["id"]], "isActive": True}), "ders acma")
        madde("Ogretim elemani dersleri kapatamaz", hoca.put("/api/department/catalog/active", {"ids": [target["id"]], "isActive": False}).status == 403)

    gecen = sum(1 for _, k in SONUC if k)
    print("\nRapor akisi testi: %d/%d madde gecti." % (gecen, len(SONUC)))
    sys.exit(0 if gecen == len(SONUC) else 1)


if __name__ == "__main__":
    main()
