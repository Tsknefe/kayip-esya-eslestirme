"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const read = file => fs.readFileSync(path.join(__dirname, "..", "user-portal", file), "utf8");
const app = read("app.js"), html = read("index.html"), css = read("login-polish.css");
test("login mode remains correct with unrelated URL parameters", () => {
  const start = app.indexOf("  function loginModeOf(");
  const end = app.indexOf("  const loginMode =", start);
  assert.ok(start >= 0 && end > start);
  const mode = vm.runInNewContext(app.slice(start,end) + "\nloginModeOf", {URLSearchParams});
  assert.equal(mode("?mode=student&utm_source=chatgpt.com"), "student");
  assert.equal(mode("?x=1&mode=staff"), "staff");
  assert.equal(mode("?mode=student&mode=staff"), "normal");
  assert.equal(mode(""), "normal");
  assert.equal(mode("?mode=admin"), "normal");
});
test("public login rejection uses a generic localized message without account disclosure", () => {
  const start = app.indexOf("      if (response.status === 401 && !token &&");
  const end = app.indexOf("      if (response.status===403)", start);
  assert.ok(start >= 0 && end > start);
  const snippet = app.slice(start,end);
  const get = (status, token, path) => vm.runInNewContext('let reason = "original";\n' + snippet + '\nreason', {response:{status}, token, path});
  const normal = get(401, "", "/api/v1/auth/token");
  assert.match(normal, /Giriş yapılamadı/);
  assert.equal(get(401, "", "/api/v1/auth/student-token"), normal);
  assert.equal(get(401, "jwt", "/api/v1/auth/token"), "original");
  assert.equal(get(403, "", "/api/v1/auth/token"), "original");
  assert.match(app, /response.status === 401 && token/);
});
test("legal documents have keyboard-focusable scroll regions and separate checks", () => {
  for (const id of ["privacy", "terms"]) {
    assert.match(html, new RegExp('id="registration-' + id + '-text"[^>]*tabindex="0"[^>]*role="region"'));
    assert.match(html, new RegExp('id="registration-' + id + '-check" type="checkbox" required'));
  }
  assert.match(css, /max-height: min\(20rem, 45vh\); overflow-y: auto/);
  assert.match(css, /\.registration-document-text\):focus-visible/);
});
test("student autofill hints and registration notice do not change authentication rules", () => {
  assert.match(app, /input\.name = "studentNumber";[\s\S]*?input\.autocomplete = "off"/);
  assert.match(app, /input\.pattern = "\[0-9\]\{1,32\}"/);
  assert.match(app, /if \(accepted\) \{[\s\S]*?false, true, false\);[\s\S]*?window\.scrollTo\(\{top:0/);
  assert.match(app, /state\.user\.isStudent !== studentMode/);
});
