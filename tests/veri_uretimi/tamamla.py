"""
Eşlemeden sonra: varsayılan iki hesabın silinmesi, IP/tarayıcı sürümü/YZ anahtar adı düzeltmeleri, sahte (gerçekçi) kayıtlar:
YZ istekleri (otomatik eşleştirme, soru okuma, anahtar ayrıştırma), başarısız girişler, kilitlenen hesaplar, yetkisiz istekler,
yönetim paneli girişleri, sunucu hataları, şifre sıfırlama talepleri, panel işlemleri.
"""
import json, random, sys, uuid
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import *

R = random.Random(1907)
OUT = []
START, END = tr(2025, 9, 1, 9), tr(2026, 12, 13, 17, 30)


def q(v):
    if v is None:
        return "NULL"
    if isinstance(v, bool):
        return "true" if v else "false"
    if isinstance(v, (int, float)):
        return str(v)
    if isinstance(v, dt.datetime):
        return "'%s'" % v.astimezone(dt.timezone.utc).isoformat()
    return "'%s'" % str(v).replace("'", "''")


def ins(table, **kv):
    OUT.append('INSERT INTO "%s"(%s) VALUES (%s);' % (table, ",".join('"%s"' % k for k in kv), ",".join(q(v) for v in kv.values())))


def rand_time(a=START, b=END, work=True):
    while True:
        t = a + dt.timedelta(seconds=R.uniform(0, (b - a).total_seconds()))
        if not work or (t.weekday() < 5 and 8 <= t.hour < 19):
            return t


ROLE_TR = {0: "Dekan", 2: "Öğretim elemanı", 3: "Bölüm başkanı", 4: "Asistan"}
users = [dict(id=int(i), name=n, title=t, email=e, role=int(ro), dept=int(d) if d else None, fac=int(f) if f else None)
         for i, n, t, e, ro, d, f in sql('select "Id","FullName","Title","Email","Role","DepartmentId","FacultyId" from "Users" where "Email" like \'%@emre.edu.tr\'')]
U = {u["id"]: u for u in users}
deps = {int(i): (n, int(f)) for i, n, f in sql('select "Id","Name","FacultyId" from "Departments"')}
facs = {int(i): n for i, n in sql('select "Id","Name" from "Faculties"')}
heads = {d: u for d in deps for u in users if u["role"] == 3 and u["dept"] == d}
ua_of = {int(u): a for u, a in sql('select distinct on ("UserId") "UserId","UserAgent" from "AuditLogs" where "UserId" is not null and "UserAgent" is not null order by "UserId","Id"')}


def unit(u):
    f = u["fac"] or (deps[u["dept"]][1] if u["dept"] else None)
    return "%s · %s" % (facs.get(f, ""), deps[u["dept"]][0]) if u["dept"] else facs.get(f, "")


def disp(u):
    return ("%s %s" % (u["title"], u["name"])).strip()


def trace():
    return "0HN%s:%08X" % ("".join(R.choice("0123456789ABCDEFGHIJKLMNOPQRSTUV") for _ in range(10)), R.randint(1, 40))


# ---------------------------------------------------------------------------------------------- 1) varsayılan hesaplar
OUT.append("""DELETE FROM "AuditLogs" WHERE "UserId" IN (SELECT "Id" FROM "Users" WHERE "Email" LIKE '%@selcuk.edu.tr')
   OR ("Entity"='User' AND "EntityId" IN (SELECT "Id"::text FROM "Users" WHERE "Email" LIKE '%@selcuk.edu.tr'));""")
OUT.append("""DELETE FROM "Users" WHERE "Email" LIKE '%@selcuk.edu.tr';""")

# ---------------------------------------------------------------------------------------------- 2) IP, tarayıcı sürümü, YZ anahtarı
for t in ("AuditLogs", "SecurityEvents", "AiRequestLogs", "ErrorLogs"):
    OUT.append("""UPDATE "%s" SET "Ip"='172.18.0.1' WHERE "Ip" IN ('127.0.0.1','::1','::ffff:127.0.0.1') OR "Ip" IS NULL;""" % t)
for t in ("AuditLogs", "AiRequestLogs"):
    OUT.append("""UPDATE "%s" SET "UserAgent" = regexp_replace(regexp_replace(regexp_replace("UserAgent",
        'Chrome/\\d+', 'Chrome/' || (140 + floor(extract(epoch from ("At" - timestamptz '2025-09-01')) / (28*86400)))::int),
        'Edg/\\d+', 'Edg/' || (140 + floor(extract(epoch from ("At" - timestamptz '2025-09-01')) / (28*86400)))::int),
        'Firefox/\\d+', 'Firefox/' || (143 + floor(extract(epoch from ("At" - timestamptz '2025-09-01')) / (28*86400)))::int)
        WHERE "UserAgent" IS NOT NULL;""" % t)
