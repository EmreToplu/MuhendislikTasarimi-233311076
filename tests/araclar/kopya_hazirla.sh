#!/bin/bash
# Kullanıcının klasörüne kopyalama hazırlığı. Kullanım: kopya_hazirla.sh <depo yolu> <cihaz klasörü adı: proje|proje_yonetim> [taban commit, varsayılan HEAD~]
# Çıktı: (1) cihazda `cd $HOME/mnt/<klasör> && echo <BASE64> | base64 -d | md5sum -c --quiet && echo OK` ile çalıştırılacak denetim komutu,
#        (2) /mnt/user-data/outputs/<klasör>_<kısa hash>/ altına kopyalanan dosyalar, (3) device_commit_files için JSON (50'şer).
set -e
depo=$1; hedef=$2; taban=${3:-HEAD~}
cd "$depo"; kisa=$(git rev-parse --short HEAD); out=/mnt/user-data/outputs/${hedef}_$kisa
rm -rf "$out"; mkdir -p "$out"
dosyalar=$(git diff --name-only --diff-filter=ACMR "$taban" HEAD)
silinen=$(git diff --name-only --diff-filter=D "$taban" HEAD)
b64=$(for f in $dosyalar; do git cat-file -e "$taban:$f" 2>/dev/null && echo "$(git show "$taban:$f" | md5sum | cut -d' ' -f1)  $f"; done | base64 -w0)
for f in $dosyalar; do mkdir -p "$out/$(dirname "$f")"; cp "$f" "$out/$f"; done
echo "=== 1) Cihazda denetim komutu (device_bash) ==="
echo "cd \$HOME/mnt/$hedef && echo $b64 | base64 -d | md5sum -c --quiet && echo DENETIM_OK"
echo "=== 2) device_commit_files (force: true) ==="
python3 - "$out" "$hedef" $dosyalar <<'PY'
import json, sys
out, hedef, fs = sys.argv[1], sys.argv[2], sys.argv[3:]
items = [{"stagedPath": f"{out}/{f}", "devicePath": f"~/mnt/{hedef}/{f}"} for f in fs]
for i in range(0, len(items), 50): print(json.dumps(items[i:i+50], ensure_ascii=False))
PY
[ -n "$silinen" ] && echo "=== Silinen dosyalar (cihazda elle kaldırılmalı): $silinen"; true
