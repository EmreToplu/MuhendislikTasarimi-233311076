from icerik_ortak import *
ALT = "Bölüm başkanları için: derslerin açılması ve atanması, hesap yönetimi, rapor inceleme, şifre talepleri, Bologna ders kataloğu"


def build():
    d = [
        H1("Bu kılavuz hakkında"),
        P("Bu kılavuz Sınav Değerlendirme Sistemi'ni bölüm başkanı rolüyle kullananlar içindir. Bölüm başkanı kendi bölümünün derslerini döneme açar, derslere öğretim elemanı ve asistan atar, "
          "bölümündeki öğretim elemanı ve asistan hesaplarını yönetir, gönderilen raporları inceler ve gerekiyorsa revizyon ister."),
        P("Bölüm başkanı ders de veriyorsa üst menüdeki **Ders Panosu** bağlantısından kendi derslerine geçer. Sınav girişi ve rapor gönderme işleri Öğretim Elemanı Kullanım Kılavuzu'nda anlatılmıştır."),
        P("Ekran görüntüleri sistemin örnek verisinden alınmıştır; çoğu Bilgisayar Mühendisliği bölümünden, rapor ekranlarının bir kısmı daha çok veri bulunan Elektrik Elektronik Mühendisliği bölümündendir. "
          "Kırmızı çerçeve adımda tıklanacak öğeyi gösterir."),
        H2("Terimler"),
        TBL(["Terim", "Anlamı"], [
            ["Katalog dersi", "Bölümün Bologna'daki ders listesinde yer alan ders. Döneme açılınca dönem dersi olur."],
            ["Dönem dersi", "Belirli bir akademik yıl ve dönemde açılmış ders; öğretim elemanı atanır, sınavları girilir."],
            ["Aktif / Pasif ders", "Dersleri Güncelle sayfasındaki durum. Pasif katalog dersi döneme açılamaz ve Dersler sayfasında görünmez."],
            ["Sorumlu / Asistan", "Dersi veren öğretim elemanı ve ona yardım eden asistan."],
            ["Gelen rapor", "Öğretim elemanının gönderdiği sınav raporu ya da dönem değerlendirmesi raporu. Taslak raporlar başkana görünmez."],
            ["Revizyon", "Gönderilen raporun düzeltilmesi için başkan ya da dekanlığın yazdığı not."],
            ["PÇ", "Program çıktısı; ders çıktılarıyla ilişkisi Bologna'dan gelir."],
        ], [4.5, 11.5]),
        H2("Rolün yapabildikleri"),
        B("Bölüm kataloğundaki dersleri döneme açmak, yeni ders eklemek, derslere öğretim elemanı ve asistan atamak.",
          "Fakültedeki başka bölümlerin öğretim elemanlarını da kendi bölümünün derslerine atamak.",
          "Bölümündeki öğretim elemanı ve asistan hesaplarını açmak, düzenlemek, silmek; geçici şifre vermek.",
          "Öğretim elemanı ve asistanların şifre sıfırlama taleplerini onaylamak ya da reddetmek.",
          "Gönderilen sınav ve dönem raporlarını görmek, revizyon istemek; bölüm raporu, MÜDEK kanıt dosyası, tutarlılık ve müfredat önerilerini incelemek.",
          "Bologna ders kataloğunu güncellemek, katalog derslerini aktif ya da pasif yapmak, ders bilgilerini ve çıktılarını düzenlemek.",
          "Bölümünün işlem kayıtlarını görmek."),
        P("Bölüm başkanı başka bir öğretim elemanının ders sayfasını açamaz; o derslerin yalnızca gönderilmiş raporlarını görür. Dönemleri açıp kapatmak dekanlığın işidir."),
    ]
    d += giris_bolumu("Bölüm Başkanı", "Bölüm Yönetimi")
    d += [
        H1("Bölüm Yönetimi sayfası"),
        P("Girişten sonra **Bölüm Yönetimi** açılır. Sol menüde iki grup vardır. **Bölüm** grubunda **Dersler**, **Öğretim Elemanları** ve **Raporlar**; **Diğer** grubunda **İşlem kayıtları**, "
          "**Şifre talepleri** ve **Dersleri Güncelle** bulunur. Sol üstteki üç çizgili düğme menüyü açıp kapatır."),
        IMG("bb_dersler", "Bölüm Yönetimi, Dersler sayfası"),

        H1("Dersleri döneme açma ve atama"),
        P("**Dersler** sayfasında üstteki listeden akademik yıl ve dönem seçilir (ör. 2026-2027 Güz). Üstteki kartlar açılmış ders sayısını, tamamlanan sınav sayısını ve öğretim elemanı atanmamış ders sayısını gösterir. "
          "Dersler müfredattaki dönemine göre (1. dönem, 3. dönem ...) ayrı tablolarda listelenir. \"Tümü\" seçilirse her akademik yıl ayrı blok olarak gösterilir."),
        TBL(["Sütun / düğme", "Anlamı"], [
            ["Ders", "Dersin adı ve kodu. \"Sistemde açılmadı\" etiketi, dersin katalogda olduğu ama bu dönem için henüz açılmadığı anlamına gelir."],
            ["Öğretim elemanları", "Sorumlu öğretim elemanları; asistanlar mavi ve \"(Asistan)\" ekiyle yazar."],
            ["Sınav durumu", "Vize, Final, Bütünleme etiketleri; girilen ve gönderilen sınavlar renkli görünür."],
            ["Öğretim elemanı ata", "Açılmış derse sorumlu ve asistan atar ya da değiştirir."],
            ["Aç ve ata", "Açılmamış katalog dersini bu dönem için açar ve atama penceresini getirir."],
            ["Kapalı dersler", "Açılmamış katalog derslerini ve kapalı dönemlerin derslerini de listeye katar."],
            ["+ Yeni ders", "Katalogda olmayan bir dersi bu dönem için ekler."],
        ], [4, 12]),
        H2("Derse öğretim elemanı atama"),
        S("Dersin satırında **Öğretim elemanı ata** (açılmamış derste **Aç ve ata**) düğmesine tıklayın.",
          "Açılan pencerede **Sorumlu öğretim elemanları** listesinden dersi verecek kişiyi işaretleyin. Ad ya da e-posta ile aramak için üstteki kutuyu kullanın.",
          "Başka bir bölümün öğretim elemanını atamak için **Fakültedeki tüm öğretim elemanları** kutusunu işaretleyin. Liste fakültenin bütün öğretim elemanlarını bölüm adlarıyla gösterir.",
          "Gerekiyorsa **Asistanlar** listesinden asistanı işaretleyin.",
          "**Kaydet** düğmesine tıklayın. Satırda atanan kişiler görünür."),
        IMG("bb_dersler_ata_isaret", "Öğretim elemanı ata düğmesi"),
        IMG("bb_ata_modal_fakulte", "Atama penceresi; fakültedeki tüm öğretim elemanları seçili", crop=MODAL),
        NOT("Bir derse en az bir sorumlu öğretim elemanı atanmalıdır. Asistan hesabı sorumlu olamaz; aynı kişi hem sorumlu hem asistan olamaz. "
            "Atanan öğretim elemanı dersi kendi Ders Panosu'nda görür."),
        H2("Katalogda olmayan ders ekleme"),
        S("**+ Yeni ders** düğmesine tıklayın.",
          "**Ders kodu**, **Ders adı**, **Yarıyıl** ve isterseniz **AKTS** alanlarını doldurun.",
          "İsterseniz **Sorumlu öğretim elemanı** ve **Asistan** seçin; seçmezseniz ders \"Öğretim elemanı atanmamış\" görünür ve sonra atanabilir.",
          "**Dersi ekle** düğmesine tıklayın."),
        IMG("bb_yeni_ders", "Yeni ders penceresi", crop=MODAL),

        H1("Öğretim elemanı ve asistan hesapları"),
        P("**Öğretim Elemanları** sayfası bölümdeki hesapları listeler: ad soyad, e-posta, personel numarası, bölüm, ders sayısı ve yetki. Arama kutusu listeyi süzer."),
        IMG("bb_hesaplar", "Öğretim Elemanları sayfası"),
        H2("Yeni hesap açma"),
        S("**+ Yeni kullanıcı ekle** düğmesine tıklayın.",
          "**Unvan**, **Ad Soyad**, **E-posta** ve **Personel numarası** alanlarını doldurun. Yıldızlı alanlar zorunludur.",
          "**Hesap türü** listesinden **Öğretim Elemanı** ya da **Asistan** seçin.",
          "İsterseniz **Sorumlu olduğu dersler** listesinden dersleri işaretleyin.",
          "**Kaydet** düğmesine tıklayın. **Geçici şifre** penceresi açılır.",
          "Şifreyi **Kopyala** ile alın ve kişiye yüz yüze ya da kurumsal kanaldan iletin. **Kapat** ile pencereyi kapatın."),
        IMG("bb_yeni_kullanici_bos", "Yeni kullanıcı ekle penceresi", crop=MODAL),
        IMG("bb_gecici_sifre", "Geçici şifre penceresi", crop=(400, 240, 966, 620)),
        DIKKAT("Geçici şifre ekranda bir kez gösterilir; e-postayla düz metin olarak göndermeyin. Kişi şifresini değiştirene kadar listede adının altında **Şifre bekliyor** etiketi görünür; "
               "etikete tıklayarak şifreyi yeniden görebilir ya da **Yeni geçici şifre üret** ile yenisini verebilirsiniz."),
        IMG("bb_hesap_sifre_bekliyor", "Şifre bekliyor etiketi"),
        H2("Hesabı düzenleme ve silme"),
        P("Satırdaki **Düzenle** düğmesi aynı pencereyi açar; unvan, ad, e-posta, personel numarası ve sorumlu olduğu dersler değiştirilir. **Sil** düğmesi onay ister. "
          "Kullanıcının sınav verisi bulunan dersleri varsa hesap silinmez, pasifleştirilir; kayıtlar korunur."),
        IMG("bb_hesap_sil_onay", "Kullanıcıyı silme onayı", crop=(270, 380, 1096, 860)),
        NOT("Bölüm başkanı yalnızca Öğretim Elemanı ya da Asistan hesabı açabilir. Bölüm başkanı ve dekan hesaplarını sistem yöneticisi açar; bölüm başkanını dekanlık atar."),

        H1("Şifre talepleri"),
        P("Öğretim elemanı ya da asistan giriş ekranında **Şifremi unuttum?** ile talep gönderdiğinde talep bu sayfanın **Bekleyen** sekmesine düşer."),
        S("Sol menüden **Şifre talepleri** sayfasını açın.",
          "**Bekleyen** sekmesinde talebi kontrol edin: kişi, e-posta, personel numarası ve talep tarihi.",
          "Talep kişiye aitse **Onayla** düğmesine tıklayın. **Geçici şifre** penceresi açılır; şifreyi kişiye güvenli bir yolla iletin.",
          "Şüpheli bir talepte **Reddet** düğmesine tıklayın. Sonuçlanan talepler **Onaylanan** ve **Reddedilen** sekmelerinde görünür."),
        IMG("bb_sifre_bekleyen", "Bekleyen şifre talebi ve Onayla düğmesi"),
        NOT("Onaylanınca kişinin açık oturumları kapanır ve ilk girişte yeni şifre belirlemesi istenir. Dekanlık ve bölüm başkanı hesaplarının talepleri sistem yöneticisi tarafından onaylanır."),

        H1("Gelen raporları inceleme"),
        P("**Raporlar** sayfasının **Gelen raporlar** sekmesi, öğretim elemanlarının gönderdiği sınav raporlarını ve dönem değerlendirmesi raporlarını listeler. Taslak raporlar burada görünmez. "
          "Üstteki listelerle akademik yıl ve dönem, **Hepsi**, **Sınav raporları** ve **Dönem değerlendirmeleri** düğmeleriyle rapor türü süzülür. Sağda gönderilmeyi bekleyen rapor sayısı yazar."),
        P("Her dönem bir satırdır. Satırda sınav raporu ve dönem değerlendirmesi sayısı ile revizyonda bekleyen rapor sayısı görünür. Satıra tıklayınca o dönemin raporları açılır; "
          "**Bütün dönemleri aç** hepsini birden açar."),
        IMG("bb2_gelen", "Gelen raporlar"),
        TBL(["Sütun / düğme", "Anlamı"], [
            ["Durum", "Gönderildi (tarih), Revizyon istendi (not özetiyle) ya da yeniden gönderildi."],
            ["Gönderen", "Raporu gönderen sorumlu öğretim elemanı."],
            ["Aç", "Raporu açar. Rapor sayfasının içeriği öğretim elemanının gördüğüyle aynıdır; kimlikli öğrenci raporu başkana kapalıdır."],
            ["Revizyon iste", "Rapora düzeltme notu yazar."],
        ], [4, 12]),
        H2("Revizyon isteme"),
        S("Raporun satırında **Revizyon iste** düğmesine tıklayın.",
          "Açılan pencereye neyin düzeltilmesi gerektiğini açıkça yazın (en çok 1000 karakter).",
          "**Revizyon iste** düğmesine tıklayın. \"Revizyon isteği öğretim elemanına iletildi.\" bildirimi çıkar; satırın durumu **Revizyon istendi** olur."),
        IMG("bb_revizyon_modal", "Revizyon iste penceresi", crop=MODAL),
        P("Öğretim elemanı düzeltip yeniden gönderdiğinde rapor tekrar **Gönderildi** olur. Kendi verdiğiniz dersin raporuna revizyon isteyemezsiniz; bunu dekanlık yapar."),

        H1("Bölüm raporları"),
        H2("Ders ve dönem karşılaştırması"),
        P("Bu sekmede seçilen akademik yılın dersleri, Dersler sayfasındaki gibi müfredat dönemi tablolarıyla listelenir. Sınav etiketleri raporun gönderilip gönderilmediğini gösterir. "
          "Sekmenin altındaki **Bölüm raporu** kısmında bölümün özet kartları (ders, ortalama, geçme oranı, öğrenme çıktılarına ulaşma, iyileştirme önlemi) ve dönem satırları bulunur. "
          "Dönem satırına tıklanınca o dönemin ders tablosu ve dönem toplamı açılır."),
        IMG("bb2_bolum_raporu", "Bölüm raporu ve dönem satırı"),
        S("Bölüm raporu kısmındaki listeden dönemi seçin (ya da **Tüm dönemler**).",
          "**Bölüm raporunu indir** düğmesine tıklayın.",
          "**PDF**, **Word** ya da **Excel** seçeneğine tıklayın. Dosya indirilir."),
        H2("Diğer rapor sekmeleri"),
        TBL(["Sekme", "İçerik"], [
            ["MÜDEK kanıt dosyası", "Bölümün program çıktısı (PÇ) başarısı ve derslerin öğrenme çıktısı başarısı. **Kanıt dosyasını indir** ile dosya alınır. PÇ'ler aktarılmamışsa sarı uyarı çıkar; Dersleri Güncelle'den Bologna aktarımını yeniden çalıştırın."],
            ["Tutarlılık", "Aynı dönemde birden çok şubesi olan derslerde ortalama ya da geçme oranı farkı; önceki dönemlere göre değişim (son iki dönem arasında 15 puanı aşan fark işaretlenir)."],
            ["Müfredat önerileri", "Aynı derste art arda iki dönem başarısı %50'nin altında kalan öğrenme çıktıları ve öneri."],
            ["Uyarılar", "Gönderilen raporlardaki kritik ve diğer uyarılar (eşiğin altında kalan çıktılar, yüksek başarısızlık oranı, sorunlu maddeler). **Aç** raporu açar."],
        ], [4, 12]),
        IMG("bb2_mudek", "MÜDEK kanıt dosyası sekmesi"),
        IMG("bb2_uyarilar", "Uyarılar sekmesi"),

        H1("Bologna ders kataloğu"),
        P("**Dersleri Güncelle** sayfası bölümün Bologna'dan aktarılan ders kataloğunu gösterir: ders ve öğrenim çıktısı sayısı, son aktarım tarihi ve kaynak adresi. "
          "Dersler müfredat dönemine göre tablolarda listelenir; her satırda kod, ad, AKTS, tür, koordinatör, çıktı sayısı ve durum yazar."),
        IMG("bb_guncelle_sonuc", "Dersleri Güncelle sayfası"),
        H2("Kataloğu Bologna'dan güncelleme"),
        S("Gerekiyorsa **Kaynak adresi** kutusuna bölümün Bologna \"Dersler\" sayfasının adresini yazın.",
          "Sağ üstteki **Dersleri Güncelle** düğmesine tıklayın. Dersler arka planda çekilir; bu sırada sayfadan ayrılabilirsiniz.",
          "Aktarım bitince sonuç kutuda yazar. Elle düzenlediğiniz dersler (\"Düzenlendi\" etiketli) korunur.",
          "Sistemde olup Bologna'da bulunamayan aktif dersler varsa \"N ders Bologna'da bulunamadı\" penceresi açılır. **Pasife al** ile bu dersleri pasif yapın ya da **Aktif kalsın** ile olduğu gibi bırakın. "
          "Karar vermezseniz sayfada uyarı kalır; uyarıdaki **Karar ver** düğmesiyle sonra seçebilirsiniz."),
        IMG("bb_guncelle_isaret", "Dersleri Güncelle düğmesi", crop=UST),
        NOT("Bologna'da bulunamayan ders silinmez. Adres yanlışsa ya da site okunamazsa \"Dersler güncellenemedi.\" ile başlayan kırmızı bir mesaj çıkar ve katalogdaki dersler değişmez."),
        H2("Dersi aktif ya da pasif yapma"),
        P("Satırdaki **Durum** düğmesi **Aktif** ve **Pasif** arasında geçiş yapar. Pasif ders Dersler sayfasında görünmez (Kapalı dersler süzgecinde de) ve yeni dönemlerde açılamaz. "
          "Daha önce açılmış ve sınavı girilmiş dönem kaydı silinmez; Dersler sayfasında \"Pasif ders\" etiketiyle kalır."),
        IMG("bb_guncelle_durum_isaret", "Durum düğmesi", crop=UST),
        H2("Ders bilgilerini ve öğrenim çıktılarını düzenleme"),
        S("Dersin satırında **Düzenle** düğmesine tıklayın.",
          "Ders kodu, ad, dönem, AKTS, tür ve koordinatör alanlarını gerektiği gibi değiştirin.",
          "**Ders öğrenim çıktıları** kısmında çıktıların kodunu ve açıklamasını düzenleyin; **+ Çıktı ekle** ile çıktı ekleyin, oklarla sırasını değiştirin, **Sil** ile kaldırın.",
          "**Kaydet** düğmesine tıklayın. Ders \"Düzenlendi\" olarak işaretlenir ve Bologna'dan yeniden getirirken korunur."),
        IMG("bb_katalog_duzenle", "Katalog dersini düzenleme", crop=MODAL),

        H1("İşlem kayıtları"),
        P("**İşlem kayıtları** sayfası bölümde yapılan işlemleri listeler: kim, ne zaman, hangi derste ne yaptı. Tarih, kullanıcı, işlem ve ders süzgeçleri vardır. "
          "**Göster** ile eski ve yeni değerler açılır, **İndir** listeyi dosya olarak verir."),
        IMG("bb_kayitlar", "Bölümün işlem kayıtları"),
    ]
    rows = hata_tablosu_giris() + [
        ["Bu e-posta adresiyle kayıtlı bir kullanıcı zaten var.", "Aynı e-postayla hesap var.", "E-postayı kontrol edin; kişinin hesabı varsa yenisini açmayın."],
        ["Ad soyad zorunludur. / Personel numarası zorunludur. / Geçerli bir e-posta adresi girin.", "Zorunlu alan boş ya da e-posta biçimi yanlış.", "Alanı doldurun."],
        ["Bölüm başkanı yalnızca Öğretim Elemanı ya da Asistan hesabı açabilir.", "Başka rol seçilmeye çalışıldı.", "Dekan ya da başkan hesabını sistem yöneticisi açar."],
        ["Kendi hesabınızı silemezsiniz.", "Kendi satırınızda Sil'e basıldı.", "Gerekiyorsa sistem yöneticisine başvurun."],
        ["Bu kullanıcı için gösterilecek geçici şifre yok (şifre değiştirilmiş ya da hesap bu özellikten önce açılmış).", "Kişi şifresini değiştirmiş.", "Gerekirse Yeni geçici şifre üret."],
        ["Derse en az bir sorumlu öğretim elemanı atanmalıdır.", "Atama penceresinde sorumlu seçilmedi.", "En az bir öğretim elemanı işaretleyin."],
        ["Yalnızca fakültenizdeki aktif öğretim elemanları sorumlu olarak atanabilir.", "Fakülte dışından ya da pasif kişi seçildi.", "Fakültedeki aktif bir öğretim elemanı seçin."],
        ["Aynı kişi hem sorumlu hem asistan olarak atanamaz.", "Kişi iki listede de işaretli.", "Birinden kaldırın."],
        ["... asistandır; dersin sorumlusu olamaz, yalnızca asistan olarak atanabilir.", "Asistan hesabı sorumlu yapılmak istendi.", "Asistanlar listesinden atayın."],
        ["... dersi pasif. Açmak için Dersleri Güncelle sayfasından dersi aktif yapın.", "Pasif katalog dersi açılmak istendi.", "Önce dersi aktif yapın."],
        ["... dersi ... döneminde zaten açılmış.", "Ders bu dönem için açık.", "Var olan dersi kullanın."],
        ["... bölümü pasif olduğu için yeni ders açılamaz.", "Bölüm pasif.", "Dekanlıktan bölümü aktif yapmasını isteyin."],
        ["Ders kodu zorunludur (en fazla 20 karakter). / Ders adı zorunludur (en fazla 200 karakter). / Yarıyıl 1 ile 12 arasında olmalıdır. / AKTS 0 ile 60 arasında olmalıdır.", "Yeni ders ya da katalog düzenlemede geçersiz değer.", "Değeri düzeltin."],
        ["Bu bölüm için kayıtlı bir Bologna adresi yok. Önce kaynak adresini girin.", "Kaynak adresi boş.", "Bologna Dersler sayfasının adresini yazın."],
        ["Dersler güncellenemedi. Bologna sitesine bağlanılamadı (...).", "Sunucu Bologna sitesine ulaşamadı ya da adres yanlış.", "Adresi kontrol edin; sorun sürerse sistem yöneticisine bildirin. Katalog değişmez."],
        ["Bu bölümün dersleri şu anda çekiliyor; adresi aktarım bitince değiştirebilirsiniz.", "Aktarım sürüyor.", "Aktarımın bitmesini bekleyin."],
        ["Bu talep zaten sonuçlandırılmış.", "Talep başka biri tarafından onaylanmış ya da reddedilmiş.", "Sayfayı yenileyin."],
        ["Revizyonu yalnızca dersin bölüm başkanı ya da dekanlık isteyebilir.", "Kendi dersinize ya da başka bölümün dersine revizyon istendi.", "Kendi dersiniz için dekanlıktan isteyin."],
        ["Sunucuda beklenmeyen bir hata oluştu. ...", "Sunucu hatası.", "Ekrandaki 8 haneli hata numarasını sistem yöneticisine bildirin."],
    ]
    d += [H1("Hata mesajları ve çözümleri"),
          P("Mesajlar sistemde göründüğü gibidir. \"...\" yerinde ders, kişi ya da dönem bilgisi yazar."),
          TBL(["Mesaj", "Nedeni", "Ne yapılır"], rows, [6.5, 4.5, 5])]
    return d
