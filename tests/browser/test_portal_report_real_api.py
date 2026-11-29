"""Create reports through the real portal and a disposable loopback API."""

import json
import os
import secrets
import socket
import subprocess
import tempfile
import threading
import time
import unittest
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from urllib.error import URLError
from urllib.request import Request, urlopen

from playwright.sync_api import expect, sync_playwright

from test_admin_panel_real_api import StaticHandler, UI_DIR

# The local portal's existing development API URL and CSP use this port.
API = "http://127.0.0.1:5080"


def call(path, body=None, token=None, expected=200):
    headers = {"Accept": "application/json"}
    if token is not None:
        headers["Authorization"] = "Bearer " + token
    if body is not None:
        headers["Content-Type"] = "application/json"
    request = Request(API + path, headers=headers,
                      data=json.dumps(body).encode() if body is not None else None)
    with urlopen(request, timeout=8) as response:
        if response.status != expected:
            raise AssertionError(f"{path}: expected {expected}, received {response.status}")
        return json.load(response)


@unittest.skipUnless(os.environ.get("ADMIN_REAL_API_DLL"), "Set ADMIN_REAL_API_DLL to run the isolated API")
class PortalReportRealApiTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="campus-portal-report-")
        self.addCleanup(temp.cleanup)
        ui = ThreadingHTTPServer(("127.0.0.1", 0), partial(StaticHandler, directory=str(UI_DIR)))
        self.addCleanup(ui.server_close)
        threading.Thread(target=ui.serve_forever, daemon=True).start()
        self.addCleanup(ui.shutdown)
        self.site = f"http://127.0.0.1:{ui.server_port}"

        # Never contact a service already occupying the portal's local API port.
        with socket.socket() as probe:
            probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            try:
                probe.bind(("127.0.0.1", 5080))
            except OSError as error:
                self.fail(f"The isolated portal API port is unavailable: {error}")
        env = {
            "PATH": os.defpath,
            "HOME": temp.name,
            "TMPDIR": temp.name,
            "ASPNETCORE_ENVIRONMENT": "Development",
            "ASPNETCORE_URLS": API,
            "Database__Provider": "Sqlite",
            "ConnectionStrings__Default": f"Data Source={Path(temp.name) / 'portal-test.db'}",
            "Jwt__Secret": secrets.token_hex(48),
            "Jwt__Issuer": "CampusPortalBrowserTest",
            "Jwt__Audience": "CampusPortalBrowserTest",
            "PhotoStorage__Root": str(Path(temp.name) / "photos"),
            "Cors__AllowedOrigins__0": self.site,
            "StudentApplications__EnableDraftRegistration": "true",
            "LocalAi__Enabled": "false",
            "RabbitMq__Enabled": "false",
            "Redis__Enabled": "false",
            "Elasticsearch__Enabled": "false",
            "Observability__Enabled": "false",
        }
        log = (Path(temp.name) / "api.log").open("wb")
        self.addCleanup(log.close)
        process = subprocess.Popen(
            [os.environ.get("ADMIN_DOTNET", "dotnet"), str(Path(os.environ["ADMIN_REAL_API_DLL"]).resolve())],
            cwd=temp.name, env=env, stdout=log, stderr=subprocess.STDOUT,
        )
        self.addCleanup(self.stop, process)
        for _ in range(75):
            if process.poll() is not None:
                self.fail("The isolated portal API exited during startup")
            try:
                call("/health")
                break
            except (URLError, TimeoutError):
                time.sleep(.2)
        else:
            self.fail("The isolated portal API did not become healthy")

    @staticmethod
    def stop(process):
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()

    def test_unknown_category_is_saved_without_ai_and_suggestions_remain_optional(self):
        documents = call("/api/v1/auth/student-registration-documents")
        account = {"email": "portal-report@example.test", "password": secrets.token_hex(18)}
        call("/api/v1/auth/register", {
            **account, "displayName": "Sentetik Portal",
            "privacyAcknowledged": True, "termsAccepted": True,
            "privacyNoticeVersion": documents["privacyNotice"]["version"],
            "privacyNoticeSha256": documents["privacyNotice"]["sha256"],
            "termsVersion": documents["terms"]["version"], "termsSha256": documents["terms"]["sha256"],
        }, expected=202)

        with sync_playwright() as playwright:
            executable = os.environ.get("ADMIN_BROWSER_EXECUTABLE")
            browser = playwright.chromium.launch(**(
                {"executable_path": executable} if executable else {"channel": "chrome"}))
            try:
                page = browser.new_page()
                page.set_default_timeout(8000)
                requests = []
                page.on("request", lambda request: requests.append(request.url))
                page.goto(self.site + "/user-portal/")
                page.locator("#login-identifier").fill(account["email"])
                page.locator('#login-form input[name="password"]').fill(account["password"])
                page.locator('#login-form button[type="submit"]').click()
                nav = page.locator("#section-nav")
                nav.get_by_role("button", name="Yeni ilan", exact=True).click()
                form = page.locator("#new-report")
                title = form.get_by_role("textbox", name="Eşya adı")
                category = form.get_by_role("textbox", name="Kategori", exact=True)
                unknown = form.get_by_role("checkbox", name="Kategoriyi bilmiyorum")
                next_step = form.get_by_role("button", name="Devam et")
                title.fill("Siyah fare altlığımı kaybettim")
                next_step.click()
                expect(category).to_be_focused()
                category.fill("Elle girilen kategori")
                unknown.focus()
                unknown.press("Space")
                expect(unknown).to_be_checked()
                expect(category).to_be_disabled()
                nav.get_by_role("button", name="Yeni ilan", exact=True).click()
                expect(unknown).to_be_checked()
                unknown.uncheck()
                expect(category).to_have_value("Elle girilen kategori")
                unknown.check()
                next_step.click()
                form.get_by_role("textbox", name="Konum").fill("Kampüs merkez kütüphanesi")
                next_step.click()
                expect(form.locator(".cj-review")).to_contain_text("Belirtilmemiş")
                page.once("dialog", lambda dialog: dialog.accept())
                with page.expect_response(lambda response:
                                          response.url == API + "/api/v1/reports/"
                                          and response.request.method == "POST") as created_response:
                    form.get_by_role("button", name="Gizlilik kontrolü ve ilanı kaydet").click()
                self.assertEqual(201, created_response.value.status)
                created = created_response.value.json()
                self.assertEqual("Belirtilmemiş", created["category"])
                expect(page.get_by_role("heading", name="İlan kaydedildi")).to_be_visible()
                self.assertIn(API + "/api/v1/assistant/privacy-check", requests)
                self.assertNotIn(API + "/api/v1/reports/category-suggestion", requests)
                self.assertNotIn(API + "/api/v1/assistant/draft", requests)
                token = call("/api/v1/auth/token", account)["accessToken"]
                saved = call("/api/v1/reports/" + created["id"], token=token)
                self.assertEqual("Belirtilmemiş", saved["category"])

                nav.get_by_role("button", name="Yeni ilan", exact=True).click()
                title.fill("Telefonumun kılıfını kaybettim")
                unknown.check()
                form.get_by_role("button", name="Başlıktan kategori öner").click()
                expect(form.get_by_text("Önerilen kategori: Telefon Kılıfı", exact=False)).to_be_visible()
                expect(unknown).to_be_checked()
                form.get_by_role("button", name="Öneriyi kategoriye uygula").click()
                expect(unknown).not_to_be_checked()
                expect(category).to_have_value("Telefon Kılıfı")

                nav.get_by_role("button", name="İlanlarım", exact=True).click()
                page.locator(".journey-report-summary").click()
                page.get_by_text("Gizlilik ve maskeleme", exact=True).click()
                privacy_path = f"{API}/api/v1/reports/{created['id']}/photo/privacy-check"
                page.get_by_role("button", name="Fotoğraf gizliliğini denetle").click()
                self.assertNotIn(privacy_path, requests)
                with page.expect_response(lambda response: response.url == privacy_path
                                          and response.request.method == "POST") as privacy:
                    page.get_by_role("button", name="Denetimi başlat").click()
                self.assertEqual(503, privacy.value.status)
                expect(page.locator("#notice")).to_contain_text("Fotoğraf güvenli sayılmıyor")

                nav.get_by_role("button", name="Kampüs haritası", exact=True).click()
                location_list = page.get_by_role("button", name="Konum listesi")
                expect(location_list).to_have_attribute("aria-pressed", "true")
                page.once("dialog", lambda dialog: dialog.dismiss())
                page.get_by_role("button", name="Haritayı aç (OpenStreetMap)").click()
                expect(location_list).to_have_attribute("aria-pressed", "true")
                self.assertIn(API + "/api/v1/reports/map-pins", requests)
                self.assertFalse(any("tile.openstreetmap.org" in url for url in requests))
            finally:
                browser.close()