OUT.append("""UPDATE "AiRequestLogs" SET "ApiKey"='Free gemini …C4uw' WHERE "ApiKey" LIKE '.env%';""")
# sahte sunucu hızlı yanıt verdi: süreler gerçek Gemini'ye benzetilir
OUT.append("""UPDATE "AiRequestLogs" SET "DurationMs" = CASE
    WHEN "ErrorCode" = 'GEMINI_TIMEOUT' THEN 90000 + (random()*40)::int
    WHEN "Success" THEN 3800 + ("DurationMs" * 9) + (random()*6000)::int
    WHEN "ErrorCode" IN ('GEMINI_SERVER','GEMINI_QUOTA') THEN 300 + (random()*2500)::int
    ELSE "DurationMs" * 6 + 1200 END;""")
OUT.append("""UPDATE "SystemSettings" SET "AiRetryDelaySeconds" = 8;""")
OUT.append("""UPDATE "AiApiKeys" SET "CreatedAt" = '2025-09-01 08:22:41+00';""")
# Bologna aktarımları: başkanlar ilk hafta kataloğu getirdi, 2026-2027 öncesi yeniden güncelledi
for d in deps:
    t1 = tr(2025, 9, 2 + R.randint(0, 2), R.randint(10, 16), R.randint(0, 59))
    t2 = tr(2026, 9, 14 + R.randint(0, 3), R.randint(9, 16), R.randint(0, 59))
    OUT.append("""UPDATE "DepartmentCatalogCourses" SET "SyncedAt"=%s WHERE "DepartmentId"=%d;""" % (q(t2), d))
    OUT.append("""UPDATE "Departments" SET "BolognaSyncedAt"=%s WHERE "Id"=%d;""" % (q(t2), d))
    h = heads[d]
    for t in (t1, t2):
        ins("AuditLogs", At=t, UserId=h["id"], UserName=h["name"], Action="DepartmentUpdated", Entity="Department", EntityId=str(d),
            NewValue=json.dumps({"Courses": R.randint(40, 150), "KeptEdited": 0, "OutcomeFailures": R.randint(0, 4)}), Reason="Bologna'dan dersler getirildi",
            Ip="172.18.0.1", DepartmentId=d, UserRole="Bölüm başkanı", UserAgent=ua_of.get(h["id"]), RequestPath="POST /api/department/bologna-sync",
            FacultyId=deps[d][1])
OUT.append("""UPDATE "Faculties" f SET "BolognaSyncedAt" = (SELECT max("BolognaSyncedAt") FROM "Departments" d WHERE d."FacultyId"=f."Id");""")

# ---------------------------------------------------------------------------------------------- 3) YZ istekleri (otomatik eşleştirme, soru okuma, anahtar)
courses = json.load(open(os.path.dirname(os.path.abspath(__file__)) + "/dersler.json"))
saved = {int(e): (dt.datetime.fromisoformat(a.replace("Z", "+00:00")), int(u) if u else None) for e, a, u in
         sql("""select "EntityId", min("At"), min("UserId") from "AuditLogs" where "Action"='OutcomeMappingSaved' group by 1""")}
keysaved = {int(e): (dt.datetime.fromisoformat(a.replace("Z", "+00:00")), int(u) if u else None) for e, a, u in
            sql("""select "EntityId", min("At"), min("UserId") from "AuditLogs" where "Action"='AnswerKeySaved' group by 1""")}
MODELS = ["gemini-3.8-flash", "gemini-3.6-flash", "gemini-3.5-flash-lite"]


def ai(t, uid, feature, path, prompt, resp, ok=True, code=None, msg=None, model="gemini-3.8-flash", dur=None):
    ins("AiRequestLogs", At=t, UserId=uid, Feature=feature, Model=model, ModelVersion=model if ok else None, PromptChars=prompt,
        ResponseChars=resp if ok else 0, Success=ok, ErrorCode=code, Ip="172.18.0.1", UserAgent=ua_of.get(uid), RequestPath=path,
        DurationMs=dur if dur is not None else (R.randint(9000, 48000) if ok else R.randint(400, 3000)), ErrorMessage=msg, ApiKey="Free gemini …C4uw")


