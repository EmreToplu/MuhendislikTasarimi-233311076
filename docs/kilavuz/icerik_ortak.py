"""Kılavuz içeriği için küçük yazım dili ve bütün belgelerde ortak bölümler."""

MODAL = (270, 40, 1096, 852)      # ortadaki pencereyi kırpma
UST = (0, 0, 1366, 620)


def H1(t): return {"t": "h1", "x": t}
def H2(t): return {"t": "h2", "x": t}
def H3(t): return {"t": "h3", "x": t}
def P(t): return {"t": "p", "x": t}
def S(*steps): return {"t": "steps", "x": list(steps)}
def B(*items): return {"t": "bul", "x": list(items)}
def NOT(t): return {"t": "note", "x": t}
def DIKKAT(t): return {"t": "warn", "x": t}
def IMG(name, cap, crop=None, w=16.5): return {"t": "img", "x": name, "cap": cap, "crop": crop, "w": w}
def TBL(head, rows, widths=None): return {"t": "table", "head": head, "rows": rows, "w": widths}
def BR(): return {"t": "pb"}


def giris_bolumu(rol_adi, ana_sayfa):
    """Ana sistemde (dekan, başkan, öğretim elemanı, asistan) giriş ve hesap işlemleri."""
    return [
        H1("Sisteme giriş ve hesap işlemleri"),
        P("Sistem bir web uygulamasıdır; kurulum gerektirmez. Güncel bir tarayıcı (Chrome, Edge, Firefox ya da Safari) ve "
          "kurumun verdiği sistem adresi yeterlidir. Ekran genişliği en az 1280 piksel olduğunda tablolar yan yana sığar."),
        H2("İlk giriş"),
        P("Hesabınızı " + ("sistem yöneticisi" if rol_adi in ("Dekan", "Bölüm Başkanı") else "bölüm başkanınız") +
          " açar ve size bir geçici şifre verir. Geçici şifrenin süresi sınırlıdır (varsayılan 72 saat). İlk girişte kendi şifrenizi belirlemeniz istenir."),
        S("Tarayıcıda sistemin adresini açın. **Personel girişi** ekranı gelir.",
          "**Kurumsal e-posta** kutusuna e-posta adresinizi yazın. Adresiniz @selcuk.edu.tr ile bitiyorsa yalnızca @ işaretinden önceki kısmı yazmanız yeterlidir; "
          "başka bir alan adı kullanıyorsanız (örneğin @emre.edu.tr) adresin tamamını yazın.",
          "**Şifre** kutusuna geçici şifreyi yazın. Yazdığınızı görmek için kutunun sağındaki göz simgesine tıklayın.",
          "**Giriş yap** düğmesine tıklayın. **Yeni şifre belirleyin** ekranı açılır.",
          "**Mevcut şifre** kutusuna geçici şifreyi, **Yeni şifre** ve **Yeni şifre (tekrar)** kutularına kendi şifrenizi yazın.",
          "**Şifreyi kaydet** düğmesine tıklayın. Sistem sizi " + ana_sayfa + " sayfasına götürür."),
        IMG("ortak_giris", "Personel girişi ekranı", crop=(150, 140, 1216, 720)),
        IMG("ortak_ilk_giris_sifre", "İlk girişte yeni şifre belirleme", crop=(150, 140, 1216, 720)),
        P("Yeni şifre şu kurallara uymalıdır (sistem yöneticisi en kısa uzunluğu değiştirebilir):"),
        B("En az 8 karakter; en az bir harf ve bir rakam.",
          "E-posta adresinizin bir bölümünü ya da personel numaranızı içermemeli.",
          "Aynı karakter 4 ya da daha fazla kez art arda gelmemeli; 1234, abcd gibi 6 karakterlik ardışık diziler olmamalı.",
          "Çok yaygın şifrelerden biri olmamalı (sistemde bir yaygın şifre listesi tutulur).",
          "Yeni şifre geçici şifreyle aynı olmamalı."),
        NOT("Kurala uymayan şifrede **Şifreyi kaydet** düğmesi soluk kalır ve kutunun altında hangi kuralın sağlanmadığı yazar."),
        H2("Sonraki girişler"),
        P("Personel girişi ekranında e-posta ve şifrenizi yazıp **Giriş yap** düğmesine tıklayın. Şifre yanlışsa kutunun altında "
          "\"E-posta veya şifre hatalı.\" yazar."),
        IMG("ortak_giris_hata", "Hatalı şifre uyarısı", crop=(150, 140, 1216, 720)),
        DIKKAT("Art arda 5 hatalı denemeden sonra hesabınız kilitlenir (sistem yöneticisi bu sayıyı değiştirebilir). Kilidi yalnızca sistem yöneticisi açar. "
               "Aynı bilgisayardan bir dakika içinde 20'den fazla giriş denenirse sistem \"Çok fazla deneme yapıldı. Lütfen bir dakika sonra tekrar deneyin.\" der; "
               "bir dakika bekleyin."),
        H2("Şifremi unuttum"),
        S("Personel girişi ekranında **Şifremi unuttum?** bağlantısına tıklayın.",
          "Açılan **Şifre sıfırlama talebi** penceresine e-posta adresinizi yazın.",
          "**Talep Gönder** düğmesine tıklayın. Pencerede \"Talebiniz alındı.\" yazar; **Tamam** ile kapatın.",
          "Talebiniz onaylandığında size bir geçici şifre iletilir. Bu şifreyle giriş yapıp İlk giriş bölümündeki gibi yeni şifrenizi belirleyin."),
        IMG("ortak_sifremi_unuttum", "Şifre sıfırlama talebi penceresi", crop=MODAL),
        P("Öğretim elemanı ve asistan taleplerini bölüm başkanı, dekan ve bölüm başkanı taleplerini sistem yöneticisi onaylar."),
        H2("Üst menü ve hesap menüsü"),
        P("Her sayfanın üstünde aynı şerit bulunur. Solda sistemin adı ve rolünüze göre menü bağlantıları, sağda **Nasıl kullanılır?** düğmesi ve "
          "adınızın baş harflerinin yazdığı yuvarlak düğme yer alır."),
        TBL(["Öğe", "Görevi"], [
            ["Nasıl kullanılır?", "Bulunduğunuz sayfanın kısa tanıtım turunu başlatır. Tur adım adım ilerler; **İleri** ile geçin, ✕ ile kapatın."],
            ["Ad ve baş harfler", "Hesap menüsünü açar: **Hesap bilgilerim**, **Şifre değiştir**, **Çıkış yap**."],
            ["Hesap bilgilerim", "Ad, personel numarası, rol ve bölümünüzü gösterir. Buradan yalnızca giriş e-postanızı değiştirebilirsiniz; ad, unvan ve personel numarasını bölüm başkanı (bölüm başkanları ve dekanlar için sistem yöneticisi) değiştirir."],
            ["Şifre değiştir", "Mevcut şifrenizi yazıp yeni şifre belirlemenizi sağlar. Kurallar İlk giriş bölümündekiyle aynıdır."],
            ["Çıkış yap", "Oturumu kapatır ve giriş ekranına döner."],
        ], [4, 12]),
        IMG("ortak_profil_menu", "Hesap menüsü", crop=(700, 0, 1366, 420)),
        IMG("ortak_hesap_bilgilerim", "Hesap bilgilerim penceresi", crop=MODAL),
    ]


