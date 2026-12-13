"""Sınav üreticisi: öğrenci havuzu, cevaplar (yetenek modeli), optik dosya, sınıf listesi ve sihirbazın 5 adımı (API)."""
import io, json, math, random, sys, zipfile
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *

# ---------------------------------------------------------------------------------------------- öğrenciler
COHORT = {2: 72, 3: 68, 4: 64, 5: 58, 6: 88, 7: 80, 8: 42, 9: 36, 10: 84, 11: 104, 12: 92}
DCODE = {2: "330", 3: "331", 4: "332", 5: "250", 6: "410", 7: "411", 8: "420", 9: "421", 10: "260", 11: "270", 12: "280"}
ERKEK = ("Ahmet Mehmet Mustafa Ali Hüseyin Hasan İbrahim İsmail Yusuf Ömer Murat Emre Burak Furkan Enes Kaan Berk Arda Eren Mert Can "
         "Oğuzhan Onur Serkan Batuhan Barış Cem Deniz Emir Efe Ege Halil Kerem Kadir Metin Selim Sinan Taha Umut Volkan Yasin Yiğit Alperen "
         "Abdullah Bilal Doğukan Erdem Fatih Gökhan Hakan Mücahit Recep Samet Tolga Uğur Yunus Zafer Berkay Ozan Anıl Çağrı Ercan").split()
KADIN = ("Ayşe Fatma Zeynep Elif Merve Büşra Esra Kübra Sena Gizem Tuğba Rabia Esma Hatice Emine Meryem Şeyma Beyza Betül İrem Dilara "
         "Ece Ceren Selin Melike Yaren Nisa Damla Derya Gamze Hande İlayda Kader Leyla Melis Nur Özge Pınar Sevgi Sümeyye Şule Tuba Yağmur "
         "Zehra Aleyna Buse Cansu Duygu Ebru Eda Feyza Hilal Işıl Kevser Nazlı Neslihan Öykü Rümeysa Sude Tülin").split()
SOYAD = ("Yılmaz Kaya Demir Şahin Çelik Yıldız Yıldırım Öztürk Aydın Özdemir Arslan Doğan Kılıç Aslan Çetin Kara Koç Kurt Özkan Şimşek "
         "Polat Korkmaz Özer Erdoğan Güneş Aksoy Bulut Taş Keskin Ünal Turan Kaplan Tekin Bozkurt Sarı Avcı Karaca Uçar Ateş Güler Yavuz "
         "Coşkun Altun Akın Uysal Gündoğdu Erdem Kahraman Toprak Durmaz Güven Baş Işık Sevim Oral Tunç Aktaş Kocabaş Yazıcı Eren Bayram "
         "Kalkan Çakır Öz Duman Karataş Sönmez Ekinci Yüksel Akgül Özcan Bilgin Gök Taşkın Er Akbulut Ay Önal Dinç Kaçar Topal Ergin "
         "Konuk Saygılı Akyol Ünlü Akdağ Tatlı Ilgaz Çiftçi Boz Karakaya Şen Gürbüz Soylu Ertürk Ekici Yalçın Sağlam Bektaş").split()

_LOWER = str.maketrans({"I": "ı", "İ": "i"})
_UPPER = str.maketrans({"i": "İ", "ı": "I"})


def up(s):
    return s.translate(_UPPER).upper()


ASCII = str.maketrans("çğıöşüÇĞİÖŞÜ", "cgiosuCGIOSU")

_cohorts = {}


def cohort(dept, entry):
    """Bölümün o yıl giren öğrencileri (her çalışmada aynı)."""
    key = (dept, entry)
    if key not in _cohorts:
        r = random.Random(dept * 10000 + entry)
        n = int(COHORT[dept] * r.uniform(0.9, 1.08))
        used, out = set(), []
        for i in range(n):
            while True:
                fn = r.choice(KADIN if r.random() < (0.72 if dept in (10, 5) else 0.48) else ERKEK)
                if r.random() < 0.12:
                    fn += " " + r.choice(KADIN if fn.split()[0] in KADIN else ERKEK)
                ln = r.choice(SOYAD)
                if (fn, ln) not in used:
                    used.add((fn, ln))
                    break
            out.append({"no": "%02d%s%04d" % (entry % 100, DCODE[dept], i + 1), "name": up(fn + " " + ln), "theta": r.gauss(0, 1)})
        _cohorts[key] = out
    return _cohorts[key]


def class_list(dept, year, curr_sem, elective, seed):
    """Dersin sınıf listesi: dersin sınıfının girişi + birkaç alttan alan öğrenci; seçmelide kohortun bir kısmı."""
    r = random.Random(seed)
    k = (curr_sem + 1) // 2
    base = cohort(dept, year - k + 1)
    if elective:
        share = r.uniform(0.28, 0.6)
        studs = r.sample(base, max(8, int(len(base) * share)))
    else:
        studs = [s for s in base if r.random() < 0.95]
        if year - k >= 2017:
            older = cohort(dept, year - k)
            studs += r.sample(older, r.randint(0, 5))
    studs.sort(key=lambda s: s["no"])
    return studs