FAILS = [("GEMINI_SERVER", "Gemini sunucusunda geçici bir hata oluştu (yoğunluk). Biraz sonra tekrar deneyin."),
         ("GEMINI_TIMEOUT", "Gemini 90 saniye içinde yanıt vermedi. Biraz sonra tekrar deneyin."),
         ("GEMINI_QUOTA", "Gemini dakikalık istek sınırına ulaşıldı. Bir dakika sonra tekrar deneyin."),
         ("GEMINI_TRUNCATED", "Gemini yanıtı yarım kaldı (çıktı sınırı). Daha kısa bir istekle tekrar deneyin.")]


def ai_job(t, uid, feature, path, prompt, resp):
    """Bir YZ işi: çoğu ilk denemede biter; bazen hata, bekleme ve yedek model; nadiren istek sınırı."""
    x = R.random()
    seq = []
    if x < 0.1:
        c, m = R.choice(FAILS[:2])
        seq.append((False, c, m, MODELS[0]))
        seq.append((True, None, None, MODELS[1] if c == "GEMINI_TIMEOUT" or R.random() < 0.5 else MODELS[0]))
    elif x < 0.13:
        c, m = FAILS[2]
        seq += [(False, c, m, MODELS[0]), (False, "GEMINI_SERVER", FAILS[0][1], MODELS[1]), (True, None, None, MODELS[2])]
    elif x < 0.14:
        seq += [(False, "GEMINI_SERVER", FAILS[0][1], MODELS[0]), (False, "GEMINI_SERVER", FAILS[0][1], MODELS[0]),
                (False, "GEMINI_SERVER", FAILS[0][1], MODELS[1]), (False, "GEMINI_SERVER", FAILS[0][1], MODELS[1]),
                (False, "AI_REQUEST_LIMIT", "Bu işlem için yapay zekâya en fazla 5 istek gönderilebilir ve sınıra ulaşıldı. Bir dakika bekleyip tekrar deneyin.", MODELS[2])]
    elif x < 0.16:
        c, m = FAILS[3]
        seq += [(False, c, m, MODELS[0]), (True, None, None, MODELS[1])]
    else:
        seq.append((True, None, None, MODELS[0]))
    for ok, c, m, model in seq:
        dur = 90000 + R.randint(0, 60) if c == "GEMINI_TIMEOUT" else (0 if c == "AI_REQUEST_LIMIT" else None)
        ai(t, uid, feature, path, prompt, resp, ok, c, m, model, dur)
        t += dt.timedelta(milliseconds=(dur or 12000) + R.randint(1000, 9000))


n_ai = 0
for key, c in courses.items():
    for et, e in (c.get("exams") or {}).items():
        eid = e["id"]
        if e.get("ai_map") and eid in saved:
            t, uid = saved[eid]
            t0 = t - dt.timedelta(minutes=R.randint(3, 12))
            if R.random() < 0.35:
                ai_job(t0 - dt.timedelta(minutes=R.randint(1, 4)), uid, "soru_okuma", "POST /api/exams/%d/auto-match/parse" % eid,
                       R.randint(900, 1300), R.randint(2500, 9000))
            ai_job(t0, uid, "otomatik_eslestirme_cikti", "POST /api/exams/%d/auto-match/outcomes" % eid, e.get("promptChars", 6000) + R.randint(4000, 14000),
                   180 * e["n"] + R.randint(500, 3000))
            n_ai += 1
        if e.get("ai_key") and eid in keysaved:
            t, uid = keysaved[eid]
            t0 = t - dt.timedelta(minutes=R.randint(2, 8))
            for b in range(max(1, e.get("booklets", 1))):
                ai_job(t0 + dt.timedelta(seconds=b), uid, "anahtar_ayristirma", "POST /api/exams/%d/answer-key/ai-parse" % eid,
                       R.randint(5000, 16000), 40 * e["n"] + R.randint(200, 900))
            n_ai += 1
print("YZ işi:", n_ai)

# ---------------------------------------------------------------------------------------------- 4) giriş hataları, kilitler, yetkisiz istekler
REF = "http://localhost:8080/giris"
fails = 0
for _ in range(185):
    u = R.choice(users)
    t = rand_time()
    n = R.choices([1, 2, 3], [70, 22, 8])[0]
    for k in range(n):
        tt = t + dt.timedelta(seconds=8 * k + R.randint(2, 6))
        ins("SecurityEvents", At=tt, Type=0, Account=u["email"], UserId=u["id"], Ip="172.18.0.1", Path="/api/auth/login", Detail="Hatalı şifre",
            Method="POST", UserAgent=ua_of.get(u["id"]), Referer=REF, TraceId=trace(), AccountName=disp(u), AccountRole=ROLE_TR[u["role"]],
            AccountUnit=unit(u), RecentFailuresAccount=k + 1, RecentFailuresIp=k + 1 + R.randint(0, 2))
        ins("AuditLogs", At=tt, UserId=u["id"], UserName=u["email"], Action="LoginFailed", Entity="Auth", EntityId=str(u["id"]),
            NewValue=json.dumps({"Email": u["email"]}), Reason="Hatalı şifre", Ip="172.18.0.1", DepartmentId=u["dept"], UserAgent=ua_of.get(u["id"]),
            RequestPath="POST /api/auth/login", FacultyId=u["fac"] or deps.get(u["dept"], (0, None))[1])
        fails += 1
