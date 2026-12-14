from icerik_ortak import *
ALT = "Ders sorumlusu öğretim elemanları için: sınav sonuçlarının girilmesi, raporların hazırlanıp gönderilmesi, dönem değerlendirmesi"


def adim1_5(asistan=False):
    """Sınav girişi beş adım (öğretim elemanı ve asistan belgelerinde ortak)."""
    k = "asistanı olduğunuz" if asistan else "sorumlusu olduğunuz"
    return [
        H1("Sınav sonuçlarını girme"),
        P("Bir sınavın sonuçları beş adımda girilir: dosya yükleme, cevap anahtarı, öğrenci eşleştirme, not düzenleme ve öğrenme çıktıları. "
          "Adımlar sırayla açılır; bir adım kaydedilmeden sonraki adıma geçilemez. Tamamlanan adıma ekranın üstündeki adım şeridinden dönülebilir. "
          "Bu bölümdeki örnek, 2026-2027 Güz döneminde İstatistik ve Olasılık dersinin iki kitapçıklı (A, B), 20 soruluk çoktan seçmeli vize sınavıdır."),
        H2("Hazırlamanız gereken dosyalar"),
        TBL(["Dosya", "Biçim", "Zorunlu mu", "Açıklama"], [
            ["Optik dosyası", ".txt ya da .dat", "Çoktan seçmeli ve karma sınavda evet", "Optik okuyucunun ürettiği dosya. Her satır bir öğrenci ya da bir cevap anahtarıdır."],
            ["Sınıf listesi", ".xlsx", "Evet", "1. sütun öğrenci numarası, 2. sütun ad soyad. İlk satır başlık olabilir."],
            ["Soru dosyaları", ".docx ya da .pdf", "Hayır", "Kitapçık başına bir dosya. Dosya adı kitapçık harfiyle bitmeli: vize_A.docx, vize_B.docx. Yapay zekâyla cevap anahtarı çıkarmak ve sorularla öğrenme çıktılarını otomatik eşleştirmek için kullanılır; sistemde saklanmaz."],
        ], [3, 2.5, 3, 8]),
        P("Optik dosyasındaki her satırın alanları, dekanlığın tanımladığı optik form düzenine göre okunur. Varsayılan Selçuk standart formunda yerler şöyledir:"),
        TBL(["Sütun", "Alan", "Not"], [
            ["1-9", "Öğrenci numarası", "Cevap anahtarı satırlarında XXXXXXXXX yazılır."],
            ["10", "Sınav türü", "1 Vize, 2 Final, 3 Bütünleme."],
            ["11-40", "Ad soyad", "Anahtar satırında CEVAPANAHTARI yazılır."],
            ["41", "Kitapçık", "A, B, C ya da D."],
            ["42 ve sonrası", "Cevaplar", "Her soru için bir harf; boş bırakılan soru boşluk olarak gelir."],
        ], [3, 4, 9]),
        NOT("Optik dosyasına cevap anahtarı satırları eklenmişse (öğrenci numarası XXXXXXXXX, ad yerinde CEVAPANAHTARI) sistem anahtarı bu satırlardan doldurur."),

        H2("Yeni sınav girişi başlatma"),
        S("Ders Panosu'nda dersin kartına tıklayın. Ders sayfası açılır.",
          "Girmek istediğiniz sınavın kartında (Vize, Final ya da Bütünleme) **+ Yeni sınav girişi** düğmesine tıklayın.",
          "Açılan pencerede sınavın değerlendirme yöntemini seçin: **Çoktan seçmeli**, **Açık uçlu** ya da **Karma**.",
          "**Başla** düğmesine tıklayın. Sınav girişi sayfası 1. adımla açılır."),
        IMG("oe_ders_yeni_isaret", "Ders sayfası; Vize kartında Yeni sınav girişi düğmesi"),
        IMG("oe_yeni_sinav_modal", "Değerlendirme yönteminin seçilmesi", crop=MODAL),
        TBL(["Yöntem", "Ne zaman seçilir"], [
            ["Çoktan seçmeli", "Bütün sorular optik formla cevaplandı. Puanlar cevap anahtarından otomatik hesaplanır."],
            ["Açık uçlu", "Optik form yok. Her öğrencinin her sorudan aldığı puan elle girilir."],
            ["Karma", "İlk sorular çoktan seçmeli (optikten), kalan sorular açık uçlu (elle puan)."],
        ], [4, 12]),
        DIKKAT("Yöntem sınav oluşturulduktan sonra değiştirilemez. Giriş tamamlanmadıysa ders sayfasındaki sınav kartında **Girişi sıfırla** düğmesiyle girişi silip yeniden başlatabilirsiniz; "
               "yüklenen dosyalar ve yapılan bütün işlemler silinir. Tamamlanmış sınav sıfırlanamaz, yalnızca düzenlenebilir."),
        IMG("oe_girisi_sifirla", "Yarım kalan Final girişinde Girişi sıfırla düğmesi", crop=UST),

        H2("1. adım: Dosya yükleme"),
        S("**Optik dosyası** kutusuna optik okuyucu dosyasını sürükleyip bırakın ya da **göz atın** bağlantısına tıklayıp dosyayı seçin.",
          "**Sınıf listesi** kutusuna .xlsx dosyasını aynı yolla ekleyin.",
          "Soru dosyalarınız varsa **Soru dosyaları** kutusunda **Dosya seç** bağlantısına tıklayıp kitapçık dosyalarını birlikte seçin. Seçilen dosyalar kutunun altında listelenir; ✕ ile çıkarılabilir.",
          "**Yükle ve İlerle** düğmesine tıklayın. Dosyalar okunur ve 2. adım açılır."),
        IMG("oe_adim1_dolu", "Dosyaları seçilmiş 1. adım"),
        NOT("Seçilen dosyanın adının yanında \"yüklenmeyi bekliyor\" yazar; **Yükle ve İlerle**'ye basılınca \"yüklendi\" olur. Soru dosyaları sunucuda saklanmaz; sayfa yenilenirse yeniden seçmeniz gerekir."),
        P("Sistem dosyayı okurken sorun görürse 1. adımda kırmızı kutuda yazar. Optik dosyadaki sınav türü kodu seçtiğiniz sınavla uyuşmazsa sarı bir uyarı çıkar; "
          "dosya doğruysa **İleri** ile devam edebilirsiniz."),
        IMG("hata_tur_uyusmuyor", "Final girişine vize optik dosyası yüklendiğinde çıkan uyarı", crop=(0, 280, 1366, 860)),

        H2("2. adım: Cevap anahtarı"),
        P("Bu adımda toplam puan, soru sayısı, kitapçık sayısı, şık sayısı ve her kitapçığın doğru şıkları girilir. Optik dosyada anahtar satırı varsa alanlar dolu gelir."),
        IMG("oe_adim2", "Cevap anahtarı adımı (boş)", crop=(0, 280, 1366, 1360) if False else None),
        H3("Anahtarı optik dosyadan alma"),
        S("Sağ üstteki **Optikten Seç** düğmesine tıklayın.",
          "Açılan pencerede sistemin bulduğu anahtar satırları açık turuncu ve seçili gelir. Satırdaki cevapları gözle kontrol edin.",
          "Yanlış satır seçilmişse doğru satıra tıklayın; tıklanan satır o satırdaki kitapçığın anahtarı olur.",
          "**Seçilenleri anahtar yap** düğmesine tıklayın. Şıklar forma işlenir ve \"Optikteki 2 cevap anahtarı forma dolduruldu.\" bildirimi çıkar."),
        IMG("oe_adim2_optik_modal", "Cevap anahtarı satırını seçme penceresi", crop=MODAL),
        H3("Anahtarı elle girme"),
        S("**Toplam puan**, **Soru sayısı**, **Kitapçık sayısı** ve **Şık sayısı** alanlarını doldurun.",
          "Kitapçık sekmelerinden birini seçin (örneğin **A Kitapçığı**). Sekmedeki sayı, henüz doğru şıkkı seçilmemiş soru sayısıdır.",
          "Her sorunun satırında doğru şıkka tıklayın. Hızlı yol: **Hızlı giriş** kutusuna şıkları sırayla yazın (ör. ABCDAEBC) ve **Uygula**'ya tıklayın.",
          "Diğer kitapçıklar için aynı işlemi yapın."),
        IMG("oe_adim2_dolu_alt", "Doldurulmuş anahtar ve Hızlı giriş kutusu"),
        TBL(["Öğe", "Görevi"], [
            ["Eşit dağıt / Soru başına puan gir", "Puanlar sorulara eşit dağıtılır ya da her soruya ayrı puan girilir. Ayrı puanların toplamı toplam puana eşit olmalıdır."],
            ["İptal", "Soruyu değerlendirme dışı bırakır; puanı kalan sorulara dağıtılır. İptal edilen soruda birden fazla şık doğru sayılabilir ya da soru herkese doğru kabul edilebilir."],
            ["Cevap anahtarını yapay zekâyla ayrıştır", "1. adımda soru dosyası yüklediyseniz görünür. Dosyada doğru cevaplar işaretliyse (kalın, altı çizili, renkli ya da sonda anahtar) yapay zekâ bunları okuyup forma aktarır. Soruları çözmez. Sonuç onaylanmadan kaydedilmez."],
            ["Başka dosya ekle", "Yapay zekâ ayrıştırması için başka bir kitapçık dosyası seçer."],
        ], [5, 11]),
        S("Bütün kitapçıklar tamamlanınca **Kaydet ve İlerle** düğmesine tıklayın.",
          "\"Cevap anahtarını kaydet\" penceresinde anahtarı son kez kontrol edin ve **Evet, kaydet**'e tıklayın. 3. adım açılır."),
        IMG("oe_adim2_onay", "Cevap anahtarını kaydetme onayı", crop=(270, 380, 1096, 860)),
        NOT("Doğru şıkkı seçilmemiş soru kaldıysa formun altında turuncu kutuda hangi sorular olduğu yazar ve **Kaydet ve İlerle** soluk kalır."),

        H2("3. adım: Veri eşleştirme"),
        P("Sistem sınıf listesindeki her öğrenciyi optik kayıtla öğrenci numarasından eşleştirir. Üstteki kutuda kaç öğrencinin eşleştiği, kaç şüpheli eşleşme olduğu ve kaç öğrencinin eşleşmediği yazar."),
        IMG("oe_adim3", "Veri eşleştirme adımı"),
        TBL(["Bölüm", "Anlamı", "Ne yapılır"], [
            ["Şüpheli eşleşme önerileri", "Optikteki numara listeden farklı okunmuş ama ad ya da numaranın büyük kısmı tutuyor. Neden önerildiği satırda yazar.", "Doğruysa **Onayla** kutusunu işaretleyin. Hepsi doğruysa **Tüm önerileri onayla**. Onaylanmayan öneri uygulanmaz."],
            ["Eşleşmeyen öğrenciler", "Listede olup optikte kaydı bulunamayan öğrenciler.", "Öğrenci sınava girdiyse **Optik kaydı** listesinden doğru kaydı seçin; girmediyse \"Sınava girmedi\" olarak bırakın."],
            ["Sınıf listesinde olmayan optik kayıtları", "Optikte olup listede karşılığı olmayan kayıtlar.", "Bir öğrenciye atanmazsa değerlendirmeye alınmaz. Atamak için yukarıdaki listeden ilgili öğrencinin kaydını seçin."],
        ], [4, 6, 6]),
        S("Şüpheli önerileri kontrol edip doğru olanları onaylayın.",
          "Eşleşmeyen öğrenciler için gerekiyorsa optik kaydı seçin.",
          "**Kaydet ve İlerle** düğmesine tıklayın. 4. adım açılır."),
        IMG("oe_adim3_onayla", "Şüpheli eşleşmenin onaylanması"),
        DIKKAT("Onaylanmamış şüpheli eşleşme varken kaydedilirse sistem \"... numaralı öğrencinin eşleşmesi şüpheli (optik numarası farklı); onaylanmadan kaydedilemez.\" der. "
               "Bir optik kaydı iki öğrenciye atanamaz."),

        H2("4. adım: Not düzenleme"),
        P("Ham puanlar cevap anahtarından hesaplanır. Tabloda her öğrencinin kitapçığı, doğru/yanlış/boş sayısı (D / Y / B), ham puanı, bonusu ve nihai puanı görünür. "
          "Sağ üstte sınıf ortalaması, tablonun altında özet istatistikler (sınava giren, ortalama, medyan, standart sapma, en yüksek, en düşük) yer alır. "
          "Yanlış cevap doğruyu götürmez."),
        IMG("oe_adim4", "Not düzenleme adımı"),
        H3("Bir öğrenciye bonus verme"),
        S("**Bonus puan ekle** düğmesine tıklayın. Bonus sütunu düzenlenebilir olur.",
          "Öğrencinin satırındaki **Bonus** kutusuna puanı yazın. Eksi değer puan düşürür.",
          "Nihai puan hemen güncellenir; değişen satır vurgulanır."),
        IMG("oe_adim4_bireysel_bonus", "Bir öğrenciye 5 puan bonus verildi"),
        H3("Birden çok öğrenciye ya da herkese bonus verme"),
        S("**Bonus puan ekle** düğmesine tıklayın; yanında puan kutusu, **Seçililere ekle** ve **Herkese ekle** düğmeleri belirir.",
          "Puan kutusuna değeri yazın.",
          "Belirli öğrencilere vermek için satırlarına tıklayarak seçin ve **Seçililere ekle**'ye, bütün sınıfa vermek için **Herkese ekle**'ye tıklayın."),
        IMG("oe_adim4_bonus_modal", "Toplu bonus araçları", crop=UST),
        H3("Proje, ödev, uygulama ya da kısa sınav notu ekleme"),
        S("**Proje notu ekle** düğmesine tıklayın.",
          "Üstteki sekmeden bileşen türünü seçin: **Proje**, **Ödev**, **Uygulama** ya da **Kısa Sınav**.",
          "Not dosyasını kutuya bırakın. Sütunlar sırasıyla Öğrenci No, Ad Soyad ve 100 üzerinden not olmalıdır.",
          "**Ad** ve **Etkisi** (puan) alanlarını doldurun.",
          "Ekleme biçimini seçin: **Sınav puanının üzerine ekle** (not, etkisi kadar puana çevrilip eklenir) ya da **Sınav puanına dahil et** (sınav puanının etkisi kadar kısmının yerine geçer).",
          "**Notları ekle** düğmesine tıklayın."),
        IMG("oe_adim4_proje_modal", "Proje notu ekleme alanı"),
        P("Tüm değişikliklerden sonra **Kaydet ve İlerle** düğmesine tıklayın. 5. adım açılır."),
        NOT("Sınav tamamlandıktan sonra bu adımda yapılan her not değişikliği için sistem gerekçe ister. Gerekçe işlem kayıtlarına yazılır."),

        H2("5. adım: Öğrenme çıktıları"),
        P("Bu adımda her sorunun hangi öğrenme çıktısını (ÖÇ, ekranda D.Ö.Ç.) ölçtüğü belirlenir. Bir soruya en fazla üç öncelik verilir:"),
        TBL(["Öncelik", "Anlamı", "Rapordaki ağırlık"], [
            ["1", "Soruyla en çok eşleşen çıktı (soruda bir tane).", "Tek başına 1,0"],
            ["2", "En çok uyuşan ikinci çıktı (bir tane).", "1+2 birlikte: 0,6 / 0,4"],
            ["3", "Diğer uyuşan çıktılar.", "1+3: 0,7 / 0,3; 1+2+3: 0,5 / 0,3 / 0,2"],
        ], [2.5, 8, 5.5]),
        IMG("oe_adim5", "Öğrenme çıktıları adımı"),
        H3("Elle eşleştirme"),
        S("Soldaki soru ızgarasından bir soru seçin (ok tuşlarıyla da geçebilirsiniz).",
          "Sağdaki listede soruyu ölçen çıktının satırında **1**, **2** ya da **3** düğmesine tıklayın. Seçilen çıktının satırı renklenir ve sağdaki yuvarlakta öncelik numarası görünür.",
          "Aynı çıktıya tekrar tıklamak önceliği sırayla değiştirir (1, 2, 3, kaldır).",
          "**Sonraki soru** ile ilerleyin. **Önceki sorudan kopyala** bir önceki sorunun seçimlerini getirir.",
          "Birden çok kitapçık varsa üstteki **Kitapçık** sekmesinden diğer kitapçığa geçin. A kitapçığında yapılan değişiklikler diğer kitapçıktaki karşılık sorulara da uygulanır."),
        IMG("oe_adim5_elle_oncelik", "1. soruya D.Ö.Ç.1 birinci öncelik olarak verildi"),
        P("Izgarada sarı kutu 1. önceliği verilmemiş soruyu gösterir. Çıktı listesinde olmayan bir çıktıyı listenin altındaki **Yeni çıktı** satırına kod ve açıklama yazıp **+ Ekle** ile ekleyebilirsiniz; "
          "çıktılar ders koduna kaydedilir ve sonraki sınavlarda hazır gelir."),
        H3("Sınav ile otomatik eşleştirme"),
        P("Soru dosyalarınız varsa sorular yapay zekâyla öğrenme çıktılarına eşleştirilebilir. Sorular ve kitapçıklar sistemde okunur; yapay zekâya yalnızca benzersiz sorular ve dersin çıktıları gider. "
          "Bir işlem için en fazla 5 yapay zekâ isteği kullanılır."),
        S("**Sınav ile Otomatik Eşleştir** düğmesine tıklayın. Pencerede 1. adımda yüklenen soru dosyaları listelenir; başka dosya kullanmak isterseniz kutuya bırakın.",
          "**Soruları Oku** düğmesine tıklayın. Kitapçıklar okunur ve aynı soruların kitapçıklar arasında eşleşmesi gösterilir.",
          "\"Tüm sorular kitapçıklar arasında eşleşti.\" yazısını görünce **Eşleştirmeyi Onayla**'ya tıklayın.",
          "Öğrenme çıktıları listesini kontrol edip **Öğrenme Çıktılarını Eşleştir** düğmesine tıklayın. Pencereyi kapatabilirsiniz; işlem arka planda sürer ve adımın üstünde durum şeridi görünür.",
          "\"Eşleştirme başarılı\" yazınca sonuç tablosunu inceleyin ve **Tamam**'a tıklayın. Öneriler 5. adımdaki ızgaraya işlenir."),
        IMG("oe_adim5_oto_modal", "Otomatik eşleştirme penceresi, dosyalar", crop=MODAL),
        IMG("oe_adim5_oto_kitapcik", "Kitapçıkların birbiriyle eşleşmesi", crop=(270, 180, 1096, 680)),
        IMG("oe_adim5_oto_sonuc2", "Eşleştirme sonucu: güven yüzdeleri ve gerekçeler", crop=MODAL),
        P("Yapay zekânın önerileri ızgarada kesikli çerçeveyle, güveni %70'in altındaki sorular turuncu ünlemle gösterilir. Öneriler onaylanmadan rapordaki çıktı başarısına katılmaz."),
        S("Formun altındaki **Güveni yüksek olanları kabul et** düğmesine tıklayın.",
          "Turuncu ünlemli her soruyu ızgaradan seçin, sağdaki çıktıları kontrol edin, gerekiyorsa değiştirin ve **Bu soruda kabul et**'e tıklayın.",
          "Bütün sorular onaylanınca **Kaydet ve Analizi Gör** düğmesine tıklayın. Sınav raporu açılır."),
        IMG("oe_adim5_dusuk_guven", "Güveni düşük soru ve Bu soruda kabul et düğmesi"),
        NOT("Onaylanmamış öneri varken **Kaydet ve Analizi Gör**'e basılırsa \"Onaylanmamış öneriler var\" penceresi açılır. **Geri dön** ile inceleyebilir ya da "
            "**Güveni yüksek olanları onayla ve kaydet** ile devam edebilirsiniz; güveni düşük sorular onaysız kalır."),
        P("Yapay zekâ yanıt veremezse pencerede kırmızı kutuda nedeni ve hata kodu yazar (örneğin GEMINI_INCOMPLETE). **Tekrar Dene** ile yeniden deneyin ya da çıktıları elle eşleştirin."),
        IMG("oe_adim5_oto_bitti", "Yapay zekâdan yanıt alınamadığında görülen hata", crop=MODAL),

        H2("Açık uçlu ve karma sınavlarda farklar"),
        TBL(["Adım", "Açık uçlu", "Karma"], [
            ["1. Dosya yükleme", "Yalnızca sınıf listesi yüklenir.", "Optik dosyası ve sınıf listesi yüklenir."],
            ["2. adım", "Adı **Sorular**: soru sayısı ve her sorunun puanı girilir; **puanı eşit dağıt** düğmesi vardır. Toplam 100 olmalıdır.", "Cevap anahtarı yalnızca çoktan seçmeli kısım içindir; **Çoktan seçmeli toplam puan**, **Çoktan seçmeli soru sayısı** ve **Açık uçlu soru sayısı** ayrıca girilir."],
            ["3. adım", "Adı **Öğrenci Listesi**; eşleştirme gerekmez.", "Çoktan seçmelideki gibi."],
            ["4. adım", "Adı **Puan Girişi**: her öğrencinin her sorudan aldığı puan yazılır. Hiç puan girilmeyen öğrenci sınava girmedi (G) sayılır; sıfır alan öğrenci için 0 yazın.", "Çoktan seçmeli puanı (ÇS puanı) optikten gelir; açık uçlu soruların puanları elle yazılır."],
        ], [3, 6.5, 6.5]),
        IMG("oe_acik_uclu_adim4", "Açık uçlu sınavda puan girişi"),
        IMG("oe_karma_adim4", "Karma sınavda not düzenleme"),
    ]


