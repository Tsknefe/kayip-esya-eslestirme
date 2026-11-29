"""Live-sync browser regressions using the real portal with a synthetic API.

Run with ADMIN_BROWSER_EXECUTABLE=/usr/bin/chromium and unittest discovery.
"""
import os
import threading
import unittest
from collections import Counter
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright


PORTAL = Path(__file__).resolve().parents[2] / "apps/admin-panel"
API = "http://127.0.0.1:5080"
DATE = "2026-11-22T12:00:00Z"


def guid(number):
    return f"00000000-0000-0000-0000-{number:012d}"


class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *_args):
        pass


class PortalLiveSyncTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(PORTAL)))
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()
        cls.addClassCleanup(cls.server.server_close)
        cls.addClassCleanup(cls.server.shutdown)
        cls.playwright = sync_playwright().start()
        cls.addClassCleanup(cls.playwright.stop)
        executable = os.environ.get("ADMIN_BROWSER_EXECUTABLE")
        options = {"executable_path": executable} if executable else {"channel": "chrome"}
        cls.browser = cls.playwright.chromium.launch(**options)
        cls.addClassCleanup(cls.browser.close)

    def setUp(self):
        self.origin = f"http://127.0.0.1:{self.server.server_port}"
        context = self.browser.new_context()
        self.addCleanup(context.close)
        self.page = context.new_page()
        self.page.set_default_timeout(8500)
        self.errors = []
        self.page.on("pageerror", lambda error: self.errors.append(str(error)))
        self.page.on("console", lambda entry: self.errors.append(entry.text)
                     if "content security policy" in entry.text.lower() else None)
        self.addCleanup(lambda: self.assertEqual([], self.errors))
        self.status = "Pending"
        self.messages = []
        self.pickup_messages = []
        self.notifications = []
        self.unread = 0
        self.expired = False
        self.counts = Counter()
        self.hold_claims = False
        self.held_routes = []
        self.page.route(API + "/api/**", self.respond)
        self.page.goto(self.origin + "/user-portal/")
        self.page.locator("#login-identifier").fill("fixture@example.test")
        self.page.locator('#login-form input[name="password"]').fill("synthetic-fixture")
        self.page.locator('#login-form button[type="submit"]').click()
        expect(self.page.locator("#workspace")).to_be_visible()

    def reply(self, route, data, status=200):
        route.fulfill(status=status, json=data, headers={"Access-Control-Allow-Origin": self.origin,
                      "Access-Control-Allow-Headers": "authorization,content-type",
                      "Access-Control-Allow-Methods": "GET,POST,PATCH,DELETE,OPTIONS"})

    def claim(self):
        return {"id": guid(1), "status": self.status, "lostReportId": guid(2), "foundReportId": guid(3),
                "createdAtUtc": DATE, "reviewedAtUtc": DATE if self.status != "Pending" else None,
                "deliveredAtUtc": DATE if self.status == "Delivered" else None}

    def respond(self, route):
        path = urlsplit(route.request.url).path.removeprefix("/api/v1")
        if route.request.method == "OPTIONS":
            self.reply(route, {})
            return
        self.counts[path] += 1
        pickup = {"id": guid(5), "pickupLocationId": guid(4), "status": "Open", "createdAtUtc": DATE}
        if path == "/claims/mine" and self.hold_claims:
            self.held_routes.append((route, [self.claim()]))
            return
        if self.expired:
            self.reply(route, {}, 401)
            return
        payloads = {
            "/auth/token": {"accessToken": "fixture-token"},
            "/auth/me": {"displayName": "Sentetik", "isStudent": False},
            "/claims/mine": [self.claim()],
            "/claims/received": [],
            "/reports/mine": [],
            "/notifications/unread-count": {"unreadCount": self.unread},
            "/notifications/": self.notifications,
            "/pickup-locations/": [{"id": guid(4), "name": "Sentetik teslim noktası"}],
            "/pickup-conversations/mine": [pickup],
            f"/pickup-conversations/{guid(5)}": pickup,
            f"/pickup-conversations/{guid(5)}/messages": self.pickup_messages,
            f"/claims/{guid(1)}/messages/": {"messages": self.messages, "canSend": self.status != "Delivered"},
        }
        self.reply(route, payloads.get(path, {}), 200 if path in payloads else 404)

    def go(self, name):
        self.page.locator(f'#section-nav [data-page="{name}"]').click()

    def wait_poll(self, path, before):
        for _ in range(100):
            if self.counts[path] > before:
                return
            self.page.wait_for_timeout(100)
        self.fail(f"No poll for {path}")

    def test_claim_messages_edits_deletions_keep_draft_focus_and_selection(self):
        self.go("claims")
        self.page.get_by_role("button", name="Güvenli mesajlar").click()
        composer = self.page.locator(".conversation-form textarea")
        composer.fill("Korunacak taslak")
        composer.focus()
        composer.evaluate("el => el.setSelectionRange(2, 8)")
        message = {"id": guid(10), "senderRole": "finder", "body": "Sentetik mesaj",
                   "createdAtUtc": DATE, "revision": 0, "editedAtUtc": None, "deletedAtUtc": None}
        self.messages = [message]
        thread = self.page.locator(".conversation-thread")
        expect(thread).to_contain_text("Sentetik mesaj")
        expect(composer).to_be_focused()
        expect(composer).to_have_value("Korunacak taslak")
        self.assertEqual([2, 8], composer.evaluate("el => [el.selectionStart, el.selectionEnd]"))
        self.messages = [{**message, "body": "Düzenlenen metin", "revision": 1, "editedAtUtc": DATE}]
        expect(thread).to_contain_text("Düzenlenen metin")
        expect(thread).to_contain_text("Düzenlendi")
        self.messages = [{**message, "body": "", "revision": 2, "deletedAtUtc": DATE}]
        expect(thread).to_contain_text("Bu mesaj silindi.")
        expect(thread.locator(".conversation-message")).to_have_count(1)
        expect(composer).to_be_focused()
        expect(composer).to_have_value("Korunacak taslak")

    def test_claim_approval_and_handover_keep_expanded_history_and_panel(self):
        self.go("claims")
        summary = self.page.locator(".cj-claim-history summary")
        summary.click()
        self.status = "Approved"
        start_handover = self.page.get_by_role("button", name="Teslim kodu / QR oluştur")
        expect(start_handover).to_be_visible()
        self.assertTrue(summary.evaluate("el => el.parentElement.open"))
        expect(summary).to_be_focused()
        start_handover.click()
        panel = self.page.locator(".cj-handover")
        expect(panel).to_be_visible()
        self.status = "Delivered"
        expect(self.page.locator(".cj-claim-row .badge")).to_have_text("Teslim edildi")
        expect(panel).to_contain_text("artık kullanılamıyor")
        expect(start_handover).to_have_count(0)
        self.assertTrue(summary.evaluate("el => el.parentElement.open"))

    def test_notification_refresh_and_expired_session(self):
        self.go("notifications")
        expect(self.page.get_by_text("Henüz bildirimin bulunmuyor.", exact=False)).to_be_visible()
        self.notifications = [{"id": guid(12), "resourceId": guid(1), "kind": "ClaimReviewed",
                               "isRead": False, "createdAtUtc": DATE}]
        self.unread = 1
        expect(self.page.locator(".notification-item.unread")).to_be_visible()
        expect(self.page.locator("#notification-count")).to_have_text("1")
        self.notifications[0]["isRead"] = True
        self.unread = 0
        expect(self.page.locator(".notification-item.read")).to_be_visible()
        expect(self.page.locator("#notification-count")).to_be_hidden()
        self.expired = True
        expect(self.page.locator("#workspace")).to_be_hidden()
        before = self.counts.copy()
        self.page.wait_for_timeout(3300)
        self.assertEqual(before, self.counts)

    def test_slow_poll_is_single_flight_and_old_view_is_cancelled(self):
        self.go("claims")
        expect(self.page.locator(".cj-claim-row")).to_be_visible()
        self.hold_claims = True
        self.wait_poll("/claims/mine", self.counts["/claims/mine"])
        self.assertEqual(1, len(self.held_routes))
        reload = self.page.get_by_role("button", name="Talepleri yenile")
        reload.click()
        reload.click()
        self.page.wait_for_timeout(3300)
        self.assertEqual(1, len(self.held_routes))
        self.go("privacy")
        route, snapshot = self.held_routes[0]
        try:
            self.reply(route, snapshot)
        except Exception as error:
            if "route" not in str(error).lower():
                raise
        expect(self.page.locator(".cj-privacy")).to_be_visible()
        expect(self.page.locator(".cj-claim-row")).to_have_count(0)

    def test_hidden_tab_resumes_and_logout_stops_polling(self):
        self.go("claims")
        expect(self.page.locator(".cj-claim-row")).to_be_visible()
        self.page.evaluate("""() => {
            Object.defineProperty(document, "hidden", {configurable:true, value:true});
            document.dispatchEvent(new Event("visibilitychange"));
        }""")
        previous = self.counts.copy()
        self.page.wait_for_timeout(3300)
        self.assertEqual(previous, self.counts)
        self.status = "Approved"
        self.page.evaluate("""() => {
            Object.defineProperty(document, "hidden", {configurable:true, value:false});
            document.dispatchEvent(new Event("visibilitychange"));
        }""")
        expect(self.page.get_by_role("button", name="Teslim kodu / QR oluştur")).to_be_visible()
        self.page.locator("#logout").click()
        expect(self.page.locator("#workspace")).to_be_hidden()
        previous = self.counts.copy()
        self.page.wait_for_timeout(3300)
        self.assertEqual(previous, self.counts)

    def test_pickup_chat_still_refreshes(self):
        self.go("pickup-chat")
        self.page.get_by_role("button", name="Mesajları aç").click()
        expect(self.page.locator(".pickup-chat-thread")).to_be_visible()
        self.pickup_messages = [{"id": guid(13), "body": "Teslim noktası mesajı",
                                 "isMine": False, "createdAtUtc": DATE}]
        expect(self.page.locator(".pickup-chat-thread")).to_contain_text("Teslim noktası mesajı")
