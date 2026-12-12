/**
 * "Nasıl kullanılır?" turlarının içeriği. Her sayfa (ve sol menüdeki her bölüm) kendi turunu taşır.
 * Adım `target`: sayfadaki `data-tour="…"` işareti; sayfada yoksa adım atlanır. Hedefsiz adım ekranın ortasında çıkar.
 * Kural: kısa, ana hatlar; ayrıntıya girilmez (3–6 adım).
 */
export interface TourStep { target?: string; title: string; text: string }
export interface Tour { title: string; steps: TourStep[] }

const MENU: TourStep = { target: "menu", title: "Sayfalar", text: "Sayfalar arasında soldaki menüden geçin. Her sayfanın kendi tanıtımı var." };

/** [KAYIT] İşlem kayıtları turu (dekanlık, bölüm yönetimi ve öğretim elemanı sayfasında ortak). */
const AUDIT_STEPS = (who: string): TourStep[] => [
  { target: "islem-filtre", title: "Süzgeçler", text: "Tarih, kişi, işlem türü ve derse göre süzün." },
  { target: "islem-tablo", title: "Kayıtlar", text: `${who} işlemleri. Ayrıntı için satıra tıklayın.` },
  { target: "islem-indir", title: "İndir", text: "Süzülmüş kayıtları CSV ya da Excel olarak indirin." },
];

