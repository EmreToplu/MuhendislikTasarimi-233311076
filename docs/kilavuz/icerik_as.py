from icerik_ortak import *
from icerik_oe import adim1_5, rapor_bolumu, hata_bolumu_oe
ALT = "Derslere asistan olarak atanan araştırma görevlileri için: sınav sonuçlarının girilmesi ve raporların hazırlanması"


def build():
    d = [
        H1("Bu kılavuz hakkında"),
        P("Bu kılavuz Sınav Değerlendirme Sistemi'ni asistan rolüyle kullananlar içindir. Asistan, bölüm başkanının ya da dersin sorumlu öğretim elemanının atadığı derslerde "
          "sınav sonuçlarını girer ve raporu hazırlar. Raporu bölüm başkanlığına sorumlu öğretim elemanı gönderir."),
        P("Ekran görüntüleri sistemin örnek verisinden alınmıştır. Kırmızı çerçeve adımda tıklanacak öğeyi gösterir. Arayüzdeki düğme ve alan adları metinde kalın yazılmıştır."),
        H2("Terimler"),
        TBL(["Terim", "Anlamı"], [
            ["Sorumlu öğretim elemanı", "Dersin asıl hocası. Raporu gönderir, ders bilgilerini düzenler, asistan atar."],
            ["Sınav girişi", "Bir sınavın sonuçlarının beş adımda sisteme işlenmesi."],
            ["Kitapçık", "Aynı sınavın soru sırası farklı türleri (A, B, C, D)."],
            ["Optik dosyası", "Optik okuyucunun ürettiği, her satırı bir öğrencinin cevapları olan metin dosyası."],
            ["Öğrenme çıktısı (ÖÇ, D.Ö.Ç.)", "Dersin Bologna kataloğunda tanımlı kazanımı."],
            ["Taslak / Gönderildi / Revizyon istendi", "Raporun durumu."],
        ], [5, 11]),
        H2("Asistanın yapabildikleri ve yapamadıkları"),
        TBL(["İş", "Asistan"], [
            ["Atandığı derste yeni sınav girişi başlatmak, beş adımı yapmak, sınavı düzenlemek", "Yapabilir"],
            ["Sınava bileşen (proje, ödev, uygulama, kısa sınav) eklemek", "Yapabilir"],
            ["Sınav raporunu görmek, genel değerlendirme yazmak, raporları indirmek", "Yapabilir"],
            ["Öğrenim çıktılarını ve sürekli iyileştirme kayıtlarını görmek", "Yapabilir"],
            ["Raporu ya da dönem değerlendirmesi raporunu bölüm başkanlığına göndermek", "Yapamaz (sorumlu gönderir)"],
            ["Ders bilgilerini değiştirmek, dersi silmek, asistan atamak", "Yapamaz"],
            ["Dönem notlarını kesinleştirmek", "Yapamaz"],
            ["İşlem kayıtları sayfasını açmak", "Yapamaz (menüde yoktur)"],
        ], [11, 5]),
    ]
    d += giris_bolumu("Asistan", "Ders Panosu")
    d += [
        H1("Ders Panosu"),
        P("Girişten sonra atandığınız dersler kart olarak listelenir. Her kartta \"Asistan olarak atandınız\" etiketi ve dersin sorumlu öğretim elemanının adı yazar. "
          "Sağ üstten akademik yılı, **Dönem** sekmelerinden dönemi seçin."),
        IMG("as_pano", "Asistanın Ders Panosu"),
        H1("Ders sayfası"),
        P("Ders kartına tıklayınca açılır. Sayfanın üstündeki sarı kutuda \"Bu derse asistan olarak atandınız: sınav ve rapor işlemlerini yapabilirsiniz.\" yazar. "
          "Asistan sayfasında yalnızca **Öğrenim çıktıları** ve **Sürekli iyileştirme** düğmeleri bulunur; **Ders bilgileri** ve **Asistanlar** düğmeleri görünmez."),
        IMG("as_ders", "Asistanın gördüğü ders sayfası"),
        TBL(["Düğme", "Görevi"], [
            ["+ Yeni sınav girişi", "Sınav henüz girilmemişse yeni giriş başlatır."],
            ["Sınavı düzenle", "Girilmiş sınavın adımlarını yeniden açar."],
            ["Analiz", "Sınav raporunu açar."],
            ["+ Bileşen ekle", "Sınava proje, ödev, uygulama ya da kısa sınav notu ekler."],
            ["Girişi sıfırla", "Yarım kalan girişi siler."],
        ], [4, 12]),
    ]
    d += adim1_5(asistan=True)
    d += rapor_bolumu(asistan=True)
    d += [IMG("as_rapor", "Asistanın gördüğü rapor: gönderme düğmesi yoktur", crop=UST)]
    d += hata_bolumu_oe()
    return d
