"""Real Chrome UI tests with a deterministic in-process mock admin API.

No PostgreSQL, SQLite, real JWTs, external network, Docker or photo access.
Requires Python package 'playwright' and locally installed Google Chrome.
Run: python -m unittest discover -s tests/browser -p "test_*.py" -v
Set ADMIN_BROWSER_EXECUTABLE to use a local Chromium executable.
"""
from __future__ import annotations

import json
import os
import threading
import time
import unittest
from collections import Counter
from datetime import datetime, timezone
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

try:
    from playwright.sync_api import sync_playwright, expect
except ImportError as exc:
    raise RuntimeError(
        "Playwright is not installed. Run: python -m pip install playwright"
    ) from exc


UI_DIR = Path(__file__).resolve().parents[2] / "apps" / "admin-panel"
DATE = "2026-11-10T18:00:00Z"


def guid(value: int) -> str:
    return f"00000000-0000-0000-0000-{value:012d}"


class FakeState:
    def __init__(self) -> None:
        self.lock = threading.RLock()
        self.accounts = {
            "admin@test.invalid": dict(id=guid(1), displayName="Demo Admin", role="User", bootstrap=True),
            "moderator@test.invalid": dict(id=guid(2), displayName="Bulan Kullanıcı", role="Moderator", bootstrap=False),
            "staff@test.invalid": dict(id=guid(3), displayName="Kaybeden Kullanıcı", role="Staff", bootstrap=False),
            "visitor@test.invalid": dict(id=guid(4), displayName="Normal Kullanıcı", role="User", bootstrap=False),
        }
        self.tokens = {f"test-token-{idx}": email for idx, email in enumerate(self.accounts)}
        self.reports = [
            dict(id=guid(21), ownerId=guid(3), reportType="Lost", status="Active",
                 category="Kulaklık", title="Siyah kablosuz kulaklık",
                 locationText="Kütüphane", isHidden=False, createdAtUtc=DATE),
            dict(id=guid(22), ownerId=guid(2), reportType="Found", status="Active",
                 category="Kulaklık", title="Bulunan siyah kulaklık",
                 locationText="Kütüphane", isHidden=False, createdAtUtc=DATE),
        ]
        self.claims = [
            dict(id=guid(30), lostReportId=guid(21), foundReportId=guid(22),
                 lostReportTitle="Siyah kablosuz kulaklık", foundReportTitle="Bulunan siyah kulaklık",
                 requesterId=guid(3), status="Pending", createdAtUtc=DATE,
                 reviewedAtUtc=None, deliveredAtUtc=None)
        ]
        self.moderation = [
            dict(id=guid(41), reporterId=guid(2), targetType="Report",
                 targetId=guid(21), reason="IncorrectInformation",
                 note="Örnek ilanın bilgileri incelenmelidir.",
                 status="Pending", createdAtUtc=DATE, reviewedAtUtc=None,
                 reviewerId=None, reviewNote=None)
        ]
        self.role_audit = []
        self.visibility_audit = []
        self.summary_requested = threading.Event()
        self.delay_summary_seconds = 0.0
        self.fail_users_status = 0
        self.students = [
            dict(id=guid(51 + index), displayName=name, studentNumber=str(110001 + index),
                 email=f"student{index}@test.invalid", status="Pending", createdAtUtc=DATE)
            for index, name in enumerate(("Sentetik Ada", "Sentetik Deniz"))
        ]
        self.student_reads = Counter()
        self.student_hold_status = None
        self.student_request_held = threading.Event()
        self.release_student_request = threading.Event()

    def account_for(self, authorization: str) -> dict | None:
        if not authorization.startswith("Bearer "):
            return None
        email = self.tokens.get(authorization[7:])
        return self.accounts.get(email) if email else None

    @staticmethod
    def capabilities(role: str, bootstrap: bool) -> dict:
        hierarchy = {"User": 0, "Staff": 1, "Moderator": 2, "Administrator": 3}
        rank = 3 if bootstrap else hierarchy[role]
        return dict(
            canViewDashboard=rank >= 1,
            canViewReports=rank >= 1,
            canViewClaims=rank >= 1,
            canViewUsers=rank >= 2,
            canReviewModeration=rank >= 2,
            canHideReports=rank >= 2,
            canRestoreReports=rank >= 3,
            canViewAudit=rank >= 3,
            canManageRoles=bootstrap,
        )

    def summary(self) -> dict:
        return dict(
            users=len(self.accounts),
            activeLost=sum(r["reportType"] == "Lost" and r["status"] == "Active"
                           and not r["isHidden"] for r in self.reports),
            activeFound=sum(r["reportType"] == "Found" and r["status"] == "Active"
                            and not r["isHidden"] for r in self.reports),
            resolvedReports=sum(r["status"] == "Resolved" for r in self.reports),
            hiddenReports=sum(r["isHidden"] for r in self.reports),
            pendingClaims=sum(c["status"] == "Pending" for c in self.claims),
            approvedClaims=sum(c["status"] == "Approved" for c in self.claims),
            deliveredClaims=sum(c["status"] == "Delivered" for c in self.claims),
        )