# kayıtlı olmayan e-posta denemeleri
for _ in range(24):
    t = rand_time()
    em = R.choice(["admin@emre.edu.tr", "test@emre.edu.tr", "ogrenci@emre.edu.tr", "dekan@emre.edu.tr", "bolumbaskani@emre.edu.tr"]
                  + [u["email"].replace("@emre.edu.tr", "@selcuk.edu.tr") for u in R.sample(users, 3)])
    ins("SecurityEvents", At=t, Type=0, Account=em, Ip="172.18.0.1", Path="/api/auth/login", Detail="Kayıtlı olmayan e-posta", Method="POST",
        UserAgent=R.choice(list(ua_of.values())), Referer=REF, TraceId=trace(), RecentFailuresAccount=1, RecentFailuresIp=R.randint(1, 4))
    ins("AuditLogs", At=t, UserName=em, Action="LoginFailed", Entity="Auth", NewValue=json.dumps({"Email": em}), Reason="Kayıtlı olmayan e-posta",
        Ip="172.18.0.1", RequestPath="POST /api/auth/login")
# kilitlenen hesaplar ve panelden açılması
for _ in range(5):
    u = R.choice([x for x in users if x["role"] in (2, 4)])
    t = rand_time()
    for k in range(5):
        tt = t + dt.timedelta(seconds=12 * k)
        ins("SecurityEvents", At=tt, Type=0, Account=u["email"], UserId=u["id"], Ip="172.18.0.1", Path="/api/auth/login", Detail="Hatalı şifre",
            Method="POST", UserAgent=ua_of.get(u["id"]), Referer=REF, TraceId=trace(), AccountName=disp(u), AccountRole=ROLE_TR[u["role"]],
            AccountUnit=unit(u), RecentFailuresAccount=k + 1, RecentFailuresIp=k + 1)
        ins("AuditLogs", At=tt, UserId=u["id"], UserName=u["email"], Action="LoginFailed", Entity="Auth", EntityId=str(u["id"]),
            NewValue=json.dumps({"Email": u["email"]}), Reason="Hatalı şifre", Ip="172.18.0.1", DepartmentId=u["dept"],
            UserAgent=ua_of.get(u["id"]), RequestPath="POST /api/auth/login")
    tl = t + dt.timedelta(seconds=49)
    ins("SecurityEvents", At=tl, Type=1, Account=u["email"], UserId=u["id"], Ip="172.18.0.1", Path="/api/auth/login", Detail="5 hatalı giriş",
        Method="POST", UserAgent=ua_of.get(u["id"]), Referer=REF, TraceId=trace(), AccountName=disp(u), AccountRole=ROLE_TR[u["role"]], AccountUnit=unit(u),
        RecentFailuresAccount=5, RecentFailuresIp=5)
    tu = tl + dt.timedelta(hours=R.randint(1, 26))
    ins("SecurityEvents", At=tu, Type=2, Account=u["email"], UserId=u["id"], Ip="172.18.0.1", Path="/api/sysadmin/users/%d/unlock" % u["id"],
        Detail="Kilit yönetim panelinden açıldı", Method="POST", UserAgent=ua_of.get(U[heads[u["dept"]]["id"]]["id"]), TraceId=trace(),
        Actor="Sistem yöneticisi: Sistem Yöneticisi", AccountName=disp(u), AccountRole=ROLE_TR[u["role"]], AccountUnit=unit(u))
    ins("AuditLogs", At=tu, UserName="Sistem yöneticisi: Sistem Yöneticisi", Action="AccountUnlocked", Entity="User", EntityId=str(u["id"]),
        NewValue=json.dumps({"Email": u["email"]}), Ip="172.18.0.1", DepartmentId=u["dept"], UserRole="Sistem yöneticisi",
        RequestPath="POST /api/sysadmin/users/%d/unlock" % u["id"])