def rapor_bolumu(asistan=False):
    b = [
        H1("Sınav raporu"),
        P("5. adım kaydedilince sınav raporu açılır. Rapora sonradan ders sayfasındaki sınav kartında **Analiz** düğmesiyle ulaşılır."),
        IMG("oe_rapor_ust", "Sınav raporunun üst kısmı"),
        TBL(["Kısım", "İçerik"], [
            ["Özet kartları", "Sınava katılan, ortalama, medyan, standart sapma, en düşük ve en yüksek puan."],
            ["Dikkat edilmesi gerekenler", "Eşiğin altında kalan çıktılar, sorunlu maddeler gibi uyarılar. Rapor gönderilince bölüm başkanlığı ve dekanlıkta da görünür."],
            ["Katılım oranı, Geçme oranı, Geçme eşiği", "Geçme eşiği, harf aralıklarında katsayısı 0'dan büyük en düşük harfin alt sınırıdır."],
            ["Genel değerlendirme", "Sayısal özet, öğrenme çıktısı başarıları, en zor sorular ve yorum/iyileştirme metni."],
            ["Harf notu, başarı ve puan dağılımı", "Grafikler. Kalan harfler kırmızıdır."],
            ["Soru bazlı başarı analizi", "Her sorunun doğru cevaplanma oranı; %40 altı kırmızı. Kitapçık sekmeleriyle ayrı görülebilir."],
            ["Şıklara göre dağılım", "Her soruda öğrencilerin hangi şıkkı seçtiği. Yanlış bir şık doğrudan çok seçildiyse kart kırmızı olur."],
        ], [5, 11]),
        H2("Genel değerlendirme metni"),
        P("Sayılar sistem tarafından hesaplanır; yalnızca **Yorum** ve **İyileştirme** metni yazılır."),
        S("**Genel değerlendirme** kartında **Yapay zekâ ile oluştur** düğmesine tıklayın ya da **Kendim yazacağım** ile metni kendiniz yazın.",
          "Yapay zekâ metni birkaç saniyede gelir. Değiştirmek için **Düzenle**, yeniden üretmek için **Yeniden oluştur** düğmesine tıklayın."),
        IMG("oe_rapor_genel_yz", "Yapay zekâ ile oluşturulan genel değerlendirme"),
        H2("Raporu indirme ve yazdırma"),
        P("**İndir** menüsünde beş rapor türü vardır; her biri PDF, Word ve (çoğu) Excel olarak indirilir. **Yazdır** sayfayı yazıcıya gönderir."),
        IMG("oe_rapor_indir_menu", "İndir menüsü", crop=(640, 140, 1366, 790)),
        TBL(["Rapor", "İçerik"], [
            ["Sınav raporu", "Yönetici özeti, madde ve çeldirici analizi, imza; ekte şık dağılımı. Excel: resmî analiz formu."],
            ["Öğrenci performans raporu (kimlikli)", "Yalnızca dersi verenler için: ad, numara, harf, risk grubu. Excel'de soru soru hata listesi."],
            ["Öğrenci performans raporu (paylaşım)", "Aynı içerik; numara ve adlar gizlenir."],
            ["Ders öğrenme çıktısı raporu", "Çıktı başarısı, ilişkili program çıktıları (PÇ), karşılaştırma, soru-çıktı matrisi."],
            ["İyileştirme raporu", "Ders geneli tespitler, kabul edilen önlemler, önceki dönem önlemlerinin etkisi."],
        ], [6, 10]),
    ]
    if asistan:
        b += [NOT("Raporu bölüm başkanlığına yalnızca dersin sorumlu öğretim elemanı gönderebilir. Asistan olarak raporda **Bölüm Başkanlığına Gönder** düğmesini görmezsiniz; "
                  "raporu hazırladıktan sonra sorumluya haber verin.")]
        return b
    b += [
        H2("Raporu bölüm başkanlığına gönderme"),
        P("Rapor ilk oluştuğunda **Taslak** durumundadır ve yalnızca dersi verenler görür. Gönderilen raporu bölüm başkanı ve dekanlık görür."),
        S("Raporun sağ üstündeki **Bölüm Başkanlığına Gönder** düğmesine tıklayın.",
          "\"Rapor gönderilsin mi?\" penceresinde **Gönder**'e tıklayın.",
          "Durum etiketi **Gönderildi** ve tarih olarak değişir; \"Rapor bölüm başkanlığına gönderildi.\" bildirimi çıkar."),
        IMG("oe_rapor_gonder_modal", "Gönderme onayı", crop=(400, 300, 966, 560)),
        IMG("oe_rapor_gonderildi", "Gönderilmiş rapor", crop=UST),
        DIKKAT("Gönderilmiş raporun sınav verisi (anahtar, eşleştirme, not, çıktı) değiştirilirse rapor yeniden **Taslak** olur ve tekrar gönderilmesi gerekir."),
        H2("Revizyon istenen raporu düzeltme"),
        P("Bölüm başkanı ya da dekanlık gönderilen raporda düzeltme isteyebilir. Bu durumda ders sayfasındaki sınav kartında **Revizyon istendi** etiketi ve revizyon notu görünür."),
        S("Ders sayfasında sınav kartındaki revizyon notunu okuyun.",
          "Gerekli düzeltmeyi yapın (ör. **Sınavı düzenle** ile ilgili adımı açıp kaydedin ya da raporda genel değerlendirmeyi düzenleyin).",
          "Kartta ya da raporda **Düzeltip yeniden gönder** düğmesine tıklayın ve onaylayın."),
        IMG("oe_revizyon_ders", "Revizyon istenen sınav kartı", crop=UST),
        IMG("oe_revizyon_rapor", "Raporda revizyon notu", crop=UST),
    ]
    return b


