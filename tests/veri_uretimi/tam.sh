#!/bin/bash
cd "$(dirname "$0")"
bash sifirla.sh > /tmp/tam.log 2>&1 && bash api_baslat.sh >> /tmp/tam.log 2>&1 && python3 -I asama_hesap.py >> /tmp/tam.log 2>&1 && rm -f uret.log && python3 -I uret.py --workers 10 >> /tmp/tam.log 2>&1; echo TAM_BITTI >> /tmp/tam.log
