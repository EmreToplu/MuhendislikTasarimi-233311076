# Sahte Bologna sunucusu (yönetim testi): klasörü 80. bağlantı noktasında sunar, ders ayrıntılarında gecikme ekler
# (gerçek sitedeki gibi sırayla işler). Kullanım: python3 bologna_yavas.py <gecikme_sn> <klasör>
import http.server, socketserver, time, threading, sys, functools
lock = threading.Lock()
delay = float(sys.argv[1]) if len(sys.argv) > 1 else 0.3
root = sys.argv[2] if len(sys.argv) > 2 else "tests/yonetim/veri/bologna"
class H(http.server.SimpleHTTPRequestHandler):
    def do_GET(self):
        if "IDersAyrinti" in self.path:
            with lock:
                time.sleep(delay)
        super().do_GET()
    def log_message(self, *a): pass
class S(socketserver.ThreadingMixIn, http.server.HTTPServer): daemon_threads = True
S(("0.0.0.0", 80), functools.partial(H, directory=root)).serve_forever()