def build():
    d = [
        H1("Bu kılavuz hakkında"),
        P("Bu kılavuz Sınav Değerlendirme Sistemi'ni öğretim elemanı rolüyle kullananlar içindir. Sistemi ilk kez kullanan biri, yalnızca bu belgeyi izleyerek sınav sonuçlarını girip "
          "raporunu bölüm başkanlığına gönderebilir. Dekan ve bölüm başkanları da ders verdiklerinde aynı ekranları kullanır."),
        P("Ekran görüntüleri sistemin örnek verisinden alınmıştır. Görüntülerdeki kırmızı çerçeve, adımda tıklanacak öğeyi gösterir. Arayüzdeki düğme ve alan adları metinde kalın yazılmıştır."),
        H2("Terimler"),
        TBL(["Terim", "Anlamı"], [
            ["Ders Panosu", "Girişten sonra açılan, verdiğiniz dersleri kart olarak gösteren sayfa."],
            ["Sınav girişi", "Bir sınavın sonuçlarının beş adımda sisteme işlenmesi."],
            ["Kitapçık", "Aynı sınavın soru sırası farklı türleri (A, B, C, D)."],
            ["Optik dosyası", "Optik okuyucunun ürettiği, her satırı bir öğrencinin cevapları olan metin dosyası."],
            ["Öğrenme çıktısı (ÖÇ, D.Ö.Ç.)", "Dersin Bologna kataloğunda tanımlı kazanımı. Sorular bunlarla eşleştirilir."],
            ["Program çıktısı (PÇ)", "Bölümün mezun yeterliliği. Ders çıktılarıyla ilişkisi Bologna'dan gelir."],
            ["Bileşen", "Sınava eklenen proje, ödev, uygulama ya da kısa sınav notu."],
            ["Taslak / Gönderildi / Revizyon istendi", "Raporun durumu. Taslak raporu yalnızca dersi verenler görür."],
            ["Dönem değerlendirmesi", "Vize, final ve bütünlemenin birlikte hesaplandığı dönem sonu notları ve raporu."],
        ], [5, 11]),
        H2("Rolün yapabildikleri"),
        B("Sorumlusu olduğu derslerin sınavlarını girmek, düzenlemek ve raporlarını bölüm başkanlığına göndermek.",
          "Derse asistan atamak ve asistanı kaldırmak.",
          "Ders bilgilerini (sınıf, öğretim türü, unvan) düzenlemek, sınava bileşen eklemek.",
          "Dönem notlarını kesinleştirmek ve dönem değerlendirmesi raporunu göndermek.",
          "Sürekli iyileştirme kayıtlarını tutmak, kendi işlem kayıtlarını görmek."),
    ]
    d += giris_bolumu("Öğretim elemanı", "Ders Panosu")
    d += [
        H1("Ders Panosu"),
        P("Girişten sonra açılan sayfadır. Sağ üstteki listeden akademik yılı, **Dönem** sekmelerinden (Tümü, Güz, Bahar, Yaz) dönemi seçin. "
          "Her kartta ders kodu, adı, dönemi, sınav etiketleri ve tamamlanan sınav sayısı yazar. Tamamlanan sınavın etiketinde ✓ işareti bulunur."),
        IMG("oe_pano", "Ders Panosu"),
        H1("Ders sayfası"),
        P("Ders kartına tıklayınca açılır. Başlıkta dersin kodu, adı, dönemi, bölümü, sınıfı ve öğretim elemanı yazar."),
        IMG("oe_ders_vize_sonra", "Vize girildikten sonra ders sayfası"),
        TBL(["Düğme", "Görevi"], [
            ["Ders bilgileri", "Akademik yıl, dönem, sınıf, öğretim türü ve unvanınızı düzenler. Bu bilgiler sınav analiz raporlarının başlığında kullanılır. Dersin bölümünü yalnızca bölüm başkanı değiştirir."],
            ["Asistanlar", "Derse asistan atar ya da asistanı kaldırır."],
            ["Öğrenim çıktıları", "Dersin öğrenme çıktılarını listeler; düzenleme ve silme yapılabilir."],
            ["Sürekli iyileştirme", "Dersin tespit ve önlem kayıtlarını açar."],
            ["+ Yeni sınav girişi", "Sınav kartında, sınav henüz girilmemişse görünür."],
            ["Sınavı düzenle", "Girilmiş sınavın beş adımını yeniden açar."],
            ["Analiz", "Sınav raporunu açar."],
            ["Raporu gönder", "Tamamlanmış sınavın raporunu bölüm başkanlığına gönderir (rapor sayfasındaki düğmeyle aynı iş)."],
            ["Girişi sıfırla", "Yarım kalan girişi siler; aynı sınav için yeni giriş açılabilir."],
            ["+ Bileşen ekle", "Sınava proje, ödev, uygulama ya da kısa sınav notu ekler."],
            ["Dönem notlarını gör", "Dönem Değerlendirme kartında, dönem değerlendirmesi açılınca görünür."],
        ], [4, 12]),
        P("Dönem Değerlendirme kartı vize ve final (ya da vize ve bütünleme) bileşenleriyle birlikte tamamlanana kadar **Kilitli**'dir."),
    ]
    d += adim1_5()
    d += rapor_bolumu()
    d += [
        H1("Sınava bileşen ekleme"),
        P("Proje, ödev, uygulama ya da kısa sınav notu sınav kartındaki **+ Bileşen ekle** ile de eklenebilir. Önce sınavın 1. adımında sınıf listesi yüklenmiş olmalıdır."),
        S("Ders sayfasında sınav kartının altındaki **+ Bileşen ekle** bağlantısına tıklayın.",
          "**Bileşen** sekmesinden türü seçin, **Ad** ve **Etkisi** alanlarını doldurun.",
          "**Sınava dahil** (not, etkisi kadar sınav puanının yerine geçer) ya da **Sınava ek olarak** (etkisi kadar puana çevrilip eklenir) seçeneğini seçin.",
          "Not dosyasını kutuya bırakın (Öğrenci No, Ad Soyad, 100 üzerinden not).",
          "Sınav tamamlanmışsa **Değişiklik gerekçesi** kutusunu doldurun.",
          "**Bileşeni ekle** düğmesine tıklayın."),
        IMG("oe_bilesen_ekle", "Vize sınavına bileşen ekleme", crop=MODAL),

        H1("Dönem değerlendirmesi"),
        P("Vize ve final (ya da vize ve bütünleme) bileşenleriyle tamamlanınca ders sayfasındaki **Dönem Değerlendirme** kartında **Dönem notlarını gör** düğmesi açılır. "
          "Dönem puanı varsayılan olarak vize %40 ve final %60'tır; dekanlık bu ağırlıkları değiştirebilir. Bütünlemeye giren öğrencide bütünleme notu finalin yerine geçer "
          "(dekanlık \"yüksek olan alınır\" kuralını da seçebilir)."),
        IMG("oe_donem_ust", "Dönem Değerlendirme sayfası"),
        TBL(["Düğme", "Görevi"], [
            ["Dönem notlarını kesinleştir", "Dönem puanlarını ve harf notlarını o anki kural ve ağırlıklarla kaydeder. Sonradan değişen kurallar kesinleşmiş sonucu etkilemez."],
            ["Yeniden kesinleştir", "Kesinleşmiş notları güncel verilerle yeniden kaydeder; gerekçe zorunludur."],
            ["Dönem raporu", "Dönem raporunu PDF, Word ya da Excel olarak indirir."],
            ["Excel indir", "Öğrenci notları tablosunu Excel olarak indirir."],
            ["Yazdır", "Sayfayı yazdırır."],
        ], [5, 11]),
        S("Dönem Değerlendirme sayfasında öğrenci tablosunu kontrol edin. Üstü çizili final notu, bütünleme notunun esas alındığını gösterir.",
          "**Dönem notlarını kesinleştir** düğmesine tıklayın. Açılan pencereye isteğe bağlı bir gerekçe yazıp **Kesinleştir**'e tıklayın. Sayfanın üstünde kesinleştirme tarihi ve kişisi yazar.",
          "Derse ait bütün sınav raporlarını gönderdiyseniz sayfanın sağ üstündeki **Dönem raporu:** etiketinin yanında çıkan **Dönem raporunu gönder** düğmesiyle raporu bölüm başkanlığına gönderin."),
        IMG("oe_donem_ogrenciler", "Dönem notları tablosu"),
        IMG("oe_donem_kesinlestir", "Yeniden kesinleştirme penceresi", crop=MODAL),
        NOT("Dönem değerlendirmesi raporu, sınav raporları gönderildikten sonra en son gönderilir. Raporu yalnızca dersin sorumlu öğretim elemanı gönderebilir."),

        H1("Sürekli iyileştirme"),
        P("Ders sayfasındaki **Sürekli iyileştirme** düğmesi dersin tespit ve önlem kayıtlarını açar. Kayıtlar ders koduna bağlıdır; sonraki dönemlerde de görünür ve İyileştirme raporuna girer."),
        S("**+ Önlem ekle** düğmesine tıklayın.",
          "İsterseniz **İlgili sınav** ve **Öğrenme çıktısı** seçin.",
          "**Sorun / tespit** ve **Alınan önlem** kutularını doldurun.",
          "**Durum** (Planlandı, Uygulandı ya da Değerlendirildi), **Başlangıç başarı oranı** ve **Takip başarı oranı** alanlarını doldurun. Başlangıç oranı boş bırakılırsa sınavdan alınır.",
          "**Kaydet**'e tıklayın. Karar veren öğretim elemanı ve tarih otomatik yazılır."),
        IMG("oe_iyilestirme_ust", "Sürekli iyileştirme sayfası", crop=UST),
        IMG("oe_onlem_ekle", "Yeni iyileştirme önlemi", crop=MODAL),
        NOT("Kapalı ya da arşivlenmiş dönemin dersine önlem eklenemez. **İyileştirme raporu (PDF)** ve **İyileştirme raporu (Word)** düğmeleri raporu indirir."),

        H1("Asistan atama"),
        S("Ders sayfasında **Asistanlar** düğmesine tıklayın.",
          "**Asistan ekle** kutusuna asistanın adını, e-postasını ya da personel numarasını yazın ve listeden seçin.",
          "Asistanı kaldırmak için listedeki **Kaldır** bağlantısına tıklayın. **Kapat** ile pencereyi kapatın."),
        IMG("oe_asistanlar", "Asistanlar penceresi", crop=MODAL),
        P("Listede yalnızca bölümünüzde Asistan hesabı olan kişiler çıkar. Uygun hesap yoksa bölüm başkanınızdan hesap açmasını isteyin. Asistan sınav ve rapor işlerini sizinle birlikte yapar; "
          "raporu gönderemez, ders bilgilerini değiştiremez, başka asistan atayamaz."),

        H1("Öğrenim çıktıları penceresi"),
        P("Ders sayfasındaki **Öğrenim çıktıları** düğmesi dersin çıktılarını gösterir. Çıktılar ders koduna kayıtlıdır, Bologna kataloğuyla aynıdır ve dersin bütün sınavlarında kullanılır. "
          "Kalem simgesi açıklamayı düzenler, çöp kutusu çıktıyı siler."),
        IMG("oe_ogrenim_ciktilari", "Öğrenim çıktıları penceresi", crop=MODAL),

        H1("İşlem kayıtları"),
        P("Üst menüdeki **İşlem Kayıtları** sayfası sizin ve derslerinize atadığınız asistanların işlemlerini listeler. Tarih, kullanıcı, işlem ve ders süzgeçleri vardır; "
          "**Göster** ile eski ve yeni değerler açılır, **İndir** listeyi dosya olarak verir."),
        IMG("oe_islem_kayitlari", "İşlem kayıtları"),
    ]
    d += hata_bolumu_oe()
    return d


