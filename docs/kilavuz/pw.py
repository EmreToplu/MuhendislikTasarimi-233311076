"""Kılavuz ekran görüntüsü yardımcıları."""
import json, sys
sys.path.insert(0, "/home/claude/uretim")
import lib
lib.DB = "sinav_kilavuz"
from lib import user_token, sysadmin_token
def sql(q): return lib.sql(q, "sinav_kilavuz")
from playwright.sync_api import sync_playwright

UI = "http://localhost:5173"
PANEL = "http://localhost:5174"
OUT = "/home/claude/kilavuz/ekran/"

ROLE = {0: "Dean", 2: "Instructor", 3: "DepartmentHead", 4: "Assistant"}


def user(email):
    rows = sql('select "Id","FullName","Email","Role" from "Users" where "Email"=\'%s\'' % email)
    i, n, e, r = rows[0]
    return dict(id=int(i), name=n, email=e, role=ROLE[int(r)])


MARK_JS = """(el) => { el.dataset.kmark = '1'; el.style.outline = '3px solid #dc2626'; el.style.outlineOffset = '3px'; el.style.borderRadius = el.style.borderRadius || '6px'; }"""
UNMARK_JS = """() => document.querySelectorAll('[data-kmark]').forEach(el => { el.style.outline = ''; el.style.outlineOffset = ''; delete el.dataset.kmark; })"""


class Shooter:
    def __init__(self, p, w=1366, h=860):
        self.b = p.chromium.launch()
        self.w, self.h = w, h

    def page(self, email=None, sysadmin=False, extra=None):
        c = self.b.new_context(viewport={"width": self.w, "height": self.h}, locale="tr-TR", accept_downloads=True)
        js = ["localStorage.setItem('sd_tour_seen','1')"]
        if email:
            u = user(email)
            tok = user_token(u["id"], u["name"], u["email"], u["role"])
            js.append("localStorage.setItem('sd_token', %s)" % json.dumps(tok))
        if extra:
            js.append(extra)
        c.add_init_script("(() => { try { %s } catch (e) {} })()" % "; ".join(js))
        pg = c.new_page()
        if sysadmin:
            pg.goto(PANEL + "/")
            pg.evaluate("t => sessionStorage.setItem('sy_admin_token', t)", sysadmin_token(1))
        return pg

    @staticmethod
    def mark(loc):
        loc.first.evaluate(MARK_JS)

    @staticmethod
    def shot(pg, name, full=False, clip=None, locator=None):
        pg.wait_for_timeout(350)
        if locator is not None:
            locator.first.screenshot(path=OUT + name + ".png")
        else:
            pg.screenshot(path=OUT + name + ".png", full_page=full, clip=clip)
        pg.evaluate(UNMARK_JS)

    def close(self):
        self.b.close()
