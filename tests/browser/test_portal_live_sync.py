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
from urllib.parse import parse_qs, urlsplit

from playwright.sync_api import Error, expect, sync_playwright


PORTAL = Path(__file__).resolve().parents[2] / "apps/admin-panel"
API = "http://127.0.0.1:5080"
DATE = "2026-11-22T12:00:00Z"
CODE = "x" * 43


def guid(number):
    return f"00000000-0000-0000-0000-{number:012d}"


CLAIM = f"/claims/{guid(1)}"
MESSAGES = CLAIM + "/messages/"
PICKUP_MESSAGES = f"/pickup-conversations/{guid(5)}/messages"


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
        self.addCleanup(self.release_held_reads)
        self.context = context
        self.errors = []
        self.addCleanup(lambda: self.assertEqual([], self.errors))
        self.status = "Pending"
        self.messages = []
        self.pickup_messages = []
        self.notifications = []
        self.unread = 0
        self.expired = False
        self.conversation_denied = False
        self.claim_visible = True
        self.outdated_thread_writable = False
        self.block_message_reads = set()
        self.counts = Counter()
        self.writes = []
        self.code_issued = False
        self.hold_claims = False
        self.held_routes = []
        self.page = self.login()

    def release_held_reads(self):
        while self.held_routes:
            route, _ = self.held_routes.pop()
            try:
                route.abort()
            except Error:
                # Chromium already canceled the intercepted request.
                pass

    def login(self, role="requester"):
        page = self.context.new_page()
        page.set_default_timeout(8500)
        page.on("pageerror", lambda error: self.errors.append(str(error)))
        page.on("console", lambda entry: self.errors.append(entry.text)
                if "content security policy" in entry.text.lower() else None)
        page.route(API + "/api/**", self.respond)
        page.goto(self.origin + "/user-portal/")
        page.locator("#login-identifier").fill(f"{role}@example.test")
        page.locator('#login-form input[name="password"]').fill("synthetic-fixture")
        page.locator('#login-form button[type="submit"]').click()
        expect(page.locator("#workspace")).to_be_visible()
        return page

    def reply(self, route, data, status=200):
        route.fulfill(status=status, json=data, headers={"Access-Control-Allow-Origin": self.origin,
                      "Access-Control-Allow-Headers": "authorization,content-type",
                      "Access-Control-Allow-Methods": "GET,POST,PATCH,DELETE,OPTIONS"})

    def claim(self):
        return {"id": guid(1), "status": self.status, "lostReportId": guid(2), "foundReportId": guid(3),
                "createdAtUtc": DATE, "reviewedAtUtc": DATE if self.status != "Pending" else None,
                "deliveredAtUtc": DATE if self.status == "Delivered" else None}

    def respond(self, route):
        url = urlsplit(route.request.url)
        path = url.path.removeprefix("/api/v1")
        method = route.request.method
        if method == "OPTIONS":
            self.reply(route, {})
            return
        self.counts[path] += 1
        pickup = {"id": guid(5), "pickupLocationId": guid(4), "status": "Open", "createdAtUtc": DATE}
        if self.expired:
            self.reply(route, {}, 401)
            return
        if path == "/claims/mine" and self.hold_claims:
            self.held_routes.append((route, [self.claim()]))
            return
        body = route.request.post_data_json
        role = "finder" if route.request.headers.get("authorization") == "Bearer fixture-finder" else "requester"
        if path == "/auth/token":
            identifier = body.get("email") or body.get("identifier", "")
            self.reply(route, {"accessToken": "fixture-" + identifier.split("@")[0]})
            return
        if method != "GET":
            self.writes.append((method, path, body, parse_qs(url.query)))
            self.mutate(route, role, method, path, body, parse_qs(url.query))
            return
        if path == MESSAGES:
            if route.request.frame.page in self.block_message_reads:
                self.reply(route, {}, 503)
            elif self.conversation_denied:
                self.reply(route, {}, 404)
            else:
                self.reply(route, {"messages": self.messages, "canSend": self.writable()})
            return
        rows = [self.claim()] if self.claim_visible else []
        payloads = {
            "/auth/me": {"displayName": "Sentetik", "isStudent": False},
            "/claims/mine": rows if role == "requester" else [],
            "/claims/received": rows if role == "finder" else [],
            "/reports/mine": [],
            "/notifications/unread-count": {"unreadCount": self.unread},
            "/notifications/": self.notifications,
            "/pickup-locations/": [{"id": guid(4), "name": "Sentetik teslim noktası"}],
            "/pickup-conversations/mine": [pickup],
            f"/pickup-conversations/{guid(5)}": pickup,
            PICKUP_MESSAGES: self.pickup_messages,
        }
        self.reply(route, payloads.get(path, {}), 200 if path in payloads else 404)

    def writable(self):
        return self.outdated_thread_writable or self.status in ("Pending", "Approved")

    def own_message(self, id=10):
        return {"id": guid(id), "senderRole": "requester", "body": "İlk mesaj",
                "createdAtUtc": DATE, "revision": 0, "editedAtUtc": None, "deletedAtUtc": None}

    def mutate(self, route, role, method, path, body, query):
        if path.startswith(MESSAGES):
            if self.conversation_denied or not self.claim_visible:
                return self.reply(route, {}, 404)
            if not self.writable():
                return self.reply(route, {}, 409)
            if method == "POST" and path == MESSAGES and body["privacyReviewed"]:
                existing = next((item for item in self.messages if item["id"] == body["messageId"]), None)
                if existing:
                    return self.reply(route, existing)
                item = {**self.own_message(), "id": body["messageId"], "senderRole": role, "body": body["body"]}
                self.messages.append(item)
                return self.reply(route, item, 201)
            item = next((item for item in self.messages
                         if item["id"] == path.removeprefix(MESSAGES) and item["senderRole"] == role), None)
            if item is None:
                return self.reply(route, {}, 404)
            revision = int(query["revision"][0]) if method == "DELETE" else body.get("revision")
            if item["deletedAtUtc"] or item["revision"] != revision:
                return self.reply(route, {}, 409)
            if method == "PATCH" and body["privacyReviewed"]:
                item.update(body=body["body"], editedAtUtc=DATE, revision=revision + 1)
                return self.reply(route, item)
            if method == "DELETE":
                item.update(body="", deletedAtUtc=DATE, revision=revision + 1)
                return self.reply(route, item)
        if method == "PATCH" and path.startswith(PICKUP_MESSAGES + "/"):
            message_id = path.removeprefix(PICKUP_MESSAGES + "/")
            item = next((item for item in self.pickup_messages if item["id"] == message_id and item["isMine"]), None)
            if item and item["revision"] == body.get("revision") and "privacyReviewed" not in body:
                item.update(body=body["body"], editedAtUtc=DATE, revision=item["revision"] + 1)
                return self.reply(route, item)
            return self.reply(route, {}, 409)
        if path == CLAIM + "/review" and role == "finder" and self.status == "Pending":
            if body == {"decision": "Approve", "ownershipVerified": True}:
                self.status = "Approved"
                return self.reply(route, self.claim())
        if path == CLAIM + "/handover-code" and role == "requester" and self.status == "Approved":
            self.code_issued = True
            return self.reply(route, {"code": CODE, "expiresAtUtc": DATE})
        if path == CLAIM + "/deliver" and role == "finder" and self.status == "Approved":
            if self.code_issued and body == {"code": CODE, "physicalHandoverConfirmed": True}:
                self.status = "Delivered"
                return self.reply(route, self.claim())
        if path == f"/notifications/{guid(12)}/read":
            self.notifications[0]["isRead"] = True
            self.unread = 0
            return self.reply(route, self.notifications[0])
        self.reply(route, {}, 404)

    def go(self, name, page=None):
        target = page or self.page
        target.locator(f'#section-nav [data-page="{name}"]').click()

    def conversation(self, page=None):
        target = page or self.page
        self.go("claims", target)
        target.get_by_role("button", name="Güvenli mesajlar").click()
        return target.locator(".conversation-thread")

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
        start_handover = self.page.get_by_role("button", name="Güvenli teslim kodu oluştur")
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
        expect(self.page.get_by_role("button", name="Güvenli teslim kodu oluştur")).to_be_visible()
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

    def edit(self, thread, body):
        thread.get_by_role("button", name="Düzenle").click()
        editor = thread.locator(".message-mutation-form")
        editor.locator("textarea").fill(body)
        editor.get_by_role("checkbox").check()
        return editor

    def test_two_tabs_conflict_waits_for_manual_refresh_and_explicit_resubmission(self):
        self.messages = [self.own_message()]
        other = self.login()
        first, second = self.conversation(), self.conversation(other)
        other_editor = self.edit(second, "İkinci sekmenin taslağı")
        first_editor = self.edit(first, "Birinci sekmenin kaydı")
        self.block_message_reads.add(other)
        first_editor.get_by_role("button", name="Kaydet").click()
        expect(first).to_contain_text("Birinci sekmenin kaydı")
        expect(first.locator(".message-mutation-form")).to_have_count(0)
        other_editor.get_by_role("button", name="Kaydet").click()

        expect(second).to_contain_text("taslak otomatik gönderilmez")
        save = other_editor.get_by_role("button", name="Kaydet")
        field = other_editor.locator("textarea")
        expect(save).to_be_disabled()
        expect(field).to_have_value("İkinci sekmenin taslağı")
        self.assertEqual([0, 0], [body["revision"] for method, _, body, _ in self.writes if method == "PATCH"])

        self.block_message_reads.remove(other)
        other.get_by_role("button", name="Yenile", exact=True).click()
        expect(other_editor).to_contain_text("Sunucudaki metin (sürüm 1): Birinci sekmenin kaydı")
        expect(save).to_be_disabled()
        other_editor.get_by_role("button", name="Son sürümü gördüm, taslağımla devam et").click()
        expect(field).to_have_value("İkinci sekmenin taslağı")
        expect(field).to_be_focused()
        self.assertEqual(2, len(self.writes))
        save.click()
        expect(first).to_contain_text("İkinci sekmenin taslağı")
        self.assertEqual([0, 0, 1], [body["revision"] for method, _, body, _ in self.writes if method == "PATCH"])

        # An actual delete from the second tab invalidates a new first-tab edit.
        removed_editor = self.edit(first, "Silinen ileti yeniden gönderilemez")
        other.once("dialog", lambda dialog: dialog.accept())
        second.get_by_role("button", name="Sil", exact=True).click()
        expect(first).to_contain_text("Bu mesaj silindi.")
        expect(removed_editor).to_have_count(0)
        self.assertEqual(("DELETE", MESSAGES + guid(10), None, {"revision": ["2"]}), self.writes[-1])

    def test_actual_send_review_handover_and_notification_writes(self):
        thread = self.conversation()
        form = self.page.locator(".conversation-form")
        form.locator("textarea").fill("Sentetik yeni gönderi")
        form.get_by_role("checkbox").check()
        form.get_by_role("button", name="Mesaj gönder").click()
        expect(thread).to_contain_text("Sentetik yeni gönderi")
        posted = self.writes[-1]
        self.assertEqual(("POST", MESSAGES), posted[:2])
        self.assertTrue(posted[2]["privacyReviewed"])
        self.assertEqual(self.messages[0]["id"], posted[2]["messageId"])

        finder = self.login("finder")
        finder_thread = self.conversation(finder)
        expect(finder_thread.locator(".conversation-message:not(.own)")).to_contain_text("Sentetik yeni gönderi")
        reply = finder.locator(".conversation-form")
        reply.locator("textarea").fill("Bulan kullanıcının yanıtı")
        reply.get_by_role("checkbox").check()
        reply.get_by_role("button", name="Mesaj gönder").click()
        expect(thread.locator(".conversation-message:not(.own)")).to_contain_text("Bulan kullanıcının yanıtı")
        approve = finder.get_by_role("button", name="Doğrulamadan sonra onayla")
        approve.evaluate("el => window.oldApprove = el")
        finder.once("dialog", lambda dialog: dialog.accept())
        approve.click()
        expect(approve).to_have_count(0)
        self.assertEqual(0, finder.evaluate("""() => {
            let calls = 0;
            const original = window.confirm;
            window.confirm = () => { calls++; return false; };
            window.oldApprove.click();
            window.confirm = original;
            return calls;
        }"""))
        issue = self.page.get_by_role("button", name="Güvenli teslim kodu oluştur")
        expect(issue).to_be_visible()
        issue.click()
        self.page.get_by_role("button", name="Tek kullanımlık kod oluştur").click()
        expect(self.page.locator(".handover-code-text")).to_have_text(CODE)
        expect(self.page.locator(".cj-handover .handover-qr")).to_have_count(0)
        expect(self.page.locator('script[src*="qrcode-generator"]')).to_have_count(0)

        finder.get_by_role("button", name="Teslim kodu ile doğrula").click()
        redeem = finder.locator(".handover-form")
        redeem.get_by_role("textbox").fill(CODE)
        redeem.get_by_role("checkbox").check()
        finder.once("dialog", lambda dialog: dialog.accept())
        redeem.get_by_role("button", name="Teslimi güvenli şekilde tamamla").click()
        expect(finder.locator(".cj-claim-row .badge")).to_have_text("Teslim edildi")
        expect(self.page.locator(".handover-code-text")).to_have_count(0)
        expect(issue).to_have_count(0)

        self.notifications = [{"id": guid(12), "resourceId": guid(1), "kind": "ClaimReviewed",
                               "isRead": False, "createdAtUtc": DATE}]
        self.unread = 1
        self.go("notifications")
        self.page.get_by_role("button", name="Okundu işaretle").click()
        expect(self.page.locator(".notification-item.read")).to_be_visible()
        expect(self.page.locator("#notification-count")).to_be_hidden()
        self.assertEqual(
            [MESSAGES, MESSAGES, CLAIM + "/review", CLAIM + "/handover-code", CLAIM + "/deliver",
             f"/notifications/{guid(12)}/read"], [path for _, path, _, _ in self.writes])

    def test_terminal_claim_blocks_old_editor_and_send_even_with_stale_thread_response(self):
        self.messages = [self.own_message()]
        thread = self.conversation()
        editor = self.edit(thread, "Açık editör")
        composer = self.page.locator(".conversation-form")
        composer.locator("textarea").fill("Gönderilmemiş taslak")
        composer.get_by_role("checkbox").check()
        editor.evaluate("el => window.oldEditor = el")
        self.outdated_thread_writable = True
        self.status = "Delivered"
        expect(self.page.locator(".cj-claim-row .badge")).to_have_text("Teslim edildi")
        send = composer.get_by_role("button", name="Mesaj gönder")
        expect(send).to_be_disabled()
        expect(editor).to_have_count(0)
        expect(composer.locator("textarea")).to_have_value("Gönderilmemiş taslak")
        before = self.counts[MESSAGES]
        self.page.get_by_role("button", name="Yenile", exact=True).click()
        self.wait_poll(MESSAGES, before)
        expect(send).to_be_disabled()
        self.page.evaluate("""() => {
            const submit = new Event("submit", {cancelable:true, bubbles:true});
            window.oldEditor.dispatchEvent(submit);
            document.querySelector(".conversation-form").dispatchEvent(submit);
        }""")
        self.assertEqual([], self.writes)

    def test_mutation_denial_clears_private_thread_and_logout_detaches_controls(self):
        self.messages = [self.own_message()]
        thread = self.conversation()
        editor = self.edit(thread, "Reddedilecek düzenleme")
        self.conversation_denied = True
        # Hold off read-side detection until the real mutation has been denied.
        self.block_message_reads.add(self.page)
        editor.get_by_role("button", name="Kaydet").click()
        expect(editor).to_have_count(0)
        self.block_message_reads.remove(self.page)
        expect(self.page.get_by_text("Bu görüşmeye artık erişilemiyor.")).to_be_visible(timeout=20000)
        expect(thread.locator(".conversation-message")).to_have_count(0)
        expect(self.page.locator(".conversation-form")).to_have_count(0)
        self.assertEqual(1, len(self.writes))
        self.assertEqual("PATCH", self.writes[0][0])

        self.conversation_denied = False
        self.page.get_by_role("button", name="Güvenli mesajlar").click()
        editor = self.edit(thread, "Oturum sonrası gönderilmemeli")
        editor.evaluate("el => window.oldEditor = el")
        self.page.locator("#logout").click()
        expect(self.page.locator("#workspace")).to_be_hidden()
        self.page.evaluate('window.oldEditor.dispatchEvent(new Event("submit", {cancelable:true}))')
        self.assertEqual(1, len(self.writes))

    def test_stalled_poll_aborts_and_automatic_polling_recovers(self):
        self.go("claims")
        expect(self.page.locator(".cj-claim-row")).to_be_visible()
        self.hold_claims = True
        path = "/claims/mine"
        self.wait_poll(path, self.counts[path])
        with self.page.expect_event("requestfailed", predicate=lambda request: request.url.endswith(path),
                                    timeout=9500) as aborted:
            self.hold_claims = False
        self.assertIn("ABORTED", aborted.value.failure)
        self.assertEqual(1, len(self.held_routes))
        self.status = "Approved"
        expect(self.page.locator(".cj-claim-row .badge")).to_have_text("Onaylandı")

    def test_pickup_actual_edit_exposes_new_revision_in_other_tab(self):
        self.pickup_messages = [{"id": guid(13), "body": "İlk teslim noktası mesajı", "isMine": True,
                                 "revision": 0, "deletedAtUtc": None, "createdAtUtc": DATE}]
        other = self.login()
        for tab in (self.page, other):
            self.go("pickup-chat", tab)
            tab.get_by_role("button", name="Mesajları aç").click()
        first, second = [tab.locator(".pickup-chat-thread") for tab in (self.page, other)]
        for thread, body in [(second, "İkinci taslak"), (first, "Yeni teslim noktası mesajı")]:
            thread.get_by_role("button", name="Düzenle").click()
            thread.locator(".message-mutation-form textarea").fill(body)
        first.get_by_role("button", name="Kaydet").click()
        expect(first).to_contain_text("Yeni teslim noktası mesajı")
        expect(second).to_contain_text("Sunucudaki metin (sürüm 1): Yeni teslim noktası mesajı")
        expect(second.locator("textarea")).to_have_value("İkinci taslak")
        expect(second.get_by_role("button", name="Kaydet")).to_be_disabled()
        self.assertEqual([("PATCH", PICKUP_MESSAGES + "/" + guid(13),
                           {"body": "Yeni teslim noktası mesajı", "revision": 0}, {})], self.writes)
