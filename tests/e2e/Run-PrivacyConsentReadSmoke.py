"""Disposable, loopback-only consent read API smoke. No real database or credentials."""
import contextlib
import hashlib
import json
import os
from pathlib import Path
import secrets
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / "src" / "KayipEsya.Api"
DLL = PROJECT / "bin" / "Release" / "net10.0" / "KayipEsya.Api.dll"
ROUTE = "/api/v1/privacy/consents"
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def require(condition, label):
    if not condition:
        raise RuntimeError(label)
    print("[OK] " + label, flush=True)


def request(base, route, expected, token=None, payload=None):
    headers = {}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if payload is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(base + route, data=data, headers=headers)
    try:
        response = OPENER.open(req, timeout=12)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        status = response.code
        raw = response.read()
        cache = response.headers.get("Cache-Control", "")
    if status not in (expected if isinstance(expected, tuple) else (expected,)):
        raise RuntimeError(f"{route}: expected HTTP {expected}, got {status}")
    return (json.loads(raw) if raw and status in (200, 202) else None), cache


@contextlib.contextmanager
def server(temp, db, secret, environment, flag, write_flag="false", postgres=None, frontend_origin=None, fake_model_origin=None):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    base = f"http://127.0.0.1:{port}"
    env = os.environ.copy()
    env.update({
        "Database__Provider": "Sqlite",
        "ConnectionStrings__Default": f"Data Source={db};Foreign Keys=True",
        "ConnectionStrings__Postgres": "Host=127.0.0.1;Port=1;Database=isolated;Username=test;Password=test",
        "Database__ApplyPostgresMigrationsOnStartup": "false",
        "Jwt__Secret": secret,
        "Jwt__Issuer": "ConsentSmoke",
        "Jwt__Audience": "ConsentSmoke",
        "ASPNETCORE_ENVIRONMENT": environment,
        "DOTNET_ENVIRONMENT": environment,
        "ASPNETCORE_URLS": base,
        "StudentApplications__EnableDraftRegistration": "true",
        "PrivacyConsent__EnableDraftApi": flag,
        "PrivacyConsent__EnableDraftWrites": write_flag,
        "PrivacyConsent__RequireApprovedProcessing": "false",
        "Redis__Enabled": "false",
        "RabbitMq__Enabled": "false",
        "LocalAi__Enabled": "false",
        "Elasticsearch__Enabled": "false",
        "Observability__Enabled": "false",
        "Admin__UserIds": str(uuid.uuid4()),
        "PhotoStorage__Root": str(temp / "photos"),
    })
    if fake_model_origin is not None:
        import re
        if not re.fullmatch(r"http://127\.0\.0\.1:[0-9]+/", fake_model_origin):
            raise ValueError("Expected a disposable loopback model")
        env.update({"LocalAi__Enabled": "true", "LocalAi__BaseUrl": fake_model_origin,
                    "LocalAi__VisionModel": "synthetic-test"})
    if frontend_origin is not None:
        env["Cors__AllowedOrigins__0"] = frontend_origin
    if postgres is not None:
        env.update({
            "Database__Provider": "Postgres",
            "ConnectionStrings__Postgres": postgres,
            "Database__ApplyPostgresMigrationsOnStartup": str(environment == "Development").lower(),
        })
    with (temp / "server.log").open("wb") as log:
        process = subprocess.Popen(["dotnet", str(DLL), "--urls", base],
                                   cwd=PROJECT, env=env, stdout=log, stderr=subprocess.STDOUT)
        try:
            deadline = time.monotonic() + 40
            while time.monotonic() < deadline and process.poll() is None:
                try:
                    body, _ = request(base, "/health", 200)
                    if body.get("status") == "ok":
                        break
                except (OSError, RuntimeError, ValueError):
                    pass
                time.sleep(.25)
            else:
                raise RuntimeError("Disposable API failed health check")
            if process.poll() is not None:
                raise RuntimeError("Disposable API exited")
            yield base
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


def register(base, email, password, docs):
    request(base, "/api/v1/auth/register", 202, payload={
        "email": email, "password": password, "displayName": "Synthetic Consent Smoke",
        "privacyAcknowledged": True, "termsAccepted": True,
        "privacyNoticeVersion": docs["privacyNotice"]["version"],
        "privacyNoticeSha256": docs["privacyNotice"]["sha256"],
        "termsVersion": docs["terms"]["version"],
        "termsSha256": docs["terms"]["sha256"],
    })
    result, _ = request(base, "/api/v1/auth/token", 200,
                        payload={"email": email, "password": password})
    return result["accessToken"]


