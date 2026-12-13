"""Zaman eşlemesi: üretim sırasında yazılan bütün zaman damgalarını saat.jsonl'deki dilimlere göre benzetim zamanına taşır."""
import json, sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *

rows = [json.loads(l) for l in open(os.path.dirname(os.path.abspath(__file__)) + "/saat.jsonl")]
print("dilim:", len(rows))
vals = ",\n".join("('%s'::timestamptz,'%s'::timestamptz,'%s'::timestamptz,'%s'::timestamptz)" % tuple(r) for r in rows)
gmin, gmax = min(r[0] for r in rows), max(r[1] for r in rows)
cols = sql("""select table_name, column_name from information_schema.columns where table_schema='public' and data_type like 'timestamp%'
              and table_name not in ('__SchemaMarkers','SystemAdmins','RuleVersions')""")
script = ["BEGIN;", "CREATE TEMP TABLE _saat(r0 timestamptz, r1 timestamptz, s0 timestamptz, s1 timestamptz);",
          "INSERT INTO _saat VALUES %s;" % vals, "CREATE INDEX ON _saat(r0, r1);"]
for t, c in cols:
    q = '"%s"."%s"' % (t, c)
    # dilim dışında kalan (dilimler arasındaki) değerler: önceki dilimin sonuna
    script.append("""UPDATE "%s" x SET "%s" = (SELECT m.s1 FROM _saat m WHERE m.r1 <= x."%s" ORDER BY m.r1 DESC LIMIT 1)
        WHERE x."%s" BETWEEN '%s' AND '%s' AND NOT EXISTS (SELECT 1 FROM _saat m WHERE x."%s" BETWEEN m.r0 AND m.r1)
          AND EXISTS (SELECT 1 FROM _saat m WHERE m.r1 <= x."%s");""" % (t, c, c, c, gmin, gmax, c, c))
    script.append("""UPDATE "%s" x SET "%s" = to_timestamp(extract(epoch from m.s0) + (extract(epoch from x."%s") - extract(epoch from m.r0))
        * (extract(epoch from m.s1) - extract(epoch from m.s0)) / greatest(extract(epoch from m.r1) - extract(epoch from m.r0), 0.001))
        FROM _saat m WHERE x."%s" BETWEEN m.r0 AND m.r1;""" % (t, c, c, c))
script.append("COMMIT;")
sql_exec("\n".join(script))
left = []
for t, c in cols:
    n = sql("""select count(*) from "%s" where "%s" > '2026-12-13 16:00+00'""" % (t, c))[0][0]
    if n != "0":
        left.append((t, c, n))
print("benzetim sınırından sonraki değerler:", left)