class Handler(SimpleHTTPRequestHandler):
    server: ThreadingHTTPServer

    def log_message(self, *_args) -> None:
        pass

    def translate_path(self, path: str) -> str:
        if path.startswith("/demo/admin/"):
            path = path.removeprefix("/demo/admin")
        return super().translate_path(path)

    def send_json(self, status: int, value: object) -> None:
        data = json.dumps(value, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        try:
            self.wfile.write(data)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass

    def read_body(self) -> dict:
        size = int(self.headers.get("Content-Length", "0"))
        if size > 8192:
            return {}
        try:
            return json.loads(self.rfile.read(size).decode("utf-8")) if size else {}
        except (ValueError, UnicodeError):
            return {}

    def do_POST(self) -> None:
        if urlsplit(self.path).path != "/api/v1/auth/token":
            self.send_json(404, {"message": "Not found"})
            return
        body = self.read_body()
        email = body.get("email", "")
        if email not in self.server.state.accounts or body.get("password") != "test-password":
            self.send_json(401, {"message": "Invalid credentials"})
            return
        token = next(token for token, user in self.server.state.tokens.items() if user == email)
        self.send_json(200, {"accessToken": token})

    def do_GET(self) -> None:
        parts = urlsplit(self.path)
        if not parts.path.startswith("/api/"):
            return super().do_GET()
        state = self.server.state
        account = state.account_for(self.headers.get("Authorization", ""))
        if account is None:
            return self.send_json(401, {})
        if not account["bootstrap"] and account["role"] == "User":
            return self.send_json(403, {})
        params = {key: values[0] for key, values in parse_qs(parts.query).items()}
        path = parts.path
        with state.lock:
            if path == "/api/v1/admin/me":
                return self.send_json(200, {
                    **account, "bootstrapAdministrator": account["bootstrap"],
                    "capabilities": state.capabilities(account["role"], account["bootstrap"])
                })
            if path == "/api/v1/admin/summary":
                state.summary_requested.set()
                if state.delay_summary_seconds:
                    # Sleep outside the state lock: other requests must complete.
                    delay = state.delay_summary_seconds
                    state.lock.release()
                    try:
                        time.sleep(delay)
                    finally:
                        state.lock.acquire()
                return self.send_json(200, state.summary())
            if path == "/api/v1/admin/student-applications":
                if not account["bootstrap"]:
                    return self.send_json(403, {})
                status = params.get("status", "")
                state.student_reads[status, int(params.get("offset", "0"))] += 1
                records = [r.copy() for r in state.students if not status or r["status"].lower() == status]
                if status == state.student_hold_status:
                    state.student_hold_status = None
                    state.student_request_held.set()
                    state.lock.release()
                    try:
                        state.release_student_request.wait(8)
                    finally:
                        state.lock.acquire()
                fields = ("id", "studentNumber", "email", "displayName", "status", "createdAtUtc",
                          "reviewedAtUtc", "reviewedByUserId", "reviewerDisplayName", "decisionReasonCode",
                          "approvedUserId", "privacyNoticeVersion", "termsVersion",
                          "privacyAcknowledgedAtUtc", "termsAcceptedAtUtc")
                return self.send_json(200, [
                    {key: row.get(key) for key in fields} for row in self.page(records, params)
                ])
            if path == "/api/v1/admin/reports":
                records = state.reports
                for key in ("status", "reportType"):
                    if params.get(key):
                        records = [r for r in records if r[key] == params[key]]
                if params.get("isHidden") in ("true", "false"):
                    hidden = params["isHidden"] == "true"
                    records = [r for r in records if r["isHidden"] == hidden]
                return self.send_json(200, self.page(records, params))
            if path == "/api/v1/admin/claims":
                records = state.claims
                if params.get("status"):
                    records = [r for r in records if r["status"] == params["status"]]
                return self.send_json(200, self.page(records, params))
            if path == "/api/v1/admin/users":
                if state.fail_users_status:
                    return self.send_json(state.fail_users_status, {})
                if not state.capabilities(account["role"], account["bootstrap"])["canViewUsers"]:
                    return self.send_json(403, {})
                users = [
                    dict(id=a["id"], displayName=a["displayName"],
                         role=a["role"], createdAtUtc=DATE)
                    for a in state.accounts.values()
                ]
                return self.send_json(200, self.page(users, params))
            if path == "/api/v1/admin/moderation":
                if not state.capabilities(account["role"], account["bootstrap"])["canReviewModeration"]:
                    return self.send_json(403, {})
                records = state.moderation
                if params.get("status"):
                    records = [c for c in records if c["status"] == params["status"]]
                fields = ["id", "reporterId", "targetType", "targetId", "reason",
                          "status", "createdAtUtc", "reviewedAtUtc"]
                return self.send_json(200, [
                    {key: row[key] for key in fields}
                    for row in self.page(records, params)
                ])
            if path.startswith("/api/v1/admin/moderation/"):
                if not state.capabilities(account["role"], account["bootstrap"])["canReviewModeration"]:
                    return self.send_json(403, {})
                case_id = path.rsplit("/", 1)[-1]
                row = next((c for c in state.moderation if c["id"] == case_id), None)
                return self.send_json(200 if row else 404, row or {})
            if path == "/api/v1/admin/student-application-decisions":
                if not account["bootstrap"]:
                    return self.send_json(403, {})
                try:
                    offset, limit = int(params.get("offset", "0")), int(params.get("limit", "20"))
                except ValueError:
                    return self.send_json(400, {})
                if not 0 <= offset <= 10000 or not 1 <= limit <= 100:
                    return self.send_json(400, {})
                decisions = [row for row in state.students
                             if row["status"] in ("Approved", "Rejected") and row.get("reviewedAtUtc")]
                decisions.sort(key=lambda row: row["id"])
                decisions.sort(key=lambda row: row["reviewedAtUtc"], reverse=True)
                rows = [
                    dict(applicationId=row["id"], status=row["status"],
                         reviewedAtUtc=row["reviewedAtUtc"], reviewedByUserId=row["reviewedByUserId"],
                         reviewerDisplayName=row["reviewerDisplayName"], decisionReasonCode=row["decisionReasonCode"])
                    for row in decisions[offset:offset + limit]
                ]
                return self.send_json(200, rows)
            if path in ("/api/v1/admin/audit", "/api/v1/admin/visibility-audit"):
                if not state.capabilities(account["role"], account["bootstrap"])["canViewAudit"]:
                    return self.send_json(403, {})
                records = state.role_audit if path.endswith("/audit") else state.visibility_audit
                return self.send_json(200, self.page(records, params))
            return self.send_json(404, {})

    @staticmethod
    def page(records: list, params: dict) -> list:
        offset = int(params.get("offset", "0"))
        limit = int(params.get("limit", "20"))
        return records[offset:offset + limit]

    def do_PUT(self) -> None:
        path = urlsplit(self.path).path
        if not path.startswith("/api/v1/admin/"):
            return self.send_json(404, {})
        state = self.server.state
        account = state.account_for(self.headers.get("Authorization", ""))
        if account is None:
            return self.send_json(401, {})
        if account["role"] == "User" and not account["bootstrap"]:
            return self.send_json(403, {})
        body = self.read_body()
        with state.lock:
            if path.endswith("/role"):
                if not account["bootstrap"]:
                    return self.send_json(403, {})
                target_id = path.split("/")[-2]
                user = next((a for a in state.accounts.values() if a["id"] == target_id), None)
                if not user:
                    return self.send_json(404, {})
                requested = body.get("role")
                if requested not in ("User", "Staff", "Moderator", "Administrator"):
                    return self.send_json(400, {})
                changed = requested != user["role"]
                if changed:
                    state.role_audit.insert(0, dict(
                        id=guid(200 + len(state.role_audit)),
                        actorId=account["id"], targetUserId=target_id,
                        action="user_role_changed", oldRole=user["role"], newRole=requested,
                        occurredAtUtc=DATE,
                    ))
                    user["role"] = requested
                return self.send_json(200, {"id": target_id, "role": requested, "changed": changed})
            if path.startswith("/api/v1/admin/student-applications/") and path.endswith("/decision"):
                if not account["bootstrap"]:
                    return self.send_json(403, {})
                entry = next((r for r in state.students if r["id"] == path.split("/")[-2]), None)
                if not entry:
                    return self.send_json(404, {})
                if entry["status"] != "Pending":
                    return self.send_json(409, {})
                if (body.get("decision") == "approve" and body.get("identityVerified") is True
                        and body.get("applicantControlVerified") is True):
                    entry.update(status="Approved", decisionReasonCode="verified", approvedUserId=entry["id"])
                elif body.get("decision") == "reject" and body.get("reasonCode") in (
                    "identity_not_verified", "applicant_control_not_verified", "not_eligible",
                    "duplicate_account", "invalid_application",
                ):
                    entry.update(status="Rejected", decisionReasonCode=body["reasonCode"], approvedUserId=None)
                else:
                    return self.send_json(400, {})
                entry.update(reviewedAtUtc=datetime.now(timezone.utc).isoformat(),
                             reviewedByUserId=account["id"], reviewerDisplayName=account["displayName"])
                return self.send_json(200, {key: entry[key] for key in (
                    "id", "status", "reviewedAtUtc", "approvedUserId", "decisionReasonCode",
                )})
            if path.endswith("/decision"):
                if not state.capabilities(account["role"], account["bootstrap"])["canReviewModeration"]:
                    return self.send_json(403, {})
                case_id = path.split("/")[-2]
                case = next((c for c in state.moderation if c["id"] == case_id), None)
                if not case:
                    return self.send_json(404, {})
                if case["reporterId"] == account["id"]:
                    return self.send_json(403, {})
                if case["status"] != "Pending":
                    return self.send_json(409, {})
                status = body.get("status")
                note = body.get("note", "")
                if status not in ("Escalated", "Dismissed") or len(note) < 10:
                    return self.send_json(400, {})
                case.update(status=status, reviewerId=account["id"],
                            reviewNote=note, reviewedAtUtc=DATE)
                return self.send_json(200, {
                    "id": case_id, "status": status,
                    "reviewerId": account["id"], "reviewedAtUtc": DATE,
                    "note": "Decision recorded."
                })
            if path.endswith("/visibility"):
                report_id = path.split("/")[-2]
                report = next((r for r in state.reports if r["id"] == report_id), None)
                if not report:
                    return self.send_json(404, {})
                if report["ownerId"] == account["id"]:
                    return self.send_json(403, {})
                hidden = body.get("hidden")
                if not isinstance(hidden, bool) or len(body.get("reason", "")) < 10:
                    return self.send_json(400, {})
                if not hidden and not state.capabilities(account["role"], account["bootstrap"])["canRestoreReports"]:
                    return self.send_json(403, {})
                if report["isHidden"] == hidden:
                    return self.send_json(409, {})
                if hidden:
                    case = next((c for c in state.moderation if
                                 c["id"] == body.get("moderationCaseId")
                                 and c["targetId"] == report_id
                                 and c["status"] == "Escalated"), None)
                    if not case:
                        return self.send_json(400, {})
                state.visibility_audit.insert(0, dict(
                    id=guid(300 + len(state.visibility_audit)), reportId=report_id,
                    actorId=account["id"],
                    moderationCaseId=body.get("moderationCaseId") if hidden else None,
                    wasHidden=report["isHidden"], isHidden=hidden,
                    reason=body["reason"], occurredAtUtc=DATE,
                ))
                report["isHidden"] = hidden
                return self.send_json(200, {"reportId": report_id, "isHidden": hidden})
            return self.send_json(404, {})


class BrowserTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        if not UI_DIR.joinpath("index.html").exists():
            raise RuntimeError("Admin panel files missing: " + str(UI_DIR))
        cls.playwright = sync_playwright().start()
        try:
            executable = os.environ.get("ADMIN_BROWSER_EXECUTABLE")
            browser = {"executable_path": executable} if executable else {"channel": "chrome"}
            cls.browser = cls.playwright.chromium.launch(headless=True, **browser)
        except Exception:
            cls.playwright.stop()
            raise

    @classmethod
    def tearDownClass(cls) -> None:
        cls.browser.close()
        cls.playwright.stop()

    def setUp(self) -> None:
        self.data = FakeState()
        handler = partial(Handler, directory=str(UI_DIR))
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), handler)
        self.server.state = self.data
        self.server_thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.server_thread.start()
        self.base = f"http://127.0.0.1:{self.server.server_port}"
        self.context = self.browser.new_context()
        self.page = self.context.new_page()
        self.page.set_default_timeout(7000)
        self.errors = []
        self.page.on("pageerror", lambda error: self.errors.append(str(error)))
        self.page.goto(self.base)

    def tearDown(self) -> None:
        self.data.release_student_request.set()
        self.context.close()
        self.server.shutdown()
        self.server.server_close()
        self.server_thread.join(timeout=2)
        self.assertEqual(self.errors, [], "Unexpected browser JavaScript exceptions")

    def login(self, email: str) -> None:
        self.page.locator(".admin-api-settings").evaluate("element => { element.open = true; }")
        self.page.get_by_label("API sunucu adresi").fill(self.base)
        self.page.get_by_label("E-posta").fill(email)
        self.page.get_by_label("Şifre").fill("test-password")
        self.page.get_by_role("button", name="Giriş yap").click()
        expect(self.page.get_by_role("heading", name="Genel bakış")).to_be_visible()

    def go(self, name: str) -> None:
        self.page.get_by_role("button", name=name).click()

    def test_admin_login_persistence_and_keyboard_landmarks(self) -> None:
        self.login("admin@test.invalid")
        expect(self.page.locator("#account-role")).to_have_text("Başlangıç Yöneticisi")
        expect(self.page.locator(".metric")).to_have_count(8)
        self.go("Eşya ilanları")
        expect(self.page.get_by_role("table", name="İlan kayıtları")).to_be_visible()
        self.assertEqual(self.page.locator("th:not([scope='col'])").count(), 0)
        expect(self.page.get_by_role("button", name="Eşya ilanları")).to_have_attribute(
            "aria-current", "page"
        )
        self.assertEqual(self.page.evaluate("localStorage.length"), 0)
        self.assertEqual(self.page.evaluate("sessionStorage.length"), 0)
        self.page.reload()
        expect(self.page.get_by_role("heading", name="Yönetim paneli")).to_be_visible()
        expect(self.page.locator("#app-shell")).to_be_hidden()

    def test_admin_claim_titles_and_read_only_detail(self) -> None:
        self.login("staff@test.invalid")
        self.go("Sahiplik talepleri")
        table = self.page.get_by_role("table", name="Sahiplik başvuruları")
        expect(table).to_contain_text("Siyah kablosuz kulaklık")
        expect(table).to_contain_text("Bulunan siyah kulaklık")
        expect(table.get_by_role("columnheader", name="KAYIP EŞYA")).to_be_visible()
        expect(table.get_by_role("columnheader", name="BULUNAN EŞYA")).to_be_visible()
        opener = self.page.get_by_role("button", name="Talep detayı")
        opener.click()
        dialog = self.page.get_by_role("dialog")
        expect(dialog).to_contain_text("Siyah kablosuz kulaklık")
        expect(dialog).to_contain_text(guid(21))
        expect(dialog).to_contain_text(guid(22))
        expect(self.page.locator("#dialog-submit")).to_be_hidden()
        self.page.keyboard.press("Escape")
        expect(opener).to_be_focused()

    def test_admin_claim_titles_missing_or_untrusted_are_safe(self) -> None:
        self.data.claims[0].pop("foundReportTitle")
        hostile = '<img src=x onerror="window.__unsafe=1">'
        self.data.claims[0]["lostReportTitle"] = hostile
        self.login("admin@test.invalid")
        self.go("Sahiplik talepleri")
        table = self.page.get_by_role("table", name="Sahiplik başvuruları")
        expect(table).to_contain_text(hostile)
        expect(table).to_contain_text("İlan başlığı mevcut değil")
        self.page.get_by_role("button", name="Talep detayı").click()
        dialog = self.page.get_by_role("dialog")
        expect(dialog).to_contain_text(hostile)
        expect(dialog).to_contain_text("İlan başlığı mevcut değil")
        expect(dialog).to_contain_text(guid(22))
        self.assertEqual(self.page.locator("table img, #action-dialog img").count(), 0)
        self.assertIsNone(self.page.evaluate("window.__unsafe"))

    def test_admin_filters_have_unique_ids_and_names(self) -> None:
        self.login("admin@test.invalid")
        for view, key, expected in (
            ("Eşya ilanları", "reports", ["status", "reportType", "isHidden"]),
            ("Sahiplik talepleri", "claims", ["status"]),
            ("Moderasyon", "moderation", ["status"]),
        ):
            self.go(view)
            controls = self.page.locator("#view-content select[data-filter]")
            expect(controls).to_have_count(len(expected))
            for field in expected:
                control = self.page.locator(
                    f"#view-content select[data-filter='{field}']"
                )
                expect(control).to_have_attribute("id", f"admin-filter-{key}-{field}")
                expect(control).to_have_attribute("name", field)
            ids = controls.evaluate_all("elements => elements.map(element => element.id)")
            self.assertEqual(len(ids), len(set(ids)))
            originals = controls.element_handles()
            self.page.get_by_role("button", name="Yenile").click()
            expect(self.page.locator(".filter-results")).to_have_attribute("aria-busy", "false")
            for original in originals:
                self.assertTrue(original.evaluate("element => element.isConnected"))
        self.page.get_by_label("Şikâyet durumu").select_option("Escalated")
        expect(self.page.locator("#admin-filter-moderation-status")).to_have_value("Escalated")

    def decide_student(self, name, approve):
        self.page.get_by_role("row").filter(has_text=name).get_by_role("button", name="İncele").click()
        dialog = self.page.get_by_role("dialog")
        dialog.get_by_role("button", name="Onayla" if approve else "Reddet", exact=True).click()
        if approve:
            dialog.locator("#review-identity").select_option("yes")
            dialog.locator("#review-control").select_option("yes")
        else:
            dialog.locator("#review-reason").select_option("not_eligible")
        dialog.get_by_role("button", name="Onayı kaydet" if approve else "Ret kararını kaydet").click()
        expect(dialog).to_be_hidden()

    def test_student_filter_remains_pointer_target_during_delayed_approval_refresh(self) -> None:
        self.login("admin@test.invalid")
        self.go("Öğrenci başvuruları")
        control = self.page.get_by_role("combobox", name="Başvuru durumu")
        expect(control).to_have_value("pending")
        original = control.element_handle()
        original_top = original.evaluate("element => element.getBoundingClientRect().top + window.scrollY")
        self.data.student_hold_status = "pending"
        self.decide_student("Sentetik Ada", approve=True)
        self.assertTrue(self.data.student_request_held.wait(3))
        self.assertTrue(original.evaluate("element => element.isConnected"),
                        "Approval refresh detached the native status select")
        hit = original.evaluate("""element => {
            const box = element.getBoundingClientRect();
            return document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2) === element;
        }""")
        self.assertTrue(hit, "Status select is not a pointer target during the refresh")
        self.assertAlmostEqual(original_top,
                               original.evaluate("element => element.getBoundingClientRect().top + window.scrollY"),
                               delta=1)
        expect(control).to_be_focused()
        control.click()
        self.page.keyboard.press("Escape")
        control.select_option("approved")
        expect(self.page.get_by_role("table")).to_contain_text("Sentetik Ada")
        self.data.release_student_request.set()
        expect(control).to_have_value("approved")

    def test_mobile_student_filter_keys_and_focus_after_rejection(self) -> None:
        self.page.set_viewport_size({"width": 390, "height": 844})
        self.page.emulate_media(reduced_motion="reduce")
        self.login("admin@test.invalid")
        self.page.locator("#menu-toggle").click()
        self.go("Öğrenci başvuruları")
        control = self.page.get_by_role("combobox", name="Başvuru durumu")
        expect(control).to_have_value("pending")
        original = control.element_handle()

        control.focus()
        control.press("ArrowDown")
        expect(control).to_have_value("approved")
        expect(self.page.get_by_text("Kayıt bulunamadı")).to_be_visible()
        expect(control).to_be_focused()
        control.press("ArrowUp")
        expect(self.page.get_by_role("table")).to_contain_text("Sentetik Deniz")
        self.decide_student("Sentetik Deniz", approve=False)
        expect(control).to_be_focused()
        expect(control).to_have_value("pending")
        control.press("End")
        expect(control).to_have_value("")
        expect(self.page.get_by_role("table")).to_contain_text("Sentetik Deniz")
        control.press("ArrowUp")
        expect(control).to_have_value("rejected")
        expect(self.page.get_by_role("table")).to_contain_text("Reddedildi")
        with self.page.expect_response(lambda response:
                                       "/admin/student-applications?" in response.url
                                       and "status=rejected" in response.url):
            self.page.get_by_role("button", name="Yenile").click()
        expect(self.page.get_by_role("table")).to_contain_text("Sentetik Deniz")
        expect(self.page.get_by_role("button", name="Yenile")).to_be_focused()
        self.assertTrue(original.evaluate("element => element === document.querySelector('[data-filter=status]')"))
        self.assertEqual(self.page.evaluate("document.getAnimations().length"), 0)
        self.assertTrue(self.page.evaluate("document.documentElement.scrollWidth <= innerWidth"))

    def test_student_filter_coalesces_refresh_and_resets_pagination(self) -> None:
        self.data.students.extend(
            dict(id=guid(60 + index), displayName=f"Sentetik kayıt {index:02d}", status="Pending",
                 studentNumber=str(110010 + index), email=f"record{index}@test.invalid", createdAtUtc=DATE)
            for index in range(22)
        )
        self.login("admin@test.invalid")
        self.go("Öğrenci başvuruları")
        control = self.page.get_by_role("combobox", name="Başvuru durumu")
        expect(control).to_have_value("pending")
        self.page.get_by_role("button", name="Sonraki").click()
        expect(self.page.get_by_role("table")).to_contain_text("Sentetik kayıt 21")
        expect(self.page.get_by_role("button", name="Önceki")).to_be_enabled()

        refresh = self.page.get_by_role("button", name="Yenile")
        self.data.student_hold_status = "pending"
        refresh.click()
        self.assertTrue(self.data.student_request_held.wait(3))
        # Multiple refreshes and a change event with the same selection cannot
        # duplicate this read or reset the page.
        refresh.click()
        refresh.click()
        control.select_option("pending")
        self.assertEqual(self.data.student_reads["pending", 20], 2)
        self.assertEqual(self.data.student_reads["pending", 0], 1)
        with self.page.expect_event("requestfailed", predicate=lambda request:
                                    "offset=20" in request.url and "status=pending" in request.url):
            control.focus()
            control.press("ArrowDown")
        expect(control).to_have_value("approved")
        expect(control).to_be_focused()
        expect(self.page.get_by_text("Kayıt bulunamadı")).to_be_visible()
        expect(self.page.get_by_role("button", name="Önceki")).to_be_disabled()
        self.data.release_student_request.set()
        control.press("ArrowDown")
        expect(control).to_have_value("rejected")
        expect(self.page.get_by_text("Kayıt bulunamadı")).to_be_visible()
        self.assertEqual(self.data.student_reads["pending", 20], 2)
        self.assertEqual(self.data.student_reads["approved", 0], 1)
        self.assertEqual(self.data.student_reads["rejected", 0], 1)

    def test_permissions_for_staff_moderator_and_denied_user(self) -> None:
        self.login("staff@test.invalid")
        expect(self.page.get_by_text("Görevli", exact=True).first).to_be_visible()
        expect(self.page.get_by_role("button", name="Moderasyon")).to_have_count(0)
        expect(self.page.get_by_role("button", name="Kullanıcılar")).to_have_count(0)
        expect(self.page.get_by_role("button", name="Denetim kayıtları")).to_have_count(0)
        self.page.get_by_role("button", name="Çıkış").click()
        self.login("moderator@test.invalid")
        self.go("Kullanıcılar")
        expect(self.page.get_by_role("table", name="Kullanıcı hesapları")).to_be_visible()
        expect(self.page.get_by_role("button", name="Rol değiştir")).to_have_count(0)
        expect(self.page.get_by_role("button", name="Denetim kayıtları")).to_have_count(0)
        self.page.get_by_role("button", name="Çıkış").click()
        self.page.locator(".admin-api-settings").evaluate("element => { element.open = true; }")
        self.page.get_by_label("API sunucu adresi").fill(self.base)
        self.page.get_by_label("E-posta").fill("visitor@test.invalid")
        self.page.get_by_label("Şifre").fill("test-password")
        self.page.get_by_role("button", name="Giriş yap").click()
        expect(self.page.locator("#login-error")).to_contain_text("yetkiniz")
        expect(self.page.locator("#app-shell")).to_be_hidden()

    def test_role_change_is_logged(self) -> None:
        self.login("admin@test.invalid")
        self.go("Kullanıcılar")
        target_row = self.page.get_by_role("row").filter(has_text="Kaybeden Kullanıcı")
        target_row.get_by_role("button", name="Rol değiştir").click()
        self.page.get_by_label("Yeni rol").select_option("Moderator")
        self.page.locator("#action-dialog").get_by_role("button", name="Rolü değiştir").click()
        expect(self.page.get_by_role("row").filter(has_text="Kaybeden Kullanıcı")).to_contain_text(
            "Moderatör"
        )
        self.go("Denetim kayıtları")
        expect(self.page.get_by_role("table", name="Hesap ve rol işlemleri")).to_contain_text("Moderatör")
        self.assertEqual(len(self.data.role_audit), 1)

    def test_student_audit_displays_decisions_only_to_bootstrap(self) -> None:
        path = self.base + "/api/v1/admin/student-application-decisions"
        self.assertEqual(401, self.page.request.get(path).status)
        self.data.accounts["moderator@test.invalid"]["role"] = "Administrator"
        self.login("moderator@test.invalid")
        self.go("Denetim kayıtları")
        expect(self.page.locator("#view-content")).to_have_attribute("aria-busy", "false")
        expect(self.page.get_by_role("heading", name="Hesap ve rol işlemleri")).to_be_visible()
        expect(self.page.get_by_role("heading", name="Öğrenci başvuru kararları")).to_have_count(0)
        token = next(token for token, email in self.data.tokens.items() if email == "moderator@test.invalid")
        self.assertEqual(403, self.page.request.get(path, headers={"Authorization": "Bearer " + token}).status)
        self.page.get_by_role("button", name="Çıkış").click()

        self.login("admin@test.invalid")
        self.go("Öğrenci başvuruları")
        self.decide_student("Sentetik Ada", approve=True)
        self.decide_student("Sentetik Deniz", approve=False)
        self.go("Denetim kayıtları")
        audit = self.page.get_by_role("table", name="Öğrenci başvuru kararları")
        expect(audit.get_by_role("row").filter(has_text=guid(51))).to_contain_text("Onaylandı")
        expect(audit.get_by_role("row").filter(has_text=guid(52))).to_contain_text("Reddedildi")
        expect(audit).to_contain_text("Demo Admin")
        expect(audit).to_contain_text("Başvuru koşulları karşılanmıyor")
        expect(audit).not_to_contain_text("Sentetik Ada")
        expect(audit).not_to_contain_text("student0@test.invalid")
        expect(audit).not_to_contain_text("110001")
        expect(audit.get_by_role("button")).to_have_count(0)

    def test_moderation_visibility_and_audit_workflow(self) -> None:
        self.login("admin@test.invalid")
        self.go("Moderasyon")
        self.page.get_by_role("button", name="Karar").click()
        self.page.get_by_label("Karar", exact=True).select_option("Escalated")
        self.page.get_by_label("Gerekçe").fill(
            "İlan tutarsız görünüyor ve ek bağımsız inceleme gerektiriyor."
        )
        self.page.locator("#action-dialog").get_by_role("button", name="Kararı kaydet").click()
        self.page.get_by_label("Şikâyet durumu").select_option("Escalated")
        expect(self.page.get_by_role("table", name="Şikâyet incelemeleri")).to_contain_text(
            "Üst incelemede"
        )
        self.page.get_by_role("button", name="İlanı gizle").click()
        self.page.get_by_label("Gerekçe").fill(
            "Bağımsız inceleme nedeniyle ilan geçici olarak gizlenmelidir."
        )
        self.page.locator("#action-dialog").get_by_role("button", name="İlanı gizle").click()
        self.assertTrue(self.data.reports[0]["isHidden"])
        self.go("Genel bakış")
        expect(self.page.locator(".metric").filter(has_text="Gizli ilanlar")
               .locator(".metric-value")).to_have_text("1")
        self.go("Eşya ilanları")
        self.page.get_by_label("Görünürlük").select_option("true")
        self.page.get_by_role("button", name="Geri aç").click()
        self.page.get_by_label("Gerekçe").fill(
            "Tekrar yapılan inceleme sonucunda görünürlük geri açılmalıdır."
        )
        self.page.locator("#action-dialog").get_by_role("button", name="Geri aç").click()
        self.assertFalse(self.data.reports[0]["isHidden"])
        self.go("Denetim kayıtları")
        expect(self.page.get_by_role("table", name="İlan görünürlük geçmişi")).to_be_visible()
        self.assertEqual(len(self.data.visibility_audit), 2)

    def test_revoked_role_forces_logout_without_reusing_old_token(self) -> None:
        self.login("staff@test.invalid")
        # login() sees the heading before the initial summary request resolves.
        # Wait for the authenticated view to finish before revoking the role.
        expect(self.page.locator(".metric")).to_have_count(8)
        expect(self.page.get_by_role("button", name="Yenile")).to_be_visible()
        with self.data.lock:
            self.data.accounts["staff@test.invalid"]["role"] = "User"
        self.page.get_by_role("button", name="Yenile").click()
        expect(self.page.get_by_role("heading", name="Yönetim paneli")).to_be_visible()
        expect(self.page.locator("#app-shell")).to_be_hidden()
        expect(self.page.locator("#login-error")).to_contain_text("yetkiniz")

    def test_conflict_error_stays_in_confirmation_dialog(self) -> None:
        self.login("admin@test.invalid")
        self.data.moderation[0]["status"] = "Escalated"
        self.go("Eşya ilanları")
        self.page.get_by_role("button", name="Gizle").first.click()
        self.page.get_by_label("Üst incelemedeki moderasyon dosyası kimliği").fill(guid(41))
        self.page.get_by_label("Gerekçe").fill(
            "Şikâyet incelendi, ilan geçici olarak gizlenmelidir."
        )
        # Simulate another administrator having hidden the report already.
        self.data.reports[0]["isHidden"] = True
        self.page.locator("#action-dialog").get_by_role("button", name="İlanı gizle").click()
        expect(self.page.locator("#dialog-error")).to_contain_text("Kayıt")
        expect(self.page.locator("#action-dialog")).to_be_visible()
        self.page.keyboard.press("Escape")
        expect(self.page.locator("#action-dialog")).to_be_hidden()

    def test_stale_dashboard_request_cannot_replace_new_view(self) -> None:
        self.login("admin@test.invalid")
        expect(self.page.locator(".metric")).to_have_count(8)
        self.data.delay_summary_seconds = 0.8
        self.data.summary_requested.clear()
        self.page.get_by_role("button", name="Yenile").click()
        self.assertTrue(self.data.summary_requested.wait(3), "Expected a pending summary fetch")
        self.go("Eşya ilanları")
        expect(self.page.get_by_role("heading", name="Eşya ilanları")).to_be_visible()
        expect(self.page.get_by_role("table", name="İlan kayıtları")).to_be_visible()
        self.page.wait_for_timeout(950)
        expect(self.page.get_by_role("heading", name="Eşya ilanları")).to_be_visible()
        expect(self.page.get_by_role("table", name="İlan kayıtları")).to_be_visible()

    def test_keyboard_skip_navigation_and_mobile_menu(self) -> None:
        self.page.set_viewport_size({"width": 390, "height": 780})
        expect(self.page.locator("#skip-link")).to_be_hidden()
        self.login("admin@test.invalid")
        expect(self.page.locator("#skip-link")).to_be_visible()
        toggle = self.page.get_by_role("button", name="Menüyü aç")
        expect(toggle).to_have_attribute("aria-expanded", "false")
        toggle.click()
        expect(toggle).to_have_attribute("aria-expanded", "true")
        self.page.keyboard.press("Escape")
        expect(toggle).to_have_attribute("aria-expanded", "false")
        self.page.locator("#skip-link").focus()
        self.page.keyboard.press("Enter")
        self.assertEqual(urlsplit(self.page.url).fragment, "main-content")

    def test_rate_limit_and_server_error_are_explained(self) -> None:
        self.login("admin@test.invalid")
        self.data.fail_users_status = 429
        self.go("Kullanıcılar")
        expect(self.page.locator("#toast")).to_contain_text("İstek sınırına ulaşıldı")
        self.data.fail_users_status = 500
        self.page.get_by_role("button", name="Yenile").click()
        expect(self.page.locator("#toast")).to_contain_text("HTTP 500")
        self.data.fail_users_status = 403
        self.page.get_by_role("button", name="Yenile").click()
        expect(self.page.locator("#toast")).to_have_attribute("data-kind", "denied")

    def test_mobile_detail_and_filter_keep_keyboard_focus(self) -> None:
        self.page.set_viewport_size({"width": 320, "height": 780})
        self.page.emulate_media(reduced_motion="reduce")
        self.login("admin@test.invalid")
        toggle = self.page.locator("#menu-toggle")
        toggle.press("Enter")
        expect(self.page.locator("#menu [aria-current=page]")).to_be_focused()
        self.page.keyboard.press("Escape")
        expect(toggle).to_be_focused()
        toggle.click()
        self.go("Eşya ilanları")
        expect(self.page.locator("#section-title")).to_be_focused()
        control = self.page.get_by_label("İlan türü")
        control.focus()
        control.select_option("Lost")
        expect(control).to_be_focused()
        detail = self.page.get_by_role("button", name="İlan detayı")
        detail.press("Enter")
        expect(self.page.get_by_role("dialog")).to_contain_text("Kütüphane")
        expect(self.page.locator("#dialog-submit")).to_be_hidden()
        self.page.keyboard.press("Escape")
        expect(detail).to_be_focused()
        self.assertEqual(self.page.evaluate("document.getAnimations().length"), 0)
        self.assertTrue(self.page.evaluate("document.documentElement.scrollWidth <= innerWidth"))

    def test_pending_write_waits_for_api_and_disallows_repetition(self) -> None:
        self.login("admin@test.invalid")
        self.go("Moderasyon")
        self.page.get_by_role("button", name="Karar", exact=True).click()
        self.page.get_by_label("Gerekçe").fill("Sentetik dosya için bağımsız karar.")
        actions = []
        def delay(route):
            actions.append((route, route.fetch()))
        self.page.route("**/decision", delay)
        submit = self.page.locator("#dialog-submit")
        submit.click()
        expect(self.page.locator("#dialog-progress")).to_contain_text("API yanıtı")
        expect(submit).to_be_disabled()
        self.page.keyboard.press("Escape")
        expect(self.page.get_by_role("dialog")).to_be_visible()
        self.page.locator("#action-form").dispatch_event("submit", {"cancelable": True})
        self.assertEqual(len(actions), 1)
        expect(self.page.locator("#toast")).not_to_contain_text("İşlem tamamlandı")
        actions[0][0].fulfill(response=actions[0][1])
        expect(self.page.locator("#toast")).to_contain_text("İşlem tamamlandı")
        expect(self.page.get_by_role("dialog")).to_be_hidden()

    def test_portable_path_uses_current_origin_and_csp(self) -> None:
        csp_errors = []
        self.page.on("console", lambda message:
            csp_errors.append(message.text) if "content security policy" in message.text.lower() else None)
        self.page.goto(self.base + "/demo/admin/")
        self.page.locator(".admin-api-settings").evaluate("element => { element.open = true; }")
        api = self.page.get_by_label("API sunucu adresi")
        expect(api).to_have_value(self.base)
        self.assertTrue(api.evaluate("element => element.readOnly"))
        self.page.get_by_label("E-posta").fill("admin@test.invalid")
        self.page.get_by_label("Şifre").fill("test-password")
        self.page.get_by_role("button", name="Giriş yap").click()
        expect(self.page.locator(".metric")).to_have_count(8)
        expect(self.page.locator("#api-status")).to_have_text("API yanıt verdi · Yerel HTTP")
        self.assertEqual(csp_errors, [])

    def test_non_loopback_http_is_rejected_before_network(self) -> None:
        destinations = []
        self.page.on("request", lambda request: destinations.append(request.url))
        self.page.locator(".admin-api-settings").evaluate("element => { element.open = true; }")
        self.page.get_by_label("API sunucu adresi").fill("http://example.invalid")
        self.page.get_by_label("E-posta").fill("admin@test.invalid")
        self.page.get_by_label("Şifre").fill("test-password")
        self.page.get_by_role("button", name="Giriş yap").click()
        expect(self.page.locator("#login-error")).to_contain_text("HTTPS")
        self.assertEqual(destinations, [])

    def test_unsafe_report_title_is_rendered_as_plain_text(self) -> None:
        self.data.reports[0]["title"] = '<img src=x onerror="window.__unsafe=true">'
        self.login("admin@test.invalid")
        self.go("Eşya ilanları")
        expect(self.page.get_by_role("table", name="İlan kayıtları")).to_contain_text(
            '<img src=x onerror="window.__unsafe=true">'
        )
        self.assertEqual(self.page.locator("table img").count(), 0)
        self.assertIsNone(self.page.evaluate("window.__unsafe"))


if __name__ == "__main__":
    unittest.main()
