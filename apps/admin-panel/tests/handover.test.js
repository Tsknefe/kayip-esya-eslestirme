"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const root = path.join(__dirname, "..", "user-portal");
const code = fs.readFileSync(path.join(root, "handover.js"), "utf8");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const css = fs.readFileSync(path.join(root, "handover.css"), "utf8");
const handover = require("../user-portal/handover.js");
const qrcode = require("../user-portal/vendor/qrcode-generator.js");
const license = fs.readFileSync(path.join(root, "vendor", "qrcode-generator.LICENSE"), "utf8");
const claimId = "11111111-1111-4111-8111-111111111111";
const valid = "AbCdEfGhiJkLMNoPqRsTuVwXyZ0123456789_abCDef";

test("handover accepts only 43-character ASCII URL-safe codes", () => {
  assert.equal(valid.length, 43);
  assert.equal(handover.validCode(valid), true);
  for (const code of ["", "x".repeat(42), "x".repeat(44), "a@example.com", valid + "=", "ą".repeat(43), null, undefined]) {
    assert.equal(handover.validCode(code), false);
  }
});
test("claim must be approved and GUID-scoped", () => {
  assert.equal(handover.validClaim({id:claimId,status:"Approved"}),true);
  assert.equal(handover.validClaim({id:claimId,status:"Pending"}),false);
  assert.equal(handover.validClaim({id:"invalid",status:"Approved"}),false);
});
test("issued response shape refuses invalid or missing expiry", () => {
  assert.deepEqual(handover.validateIssued({
    code:valid,expiresAtUtc:"2026-11-21T12:00:00Z"
  }),{code:valid,expiresAtUtc:"2026-11-21T12:00:00Z"});
  assert.throws(()=>handover.validateIssued({code:valid,expiresAtUtc:"bogus"}));
  assert.throws(()=>handover.validateIssued({code:"test",expiresAtUtc:"2026-11-21T12:00:00Z"}));
  assert.throws(()=>handover.validateIssued(null));
});
test("MIT QR encoder generates deterministic local modules, varying by secret", () => {
  assert.equal(typeof qrcode, "function");
  const m = handover.qrMatrix(valid, qrcode);
  const n = handover.qrMatrix("Z" + valid.slice(1), qrcode);
  assert.ok(m.getModuleCount()>=21 && m.getModuleCount()<=177);
  assert.equal(m.getModuleCount(),n.getModuleCount());
  const rows = (q) => Array.from({length:q.getModuleCount()},(_,y)=>
    Array.from({length:q.getModuleCount()},(_,x)=>q.isDark(y,x)?"1":"0").join("")).join("\n");
  assert.equal(rows(m),rows(handover.qrMatrix(valid,qrcode)));
  assert.notEqual(rows(m),rows(n));
  assert.match(license,/MIT License/);
  assert.match(license,/Kazuhiko Arase/);
});
test("QR SVG is rendered with namespace DOM, white quiet zone and dark modules", () => {
  const made=[];
  const doc={createElementNS:(ns,tag)=>{
    assert.equal(ns,"http://www.w3.org/2000/svg");
    const el={tag,attrs:{},children:[],setAttribute(k,v){this.attrs[k]=v;},
      appendChild(child){this.children.push(child);}};
    made.push(el);
    return el;
  }};
  const svg=handover.renderQrSvg(doc,valid,qrcode);
  assert.equal(svg.tag,"svg");
  assert.equal(svg.attrs.role,"img");
  assert.match(svg.attrs.viewBox,/^0 0 \d+ \d+$/);
  assert.equal(svg.children[0].tag,"rect");
  assert.equal(svg.children[0].attrs.fill,"#ffffff");
  assert.equal(svg.children[1].tag,"path");
  assert.ok(svg.children[1].attrs.d.length > 500);
  assert.equal(made.length,3);
});
test("code-only portal does not load the retained QR encoder and keeps restrictive CSP", () => {
  const encoder='src="./vendor/qrcode-generator.js"';
  const module='src="./handover.js?v=';
  const main='src="./app.js?v=';
  assert.equal(html.indexOf(encoder), -1);
  assert.ok(html.indexOf(module)>0);
  assert.ok(html.indexOf(main)>html.indexOf(module));
  assert.match(html,/script-src 'self'/);
  assert.match(html,/href="\.\/handover.css"/);
  assert.match(css,/handover-qr/);
});
test("UI never exports tokens to web services, storage, URLs, HTML injection or logging", () => {
  assert.doesNotMatch(code,/localStorage|sessionStorage|document\.cookie|innerHTML|insertAdjacentHTML|console\.|fetch\s*\(/);
  assert.doesNotMatch(code,/navigator\.clipboard|window\.open|location\.|iframe|sendBeacon/);
  const activeUi = code.slice(code.indexOf("function openIssue("), code.indexOf("const api = Object.freeze"));
  assert.doesNotMatch(activeUi,/QR|renderQrSvg|qrcode/);
  assert.match(activeUi,/secret\.replaceChildren\(codeLabel, codeText, expiry,/);
  assert.match(app,/isReceived \? "Teslim kodu ile doğrula" : "Güvenli teslim kodu oluştur"/);
  assert.match(code,/codeField\.value = ""/);
  assert.match(code,/physicalHandoverConfirmed: true/);
});
test("legacy bypass delivery is removed; approved participants see distinct actions", () => {
  assert.doesNotMatch(app,/async function deliverClaim/);
  assert.match(app,/openHandover\(c, isReceived\)/);
  assert.match(app,/KayipHandover\.openRedeem/);
  assert.match(app,/KayipHandover\.openIssue/);
  // Check logout invariants independently of the exact statement ordering.
  // Preview tab-session cleanup was added in Phase 5.7; the old regex
  // expected a hard-coded function prefix and failed despite correct behavior.
  const logoutStart = app.indexOf("function logout()");
  assert.ok(logoutStart >= 0, "The portal must define logout()");
  const logout = app.slice(logoutStart, logoutStart + 950);
  assert.match(logout, /previewSession\?\.clear\(sessionScope\)/);
  assert.match(logout, /clear\(\$\("content"\)\)/);
  assert.match(logout, /state\.token\s*=\s*""/);
  assert.match(logout, /state\.user\s*=\s*null/);
  assert.doesNotMatch(app,/prompt\("Fiziksel teslimi onaylıyorsan TESLIM/);
});