# ---------------------------------------------------------------------------------------------- xlsx (standart kitaplıkla)
def xlsx(rows, head=("Öğrenci No", "Ad Soyad")):
    def esc(s):
        return s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
    def cell(ref, v):
        return '<c r="%s" t="inlineStr"><is><t>%s</t></is></c>' % (ref, esc(str(v)))
    body = "".join('<row r="%d">%s</row>' % (i, "".join(cell("%s%d" % ("ABC"[j], i), v) for j, v in enumerate(row)))
                   for i, row in enumerate([head] + list(rows), 1))
    sheet = ('<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
             '<sheetData>%s</sheetData></worksheet>' % body)
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>')
        z.writestr("_rels/.rels", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        z.writestr("xl/workbook.xml", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Liste" sheetId="1" r:id="rId1"/></sheets></workbook>')
        z.writestr("xl/_rels/workbook.xml.rels", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        z.writestr("xl/worksheets/sheet1.xml", sheet)
    return buf.getvalue()


# ---------------------------------------------------------------------------------------------- sınav içeriği
TYPE_CODE = {"Vize": "1", "Final": "2", "Butunleme": "3"}
TYPE_FILE = {"Vize": "vize", "Final": "final", "Butunleme": "but"}
LET = "ABCDE"


def sig(x):
    return 1 / (1 + math.exp(-x))


class Design:
    """Bir sınavın soruları: zorluk, ayırt edicilik, kitapçık sıraları ve anahtarlar."""

    def __init__(self, r, method, qcount, booklets, options, mc_count=0, difficulty=0.0):
        self.method, self.n, self.booklets, self.opt = method, qcount, booklets, options
        self.mc = qcount if method == "MultipleChoice" else (mc_count if method == "Mixed" else 0)
        self.b = [r.gauss(difficulty - 0.35, 0.9) for _ in range(qcount)]
        self.a = [r.uniform(0.6, 1.9) for _ in range(qcount)]
        if r.random() < 0.25 and self.mc:      # kötü soru: ayırt etmeyen ya da ters
            j = r.randrange(self.mc)
            self.a[j] = r.uniform(-0.4, 0.15)
        self.key = [r.choice(LET[:options]) for _ in range(self.mc)]       # A kitapçığı (asıl sıra)
        self.pop = [[r.random() ** 1.5 for _ in range(options)] for _ in range(self.mc)]   # çeldirici çekiciliği
        letters = "ABCD"[:booklets]
        self.order, self.perm = {}, {}
        for bk in letters:
            if bk == "A":
                self.order[bk] = list(range(self.mc))
                self.perm[bk] = [list(range(options)) for _ in range(self.mc)]
            else:
                o = list(range(self.mc)); r.shuffle(o)
                self.order[bk] = o
                ps = []
                for _ in range(self.mc):
                    p = list(range(options)); r.shuffle(p); ps.append(p)
                self.perm[bk] = ps
        # açık uçlu puanlar
        open_n = qcount - self.mc
        if method == "OpenEnded":
            pts = self._split(r, 100, open_n)
            self.points = pts
        elif method == "Mixed":
            mcp = r.choice([50, 60, 60, 70])
            per = round(mcp / self.mc, 2)
            mcpts = [per] * self.mc
            mcpts[-1] = round(mcp - per * (self.mc - 1), 2)
            self.points = mcpts + self._split(r, 100 - mcp, open_n)
        else:
            self.points = None

    @staticmethod
    def _split(r, total, n):
        w = [r.uniform(0.7, 1.5) for _ in range(n)]
        raw = [total * x / sum(w) for x in w]
        pts = [max(5, int(round(x / 5.0)) * 5) for x in raw]
        pts[-1] += total - sum(pts)
        if pts[-1] <= 0:
            pts = [total // n] * n
            pts[-1] += total - sum(pts)
        return pts

    def booklet_key(self, bk):
        """Kitapçıktaki j. sorunun doğru harfi."""
        out = []
        for j in range(self.mc):
            i = self.order[bk][j]
            corr = LET.index(self.key[i])
            out.append(LET[self.perm[bk][i].index(corr)])
        return "".join(out)

    def links(self):
        """İlk kitapçık soru no → diğer kitapçık soru no; şık eşlemeleri ("CADB": kitapçıktaki şıkların A'daki harfleri)."""
        L, O = {}, {}
        for bk, o in self.order.items():
            if bk == "A":
                continue
            L[bk] = {str(i + 1): o.index(i) + 1 for i in range(self.mc)}
            O[bk] = {str(o.index(i) + 1): "".join(LET[self.perm[bk][i][p]] for p in range(self.opt)) for i in range(self.mc)}
        return L, O

    def answer(self, r, theta, bk):
        """Öğrencinin kitapçıktaki cevap dizisi."""
        s = []
        for j in range(self.mc):
            i = self.order[bk][j]
            p = sig(self.a[i] * (theta - self.b[i]))
            if r.random() < 0.07 * (1 - p) + 0.004:
                s.append(" ")
                continue
            if r.random() < 0.0025:
                s.append("*")
                continue
            if r.random() < p:
                choice = LET.index(self.key[i])
            else:
                w = [self.pop[i][k] if LET[k] != self.key[i] else 0 for k in range(self.opt)]
                choice = r.choices(range(self.opt), weights=w)[0]
            s.append(LET[self.perm[bk][i].index(choice)])
        return "".join(s)

    def open_scores(self, r, theta):
        out = []
        for j in range(self.mc, self.n):
            p = sig(self.a[j] * (theta - self.b[j]) + r.gauss(0, 0.35))
            mx = self.points[j]
            out.append(max(0.0, min(mx, round(mx * p * 2) / 2)))
        return out


def optical_text(design, students, etype, r, typos):
    tc = TYPE_CODE[etype]
    lines = []
    letters = list(design.order)
    for bk in letters:
        lines.append("XXXXXXXXX" + tc + "CEVAPANAHTARI".ljust(30) + bk + design.booklet_key(bk))
    for s in students:
        bk = r.choice(letters)
        s["_bk"] = bk
        no = typos.get(s["no"], s["no"])
        nm = s["name"].translate(ASCII)[:30]
        lines.append(no.ljust(9)[:9] + tc + nm.ljust(30) + bk + design.answer(r, s["_t"], bk))
    return ("\n".join(lines) + "\n").encode("utf-8")