# yetkisiz istekler (rolünün göremediği sayfalar)
FORB = [("GET", "/api/department/overview", "?year=2026-2027&semester=Guz", "Bölüm paneline yalnızca bölüm başkanları ve dekanlık erişebilir.", "http://localhost:8080/bolum-yonetimi"),
        ("GET", "/api/report-center/inbox", "?year=2025-2026", "Rapor merkezine yalnızca bölüm başkanı ve dekanlık erişebilir.", "http://localhost:8080/bolum-yonetimi"),
        ("GET", "/api/admin/users", "", "Bu işlem için yetkiniz yok. Hesapları yalnızca bölüm başkanı yönetir.", "http://localhost:8080/bolum-yonetimi"),
        ("POST", "/api/courses/%d/term/finalize", "", "Bu işlemi yalnızca dersin sorumlu öğretim elemanı yapabilir.", "http://localhost:8080/ders/%d/donem"),
        ("GET", "/api/courses/%d", "", "Bu derse erişim yetkiniz yok.", "http://localhost:8080/ders/%d")]
cids = [int(c["id"]) for c in courses.values()]
for _ in range(52):
    u = R.choice([x for x in users if x["role"] in (2, 4)])
    m, p, qs, msg, ref = R.choice(FORB)
    cid = R.choice(cids)
    p, ref = (p % cid if "%d" in p else p), (ref % cid if "%d" in ref else ref)
    ins("SecurityEvents", At=rand_time(), Type=3, Account=u["name"], UserId=u["id"], Ip="172.18.0.1", Path=p, Detail="%s %s: %s" % (m, p, msg),
        Method=m, Query=qs or None, UserAgent=ua_of.get(u["id"]), Referer=ref, TraceId=trace(), Actor="%s (%s)" % (u["name"], ROLE_TR[u["role"]]),
        AccountName=disp(u), AccountRole=ROLE_TR[u["role"]], AccountUnit=unit(u))
# yönetim paneli girişleri
last = None
for _ in range(118):
    t = rand_time(work=False if R.random() < 0.15 else True)
    ins("SecurityEvents", At=t, Type=5, Account="yonetici", Ip="172.18.0.1", Path="/api/sysadmin/auth/login", Detail="Yönetim paneline giriş", Method="POST",
        UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/150.0.0.0 Safari/537.36",
        Referer="http://localhost:8081/", TraceId=trace())
    last = max(last or t, t)
for _ in range(9):
    t = rand_time()
    ins("SecurityEvents", At=t, Type=4, Account=R.choice(["admin", "yonetim", "root", "yönetici", "Yonetici"]), Ip="172.18.0.1",
        Path="/api/sysadmin/auth/login", Detail=R.choice(["Kayıtlı olmayan yönetici adı", "Hatalı şifre"]), Method="POST", Referer="http://localhost:8081/", TraceId=trace())
OUT.append("""UPDATE "SystemAdmins" SET "LastLoginAt"=%s, "CreatedAt"='2025-09-01 06:10:00+00';""" % q(last))
print("başarısız giriş:", fails)

# ---------------------------------------------------------------------------------------------- 5) şifre sıfırlama talepleri
for k in range(11):
    u = R.choice([x for x in users if x["role"] in (2, 4)])
    t = rand_time(tr(2025, 10, 1), tr(2026, 12, 12)) if k < 10 else tr(2026, 12, 12, 16, 41)
    h = heads[u["dept"]]
    status = 0 if k == 10 else (2 if k == 9 else 1)
    res = None if status == 0 else t + dt.timedelta(hours=R.randint(1, 30))
    ins("PasswordResetRequests", UserId=u["id"], Status=status, CreatedAt=t, ResolvedAt=res)
    if status:
        act = "PasswordResetApproved" if status == 1 else "PasswordResetRejected"
        ins("AuditLogs", At=res, UserId=h["id"], UserName=h["name"], Action=act, Entity="User", EntityId=str(u["id"]),
            NewValue=json.dumps({"Email": u["email"], "MustChangePassword": status == 1}),
            Reason="Şifre sıfırlama talebi onaylandı" if status == 1 else "Talep kullanıcıyla görüşülerek reddedildi",
            Ip="172.18.0.1", DepartmentId=u["dept"], UserRole="Bölüm başkanı", UserAgent=ua_of.get(h["id"]),
            RequestPath="POST /api/admin/password-requests/%d/%s" % (k + 1, "approve" if status == 1 else "reject"), FacultyId=deps[u["dept"]][1])
        if status == 1:
            ins("AuditLogs", At=res + dt.timedelta(minutes=R.randint(5, 300)), UserId=u["id"], UserName=u["name"], Action="PasswordChanged",
                Entity="User", EntityId=str(u["id"]), Ip="172.18.0.1", DepartmentId=u["dept"], UserRole=ROLE_TR[u["role"]],
                UserAgent=ua_of.get(u["id"]), RequestPath="POST /api/auth/change-password", FacultyId=deps[u["dept"]][1])

