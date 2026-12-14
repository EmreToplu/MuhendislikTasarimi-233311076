"""Kılavuz ekranları için örnek sınav girdileri: İstatistik ve Olasılık vizesi (A ve B kitapçığı, 20 soru),
optik okuyucu çıktısı, sınıf listesi ve iki kitapçığın Word dosyası."""
import math, random, sys
sys.path.insert(0, "/home/claude/uretim")
from sinav import class_list, xlsx, ASCII
from docx import Document
from docx.shared import Pt

OUT = "/home/claude/kilavuz/girdi/"
r = random.Random(2026851)

Q = [
    ("Bir zarın atılmasında üst yüze çift sayı gelme olasılığı kaçtır?", ["1/6", "1/3", "1/2", "2/3", "5/6"], 2),
    ("2, 4, 4, 5, 7, 8 veri kümesinin ortancası kaçtır?", ["4", "4,5", "5", "5,5", "6"], 1),
    ("3, 3, 5, 6, 3, 8 veri kümesinin tepe değeri (mod) kaçtır?", ["3", "5", "6", "8", "Tepe değeri yoktur"], 0),
    ("Varyansı 16 olan bir değişkenin standart sapması kaçtır?", ["2", "4", "8", "16", "256"], 1),
    ("Bağımsız A ve B olayları için P(A)=0,4 ve P(B)=0,5 ise P(A ∩ B) kaçtır?", ["0,1", "0,2", "0,45", "0,9", "0,7"], 1),
    ("Hilesiz bir para 3 kez atılıyor. En az bir yazı gelme olasılığı kaçtır?", ["1/8", "3/8", "1/2", "5/8", "7/8"], 4),
    ("Normal dağılımda ortalamanın bir standart sapma çevresinde verinin yaklaşık yüzde kaçı bulunur?", ["%50", "%68", "%90", "%95", "%99,7"], 1),
    ("5 kişiden 2 kişilik bir komisyon kaç farklı biçimde seçilir?", ["5", "10", "20", "25", "60"], 1),
    ("Binom dağılımında n=10 ve p=0,3 ise beklenen değer kaçtır?", ["0,3", "2,1", "3", "7", "10"], 2),
    ("Korelasyon katsayısı r için aşağıdakilerden hangisi her zaman doğrudur?", ["0 ≤ r ≤ 1", "-1 ≤ r ≤ 1", "r > 0", "r ≥ 1", "-2 ≤ r ≤ 2"], 1),
    ("Poisson dağılımında ortalama 4 ise varyans kaçtır?", ["1", "2", "4", "8", "16"], 2),
    ("Bir kutuda 3 kırmızı ve 7 mavi top vardır. Rastgele çekilen bir topun kırmızı olma olasılığı kaçtır?", ["0,3", "0,7", "0,43", "0,1", "0,5"], 0),
    ("Örneklem büyüklüğü artırıldığında ortalamanın standart hatası nasıl değişir?", ["Artar", "Değişmez", "Azalır", "Önce artar sonra azalır", "Sıfır olur"], 2),
    ("P(A)=0,6 ise A olayının tümleyeninin olasılığı kaçtır?", ["0,2", "0,4", "0,6", "1,6", "0,36"], 1),
    ("Sürekli bir rastlantı değişkeninin tek bir noktadaki olasılığı kaçtır?", ["0", "0,5", "1", "Yoğunluk değeri kadar", "Belirlenemez"], 0),
    ("4 farklı kitap bir rafa kaç farklı biçimde dizilir?", ["4", "8", "12", "16", "24"], 4),
    ("Hipotez testinde I. tip hata nedir?", ["Yanlış H0'ı kabul etmek", "Doğru H0'ı reddetmek", "Örneklemi küçük seçmek", "Güven düzeyini düşürmek", "H1'i kabul etmek"], 1),
    ("Standart normal dağılımda Z=0 için birikimli olasılık kaçtır?", ["0", "0,25", "0,5", "0,84", "1"], 2),
    ("Bir veri kümesindeki her değere 5 eklenirse varyans nasıl değişir?", ["5 artar", "25 artar", "Değişmez", "5 katına çıkar", "Yarıya iner"], 2),
    ("İki zar birlikte atıldığında toplamın 7 olma olasılığı kaçtır?", ["1/36", "1/12", "1/9", "1/6", "7/36"], 3),
]
N = len(Q)
LET = "ABCDE"
# B kitapçığı: soru sırası karışık, şıklar aynı sırada
perm = list(range(N)); r.shuffle(perm)
book = {"A": list(range(N)), "B": perm}
key = {bk: "".join(LET[Q[i][2]] for i in order) for bk, order in book.items()}
diff = [r.uniform(-1.2, 1.4) for _ in range(N)]

students = class_list(2, 2026, 3, False, 851)
present = [s for s in students if r.random() > 0.06]
typo = present[5]["no"]
lines = []
for bk in "AB":
    lines.append("XXXXXXXXX1" + "CEVAPANAHTARI".ljust(30) + bk + key[bk])
for s in present:
    bk = r.choice("AB")
    ans = ""
    for qi in book[bk]:
        p = 1 / (1 + math.exp(-(1.3 * (s["theta"] - diff[qi]) + 0.6)))
        if r.random() < p:
            ans += LET[Q[qi][2]]
        elif r.random() < 0.08:
            ans += " "
        else:
            ans += r.choice([c for c in LET if c != LET[Q[qi][2]]])
    no = s["no"] if s["no"] != typo else s["no"][:-4] + "9" + s["no"][-3:]
    lines.append(no.ljust(9)[:9] + "1" + s["name"].translate(ASCII)[:30].ljust(30) + bk + ans)
open(OUT + "istatistik_vize_optik.txt", "w", encoding="utf-8").write("\n".join(lines) + "\n")
open(OUT + "istatistik_sinif_listesi.xlsx", "wb").write(xlsx([(s["no"], s["name"]) for s in students]))

for bk, order in book.items():
    d = Document()
    st = d.styles["Normal"]; st.font.name = "Calibri"; st.font.size = Pt(11)
    d.add_paragraph("SELÇUK ÜNİVERSİTESİ TEKNOLOJİ FAKÜLTESİ").runs[0].bold = True
    d.add_paragraph("İSTATİSTİK VE OLASILIK ARA SINAVI   %s KİTAPÇIĞI" % bk).runs[0].bold = True
    d.add_paragraph("Süre 60 dakikadır. Her soru 5 puandır.")
    for n, qi in enumerate(order, 1):
        q, opts, _ = Q[qi]
        d.add_paragraph("%d) %s" % (n, q))
        for j, o in enumerate(opts):
            d.add_paragraph("%s) %s" % (LET[j], o))
    d.save(OUT + "istatistik_vize_%s.docx" % bk)
print(len(students), len(present), "hatali no:", typo, key)
