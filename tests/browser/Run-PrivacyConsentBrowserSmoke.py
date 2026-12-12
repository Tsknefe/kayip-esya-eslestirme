"""Real Chromium + disposable API and SQLite; never contacts the presentation instance."""
import argparse
import contextlib
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import runpy
import secrets
import shutil
import sqlite3
import tempfile
import threading
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright

ROOT = Path(__file__).resolve().parents[2]
helper = runpy.run_path(str(ROOT / "tests/e2e/Run-PrivacyConsentReadSmoke.py"))
server, request, register, require = (helper[k] for k in ("server", "request", "register", "require"))
ROUTE = helper["ROUTE"]


class Static(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()


def patch_origin(ui, api):
    for relative in ("user-portal/app.js", "user-portal/index.html"):
        path = ui / relative
        source = path.read_text(encoding="utf-8")
        old = "http://127.0.0.1:5080"
        if source.count(old) != 1:
            raise RuntimeError("Unexpected preview API origin in " + relative)
        path.write_text(source.replace(old, api), encoding="utf-8")


def main(headed=False):
    with tempfile.TemporaryDirectory(prefix="ke-consent-browser-") as folder:
        temp = Path(folder)
        db = temp / "browser.db"
        ui = temp / "web"
        shutil.copytree(ROOT / "apps/admin-panel", ui)
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        email_a, email_b = "browser-a@example.test", "browser-b@example.test"
        with ThreadingHTTPServer(("127.0.0.1", 0), partial(Static, directory=str(ui))) as web:
            site = "http://127.0.0.1:" + str(web.server_port)
            thread = threading.Thread(target=web.serve_forever, daemon=True)
            thread.start()
            try:
                with server(temp, db, secret, "Development", "true", "true", frontend_origin=site) as api:
                    patch_origin(ui, api)
                    registration, _ = request(api, "/api/v1/auth/registration-documents", 200)
                    a = register(api, email_a, password, registration)
                    b = register(api, email_b, password, registration)
                    with sync_playwright() as p:
                        browser = p.chromium.launch(channel="chrome", headless=not headed)
                        try:
                            context = browser.new_context(viewport={"width": 1440, "height": 900})
                            allowed = {urlsplit(site).netloc, urlsplit(api).netloc}
                            context.route("**/*", lambda route: route.continue_()
                                if urlsplit(route.request.url).scheme == "http" and
                                urlsplit(route.request.url).netloc in allowed else route.abort())
                            page = context.new_page()
                            page.set_default_timeout(12000)
                            errors = []
                            page.on("pageerror", lambda error: errors.append(str(error)))
                            writes = []
                            page.on("request", lambda req: writes.append(req.url)
                                if req.method == "POST" and ROUTE in req.url else None)

                            def login(email):
                                page.goto(site + "/user-portal/")
                                page.locator("#login-identifier").fill(email)
                                page.locator('#login-form input[name="password"]').fill(password)
                                page.locator('#login-form button[type="submit"]').click()
                                page.locator('#section-nav [data-page="privacy"]').click()
                                panel = page.get_by_role("region", name="Taslak açık rıza tercihleri")
                                expect(panel.get_by_text("Sentetik tercih kaydı etkin.", exact=True)).to_be_visible()
                                return panel

                            def card(panel, title):
                                # Playwright evaluates has relative to each candidate card.
                                # The inner locator must not start at the outer privacy region.
                                result = panel.locator("section.panel").filter(
                                    has=page.get_by_role("heading", name=title, exact=True))
                                expect(result).to_have_count(1)
                                return result

                            panel = login(email_a)
                            titles = ["Yapay zekâ ile fotoğraf analizi", "Maskelenmiş fotoğraf paylaşımı",
                                      "Yaklaşık konum paylaşımı"]
                            expect(panel.get_by_text("Henüz tercih kaydı yok", exact=True)).to_have_count(3)
                            expect(panel.get_by_role("checkbox")).to_have_count(3)
                            for checkbox in panel.get_by_role("checkbox").all():
                                expect(checkbox).not_to_be_checked()
                            for button in panel.get_by_role("button", name="Test rızası ver", exact=True).all():
                                expect(button).to_be_disabled()
                            require(not writes, "opening privacy and unchecked controls made no writes")

                            first = card(panel, titles[0])
                            first.get_by_text("Amaç ve taslak belgeyi incele", exact=True).click()
                            expect(first.get_by_text("Belge sürümü: review-draft-v2", exact=True)).to_be_visible()
                            first.get_by_role("checkbox").focus()
                            first.get_by_role("checkbox").press("Space")
                            expect(first.get_by_role("button", name="Test rızası ver", exact=True)).to_be_enabled()
                            with page.expect_response(lambda r: r.url == api + ROUTE + "/1/grant"
                                                      and r.request.method == "POST") as result:
                                first.get_by_role("button", name="Test rızası ver", exact=True).click()
                            require(result.value.status == 200, "keyboard confirmation and real grant HTTP 200")
                            expect(first.get_by_text("Verildi (test kaydı)", exact=True)).to_be_visible()
                            expect(panel.get_by_text("Henüz tercih kaydı yok", exact=True)).to_have_count(2)

                            # Non-default preview port deliberately disables local session storage.
                            # Reload then authenticate again to verify persisted state from the server.
                            panel = login(email_a)
                            first = card(panel, titles[0])
                            expect(first.get_by_text("Verildi (test kaydı)", exact=True)).to_be_visible()
                            with page.expect_response(lambda r: r.url == api + ROUTE + "/1/withdraw"
                                                      and r.request.method == "POST") as result:
                                first.get_by_role("button", name="Test rızasını geri çek", exact=True).click()
                            require(result.value.status == 200, "real withdrawal HTTP 200")
                            expect(first.get_by_text("Geri çekildi (test kaydı)", exact=True)).to_be_visible()
                            first.get_by_role("button", name="İşlem geçmişini göster").click()
                            expect(first.get_by_text("Geri çekildi ·", exact=False)).to_be_visible()
                            expect(first.get_by_text("Verildi ·", exact=False)).to_be_visible()
                            require(len(writes) == 2, "exactly two explicit mutation requests")

                            # Create a stale browser revision via a separate authenticated request.
                            docs, _ = request(api, ROUTE + "/documents", 200, a)
                            doc = next(d for d in docs["documents"] if d["purpose"] == "LocalPhotoAnalysis")
                            body = {"expectedRevision":2, "documentVersion":doc["version"],
                                    "documentSha256":doc["sha256"], "confirmed":True}
                            request(api, ROUTE + "/1/grant", 200, a, body)
                            first.get_by_role("checkbox").check()
                            with page.expect_response(lambda r: r.url == api + ROUTE + "/1/grant"
                                                      and r.request.method == "POST") as conflict:
                                first.get_by_role("button", name="Test rızası ver", exact=True).click()
                            require(conflict.value.status == 409, "stale UI revision HTTP 409")
                            expect(panel.get_by_text("Kayıt veya belge değişti.", exact=False)).to_be_visible()
                            expect(first.get_by_text("Verildi (test kaydı)", exact=True)).to_be_visible()
                            require(len(writes) == 3, "conflict refresh did not replay the write")

                            panel = login(email_b)
                            expect(panel.get_by_text("Henüz tercih kaydı yok", exact=True)).to_have_count(3)
                            card(panel,titles[0]).get_by_role("button", name="İşlem geçmişini göster").click()
                            expect(panel.get_by_text("Henüz işlem geçmişi yok.", exact=True)).to_be_visible()
                            require(not errors, "no uncaught browser JavaScript errors")
                            other, _ = request(api, ROUTE + "/", 200, b)
                            require(all(s["revision"] == 0 for s in other["states"]), "second account isolated")
                        finally:
                            browser.close()
                    with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as conn:
                        rows = conn.execute('SELECT "Purpose","Revision","Action" FROM "PrivacyConsentEvents" ORDER BY "Revision"').fetchall()
                        require(rows == [(1,1,1),(1,2,2),(1,3,1)], "exact persisted ledger")
            finally:
                web.shutdown()
                thread.join(timeout=5)
    print("PHASE 6.04 ISOLATED REAL BROWSER PASSED", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--headed", action="store_true")
    main(parser.parse_args().headed)
