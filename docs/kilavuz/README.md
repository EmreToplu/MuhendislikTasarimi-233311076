# Kullanım kılavuzları (kaynak)

Beş rol için kullanım kılavuzunun (Öğretim Elemanı, Asistan, Bölüm Başkanı, Dekan, Sistem Yöneticisi) üretim betikleri.
Çıktılar (Word ve PDF) depoda tutulmaz; kullanıcının klasöründe `kilavuzlar/` altındadır.

- `KURALLAR.md`: yazım kuralları ve dayandığı kaynaklar.
- `icerik_*.py`: kılavuz metinleri (rol başına bir dosya, ortak bölümler `icerik_ortak.py`).
- `build.py` + `build.js`: içerikten docx üretir (docx-js), LibreOffice ile içindekileri günceller ve PDF verir. Kullanım: `python3 build.py oe as bb dk sy`.
- `cdp.py`, `pw.py`: ekran görüntüsü araçları (çalışan API, Vite ve uzaktan hata ayıklama portu açık Chromium gerekir).
- `girdi_uret.py`: kılavuzdaki örnek sınav girdileri (optik dosya, sınıf listesi, kitapçıklar).

Betiklerdeki yollar (`/home/claude/kilavuz/`) üretim ortamına göredir. Ekran görüntüleri `sinav_kilavuz` adlı geçici veritabanında,
`tests/veri_uretimi` örnek verisi ve sahte Gemini sunucusuyla alındı.
