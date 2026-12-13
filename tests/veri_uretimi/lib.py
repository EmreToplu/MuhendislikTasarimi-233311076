"""Veri üretimi ortak araçları: belirteç imzalama, API istemcisi, zaman eşlemesi, veritabanı sorgusu."""
import base64, datetime as dt, hashlib, hmac, http.client, io, json, os, subprocess, threading, time, uuid, urllib.parse

JWT_KEY = "test-anahtari-en-az-32-karakter-olmali-0123456789"   # tests/araclar/api.sh ile aynı
ISSUER = "SinavDegerlendirme"
BASE = ("localhost", 5000)
TR = dt.timezone(dt.timedelta(hours=3))


def b64u(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()


def jwt(claims, key, aud):
    now = int(time.time())
    payload = dict(claims, iss=ISSUER, aud=aud, exp=now + 8 * 3600, iat=now)
    h = b64u(json.dumps({"alg": "HS256", "typ": "JWT"}).encode())
    p = b64u(json.dumps(payload, ensure_ascii=False).encode())
    s = b64u(hmac.new(key, (h + "." + p).encode(), hashlib.sha256).digest())
    return h + "." + p + "." + s


NS = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/"
ROLE = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role"


def user_token(uid, name, email, role, must_change=False):
    return jwt({NS + "nameidentifier": str(uid), NS + "name": name, NS + "emailaddress": email, ROLE: role,
                "mcp": "1" if must_change else "0"}, JWT_KEY.encode(), ISSUER)


def sysadmin_token(sa_id=1):
    key = hashlib.sha256((JWT_KEY + "|yonetim-paneli").encode()).digest()
    return jwt({"sa_id": str(sa_id), NS + "name": "Sistem yöneticisi: Sistem Yöneticisi", "mcp": "0"}, key, ISSUER + ".Yonetim")


class ApiError(Exception):
    def __init__(self, method, path, status, body):
        super().__init__("%s %s -> %s %s" % (method, path, status, body[:400]))
        self.status, self.body = status, body


_local = threading.local()


def _conn():
    c = getattr(_local, "c", None)
    if c is None:
        c = _local.c = http.client.HTTPConnection(*BASE, timeout=300)
    return c


UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{v}.0.0.0 Safari/537.36"


class Api:
    def __init__(self, token, ua=None, ip=None):
        self.token, self.ua = token, ua or UA.format(v=141)
        self.ip = ip

    def call(self, method, path, body=None, files=None, expect=(200, 201, 204), raw=False):
        headers = {"Authorization": "Bearer " + self.token, "User-Agent": self.ua}
        if self.ip:
            headers["X-Forwarded-For"] = self.ip
        data = None
        if files is not None:
            boundary = "----uretim" + uuid.uuid4().hex
            buf = io.BytesIO()
            for field, (fname, content, ctype) in files:
                buf.write(("--%s\r\nContent-Disposition: form-data; name=\"%s\"; filename=\"%s\"\r\nContent-Type: %s\r\n\r\n"
                           % (boundary, field, fname, ctype)).encode("utf-8"))
                buf.write(content)
                buf.write(b"\r\n")
            buf.write(("--%s--\r\n" % boundary).encode())
            data = buf.getvalue()
            headers["Content-Type"] = "multipart/form-data; boundary=" + boundary
        elif body is not None:
            data = json.dumps(body, ensure_ascii=False).encode("utf-8")
            headers["Content-Type"] = "application/json"
        for attempt in range(3):
            try:
                c = _conn()
                c.request(method, path, body=data, headers=headers)
                r = c.getresponse()
                raw_body = r.read()
                break
            except (http.client.HTTPException, ConnectionError, OSError):
                _local.c = None
                if attempt == 2:
                    raise
                time.sleep(1)
        if expect and r.status not in expect:
            raise ApiError(method, path, r.status, raw_body.decode("utf-8", "replace"))
        if raw:
            return r.status, raw_body
        if not raw_body:
            return None
        try:
            return json.loads(raw_body.decode("utf-8"))
        except ValueError:
            return raw_body

    def get(self, p, **kw): return self.call("GET", p, **kw)
    def post(self, p, body=None, **kw): return self.call("POST", p, body if body is not None else ({} if "files" not in kw else None), **kw)
    def put(self, p, body=None, **kw): return self.call("PUT", p, body, **kw)
    def delete(self, p, **kw): return self.call("DELETE", p, **kw)


# ---------------------------------------------------------------------------------------------- zaman eşlemesi
class Clock:
    """
    API'nin yazdığı her zaman damgası gerçek saattir. Her işlem dilimi için (gerçek başlangıç, gerçek bitiş) → (benzetim başlangıç,
    benzetim bitiş) kaydedilir; sonunda bütün tablolardaki zamanlar bu eşlemeyle geçmişe taşınır (eslestir.py).
    """
    def __init__(self, path):
        self.path = path
        self.lock = threading.Lock()

    def slice(self, sim_start, sim_end):
        return _Slice(self, sim_start, sim_end)

    def write(self, r0, r1, s0, s1):
        with self.lock, open(self.path, "a") as f:
            f.write(json.dumps([r0, r1, s0.astimezone(dt.timezone.utc).isoformat(), s1.astimezone(dt.timezone.utc).isoformat()]) + "\n")


class _Slice:
    def __init__(self, clock, s0, s1):
        self.clock, self.s0, self.s1 = clock, s0, s1

    def __enter__(self):
        time.sleep(0.002)
        self.r0 = dt.datetime.now(dt.timezone.utc).isoformat()
        return self

    def __exit__(self, *a):
        r1 = dt.datetime.now(dt.timezone.utc).isoformat()
        self.clock.write(self.r0, r1, self.s0, self.s1)
        time.sleep(0.002)


# ---------------------------------------------------------------------------------------------- veritabanı
DB = "sinav_uretim"


def sql(q, db=None):
    out = subprocess.run(["psql", "-h", "localhost", "-U", "postgres", "-d", db or DB, "-qtAF", "\t", "-v", "ON_ERROR_STOP=1", "-c", q],
                         capture_output=True, text=True, env={"PGPASSWORD": "postgres", "PATH": "/usr/bin:/bin"})
    if out.returncode != 0:
        raise RuntimeError(out.stderr)
    return [l.split("\t") for l in out.stdout.splitlines() if l != ""]


def sql_exec(script, db=None):
    out = subprocess.run(["psql", "-h", "localhost", "-U", "postgres", "-d", db or DB, "-q", "-v", "ON_ERROR_STOP=1"], input=script,
                         capture_output=True, text=True, env={"PGPASSWORD": "postgres", "PATH": "/usr/bin:/bin"})
    if out.returncode != 0:
        raise RuntimeError(out.stderr[-3000:])
    return out.stdout


def tr(y, m, d, h=10, mi=0):
    return dt.datetime(y, m, d, h, mi, tzinfo=TR)
