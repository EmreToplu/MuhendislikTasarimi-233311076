"""Kılavuz üretimi: içerik modülü → kırpılmış görseller + JSON → Word (build.js) → içindekiler güncelleme ve PDF (LibreOffice UNO).
Kullanım: python3 build.py oe|as|bb|dk|sy"""
import json, os, subprocess, sys, time
from PIL import Image

K = "/home/claude/kilavuz/"
SRC = K + "ekran/"
OUT = K + "cikti/"
os.makedirs(OUT + "img", exist_ok=True)

BELGELER = {
    "oe": ("icerik_oe", "Öğretim Elemanı Kullanım Kılavuzu", "Ogretim_Elemani_Kilavuzu"),
    "as": ("icerik_as", "Asistan Kullanım Kılavuzu", "Asistan_Kilavuzu"),
    "bb": ("icerik_bb", "Bölüm Başkanı Kullanım Kılavuzu", "Bolum_Baskani_Kilavuzu"),
    "dk": ("icerik_dk", "Dekan Kullanım Kılavuzu", "Dekan_Kilavuzu"),
    "sy": ("icerik_sy", "Sistem Yöneticisi Kullanım Kılavuzu", "Sistem_Yoneticisi_Kilavuzu"),
}


def hazirla(kod):
    mod, title, dosya = BELGELER[kod]
    sys.path.insert(0, K)
    m = __import__(mod)
    blocks = m.build()
    for b in blocks:
        if b["t"] != "img":
            continue
        im = Image.open(SRC + b["x"] + ".png").convert("RGB")
        if b.get("crop"):
            x0, y0, x1, y1 = b["crop"]
            im = im.crop((x0, y0, min(x1, im.width), min(y1, im.height)))
        name = "%s__%s.png" % (b["x"], "_".join(map(str, b["crop"])) if b.get("crop") else "tam")
        p = OUT + "img/" + name
        if not os.path.exists(p):
            im.save(p)
        b["file"], b["w"], b["h"] = p, im.width, im.height
        # dar görsel (kırpılmış pencere) sayfayı kaplamasın
        b["wcm"] = min(b.get("w_cm", 16.5), 16.5 * im.width / 1366 if im.width < 1100 else 16.5)
        b["wcm"] = max(b["wcm"], 11.0)
        b["wcm"] = min(b["wcm"], 21.0 * im.width / im.height)   # sayfa boyunu aşmasın
    data = {"title": title, "subtitle": getattr(m, "ALT", ""), "version": "1.0", "date": "Aralık 2026", "blocks": blocks}
    j = OUT + dosya + ".json"
    json.dump(data, open(j, "w"), ensure_ascii=False)
    return j, OUT + dosya + ".docx", OUT + dosya + ".pdf"


UNO = r'''
import sys, time, uno
from com.sun.star.beans import PropertyValue
def pv(n, v):
    p = PropertyValue(); p.Name = n; p.Value = v; return p
local = uno.getComponentContext()
res = local.ServiceManager.createInstanceWithContext("com.sun.star.bridge.UnoUrlResolver", local)
for i in range(60):
    try:
        ctx = res.resolve("uno:socket,host=localhost,port=2002;urp;StarOffice.ComponentContext"); break
    except Exception: time.sleep(1)
smgr = ctx.ServiceManager
desk = smgr.createInstanceWithContext("com.sun.star.frame.Desktop", ctx)
src, pdf = sys.argv[1], sys.argv[2]
doc = desk.loadComponentFromURL(uno.systemPathToFileUrl(src), "_blank", 0, (pv("Hidden", True),))
for _ in range(2):
    idx = doc.getDocumentIndexes()
    for i in range(idx.getCount()): idx.getByIndex(i).update()
    doc.refresh()
doc.storeToURL(uno.systemPathToFileUrl(src), (pv("FilterName", "MS Word 2007 XML"),))
doc.storeToURL(uno.systemPathToFileUrl(pdf), (pv("FilterName", "writer_pdf_Export"),))
doc.close(True)
print("tamam")
'''


def office(docx, pdf):
    open("/tmp/uno_kilavuz.py", "w").write(UNO)
    p = subprocess.Popen(["soffice", "--headless", "--invisible", "--norestore", "--accept=socket,host=localhost,port=2002;urp;"],
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        r = subprocess.run(["python3", "/tmp/uno_kilavuz.py", docx, pdf], capture_output=True, text=True, timeout=600)
        print(r.stdout.strip(), r.stderr.strip()[-500:])
    finally:
        p.terminate(); time.sleep(2)
        subprocess.run(["pkill", "-f", "soffice.bin"])


if __name__ == "__main__":
    for kod in sys.argv[1:]:
        j, d, pdf = hazirla(kod)
        subprocess.run(["node", K + "build.js", j, d], check=True)
        office(d, pdf)
        subprocess.run(["zip", "-d", d, "*/"], capture_output=True)
        print(d, pdf)
