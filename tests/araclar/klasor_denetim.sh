#!/bin/bash
# İşe başlamadan: kullanıcının klasörü depodaki son hâlle aynı mı? Son N commit'te değişen dosyaların HEAD md5'leriyle denetim komutu üretir.
# Kullanım: klasor_denetim.sh <depo yolu> <proje|proje_yonetim> [N=5]  → çıkan komutu device_bash ile çalıştır (DENETIM_OK beklenir;
# FAILED satırları kullanıcının ya da başka bir sohbetin klasörde yaptığı değişikliklerdir, ezilmeden önce sorulur).
depo=$1; hedef=$2; n=${3:-5}; cd "$depo"
b64=$(for f in $(git diff --name-only --diff-filter=ACMR HEAD~$n HEAD); do echo "$(git show "HEAD:$f" | md5sum | cut -d' ' -f1)  $f"; done | base64 -w0)
echo "cd \$HOME/mnt/$hedef && echo $b64 | base64 -d | md5sum -c --quiet && echo DENETIM_OK"
