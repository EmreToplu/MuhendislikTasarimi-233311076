"""Açık kalan Chromium'a (9222) bağlanır; sayfa ve durum betikler arasında korunur.
Kullanım: python3 run.py '<python kodu>'  (pg, sh, mark, go, as_user, panel kullanılabilir)"""
import json, sys
from playwright.sync_api import sync_playwright
import pw

OUT = pw.OUT
UI, PANEL = pw.UI, pw.PANEL


def main(code):
    with sync_playwright() as p:
        b = p.chromium.connect_over_cdp("http://localhost:9222")
        ctx = b.contexts[0]
        pg = ctx.pages[0] if ctx.pages else ctx.new_page()
        pg.set_viewport_size({"width": 1366, "height": 860})

        def mark(loc):
            loc.first.evaluate(pw.MARK_JS)

        def sh(name, full=False, locator=None, wait=400):
            pg.wait_for_timeout(wait)
            if locator is not None:
                locator.first.screenshot(path=OUT + name + ".png")
            else:
                pg.screenshot(path=OUT + name + ".png", full_page=full)
            pg.evaluate(pw.UNMARK_JS)
            print("ekran:", name)

        def go(path, wait=2500):
            pg.goto(path if path.startswith("http") else UI + path)
            pg.wait_for_timeout(wait)

        def as_user(email, path="/panel"):
            u = pw.user(email)
            tok = pw.user_token(u["id"], u["name"], u["email"], u["role"])
            if not pg.url.startswith(UI):
                pg.goto(UI + "/giris"); pg.wait_for_timeout(500)
            pg.evaluate("t => { localStorage.setItem('sd_token', t); localStorage.setItem('sd_tour_seen','1'); }", tok)
            go(path)

        def panel(path="/"):
            pg.goto(PANEL + "/"); pg.wait_for_timeout(500)
            pg.evaluate("t => sessionStorage.setItem('sy_admin_token', t)", pw.sysadmin_token(1))
            go(PANEL + path)

        def text(sel="main"):
            return pg.locator(sel).first.inner_text()

        env = dict(pg=pg, sh=sh, mark=mark, go=go, as_user=as_user, panel=panel, text=text, UI=UI, PANEL=PANEL,
                   G="/home/claude/kilavuz/girdi/")
        exec(code, env)


if __name__ == "__main__":
    main(open(sys.argv[1]).read() if sys.argv[1].endswith(".py") else sys.argv[1])
