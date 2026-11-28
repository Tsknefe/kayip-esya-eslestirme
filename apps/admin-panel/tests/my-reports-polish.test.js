"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const dir = path.join(__dirname,"..","user-portal");
const app = fs.readFileSync(path.join(dir,"app.js"),"utf8");
const journey = fs.readFileSync(path.join(dir,"campus-journey.js"),"utf8");
const html = fs.readFileSync(path.join(dir,"index.html"),"utf8");
const css = fs.readFileSync(path.join(dir,"my-reports-polish.css"),"utf8");

test("my reports style loads last, scoped to native report disclosure cards",()=>{
  assert.match(html,/href="\.\/my-reports-polish\.css"/);
  assert.ok(html.indexOf("visual-consistency.css") < html.indexOf("my-reports-polish.css"));
  assert.match(css,/\.journey-ledger-layout \.journey-report-summary/);
  assert.match(css,/\.journey-ledger-layout \.journey-item-mark svg/);
  assert.match(css,/width: 26px/);
  assert.match(css,/height: 26px/);
  assert.match(css,/@media \(prefers-reduced-motion:reduce\)/);
});
test("my reports header uses live reports count and keeps normal fallback",()=>{
  assert.match(app,/const reports = await request\("\/api\/v1\/reports\/mine", \{\}, scope\)/);
  assert.match(app,/reports\.length \+ " ilan kaydı"/);
  assert.match(app,/if \(!journey\) \{ el\.append\(list\); return; \}/);
  assert.match(app,/list\.classList\.add\("journey-ledger"\)/);
});
test("report type, state, actions and privacy tools are unchanged",()=>{
  assert.match(journey,/row\.dataset\.reportType = report\.reportType === "Lost"/);
  assert.match(journey,/row\.dataset\.status = report\.isHidden/);
  assert.match(journey,/const row = make\("details", "journey-report"\)/);
  assert.match(journey,/const disclosure = make\("details", "journey-tool-group"\)/);
  assert.match(journey,/loadPrivateImage\(`\/api\/v1\/reports\//);
  assert.match(app,/button\("Eşleşmeleri gör"/);
  assert.match(app,/button\("Hibrit eşleştirme"/);
  assert.match(app,/button\("Fotoğraf gizliliğini denetle"/);
});
test("responsive layout does not change overview or map components",()=>{
  assert.match(css,/@media \(max-width: 760px\)/);
  assert.match(css,/@media \(max-width: 540px\)/);
  assert.doesNotMatch(css,/\.cj-overview\s*\{/);
  assert.doesNotMatch(css,/\.cj-campus-map\s*\{/);
});

test("owner thumbnail uses compact wrapping layout and centered mobile preview",()=>{
  const section=css.slice(css.indexOf("/* Phase 5.22.2:"));
  assert.match(section,/\.journey-report-detail > \.journey-photo\s*\{[^}]*display: flex;[^}]*flex-wrap: wrap;[^}]*width: fit-content;[^}]*max-width: 100%;/s);
  assert.match(section,/@media \(max-width: 540px\)\s*\{[^}]*\.journey-photo\s*\{[^}]*grid-template-columns: minmax\(0,1fr\);[^}]*width: 100%;[^}]*justify-items: center;/s);
  assert.match(section,/\.cj-owner-thumbnail-frame \.journey-thumbnail\s*\{[^}]*max-height: 160px;[^}]*height: auto;[^}]*object-fit: contain;/s);
});
test("owner thumbnail actions use theme tokens and visible keyboard focus",()=>{
  const section=css.slice(css.indexOf("/* Phase 5.22.2:"));
  assert.match(section,/\.journey-photo > \.btn\s*\{[^}]*min-height: 44px;[^}]*color: var\(--cj-green\);[^}]*background: var\(--cj-card-bg\);[^}]*border-color: var\(--cj-rule\);/s);
  assert.match(section,/\.journey-photo > \.btn:focus-visible\s*\{[^}]*outline: 3px solid var\(--cj-focus\);/s);
  assert.match(section,/@media \(forced-colors: active\)[\s\S]*outline-color: Highlight;/);
});
test("owner thumbnail empty status stays available without occupying layout space",()=>{
  const section=css.slice(css.indexOf("/* Phase 5.22.2:"));
  assert.match(section,/\.journey-photo > \[role="status"\]:empty\s*\{[^}]*display: block;[^}]*position: absolute;[^}]*clip-path: inset\(50%\);/s);
  assert.match(journey,/feedback\.setAttribute\("role", "status"\)/);
});

function pendingMineHarness() {
  const vm = require("node:vm");
  const view = new AbortController();
  let finish;
  const pendingPhotoDeletion = new Promise(resolve => { finish = resolve; });
  const calls = [];
  const stop = new Error("stop after request");
  const el = {isConnected:true};
  const ctx = {view, pendingPhotoDeletion, pendingReportStatus:undefined, request:async (...args) => {
    calls.push(args);
    throw stop;
  }};
  const source = app.slice(app.indexOf("  async function mine(el)"), app.indexOf("  function openMap(place)"));
  const mine = vm.runInNewContext("(" + source.trim() + ")", ctx);
  return {view, finish, calls, stop, el, run:() => mine(el)};
}
test("my reports waits for pending photo deletion before fetching fresh data",async()=>{
  const h = pendingMineHarness();
  const running = h.run();
  assert.equal(h.calls.length, 0);
  h.finish();
  await assert.rejects(running, error => error === h.stop);
  assert.equal(h.calls.length, 1);
  assert.equal(h.calls[0][0], "/api/v1/reports/mine");
  assert.equal(h.calls[0][2], h.view.signal);
});
test("leaving my reports during pending photo deletion prevents stale fetch",async()=>{
  const h = pendingMineHarness();
  const running = h.run();
  h.view.abort();
  h.finish();
  await running;
  assert.equal(h.calls.length, 0);
});