def hata_bolumu_oe():
    rows = hata_tablosu_giris() + [
        ["Excel dosyası okunamadı. Lütfen .xlsx biçiminde bir dosya yükleyin.", "Sınıf listesi kutusuna .xlsx olmayan dosya verildi.", "Listeyi Excel'de açıp .xlsx olarak kaydedin."],
        ["Sınıf listesinde öğrenci bulunamadı. 1. sütunda öğrenci numarası, 2. sütunda ad soyad olmalıdır.", "Sütun sırası farklı ya da sayfa boş.", "Numarayı A, adı B sütununa taşıyın."],
        ["Optik dosyasında öğrenci satırı bulunamadı. Dosyayı ve optik form ayarlarını kontrol edin.", "Dosya boş ya da satırlar optik form düzenine uymuyor.", "Doğru dosyayı yükleyin; sorun sürerse dekanlıktan optik form ayarını kontrol etmesini isteyin."],
        ["Final sınavını seçtiniz ancak optik dosyada 10. sütunda \"1\" yazıyor. ...", "Optik dosyadaki sınav türü kodu sınavla uyuşmuyor.", "Dosyayı kontrol edin; doğruysa İleri ile devam edin."],
        ["A kitapçığı 5. soru için doğru cevap seçilmedi.", "Anahtar eksik.", "Eksik soruların şıkkını seçin."],
        ["Kitapçık sayısı 1 ile 4 arasında olmalıdır. / Soru sayısı 1 ile 200 arasında olmalıdır.", "Geçersiz değer.", "Değeri aralığa getirin."],
        ["... numaralı öğrencinin eşleşmesi şüpheli (optik numarası farklı); onaylanmadan kaydedilemez.", "3. adımda onaylanmamış şüpheli eşleşme var.", "Öneriyi onaylayın ya da kaydı değiştirin."],
        ["Aynı optik kaydı birden fazla öğrenciye atanamaz (...).", "Bir kayıt iki öğrenciye seçildi.", "Yanlış seçimi düzeltin."],
        ["Tamamlanmış sınav sıfırlanamaz; yalnızca düzenlenebilir.", "Beş adımı bitmiş sınav için Girişi sıfırla denendi.", "Sınavı düzenle ile ilgili adımı değiştirin."],
        ["Bu adıma geçmeden önce önceki adımı tamamlamalısınız.", "Adımlar sırayla kaydedilmedi.", "Önceki adımı kaydedin."],
        ["Sınav tamamlandıktan sonra yapılan not değişikliği için gerekçe yazmalısınız.", "Tamamlanmış sınavda not değişti.", "Gerekçe kutusunu doldurun."],
        ["Yapay zekâ ile çıkarılan cevap anahtarı henüz onaylanmadı. 2. adımda anahtarı kontrol edip onaylayın.", "Yapay zekâ anahtarı onaysız.", "2. adımda anahtarı onaylayın."],
        ["Bu işlem için yapay zekâya en fazla 5 istek gönderilebilir ve sınıra ulaşıldı. Bir dakika bekleyip tekrar deneyin.", "Bir yapay zekâ işinin 5 istek hakkı bitti.", "Bir dakika bekleyip tekrar deneyin ya da elle devam edin."],
        ["Anahtarın dakikalık istek sınırı (5) dolu ve süre sınırı içinde yer açılmadı. Bir dakika sonra tekrar deneyin.", "Aynı anahtarla bir dakikada 5 istek yapıldı.", "Bir dakika bekleyin."],
        ["Hiçbir modelden yanıt alınamadı (...). Son hata: ...", "Yapay zekâ servisi yanıt vermedi ya da eksik yanıt verdi (GEMINI_SERVER, GEMINI_TIMEOUT, GEMINI_INCOMPLETE, GEMINI_QUOTA).", "Tekrar Dene; sürerse işi elle yapın ve sistem yöneticisine bildirin."],
        ["Yapay zekâ özellikleri bölümünüz için sistem yöneticisi tarafından kapatılmış.", "Birim bazında yapay zekâ kapalı.", "İşi elle yapın ya da sistem yöneticisine başvurun."],
        ["2025-2026 Güz dönemi kapatılmıştır. Sınav oluşturulamaz ve notlar değiştirilemez; Dekanlık dönemi yeniden açabilir.", "Dersin dönemi kapalı.", "Bölüm başkanınız aracılığıyla dekanlıktan dönemi açmasını isteyin."],
        ["... dönemi arşivlenmiştir; yalnızca görüntülenebilir.", "Dönem arşivde.", "Değişiklik yapılamaz; yalnızca okunur."],
        ["Rapor, sınav girişinin 5 adımı tamamlandıktan sonra gönderilebilir.", "Sınav girişi bitmedi.", "5. adımı kaydedin."],
        ["Raporu bölüm başkanlığına yalnızca dersin sorumlu öğretim elemanı gönderebilir.", "Asistan raporu göndermeye çalıştı.", "Sorumlu öğretim elemanı göndermelidir."],
        ["Bileşen notu eklemek için önce sınav girişinin 1. adımında sınıf listesini yükleyin.", "Sınıf listesi yok.", "1. adımı tamamlayın."],
        ["Dönem notları daha önce kesinleştirilmiş; yeniden kesinleştirmek için gerekçe yazmalısınız.", "Yeniden kesinleştirmede gerekçe boş.", "Gerekçe yazın."],
        ["Sunucuda beklenmeyen bir hata oluştu. Sayfayı yenileyip tekrar deneyin; sürerse bu numarayı sistem sorumlusuna iletin.", "Sunucu hatası.", "Ekrandaki 8 haneli hata numarasını sistem yöneticisine bildirin."],
    ]
    return [H1("Hata mesajları ve çözümleri"),
            P("Mesajlar sistemde göründüğü gibidir. \"...\" yerinde ders, öğrenci ya da dönem bilgisi yazar."),
            TBL(["Mesaj", "Nedeni", "Ne yapılır"], rows, [6.5, 4.5, 5])]
