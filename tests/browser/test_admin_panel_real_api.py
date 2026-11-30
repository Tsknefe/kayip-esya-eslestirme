"""Phase 4 with a real ASP.NET Core API and disposable SQLite.

Set ADMIN_REAL_API_DLL to an already built KayipEsya.Api.dll. Optional settings
are ADMIN_DOTNET, ADMIN_BROWSER_EXECUTABLE and ADMIN_SCREENSHOTS. The API only
listens on loopback and each run generates its own accounts, signing key and DB.
"""
from __future__ import annotations

import json
import os
import re
import secrets
import signal
import subprocess
import tempfile
import threading
import time
import unittest
from datetime import datetime, timezone
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

from playwright.sync_api import Error, expect, sync_playwright

from registration_fixture import registration_evidence

UI_DIR = Path(__file__).resolve().parents[2] / "apps" / "admin-panel"


class StaticHandler(SimpleHTTPRequestHandler):
    def log_message(self, *_args):
        pass


def wait_for_api(process, log_path):
    for _ in range(75):
        if process.poll() is not None:
            raise RuntimeError("Isolated API exited during startup")
        # This process must report its own loopback bind before the fixture sends any requests.
        bound = re.search(r"Now listening on: (http://127\.0\.0\.1:[0-9]+)", log_path.read_text(errors="replace"))
        if bound is not None:
            api = bound.group(1)
            try:
                with urlopen(api + "/health", timeout=.3) as response:
                    if response.status == 200:
                        return api
            except (URLError, TimeoutError):
                pass
        time.sleep(.2)
    raise TimeoutError("Isolated API did not become healthy")