export const TOURS: Record<string, Tour> = {
  // ------------------------------------------------------------------ Dekanlık Yönetimi
  "dekanlik.bolum": { title: "Fakülte ve bölümler", steps: [
    MENU,
    { target: "fakulte", title: "Fakülte bilgisi", text: "Fakültenin adını ve kodunu buradan düzenleyin." },
    { target: "bolum-ekle", title: "Bölüm ekleme", text: "Yeni bölüm ekleyin. Bölümün dersleri Bologna'dan otomatik gelir." },
    { target: "bolum-tablo", title: "Bölümler", text: "Fakültedeki bölümler, başkanları ve ders sayıları." },
    { target: "bolum-islem", title: "Bölüm işlemleri", text: "Ders kataloğunu görün, bölüm başkanı atayın, bölümü düzenleyin." },
  ] },
  "dekanlik.donem": { title: "Dönemler", steps: [
    { target: "donem-sec", title: "Dönem seçimi", text: "Akademik yılı ve dönemi seçin." },
    { target: "donem-toplu", title: "Toplu işlem", text: "Bölümleri işaretleyip dönemi açın, kapatın ya da arşivleyin." },
    { target: "donem-tablo", title: "Bölümlerin durumu", text: "Kapalı ya da arşivlenmiş dönemde not girilemez." },
  ] },
  "dekanlik.raporlar": { title: "Raporlar", steps: [
    { target: "rapor-filtre", title: "Dönem ve indirme", text: "Yıl ve dönem seçin, fakülte raporunu indirin." },
    { target: "rapor-ozet", title: "Fakülte özeti", text: "Ders, öğrenci ve başarı sayılarının özeti." },
    { target: "rapor-bolumler", title: "Bölümler", text: "Bölüme tıklayınca dersleri açılır. Bölüm raporu da buradan indirilir." },
  ] },
  "dekanlik.not": { title: "Notlandırma yönetmeliği", steps: [
    { target: "not-agirlik", title: "Sınav ağırlıkları", text: "Vize, final ve bütünlemenin dönem notundaki payını belirleyin." },
    { target: "not-sema", title: "Harf notları", text: "Harf notu aralıklarını tanımlayın, kullanılacak şemayı seçin." },
    { target: "not-surum", title: "Kural geçmişi", text: "Eski dönemler kendi kurallarıyla hesaplanmaya devam eder." },
  ] },
  "dekanlik.optik": { title: "Optik form ayarları", steps: [
    { target: "optik-formlar", title: "Optik formlar", text: "Kayıtlı form düzenleri. Birini seçin ya da yenisini ekleyin." },
    { target: "optik-kaydet", title: "Kaydet ve etkinleştir", text: "Değişiklikleri kaydedin. Sınavlarda aktif form kullanılır." },
    { target: "optik-onizleme", title: "Canlı önizleme", text: "Optik dosyasından bir satır yapıştırın, alanlar renklerle görünür." },
    { target: "optik-alanlar", title: "Alanlar", text: "Her alanın başladığı ve bittiği sütunu ayarlayın." },
  ] },
  "dekanlik.yz": { title: "Yapay zekâ", steps: [
    { target: "yz-anahtar", title: "API anahtarı", text: "Gemini API anahtarını buraya ekleyin." },
    { target: "yz-ayar", title: "Ayarlar", text: "Yapay zekâyı açıp kapatın, çıktı başarı eşiğini belirleyin." },
    { target: "yz-gunluk", title: "İstek günlüğü", text: "Yapay zekâya yapılan isteklerin kaydı." },
  ] },
  "dekanlik.islem": { title: "İşlem kayıtları", steps: AUDIT_STEPS("Fakültedeki tüm kullanıcıların") },
  "dekanlik.yedek": { title: "Yedekler", steps: [
    { target: "yedek-al", title: "Yedek alma", text: "Veritabanının yedeğini hemen alın." },
    { target: "yedek-yukle", title: "Dosyadan geri yükleme", text: "Bilgisayarınızdaki bir yedek dosyasını geri yükleyin." },
    { target: "yedek-oto", title: "Otomatik yedek", text: "Yedeğin ne sıklıkla alınacağını ve kaç gün saklanacağını seçin." },
    { target: "yedek-liste", title: "Alınan yedekler", text: "Yedekleri indirin ya da geri yükleyin." },
  ] },

  // ------------------------------------------------------------------ Bölüm Yönetimi
  "bolum.dersler": { title: "Dersler", steps: [
    MENU,
    { target: "sayfa-islemler", title: "Dönem ve yeni ders", text: "Dönemi seçin, kapalı dersleri gösterin ya da yeni ders açın." },
    { target: "ders-tablo", title: "Dersler", text: "Derslerin öğretim elemanları ve sınav durumları. Atamayı satırdan yapın." },
  ] },
  "bolum.hesaplar": { title: "Öğretim elemanları", steps: [
    { target: "kullanici-ekle", title: "Yeni hesap", text: "Öğretim elemanı ya da yardımcı için hesap açın." },
    { target: "kullanici-tablo", title: "Hesaplar", text: "Hesapları düzenleyin, ders atayın, geçici şifreyi görün." },
  ] },
  "bolum.raporlar": { title: "Bölüm raporları", steps: [
    { target: "bolum-rapor-yil", title: "Akademik yıl", text: "Raporun yılını seçin." },
    { target: "ders-tablo", title: "Dersler", text: "Bölümdeki derslerin sınav durumu." },
    { target: "bolum-rapor", title: "Bölüm raporu", text: "Bölümün başarı özeti. Rapor buradan indirilir." },
  ] },
  "bolum.kayitlar": { title: "İşlem kayıtları", steps: [{ target: "menu-kayitlar", title: "İşlem kayıtları", text: "Bölümünüzdeki kullanıcı ve derslerin işlem kayıtları." }, ...AUDIT_STEPS("Bölümünüzdeki")] },
  "bolum.sifre": { title: "Şifre talepleri", steps: [
    { target: "sifre-talepler", title: "Talepler", text: "Şifresini unutanların talepleri. Onaylayınca geçici şifre oluşur." },
  ] },
  "bolum.bologna": { title: "Dersleri güncelle", steps: [
    { target: "bologna-adres", title: "Bologna adresi", text: "Bölümün Bologna ders sayfası. Kaydedince dersler güncellenir." },
    { target: "bologna-katalog", title: "Ders kataloğu", text: "Dersler ve öğrenme çıktıları. Satıra tıklayınca açılır." },
  ] },

  // ------------------------------------------------------------------ Ders tarafı
  islemkayitlari: { title: "İşlem kayıtları", steps: AUDIT_STEPS("Sizin ve derslerinize atadığınız yardımcıların") },
  panel: { title: "Ders Panosu", steps: [
    { target: "sayfa-islemler", title: "Akademik yıl", text: "Derslerini görmek istediğiniz yılı seçin." },
    { target: "panel-donem", title: "Dönem", text: "Güz, Bahar ya da Yaz derslerini süzün." },
    { target: "panel-dersler", title: "Dersleriniz", text: "Bir derse tıklayarak sınav girişine başlayın." },
    { target: "nav-islem", title: "İşlem kayıtları", text: "Yaptığınız işlemleri görün ve indirin." },
  ] },
  ders: { title: "Ders sayfası", steps: [
    { target: "sayfa-islemler", title: "Ders işlemleri", text: "Ders bilgileri, yardımcılar, öğrenme çıktıları ve sürekli iyileştirme." },
    { target: "sinav-kart", title: "Sınav kartları", text: "Vize, final ve bütünleme. Girişi buradan başlatın ya da sürdürün." },
    { target: "bilesen-ekle", title: "Bileşen", text: "Sınava proje, ödev, uygulama ya da kısa sınav notu ekleyin." },
    { target: "sinav-analiz", title: "Analiz", text: "Tamamlanan sınavın raporunu açın." },
    { target: "donem-kart", title: "Dönem değerlendirme", text: "Sınavlar girilince dönem notları ve harf notları burada hesaplanır." },
  ] },
  "sinav.1": { title: "Sınav girişi · Dosyalar", steps: [
    { target: "sinav-adimlar", title: "Adımlar", text: "Sınav girişi beş adımdır. Tamamlanan adıma dönebilirsiniz." },
    { target: "sinav-dosyalar", title: "Dosyalar", text: "Optik dosyasını ve sınıf listesini bırakın." },
    { target: "sinav-soru-dosya", title: "Soru dosyaları", text: "İsterseniz soru dosyalarını da ekleyin. Kaydedilmez, yalnızca yapay zekâ için kullanılır." },
    { target: "adim-ileri", title: "İlerleyin", text: "Dosyalar okununca sonraki adıma geçin." },
  ] },
  "sinav.2": { title: "Sınav girişi · Cevap anahtarı", steps: [
    { target: "sinav-adimlar", title: "Adımlar", text: "Sınav girişi beş adımdır. Tamamlanan adıma dönebilirsiniz." },
    { target: "optikten-sec", title: "Optikten seç", text: "Cevap anahtarı satırını optik dosyasından seçin." },
    { target: "kitapcik", title: "Kitapçıklar", text: "Her kitapçığın anahtarını ayrı girin." },
    { target: "yz-anahtar-cikar", title: "Yapay zekâ", text: "Soru dosyasında doğru cevaplar işaretliyse yapay zekâ bunları anahtara aktarır. Soruları çözmez." },
    { target: "adim-ileri", title: "Kaydedin", text: "Anahtarı kaydedip sonraki adıma geçin." },
  ] },
  "sinav.3": { title: "Sınav girişi · Eşleştirme", steps: [
    { target: "sinav-adimlar", title: "Adımlar", text: "Sınav girişi beş adımdır. Tamamlanan adıma dönebilirsiniz." },
    { target: "eslesme", title: "Eşleştirme", text: "Öğrenciler optik kayıtlarıyla eşleşir. Eksik ya da şüpheli olanları kontrol edin." },
    { target: "adim-ileri", title: "Kaydedin", text: "Eşleştirmeyi kaydedip sonraki adıma geçin." },
  ] },
  "sinav.4": { title: "Sınav girişi · Notlar", steps: [
    { target: "sinav-adimlar", title: "Adımlar", text: "Sınav girişi beş adımdır. Tamamlanan adıma dönebilirsiniz." },
    { target: "bonus", title: "Bonus puan", text: "Seçili öğrencilere bonus puan verin." },
    { target: "proje-notu", title: "Proje notu", text: "Proje, ödev gibi notları buradan ekleyin." },
    { target: "not-tablo", title: "Notlar", text: "Öğrencilerin puanları. Sütun başlığına tıklayıp sıralayın." },
    { target: "adim-ileri", title: "Kaydedin", text: "Notları kaydedip sonraki adıma geçin." },
  ] },
  "sinav.5": { title: "Sınav girişi · Öğrenme çıktıları", steps: [
    { target: "sinav-adimlar", title: "Adımlar", text: "Sınav girişi beş adımdır. Tamamlanan adıma dönebilirsiniz." },
    { target: "otomatik-eslestir", title: "Otomatik eşleştirme", text: "Soruları çıktılarla yapay zekâ eşleştirsin; ilk çıktı 1., ikincisi 2. öncelik olur." },
    { target: "oncelik-lejant", title: "Öncelikler", text: "1 en çok eşleşen, 2 ikinci, 3 diğer uyuşan çıktılar. Ağırlıklar öncelikten hesaplanır." },
    { target: "soru-izgara", title: "Sorular", text: "Soruyu seçin. Noktalar atanan çıktılardır; sarı soruda 1. öncelik yok. ←/→ ile gezinin." },
    { target: "cikti-liste", title: "Çıktılar", text: "Çıktıya tıklayın: boş önceliği alır; tekrar tıklama 1 → 2 → 3 → kaldır." },
    { target: "yeni-cikti", title: "Yeni çıktı", text: "Eksik çıktıyı buradan ekleyin." },
    { target: "soru-gezinti", title: "Gezinti", text: "Sonraki soruya geçin, önceki sorudan kopyalayın ya da temizleyin." },
    { target: "adim-ileri", title: "Bitirin", text: "Kaydedin; sınavın raporu hazırlanır." },
  ] },
  rapor: { title: "Sınav raporu", steps: [
    { target: "rapor-islemler", title: "Yazdır ve indir", text: "Raporu yazdırın ya da Excel, PDF, Word olarak indirin." },
    { target: "rapor-kutular", title: "Özet", text: "Katılım, ortalama ve dağılımın özeti." },
    { target: "rapor-analiz", title: "Genel değerlendirme", text: "Sınavın genel değerlendirmesini yapay zekâ ile oluşturabilir, düzenleyebilir ya da kendiniz yazabilirsiniz." },
    { target: "rapor-grafik", title: "Grafikler", text: "Puan dağılımı ve soru bazlı başarı." },
    { target: "rapor-ogrenci", title: "Öğrenci bazında", text: "Öğrencilerin cevaplarını yan yana karşılaştırın." },
  ] },
  donem: { title: "Dönem değerlendirme", steps: [
    { target: "sayfa-islemler", title: "İndir ve kesinleştir", text: "Dönem notlarını indirin. Kesinleştirince notlar sabitlenir." },
    { target: "donem-kutular", title: "Özet", text: "Öğrenci sayısı, ortalama, geçen ve kalanlar." },
    { target: "donem-grafik", title: "Grafikler", text: "Sınav ortalamaları ve harf notu dağılımı." },
    { target: "donem-tablo", title: "Öğrenci notları", text: "Harfe göre süzün, arayın, sıralayın." },
  ] },
  iyilestirme: { title: "Sürekli iyileştirme", steps: [
    { target: "sayfa-islemler", title: "Yeni kayıt", text: "Tespit ettiğiniz sorunu ve alınacak önlemi ekleyin." },
    { target: "iyilestirme-tablo", title: "Kayıtlar", text: "Önlemlerin durumu. Tamamlananları işaretleyin." },
  ] },
};
