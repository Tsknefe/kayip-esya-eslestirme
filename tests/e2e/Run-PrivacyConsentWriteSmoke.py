"""Synthetic, isolated SQLite HTTP write and concurrency checks; never legal consent."""
import contextlib
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from pathlib import Path
import runpy
import re
import secrets
import sqlite3
import tempfile
import threading

helper = runpy.run_path(str(Path(__file__).with_name("Run-PrivacyConsentReadSmoke.py")))
server, request, register, require = (helper[k] for k in ("server", "request", "register", "require"))
ROUTE = helper["ROUTE"]


def main():
    with tempfile.TemporaryDirectory(prefix="kayipesya-consent-write-") as directory:
        temp = Path(directory)
        db = temp / "synthetic.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        email_a, email_b = "write-a@example.test", "write-b@example.test"
        started = datetime.now(timezone.utc)
        with server(temp, db, secret, "Development", "true", "true") as base:
            registration, _ = request(base, "/api/v1/auth/registration-documents", 200)
            a = register(base, email_a, password, registration)
            b = register(base, email_b, password, registration)
            docs, _ = request(base, ROUTE + "/documents", 200, a)
            require(docs["isDraft"] and docs["canRecord"], "draft writes explicitly enabled")
            doc = next(d for d in docs["documents"] if d["purpose"] == "LocalPhotoAnalysis")
            doc2 = next(d for d in docs["documents"] if d["purpose"] == "MaskedPhotoPublication")
            grant, withdraw = ROUTE + "/1/grant", ROUTE + "/1/withdraw"

            def payload(revision, document=doc):
                return {"expectedRevision": revision, "documentVersion": document["version"],
                        "documentSha256": document["sha256"], "confirmed": True}

            request(base, grant, 401, payload=payload(0))
            request(base, withdraw, 401, payload={"expectedRevision": 0})
            request(base, grant, 400, a, payload={})
            request(base, grant, 400, a, payload=dict(payload(0), confirmed=False))
            request(base, grant, 400, a, payload=dict(payload(0), expectedRevision=-1))
            request(base, ROUTE + "/99/grant", 400, a, payload=payload(0))
            request(base, grant, 409, a, payload=dict(payload(0), documentVersion="review-draft-v1"))
            request(base, grant, 409, a, payload=dict(payload(0), documentSha256="0" * 64))
            request(base, grant, 409, a, payload=payload(0, doc2))
            request(base, withdraw, 400, a, payload={})
            result, _ = request(base, withdraw, 200, a, payload={"expectedRevision": 0})
            require(not result["changed"] and result["revision"] == 0, "withdraw without grant is no-op")
            state, _ = request(base, ROUTE + "/", 200, a)
            require(all(s["revision"] == 0 for s in state["states"]), "invalid requests made no writes")

            def race(route, body, revision, action):
                barrier = threading.Barrier(2)
                def submit():
                    barrier.wait(timeout=5)
                    result, _ = request(base, route, (200, 409), a, payload=body)
                    return result
                with ThreadPoolExecutor(max_workers=2) as pool:
                    first, second = pool.submit(submit), pool.submit(submit)
                    results = [first.result(), second.result()]
                wins = [r for r in results if r is not None]
                require(len(wins) == 1 and wins[0]["changed"] and wins[0]["revision"] == revision
                        and wins[0]["lastAction"] == action,
                        "concurrent " + action + ": exactly one HTTP 200 and one HTTP 409")

            race(grant, payload(0), 1, "Grant")
            result, cache = request(base, grant, 200, a, payload=payload(1))
            require(not result["changed"] and result["revision"] == 1 and "no-store" in cache.lower(),
                    "duplicate current grant is no-op; no-store")
            request(base, withdraw, 409, a, payload={"expectedRevision": 0})
            race(withdraw, {"expectedRevision": 1}, 2, "Withdraw")
            result, _ = request(base, withdraw, 200, a, payload={"expectedRevision": 2})
            require(not result["changed"] and result["revision"] == 2, "duplicate withdrawal is no-op")
            result, _ = request(base, grant, 200, a, payload=payload(2))
            require(result["changed"] and result["revision"] == 3, "regrant advances revision")
            result, _ = request(base, ROUTE + "/2/grant", 200, a, payload=payload(0, doc2))
            require(result["changed"] and result["revision"] == 1, "independent purpose starts at revision one")
            with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as conn:
                user_a = conn.execute('SELECT "Id" FROM "Users" WHERE "Email"=?', (email_a,)).fetchone()[0]
                user_b = conn.execute('SELECT "Id" FROM "Users" WHERE "Email"=?', (email_b,)).fetchone()[0]
            other, _ = request(base, ROUTE + "/", 200, b)
            require(all(s["revision"] == 0 for s in other["states"]), "other user initially unaffected")
            result, _ = request(base, grant + "?userId=" + user_a, 200, b,
                                payload=dict(payload(0), userId=user_a))
            require(result["changed"] and result["revision"] == 1, "caller identity wins over supplied userId")
            history, _ = request(base, ROUTE + "/1/history", 200, a)
            require([(i["revision"], i["action"]) for i in history["items"]] ==
                    [(3, "Grant"), (2, "Withdraw"), (1, "Grant")], "own history retains all transitions once")
            for item in history["items"]:
                stamp = item["recordedAtUtc"].replace("Z", "+00:00")
                # .NET emits up to seven fractional digits; Python 3.9 needs six.
                stamp = re.sub(r"\.(\d+)(?=[+-])", lambda m: "." + (m.group(1) + "000000")[:6], stamp)
                recorded = datetime.fromisoformat(stamp)
                require(item["documentVersion"] == doc["version"] and item["documentSha256"] == doc["sha256"]
                        and started <= recorded <= datetime.now(timezone.utc), "server UTC and document evidence")
            other, _ = request(base, ROUTE + "/1/history", 200, b)
            require(len(other["items"]) == 1 and other["items"][0]["revision"] == 1, "other user own history only")

        for environment, read_flag, write_flag in (("Development", "true", "false"),
                ("Development", "false", "true"), ("Production", "true", "true"),
                ("Staging", "true", "true")):
            with server(temp, db, secret, environment, read_flag, write_flag) as base:
                request(base, "/api/v1/auth/me", 200, a)
                request(base, grant, 404, a, payload=payload(3))
                request(base, withdraw, 404, a, payload={"expectedRevision": 3})
                if environment == "Development" and read_flag == "true":
                    docs, _ = request(base, ROUTE + "/documents", 200, a)
                    require(not docs["canRecord"], "read-only mode advertises no writes")
                require(True, "write routes absent: " + environment + " " + read_flag + "/" + write_flag)

        with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as conn:
            rows = conn.execute('SELECT "UserId","Purpose","Revision","Action","DocumentVersion","DocumentSha256" '
                                'FROM "PrivacyConsentEvents" ORDER BY "UserId","Purpose","Revision"').fetchall()
            expected = [(user_a, 1, rev, action, doc["version"], doc["sha256"])
                        for rev, action in ((1,1),(2,2),(3,1))]
            expected += [(user_a,2,1,1,doc2["version"],doc2["sha256"]),
                         (user_b,1,1,1,doc["version"],doc["sha256"])]
            require(sorted(rows) == sorted(expected), "exact persisted event ledger; disabled routes made no writes")
            require(conn.execute("PRAGMA integrity_check").fetchone()[0] == "ok" and
                    not conn.execute("PRAGMA foreign_key_check").fetchall(), "database integrity")
    print("PHASE 6.03B ISOLATED WRITE HTTP SMOKE PASSED", flush=True)


if __name__ == "__main__":
    main()