@unittest.skipUnless(os.environ.get("ADMIN_REAL_API_DLL"), "Set ADMIN_REAL_API_DLL to run the isolated API")
class AdminRealApiTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="campus-admin-browser-")
        self.addCleanup(temporary.cleanup)
        self.temp = Path(temporary.name)
        ui = ThreadingHTTPServer(("127.0.0.1", 0), partial(StaticHandler, directory=str(UI_DIR)))
        self.addCleanup(ui.server_close)
        threading.Thread(target=ui.serve_forever, daemon=True).start()
        self.addCleanup(ui.shutdown)
        self.site = f"http://127.0.0.1:{ui.server_port}"
        self.env = {
            "PATH": os.defpath,
            "HOME": temporary.name,
            "TMPDIR": temporary.name,
            "ASPNETCORE_ENVIRONMENT": "Development",
            "ASPNETCORE_URLS": "http://127.0.0.1:0",
            "StudentApplications__EnableDraftRegistration": "true",
            "Database__Provider": "Sqlite",
            "ConnectionStrings__Default": f"Data Source={self.temp / 'admin-test.db'}",
            "Jwt__Secret": secrets.token_hex(48),
            "Jwt__Issuer": "CampusAdminBrowserTest",
            "Jwt__Audience": "CampusAdminBrowserTest",
            "PhotoStorage__Root": str(self.temp / "photos"),
            "Cors__AllowedOrigins__0": self.site,
            "LocalAi__Enabled": "false",
            "RabbitMq__Enabled": "false",
            "Redis__Enabled": "false",
            "Elasticsearch__Enabled": "false",
            "Observability__Enabled": "false",
        }
        self.api_starts = 0
        self.start_api()
        self.evidence = registration_evidence(self.call)
        self.accounts = {}
        for name in ("bootstrap", "administrator", "moderator", "staff", "visitor"):
            email = name + "@test.invalid"
            password = secrets.token_hex(18)
            body = {"email": email, "password": password, "displayName": f"Sentetik {name.title()}"}
            self.call("/api/v1/auth/register", "POST", {**body, **self.evidence}, expected=202)
            login = self.call("/api/v1/auth/token", "POST", {"email": email, "password": password})
            token = login["accessToken"]
            identity = self.call("/api/v1/auth/me", token=token)
            self.accounts[name] = (email, password, token, identity["id"])
        self.stop_api(self.process)
        self.env["Admin__UserIds__0"] = self.accounts["bootstrap"][3]
        self.start_api()
        for name, role in (("administrator", "Administrator"), ("moderator", "Moderator"), ("staff", "Staff")):
            target = self.accounts[name][3]
            self.auth("bootstrap", f"/api/v1/admin/users/{target}/role", "PUT", {"role": role})

    def start_api(self):
        command = [os.environ.get("ADMIN_DOTNET", "dotnet"), str(Path(os.environ["ADMIN_REAL_API_DLL"]).resolve())]
        self.api_starts += 1
        log_path = self.temp / f"api-{self.api_starts}.log"
        log = log_path.open("wb")
        self.addCleanup(log.close)
        self.process = subprocess.Popen(command, cwd=self.temp, env=self.env, stdout=log, stderr=log)
        self.addCleanup(self.stop_api, self.process)
        self.api = wait_for_api(self.process, log_path)

    @staticmethod
    def stop_api(process):
        if process.poll() is None:
            process.send_signal(signal.SIGINT)
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()

    def call(self, path, method="GET", body=None, token=None, expected=200, rate_limited=False):
        header = {"Accept": "application/json"}
        if token:
            header["Authorization"] = "Bearer " + token
        if body is not None:
            header["Content-Type"] = "application/json"
        request = Request(self.api + path, method=method, headers=header,
                          data=json.dumps(body).encode() if body is not None else None)
        try:
            response = urlopen(request, timeout=8)
        except HTTPError as error:
            response = error
        with response:
            self.assertEqual(response.code, expected, f"{method} {path}")
            if rate_limited:
                self.assertGreater(int(response.headers["Retry-After"]), 0)
            if "application/json" in response.headers.get("Content-Type", ""):
                return json.load(response)
            return None

    def auth(self, role, path, method="GET", body=None, expected=200):
        return self.call(path, method, body, self.accounts[role][2], expected)

    def seed(self):
        attrs = {"title": "Sentetik kampüs çantası", "category": "Aksesuar", "color": "Siyah",
                 "description": "Sentetik çanta ve kumaş askı.", "locationText": "Kampüs kütüphanesi",
                 "occurredAt": datetime.now(timezone.utc).isoformat()}
        lost = self.auth("visitor", "/api/v1/reports/", "POST", {**attrs, "reportType": "Lost"}, 201)
        found = self.auth("staff", "/api/v1/reports/", "POST", {**attrs, "reportType": "Found"}, 201)
        claim = self.auth("visitor", "/api/v1/claims/", "POST",
                          {"lostReportId": lost["id"], "foundReportId": found["id"]}, 201)
        case = self.auth("staff", "/api/v1/moderation/flags", "POST",
                         {"targetType": "Report", "targetId": lost["id"],
                          "reason": "IncorrectInformation", "note": "Sentetik inceleme dosyası."}, 201)
        return lost["id"], claim["id"], case["id"]

    def page(self, browser, role, width=1440):
        context = browser.new_context(viewport={"width": width, "height": 980},
                                      has_touch=width <= 390, is_mobile=width <= 390,
                                      reduced_motion="reduce" if width == 390 else "no-preference")
        page = context.new_page()
        page.set_default_timeout(8000)
        page.on("pageerror", lambda error: self.browser_faults.append(str(error)))
        def console(message):
            text = message.text.lower()
            expected_http = "failed to load resource" in text and ("403" in text or "409" in text)
            if "content security policy" in text or (message.type == "error" and not expected_http):
                self.browser_faults.append(message.text)
        page.on("console", console)
        def local_only(route):
            if route.request.url.startswith((self.site + "/", self.api + "/")):
                route.continue_()
            else:
                self.browser_faults.append("Unexpected external network request")
                route.abort()
        page.route("**/*", local_only)
        page.goto(self.site)
        email, password, _, _ = self.accounts[role]
        page.locator(".admin-api-settings").evaluate("element => { element.open = true; }")
        page.locator("#api-url").fill(self.api)
        page.locator("#email").fill(email)
        page.locator("#password").fill(password)
        page.locator("#login-button").click()
        if role == "visitor":
            expect(page.locator("#login-error")).to_contain_text("yetkiniz")
            expect(page.locator("#app-shell")).to_be_hidden()
        else:
            expect(page.locator(".metric")).to_have_count(8)
        return page

    @staticmethod
    def go(page, name):
        toggle = page.locator("#menu-toggle")
        if toggle.is_visible() and toggle.get_attribute("aria-expanded") == "false":
            if page.viewport_size["width"] <= 390:
                toggle.tap()
            else:
                toggle.click()
        page.locator("#menu").get_by_role("button", name=name, exact=True).click()
        expect(page.locator("#view-content")).to_have_attribute("aria-busy", "false")

    def screenshot(self, page, name, width):
        directory = os.environ.get("ADMIN_SCREENSHOTS")
        if directory and width in (390, 1440):
            target = Path(directory)
            target.mkdir(exist_ok=True, parents=True)
            expect(page.locator("#sign-in")).to_be_hidden()
            self.assertEqual(page.locator("#password").input_value(), "")
            page.screenshot(path=str(target / f"{name}-{width}.png"), full_page=True, animations="disabled")

    def test_registration_evidence_rate_limit_and_production_gate(self):
        # The API restarted after seeding accounts, so this process has a fresh IP quota.
        register = "/api/v1/auth/register"
        student_register = "/api/v1/auth/student-register"
        candidate = {"email": "gates@test.invalid", "password": secrets.token_hex(18),
                     "displayName": "Sentetik kapı", "studentNumber": "202611300001"}
        for path in (register, student_register):
            for field in ("privacyAcknowledged", "termsAccepted"):
                self.call(path, "POST", {**candidate, **self.evidence, field: False}, expected=400)
            field = "privacyNoticeVersion" if path == register else "termsSha256"
            self.call(path, "POST", {**candidate, **self.evidence, field: "stale"}, expected=409)
        # Both routes consume the same 12-request registration quota.
        for _ in range(6):
            self.call(register, "POST", candidate, expected=400)
        self.call(student_register, "POST", {**candidate, **self.evidence}, expected=429, rate_limited=True)

        self.stop_api(self.process)
        self.env.pop("StudentApplications__EnableDraftRegistration")
        self.start_api()
        self.call("/api/v1/auth/registration-documents", expected=503)
        self.call(register, "POST", {**candidate, **self.evidence}, expected=503)
        self.call(student_register, "POST", {**candidate, **self.evidence}, expected=503)

        self.stop_api(self.process)
        self.env["ASPNETCORE_ENVIRONMENT"] = "Production"
        self.env["StudentApplications__EnableDraftRegistration"] = "true"
        self.start_api()
        for path in ("/api/v1/auth/registration-documents", "/api/v1/auth/student-registration-documents"):
            self.call(path, expected=503)
        for path in (register, student_register):
            self.call(path, "POST", {**candidate, **self.evidence}, expected=503)
        self.call("/api/v1/auth/token", "POST",
                  {"email": candidate["email"], "password": candidate["password"]}, expected=401)
        self.call("/api/v1/auth/student-token", "POST",
                  {"studentNumber": candidate["studentNumber"], "password": candidate["password"]}, expected=401)
        self.assertEqual([], self.auth("bootstrap", "/api/v1/admin/student-applications"))

    def test_student_decision_history_is_bootstrap_only_and_excludes_applicant_data(self):
        audit = "/api/v1/admin/student-application-decisions"
        self.call(audit, expected=401)
        for role in ("administrator", "moderator", "staff", "visitor"):
            self.auth(role, audit, expected=403)
        header, payload, signature = self.accounts["bootstrap"][2].split(".")
        corrupted_signature = ("A" if signature[0] != "A" else "B") + signature[1:]
        self.call(audit, token=".".join((header, payload, corrupted_signature)), expected=401)
        self.assertEqual([], self.auth("bootstrap", audit))

        for index in range(3):
            self.call("/api/v1/auth/student-register", "POST", {
                "email": f"student-audit-{index}@test.invalid", "password": secrets.token_hex(18),
                "displayName": f"Sentetik başvuran {index}", "studentNumber": f"20261130{index:04d}",
                **self.evidence,
            }, expected=202)
        records = self.auth("bootstrap", "/api/v1/admin/student-applications?status=pending")
        ids = {row["displayName"]: row["id"] for row in records}
        approved, rejected, pending = (ids[f"Sentetik başvuran {index}"] for index in range(3))
        path = f"/api/v1/admin/student-applications/{approved}/decision"
        self.auth("administrator", path, "PUT",
                  {"decision": "approve", "identityVerified": True, "applicantControlVerified": True}, 403)
        self.auth("bootstrap", path, "PUT",
                  {"decision": "approve", "identityVerified": True}, 400)
        self.auth("bootstrap", path, "PUT",
                  {"decision": "approve", "identityVerified": True, "applicantControlVerified": True})
        self.auth("bootstrap", f"/api/v1/admin/student-applications/{rejected}/decision", "PUT",
                  {"decision": "reject", "reasonCode": "not_eligible"})

        rows = self.auth("bootstrap", audit)
        self.assertEqual([rejected, approved], [row["applicationId"] for row in rows])
        self.assertNotIn(pending, [row["applicationId"] for row in rows])
        for row, status, reason in zip(rows, ("Rejected", "Approved"), ("not_eligible", "verified")):
            self.assertEqual({"applicationId", "status", "reviewedAtUtc", "reviewedByUserId",
                              "reviewerDisplayName", "decisionReasonCode"}, set(row))
            self.assertEqual(status, row["status"])
            self.assertEqual(reason, row["decisionReasonCode"])
            self.assertEqual(self.accounts["bootstrap"][3], row["reviewedByUserId"])
            self.assertEqual("Sentetik Bootstrap", row["reviewerDisplayName"])
            self.assertTrue(row["reviewedAtUtc"])
        self.assertEqual(rows[1:], self.auth("bootstrap", audit + "?offset=1&limit=1"))
        self.auth("bootstrap", audit + "?limit=101", expected=400)
        self.auth("administrator", audit, expected=403)

    def test_role_boundaries_operational_flows_and_viewports(self):
        report, claim, case = self.seed()
        root = "/api/v1/admin"
        self.auth("visitor", root + "/summary", expected=403)
        self.auth("staff", root + "/moderation", expected=403)
        self.auth("staff", root + "/users", expected=403)
        self.auth("moderator", root + "/audit", expected=403)
        self.auth("moderator", root + "/visibility-audit", expected=403)
        self.auth("administrator", root + "/users/" + self.accounts["staff"][3] + "/role",
                  "PUT", {"role": "User"}, 403)
        self.browser_faults = []
        with sync_playwright() as playwright:
            options = {"executable_path": os.environ["ADMIN_BROWSER_EXECUTABLE"]} if os.environ.get("ADMIN_BROWSER_EXECUTABLE") else {"channel": "chrome"}
            browser = playwright.chromium.launch(headless=True, **options)
            try:
                self.page(browser, "visitor").close()
                staff = self.page(browser, "staff")
                expect(staff.locator('#menu [data-view="moderation"]')).to_be_hidden()
                expect(staff.locator('#menu [data-view="users"]')).to_be_hidden()
                moderator = self.page(browser, "moderator")
                expect(moderator.locator('#menu [data-view="audit"]')).to_be_hidden()
                self.go(moderator, "Moderasyon")
                moderator.get_by_role("button", name="Karar", exact=True).click()
                moderator.get_by_label("Gerekçe").fill("Sentetik dosya bağımsız incelemeye alındı.")
                moderator.locator("#dialog-submit").click()
                expect(moderator.locator("#toast")).to_contain_text("İşlem tamamlandı")
                moderator.get_by_label("Şikâyet durumu").select_option("Escalated")
                moderator.get_by_role("button", name="İlanı gizle", exact=True).click()
                moderator.get_by_label("Gerekçe").fill("Sentetik ilan inceleme için geçici olarak gizlendi.")
                moderator.locator("#dialog-submit").click()
                expect(moderator.locator("#toast")).to_contain_text("İşlem tamamlandı")
                path = root + f"/reports/{report}/visibility"
                self.auth("moderator", path, "PUT",
                          {"hidden": False, "reason": "Sentetik yetki sınırı kontrolü."}, 403)
                admin = self.page(browser, "administrator")
                self.go(admin, "Kullanıcılar")
                expect(admin.get_by_role("button", name="Rol değiştir")).to_have_count(0)
                self.go(admin, "Eşya ilanları")
                admin.get_by_label("Görünürlük").select_option("true")
                admin.get_by_role("button", name="Geri aç").click()
                admin.get_by_label("Gerekçe").fill("Sentetik görünürlük çakışması denetimi.")
                self.auth("bootstrap", path, "PUT", {"hidden": False, "reason": "Sentetik harici geri açma."})
                admin.locator("#dialog-submit").click()
                expect(admin.locator("#dialog-error")).to_have_attribute("data-kind", "conflict")
                admin.keyboard.press("Escape")
                expect(admin.get_by_role("button", name="Geri aç")).to_be_focused()
                self.auth("moderator", path, "PUT", {"hidden": True, "moderationCaseId": case,
                                                    "reason": "Sentetik yeniden inceleme."})
                admin.get_by_role("button", name="Geri aç").click()
                admin.get_by_label("Gerekçe").fill("Bağımsız inceleme tamamlandı, sentetik ilan geri açıldı.")
                admin.locator("#dialog-submit").click()
                expect(admin.locator("#toast")).to_contain_text("İşlem tamamlandı")

                bootstrap = self.page(browser, "bootstrap")
                self.go(bootstrap, "Kullanıcılar")
                bootstrap.get_by_role("row").filter(has_text="Sentetik Staff").get_by_role("button", name="Rol değiştir").click()
                bootstrap.get_by_label("Yeni rol").select_option("User")
                bootstrap.locator("#dialog-submit").click()
                expect(bootstrap.locator("#toast")).to_contain_text("İşlem tamamlandı")
                staff.locator("#refresh").click()
                expect(staff.locator("#login-error")).to_contain_text("yetkiniz")
                expect(staff.locator("#app-shell")).to_be_hidden()

                self.go(admin, "Moderasyon")
                admin.get_by_label("Şikâyet durumu").select_option("Escalated")
                delayed = []
                def hold(route):
                    delayed.append((route, route.fetch()))
                detail = "**/api/v1/admin/moderation/" + case
                admin.route(detail, hold)
                admin.get_by_role("button", name="İncele").click()
                for _ in range(100):
                    if delayed:
                        break
                    admin.wait_for_timeout(20)
                self.assertTrue(delayed and delayed[0][1].ok)
                self.go(admin, "Sahiplik talepleri")
                try:
                    delayed[0][0].fulfill(response=delayed[0][1])
                except Error:
                    pass
                admin.evaluate("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))")
                expect(admin.get_by_role("dialog")).to_be_hidden()
                expect(admin.get_by_role("table", name="Sahiplik başvuruları")).to_be_visible()

                for width in (320, 390, 768, 1440, 1920):
                    page = self.page(browser, "bootstrap", width)
                    def fits():
                        self.assertTrue(page.evaluate("document.documentElement.scrollWidth <= innerWidth"),
                                        f"Horizontal overflow at {width}px")
                    expect(page.get_by_text("Üst incelemedeki dosya · 1")).to_be_visible()
                    fits()
                    self.screenshot(page, "genel-bakis", width)
                    if width == 390:
                        toggle = page.locator("#menu-toggle")
                        toggle.tap()
                        expect(page.locator("#menu [aria-current=page]")).to_be_focused()
                        self.screenshot(page, "mobil-navigasyon", width)
                        page.keyboard.press("Escape")
                        expect(toggle).to_be_focused()
                    self.go(page, "Eşya ilanları")
                    expect(page.get_by_role("table", name="İlan kayıtları")).to_be_visible()
                    fits()
                    self.screenshot(page, "ilanlar", width)
                    opener = page.get_by_role("button", name="İlan detayı").first
                    opener.press("Enter")
                    expect(page.get_by_role("dialog")).to_contain_text("Kampüs kütüphanesi")
                    expect(page.locator("#dialog-submit")).to_be_hidden()
                    self.screenshot(page, "ilan-detayi", width)
                    page.keyboard.press("Escape")
                    expect(opener).to_be_focused()
                    self.go(page, "Sahiplik talepleri")
                    self.screenshot(page, "sahiplik", width)
                    page.get_by_role("button", name="Talep detayı").press("Enter")
                    expect(page.get_by_role("dialog")).to_contain_text(claim)
                    expect(page.locator("#dialog-submit")).to_be_hidden()
                    page.keyboard.press("Escape")
                    fits()
                    self.go(page, "Moderasyon")
                    page.get_by_label("Şikâyet durumu").select_option("Escalated")
                    expect(page.get_by_role("button", name="İncele")).to_be_visible()
                    self.screenshot(page, "moderasyon", width)
                    page.get_by_role("button", name="İncele").click()
                    expect(page.get_by_role("dialog")).to_contain_text("Sentetik inceleme dosyası")
                    self.screenshot(page, "moderasyon-detayi", width)
                    page.keyboard.press("Escape")
                    fits()
                    self.go(page, "Kullanıcılar")
                    self.screenshot(page, "roller", width)
                    fits()
                    self.go(page, "Denetim kayıtları")
                    expect(page.get_by_role("table", name="Hesap ve rol işlemleri")).to_contain_text("Rol değişikliği")
                    expect(page.get_by_role("table", name="İlan görünürlük geçmişi")).to_contain_text("Bağımsız inceleme")
                    expect(page.locator("table button")).to_have_count(0)
                    self.screenshot(page, "denetim", width)
                    fits()
                    if width == 390:
                        self.assertEqual(page.evaluate("document.getAnimations().length"), 0)
                    page.close()
                    print(f"PASS real API at {width}px", flush=True)
            finally:
                # Contexts close before the connection, including when an assertion fails.
                for context in browser.contexts:
                    context.close()
                browser.close()
        self.assertEqual(self.browser_faults, [])