def main():
    if not DLL.is_file():
        raise RuntimeError("Build the API in Release first")
    with tempfile.TemporaryDirectory(prefix="kayipesya-consent-read-") as directory:
        temp = Path(directory)
        db = temp / "synthetic.db"
        secret = secrets.token_urlsafe(48)
        password = "synthetic-" + secrets.token_hex(16)
        email_a, email_b = "consent-a@example.test", "consent-b@example.test"
        with server(temp, db, secret, "Development", "true") as base:
            require(db.is_file(), "isolated SQLite exists")
            for route in (ROUTE + "/documents", ROUTE + "/", ROUTE + "/1/history"):
                request(base, route, 401)
            require(True, "anonymous access rejected on all routes")
            registration, _ = request(base, "/api/v1/auth/registration-documents", 200)
            token_a = register(base, email_a, password, registration)
            token_b = register(base, email_b, password, registration)
            docs, cache = request(base, ROUTE + "/documents", 200, token_a)
            require(docs["isDraft"] and not docs["canRecord"] and len(docs["documents"]) == 3,
                    "three separate draft documents; recording disabled")
            require("no-store" in cache.lower(), "documents no-store")
            for doc in docs["documents"]:
                require(doc["isDraft"] and hashlib.sha256(doc["text"].encode("utf-8")).hexdigest() == doc["sha256"],
                        "document digest verified: " + doc["purpose"])
            states, cache = request(base, ROUTE + "/", 200, token_a)
            require("no-store" in cache.lower() and states["isDraft"] and not states["canRecord"]
                    and len(states["states"]) == 3 and all(s["revision"] == 0 and s["lastAction"] is None
                    for s in states["states"]), "registration creates no consent; state no-store")
            doc = next(d for d in docs["documents"] if d["purpose"] == "LocalPhotoAnalysis")
            # Fixture seed only, in this newly created database, not an API grant.
            with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=rw", uri=True)) as conn:
                conn.execute("PRAGMA foreign_keys=ON")
                with conn:
                    user_a = conn.execute('SELECT "Id" FROM "Users" WHERE "Email"=?', (email_a,)).fetchone()[0]
                    for revision in range(1, 53):
                        conn.execute('INSERT INTO "PrivacyConsentEvents" '
                                     '("Id","UserId","Purpose","Action","Revision","DocumentVersion","DocumentSha256","RecordedAtUtc") '
                                     'VALUES (?,?,?,?,?,?,?,?)',
                                     (str(uuid.uuid4()).upper(), user_a, 1, 1 if revision % 2 else 2,
                                      revision, doc["version"], doc["sha256"], "2026-12-06 12:00:00"))
            states, _ = request(base, ROUTE + "/", 200, token_a)
            state = next(s for s in states["states"] if s["purpose"] == "LocalPhotoAnalysis")
            require(state["revision"] == 52 and state["lastAction"] == "Withdraw", "latest revision returned")
            history, cache = request(base, ROUTE + "/1/history", 200, token_a)
            require("no-store" in cache.lower() and len(history["items"]) == 50
                    and history["items"][0]["revision"] == 52 and history["nextBeforeRevision"] == 3,
                    "history pagination and no-store")
            rest, _ = request(base, ROUTE + "/1/history?beforeRevision=3", 200, token_a)
            require([i["revision"] for i in rest["items"]] == [2, 1] and rest["nextBeforeRevision"] is None,
                    "cursor returns remaining history")
            other, _ = request(base, ROUTE + "/1/history?userId=" + user_a, 200, token_b)
            require(other["items"] == [], "other user's history inaccessible even with supplied identity")
            other_states, _ = request(base, ROUTE + "/", 200, token_b)
            require(all(s["revision"] == 0 for s in other_states["states"]), "other user's state isolated")
            request(base, ROUTE + "/99/history", 400, token_a)
            request(base, ROUTE + "/1/history?beforeRevision=0", 400, token_a)
            request(base, ROUTE + "/", 405, token_a, payload={})
            require(True, "invalid purpose/cursor rejected and write method absent")
        for environment, flag in (("Development", "false"), ("Production", "true"), ("Staging", "true")):
            with server(temp, db, secret, environment, flag) as base:
                request(base, "/api/v1/auth/me", 200, token_a)
                for route in (ROUTE + "/documents", ROUTE + "/", ROUTE + "/1/history"):
                    request(base, route, 404, token_a)
                require(True, f"all draft routes absent: {environment}, flag={flag}")
        with contextlib.closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True)) as conn:
            require(conn.execute('SELECT COUNT(*) FROM "PrivacyConsentEvents"').fetchone()[0] == 52,
                    "read endpoints made no writes")
            require(conn.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
                    and conn.execute("PRAGMA foreign_key_check").fetchall() == [], "database integrity")
    print("PHASE 6.03A ISOLATED HTTP SMOKE PASSED", flush=True)


if __name__ == "__main__":
    main()