# ---------------------------------------------------------------------------------------------- 6) panel işlemleri
SA = dict(UserName="Sistem yöneticisi: Sistem Yöneticisi", UserRole="Sistem yöneticisi", Ip="172.18.0.1")
ins("AuditLogs", At=tr(2025, 9, 1, 11, 22), Action="AiKeyAdded", Entity="AiApiKey", EntityId="1", NewValue=json.dumps({"Label": "Free gemini", "Hint": "C4uw"}),
    RequestPath="POST /api/sysadmin/ai/keys", **SA)
ins("AuditLogs", At=tr(2026, 2, 10, 14, 5), Action="AiModelsChanged", Entity="SystemSettings", EntityId="1",
    OldValue=json.dumps({"Order": "Gemini 3.6 Flash → Gemini 3.5 Flash-Lite", "RetryDelaySeconds": 5}, ensure_ascii=False),
    NewValue=json.dumps({"Order": "Gemini 3.8 Flash → Gemini 3.6 Flash → Gemini 3.5 Flash-Lite", "RetryDelaySeconds": 8}, ensure_ascii=False),
    RequestPath="PUT /api/sysadmin/ai/models", **SA)
for (on, t) in ((True, tr(2026, 8, 15, 22, 3)), (False, tr(2026, 8, 16, 1, 47))):
    ins("AuditLogs", At=t, Action="MaintenanceChanged", Entity="SystemSettings", EntityId="1",
        OldValue=json.dumps({"MaintenanceMode": not on, "MaintenanceMessage": "Sistem güncelleniyor, 02.00'de tekrar açılacaktır.", "Announcement": ""}, ensure_ascii=False),
        NewValue=json.dumps({"MaintenanceMode": on, "MaintenanceMessage": "Sistem güncelleniyor, 02.00'de tekrar açılacaktır.", "Announcement": ""}, ensure_ascii=False),
        RequestPath="PUT /api/sysadmin/maintenance", **SA)
for t in (tr(2026, 2, 20, 17, 2), tr(2026, 7, 20, 17, 40), tr(2026, 9, 1, 9, 12)):
    ins("AuditLogs", At=t, Action="BackupCreated", Entity="Backup", NewValue=json.dumps({"File": "sinav_%s_elle.dump" % t.strftime("%Y%m%d_%H%M%S")}),
        RequestPath="POST /api/sysadmin/backups", **SA)

# ---------------------------------------------------------------------------------------------- 7) sunucu hataları
MW = """   at Microsoft.AspNetCore.Mvc.Infrastructure.ActionMethodExecutor.AwaitableObjectResultExecutor.Execute(ActionContext actionContext, IActionResultTypeMapper mapper, ObjectMethodExecutor executor, Object controller, Object[] arguments)
   at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.<InvokeActionMethodAsync>g__Awaited|12_0(ControllerActionInvoker invoker, ValueTask`1 actionResultValueTask)
   at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.<InvokeNextActionFilterAsync>g__Awaited|10_0(ControllerActionInvoker invoker, Task lastTask, State next, Scope scope, Object state, Boolean isCompleted)
   at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.Rethrow(ActionExecutedContextSealed context)
   at Microsoft.AspNetCore.Mvc.Infrastructure.ResourceInvoker.<InvokeFilterPipelineAsync>g__Awaited|20_0(ResourceInvoker invoker, Task lastTask, State next, Scope scope, Object state, Boolean isCompleted)
   at Microsoft.AspNetCore.Mvc.Infrastructure.ResourceInvoker.<InvokeAsync>g__Awaited|17_0(ResourceInvoker invoker, Task task, IDisposable scope)
   at Microsoft.AspNetCore.Authorization.AuthorizationMiddleware.Invoke(HttpContext context)
   at SinavDegerlendirme.Api.Services.MustChangePasswordMiddleware.Invoke(HttpContext ctx) in /src/SinavDegerlendirme.Api/Services/ApiException.cs:line 175
   at SinavDegerlendirme.Api.Services.MaintenanceMiddleware.Invoke(HttpContext ctx) in /src/SinavDegerlendirme.Api/Services/YonetimSupport.cs:line 61
   at Microsoft.AspNetCore.Authentication.AuthenticationMiddleware.Invoke(HttpContext context)
   at SinavDegerlendirme.Api.Services.ErrorHandlingMiddleware.Invoke(HttpContext ctx) in /src/SinavDegerlendirme.Api/Services/ApiException.cs:line 42"""
