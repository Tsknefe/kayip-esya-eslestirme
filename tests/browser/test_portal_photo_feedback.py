"""Real Chromium portal interactions with synthetic photo API responses."""

import os
import threading
import unittest
from collections import Counter
from functools import partial
from http.server import ThreadingHTTPServer
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import Error, expect, sync_playwright

from test_portal_live_sync import API, DATE, PORTAL, Handler, guid


REPORT = guid(40)
OTHER = guid(41)
PHOTO = f"/reports/{REPORT}/photo"
RESULT = {"consistency": {"requiresUserReview": True, "hasPotentialConflict": False, "fields": [
    {"field": "category", "status": "match", "reportValue": "Elektronik", "suggestedValue": "Elektronik"},
    {"field": "color", "status": "missing_in_report", "suggestedValue": "Siyah"},
    {"field": "brand", "status": "unverified"},
]}}


class PhotoFeedbackTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        server = ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(PORTAL)))
        threading.Thread(target=server.serve_forever, daemon=True).start()
        cls.addClassCleanup(server.server_close)
        cls.addClassCleanup(server.shutdown)
        cls.origin = f"http://127.0.0.1:{server.server_port}"
        playwright = sync_playwright().start()
        cls.addClassCleanup(playwright.stop)
        executable = os.environ.get("ADMIN_BROWSER_EXECUTABLE")
        cls.browser = playwright.chromium.launch(**(
            {"executable_path": executable} if executable else {"channel": "chrome"}))
        cls.addClassCleanup(cls.browser.close)

    def setUp(self):
        self.context = self.browser.new_context()
        self.addCleanup(self.context.close)
        self.addCleanup(self.release_held)
        self.page = self.context.new_page()
        self.calls = Counter()
        self.held = {}
        self.hold_upload = False
        self.hold_analysis = False
        self.upload_status = 201
        self.analysis_status = 200
        self.stored = False
        self.upload_queries = []
        self.errors = []
        self.page.on("pageerror", lambda error: self.errors.append(str(error)))
        self.addCleanup(lambda: self.assertEqual([], self.errors))

    def release_held(self):
        for route in self.held.values():
            try:
                route.abort()
            except Error:
                pass
        self.held.clear()

    def login(self, email="photo@example.test"):
        self.page.route(API + "/api/**", self.respond)
        self.page.goto(self.origin + "/user-portal/")
        self.signin(email)

    def signin(self, email):
        self.page.locator("#login-identifier").fill(email)
        self.page.locator('#login-form input[name="password"]').fill("synthetic-test")
        self.page.locator('#login-form button[type="submit"]').click()
        expect(self.page.locator("#workspace")).to_be_visible()

    def reply(self, route, data=None, status=200, **kwargs):
        route.fulfill(status=status, json=data, headers={
            "Access-Control-Allow-Origin": self.origin,
            "Access-Control-Allow-Headers": "authorization,content-type",
            "Access-Control-Allow-Methods": "GET,POST,DELETE,OPTIONS",
        }, **kwargs)

    def respond(self, route):
        url = urlsplit(route.request.url)
        path = url.path.removeprefix("/api/v1")
        method = route.request.method
        if method == "OPTIONS":
            return self.reply(route, {})
        self.calls[method, path] += 1
        if method == "POST" and path == PHOTO + "/":
            self.upload_queries.append(parse_qs(url.query))
            if self.hold_upload:
                self.held["upload"] = route
                return
            if self.upload_status != 201:
                return self.reply(route, {}, self.upload_status)
            self.stored = True
            return self.reply(route, {"reportId": REPORT, "aiStatus": "not_requested"}, 201)
        if method == "POST" and path == PHOTO + "/recognize":
            if self.hold_analysis:
                self.held["analysis"] = route
                return
            return self.reply(route, RESULT if self.analysis_status == 200 else {}, self.analysis_status)
        if path == PHOTO + "/thumbnail" and self.stored:
            # The owner-only thumbnail state is confirmed by the response before decoding.
            return self.reply(route, content_type="image/jpeg", body=b"fixture")
        reports = [
            {"id": ident, "title": title, "reportType": "Lost", "status": "Active",
             "category": "Elektronik", "locationText": "Sentetik kampüs", "occurredAt": DATE}
            for ident, title in [(REPORT, "Sentetik fotoğraflı ilan"), (OTHER, "Başka sentetik ilan")]
        ]
        paths = {
            "/auth/token": {"accessToken": "token-" + route.request.post_data_json["email"]}
            if path == "/auth/token" else None,
            "/auth/me": {"displayName": "Sentetik", "isStudent": False},
            "/reports/mine": reports, "/claims/mine": [], "/claims/received": [],
            "/notifications/unread-count": {"unreadCount": 0},
        }
        self.reply(route, paths.get(path, {}), 200 if path in paths else 404)

    def go(self, name):
        self.page.locator(f'#section-nav [data-page="{name}"]').click()

    def open_report(self, ident=REPORT):
        row = self.page.locator(".journey-report").filter(
            has_text="Sentetik fotoğraflı ilan" if ident == REPORT else "Başka sentetik ilan")
        row.locator(".journey-report-summary").click()
        return row

    def open_upload(self, row, ai):
        upload = row.get_by_role("button", name="Fotoğraf yükle", exact=True)
        with self.page.expect_file_chooser() as picker:
            upload.click()
        picker.value.set_files({"name": "synthetic.png", "mimeType": "image/png", "buffer": b"fixture"})
        dialog = self.page.get_by_role("dialog")
        dialog.get_by_role("button", name="Kontrol ettim", exact=True).click()
        dialog.get_by_role("button", name="Analiz et" if ai else "Analiz etmeden devam et", exact=True).click()
        dialog.get_by_role("button", name="Fotoğrafı yükle", exact=True).click()

    def open_analysis(self, row):
        row.get_by_text("Fotoğraf analizi", exact=True).click()
        start = row.get_by_role("button", name="Fotoğrafı analiz et", exact=True)
        start.press("Enter")
        self.page.get_by_role("dialog").get_by_role("button", name="Analizi başlat").click()
        return start

    def test_upload_confirms_storage_before_delayed_ai_and_keeps_feedback_visible(self):
        self.hold_upload = self.hold_analysis = True
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_upload(row, ai=True)
        progress = row.get_by_role("progressbar")
        expect(progress).to_have_accessible_name("Fotoğraf yükleniyor. Kaydedildikten sonra yapay zekâ analizi başlayacak.")
        expect(progress).not_to_have_attribute("aria-valuenow", "0")
        self.assertEqual(self.calls["POST", PHOTO + "/recognize"], 0)
        self.stored = True
        self.reply(self.held.pop("upload"), {"reportId": REPORT}, 201)
        expect(progress).to_have_accessible_name("Fotoğraf özel depoya kaydedildi. Yapay zekâ analizi yanıtı bekleniyor…")
        row.get_by_text("Fotoğraf analizi", exact=True).click()
        analysis = row.get_by_role("button", name="Fotoğrafı analiz et", exact=True)
        expect(analysis).to_be_disabled()
        expect(row.get_by_role("button", name="Fotoğrafı sil")).to_be_disabled()
        analysis.evaluate("button => button.click()")
        self.page.wait_for_timeout(3300)
        expect(progress).to_be_visible()
        self.assertEqual(self.calls["POST", PHOTO + "/recognize"], 1)
        self.reply(self.held.pop("analysis"), RESULT)
        expect(progress).to_be_hidden()
        expect(row.locator(".cj-photo-operation")).to_contain_text("Analiz tamamlandı.")
        expect(row.locator(".vision-review")).to_contain_text("Siyah")
        expect(row.get_by_role("button", name="Fotoğrafı sil")).to_be_enabled()
        self.assertEqual([{"autoRecognize": ["false"]}], self.upload_queries)

    def test_upload_without_ai(self):
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_upload(row, ai=False)
        expect(row.locator(".cj-photo-operation")).to_contain_text("Yapay zekâ analizi yapılmadı.")
        expect(row.get_by_role("button", name="Fotoğraf mevcut")).to_be_disabled()
        self.assertEqual(0, self.calls["POST", PHOTO + "/recognize"])

    def test_model_unavailable_is_distinct_from_successful_storage(self):
        self.analysis_status = 503
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_upload(row, ai=True)
        expect(row.locator(".cj-photo-operation")).to_contain_text(
            "Fotoğraf özel depoya kaydedildi. Yerel yapay zekâ modeli şu anda kullanılamıyor.")
        expect(row.locator(".vision-review")).to_have_count(0)
        self.assertEqual(1, self.calls["POST", PHOTO + "/"])

    def test_upload_failure_and_timeout_do_not_start_analysis_or_retry(self):
        self.upload_status = 500
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_upload(row, ai=True)
        expect(row.locator(".cj-photo-operation")).to_contain_text("Fotoğraf yüklemesi doğrulanamadı.")
        self.assertEqual(1, self.calls["POST", PHOTO + "/"])
        self.upload_status = 504
        self.open_upload(row, ai=True)
        expect(row.locator(".cj-photo-operation")).to_contain_text("Yükleme yanıtı zaman aşımına uğradı.")
        self.assertEqual(2, self.calls["POST", PHOTO + "/"])
        self.assertEqual(0, self.calls["POST", PHOTO + "/recognize"])

    def test_navigation_before_storage_confirmation_does_not_start_ai(self):
        self.hold_upload = True
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_upload(row, ai=True)
        expect(row.get_by_role("progressbar")).to_be_visible()
        self.go("privacy")
        self.stored = True
        self.reply(self.held.pop("upload"), {"reportId": REPORT}, 201)
        self.go("mine")
        other = self.open_report(OTHER)
        expect(other).not_to_contain_text("Fotoğraf özel depoya kaydedildi")
        self.assertEqual(0, self.calls["POST", PHOTO + "/recognize"])

    def test_existing_photo_client_timeout_and_reduced_motion(self):
        self.stored = self.hold_analysis = True
        self.page.emulate_media(reduced_motion="reduce")
        self.page.add_init_script("""(() => {
            const original = AbortSignal.timeout.bind(AbortSignal);
            AbortSignal.timeout = milliseconds => original(milliseconds === 190000 ? 1700 : milliseconds);
        })()""")
        self.login()
        self.go("mine")
        row = self.open_report()
        start = self.open_analysis(row)
        progress = row.get_by_role("progressbar")
        expect(progress).to_be_visible()
        self.assertEqual("none", progress.evaluate("el => getComputedStyle(el, '::after').animationName"))
        expect(start).to_be_disabled()
        expect(row.locator(".cj-photo-operation")).to_contain_text("Yapay zekâ analizi zaman aşımına uğradı.")
        expect(start).to_be_enabled()
        expect(progress).to_be_hidden()
        self.assertEqual(1, self.calls["POST", PHOTO + "/recognize"])
        self.assertEqual(0, self.calls["POST", PHOTO + "/"])

    def test_existing_photo_success_and_unavailable(self):
        self.stored = True
        self.login()
        self.go("mine")
        row = self.open_report()
        start = self.open_analysis(row)
        expect(row.locator(".vision-review")).to_contain_text("Siyah")
        self.analysis_status = 503
        start.click()
        self.page.get_by_role("dialog").get_by_role("button", name="Analizi başlat").click()
        expect(row.locator(".cj-photo-operation")).to_contain_text("Yerel yapay zekâ modeli şu anda kullanılamıyor.")
        expect(row.locator(".vision-review")).to_have_count(0)

    def test_navigation_during_analysis_discards_old_result(self):
        self.stored = self.hold_analysis = True
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_analysis(row)
        expect(row.get_by_role("progressbar")).to_be_visible()
        self.go("privacy")
        self.go("mine")
        other = self.open_report(OTHER)
        self.reply(self.held.pop("analysis"), RESULT)
        expect(other).not_to_contain_text("Analiz tamamlandı")
        expect(self.page.locator(".vision-review")).to_have_count(0)

    def test_logout_during_analysis_discards_result_for_next_account(self):
        self.stored = self.hold_analysis = True
        self.login()
        self.go("mine")
        row = self.open_report()
        self.open_analysis(row)
        expect(row.get_by_role("progressbar")).to_be_visible()
        self.page.locator("#logout").click()
        expect(self.page.locator("#workspace")).to_be_hidden()
        self.signin("other@example.test")
        self.go("mine")
        other = self.open_report(OTHER)
        self.reply(self.held.pop("analysis"), RESULT)
        expect(other).not_to_contain_text("Analiz tamamlandı")
        expect(self.page.locator(".vision-review")).to_have_count(0)