def hata_tablosu_giris():
    return [
        ["E-posta veya şifre hatalı.", "E-posta ya da şifre yanlış yazıldı.", "Adresin tamamını (alan adı farklıysa) ve şifreyi yeniden yazın. Büyük/küçük harf fark eder."],
        ["Çok sayıda hatalı giriş denemesi nedeniyle hesabınız kilitlendi. Kilidin açılması için sistem yöneticisine başvurun.", "Art arda hatalı giriş sınırı aşıldı.", "Sistem yöneticisinden kilidi açmasını isteyin."],
        ["Geçici şifrenizin süresi doldu. Giriş ekranındaki 'Şifremi unuttum' ile yeni şifre isteyin.", "Geçici şifre geçerlilik süresi içinde kullanılmadı.", "Şifremi unuttum ile yeni talep gönderin."],
        ["Çok fazla deneme yapıldı. Lütfen bir dakika sonra tekrar deneyin.", "Aynı bilgisayardan bir dakikada 20'den fazla giriş denendi.", "Bir dakika bekleyin."],
        ["Mevcut şifreniz hatalı.", "Şifre değiştirirken eski şifre yanlış yazıldı.", "Eski şifreyi doğru yazın; hatırlamıyorsanız Şifremi unuttum ile talep gönderin."],
        ["Yeni şifre mevcut şifreyle aynı olamaz.", "Yeni şifre eskisiyle aynı.", "Farklı bir şifre seçin."],
        ["Bu şifre çok yaygın ve kolay tahmin edilir. Lütfen başka bir şifre seçin.", "Şifre yaygın şifreler listesinde.", "Tahmin edilmesi zor bir şifre seçin."],
    ]