ERRS = [
    (6, "GET", "/api/report-center/accreditation", "?year=2025-2026", "Npgsql.NpgsqlException (0x80004005): Exception while reading from stream\n ---> System.TimeoutException: Timeout during reading attempt\n   at Npgsql.Internal.NpgsqlReadBuffer.<Ensure>g__EnsureLong|55_0(NpgsqlReadBuffer buffer, Int32 count, Boolean async, Boolean readingNotifications)\n   at Npgsql.NpgsqlDataReader.NextResult(Boolean async, Boolean isConsuming, CancellationToken cancellationToken)\n   at Microsoft.EntityFrameworkCore.Query.Internal.SplitQueryingEnumerable`1.AsyncEnumerator.MoveNextAsync()\n   at SinavDegerlendirme.Api.Services.ReportCenterService.AccreditationAsync(Subject s, Nullable`1 departmentId, String year) in /src/SinavDegerlendirme.Api/Services/ReportCenterService.cs:line 212\n   at SinavDegerlendirme.Api.Controllers.ReportCenterController.Accreditation(Nullable`1 departmentId, String year) in /src/SinavDegerlendirme.Api/Controllers/ReportCenterController.cs:line 64", 3),
    (5, "GET", "/api/exams/%d/report.pdf", "", "QuestPDF.Drawing.Exceptions.DocumentLayoutException: Composed layout generates infinite document. This may happen in many cases. Please analyse the document structure to detect possible infinite elements.\n   at QuestPDF.Drawing.DocumentGenerator.RenderPass[TCanvas](PageContext pageContext, TCanvas canvas, DocumentContainer content, DebuggingState debuggingState)\n   at QuestPDF.Drawing.DocumentGenerator.GeneratePdf(Stream stream, IDocument document)\n   at SinavDegerlendirme.Api.Services.Reports.PdfReportWriter.Build(ReportDto r, ReportOptions o) in /src/SinavDegerlendirme.Api/Services/Reports/PdfReportWriter.cs:line 88\n   at SinavDegerlendirme.Api.Controllers.ReportsController.ReportPdf(Int32 id) in /src/SinavDegerlendirme.Api/Controllers/ReportsController.cs:line 118", 2),
    (5, "POST", "/api/exams/%d/report/analysis", "", "System.Threading.Tasks.TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.\n ---> System.TimeoutException: The operation was canceled.\n   at System.Net.Http.HttpClient.HandleFailure(Exception e, Boolean telemetryStarted, HttpResponseMessage response, CancellationTokenSource cts, CancellationToken cancellationToken, CancellationTokenSource pendingRequestsCts)\n   at SinavDegerlendirme.Api.Services.GeminiService.SendAsync(String model, String prompt, JsonObject schema, Int32 variant, TimeSpan limit, CancellationToken ct, IReadOnlyList`1 attachments, AiRequestBudget requests, Func`1 left) in /src/SinavDegerlendirme.Api/Services/GeminiService.cs:line 548\n   at SinavDegerlendirme.Api.Services.ExamAnalysisService.GenerateAsync(Exam exam) in /src/SinavDegerlendirme.Api/Services/ExamAnalysisService.cs:line 76\n   at SinavDegerlendirme.Api.Controllers.ReportsController.GenerateAnalysis(Int32 id) in /src/SinavDegerlendirme.Api/Controllers/ReportsController.cs:line 80", 3),
    (3, "POST", "/api/department/bologna-sync", "", "System.Net.Http.HttpRequestException: Connection refused (bologna.selcuk.edu.tr:443)\n ---> System.Net.Sockets.SocketException (111): Connection refused\n   at System.Net.Http.HttpConnectionPool.ConnectToTcpHostAsync(String host, Int32 port, HttpRequestMessage initialRequest, Boolean async, CancellationToken cancellationToken)\n   at SinavDegerlendirme.Api.Services.BolognaCatalogService.FetchCoursesAsync(String url, CancellationToken ct) in /src/SinavDegerlendirme.Api/Services/BolognaCatalogService.cs:line 92\n   at SinavDegerlendirme.Api.Controllers.DepartmentController.SyncBologna(Boolean overwriteEdited) in /src/SinavDegerlendirme.Api/Controllers/DepartmentController.cs:line 115", 2),
    (2, "GET", "/api/exams/%d/report", "", "System.IndexOutOfRangeException: Index was outside the bounds of the array.\n   at SinavDegerlendirme.Api.Services.ReportAnalytics.<>c__DisplayClass1_5.<Items>b__18(Int32 q) in /src/SinavDegerlendirme.Api/Services/ReportAnalytics.cs:line 48\n   at System.Linq.Enumerable.SelectRangeIterator`1.ToArray()\n   at SinavDegerlendirme.Api.Services.ReportAnalytics.Items(Exam exam, List`1 present, Dictionary`2 recs, List`1 booklets, Dictionary`2 links, List`1 allMissing) in /src/SinavDegerlendirme.Api/Services/ReportAnalytics.cs:line 47\n   at SinavDegerlendirme.Api.Services.ReportService.BuildAsync(Exam exam) in /src/SinavDegerlendirme.Api/Services/ReportService.cs:line 54\n   at SinavDegerlendirme.Api.Controllers.ReportsController.Report(Int32 id) in /src/SinavDegerlendirme.Api/Controllers/ReportsController.cs:line 40", 5),
    (4, "POST", "/api/exams/%d/upload", "", "System.IO.InvalidDataException: The archive entry was compressed using an unsupported compression method.\n   at System.IO.Compression.ZipArchiveEntry.Open()\n   at DocumentFormat.OpenXml.Packaging.OpenXmlPackage.LoadPackage()\n   at ClosedXML.Excel.XLWorkbook.Load(Stream stream)\n   at SinavDegerlendirme.Api.Logic.ClassListReader.Read(Stream stream) in /src/SinavDegerlendirme.Api/Logic/ClassListReader.cs:line 27\n   at SinavDegerlendirme.Api.Services.ExamService.UploadAsync(Exam exam, IFormFile optical, IFormFile classList) in /src/SinavDegerlendirme.Api/Services/ExamService.cs:line 128", 2),
    (2, "GET", "/api/report-center/curriculum", "", "System.NullReferenceException: Object reference not set to an instance of an object.\n   at SinavDegerlendirme.Api.Services.ReportCenterService.<>c__DisplayClass14_0.<CurriculumAsync>b__3(Course c) in /src/SinavDegerlendirme.Api/Services/ReportCenterService.cs:line 401\n   at System.Linq.Enumerable.SelectListIterator`2.ToList()\n   at SinavDegerlendirme.Api.Services.ReportCenterService.CurriculumAsync(Subject s, Nullable`1 departmentId) in /src/SinavDegerlendirme.Api/Services/ReportCenterService.cs:line 398", 1),
    (4, "PUT", "/api/exams/%d/grades", "", "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException: The database operation was expected to affect 1 row(s), but actually affected 0 row(s); data may have been modified or deleted since entities were loaded.\n   at Npgsql.EntityFrameworkCore.PostgreSQL.Update.Internal.NpgsqlModificationCommandBatch.ThrowAggregateUpdateConcurrencyExceptionAsync(RelationalDataReader reader, Int32 commandIndex, Int32 expectedRowsAffected, Int32 rowsAffected, CancellationToken cancellationToken)\n   at Microsoft.EntityFrameworkCore.DbContext.SaveChangesAsync(Boolean acceptAllChangesOnSuccess, CancellationToken cancellationToken)\n   at SinavDegerlendirme.Api.Services.ExamService.SaveGradesAsync(Exam exam, SaveGradesRequest req, Int32 userId) in /src/SinavDegerlendirme.Api/Services/ExamService.cs:line 702", 2),
]
exam_ids = [int(x[0]) for x in sql('select "Id" from "Exams" order by random() limit 200')]
n_err = 0
for kind, m, p, qs, detail, count in ERRS:
    for _ in range(count + R.randint(0, 2)):
        u = R.choice([x for x in users if x["role"] == kind or (kind == 6 and x["role"] in (0, 3))] or users)
        path = p % R.choice(exam_ids) if "%d" in p else p
        ins("ErrorLogs", ErrorNo="%08X" % R.getrandbits(32), At=rand_time(), Status=500, Code="UNEXPECTED", Method=m, Path=path, UserId=u["id"],
            Message="Sunucuda beklenmeyen bir hata oluştu. Sayfayı yenileyip tekrar deneyin; sürerse bu numarayı sistem sorumlusuna iletin.",
            Detail=detail + "\n" + MW, Query=qs or None, Ip="172.18.0.1", UserAgent=ua_of.get(u["id"]), UserName=u["name"], UserRole=ROLE_TR[u["role"]],
            TraceId=trace())
        n_err += 1
print("sunucu hatası:", n_err)

sql_exec("BEGIN;\n" + "\n".join(OUT) + "\nCOMMIT;")
print("eklenen satır:", len(OUT))
