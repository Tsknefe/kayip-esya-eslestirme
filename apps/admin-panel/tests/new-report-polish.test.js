"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const root = path.join(__dirname, "..", "user-portal");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const css = fs.readFileSync(path.join(root, "new-report-polish.css"), "utf8");
const start = app.indexOf("  async function newReport(el)");
const end = app.indexOf("\n  function localDate(", start);
const create = app.slice(start, end);

test("new report CSS is the last stylesheet and scoped to the form",()=>{
  assert.match(html,/href="\.\/new-report-polish\.css\?v=[^"]+"/);
  assert.ok(html.indexOf("my-reports-polish.css") < html.indexOf("new-report-polish.css"));
  assert.match(css,/\.cj-create form#new-report/);
  assert.match(css,/\.cj-step\[hidden\]/);
  assert.match(css,/prefers-reduced-motion:reduce/);
  assert.doesNotMatch(css,/\.cj-overview\s*\{/);
});
test("the three step fields and controls still exist with safe defaults",()=>{
  assert.match(create,/const draftState = reportDraft \?\?= \{step:0\}/);
  assert.match(create,/data-title="Eşya bilgileri"/);
  assert.match(create,/data-title="Konum ve tarih"/);
  assert.match(create,/data-title="Kontrol ve fotoğraf"/);
  assert.match(create,/showStep\(draftState\.step, false\)/);
  assert.match(create,/f\.addEventListener\("submit"/);
});
test("privacy gates, map opt-in and AI suggestion consent remain intact",()=>{
  assert.match(create,/request\("\/api\/v1\/assistant\/privacy-check"/);
  assert.match(create,/if\(result\.blocked\)throw new Error/);
  assert.match(create,/confirm\("Otomatik metin kontrolü tüm riskleri/);
  assert.match(create,/if\(!confirm\("Konumu seçmek için tarayıcın OpenStreetMap/);
  assert.match(create,/request\("\/api\/v1\/reports\/category-suggestion"/);
  assert.match(create,/categoryInput\.value = suggested/);
});
test("new intro makes no claim that photos are uploaded before the record is saved",()=>{
  assert.match(create,/class:"cj-create-lead"/);
  assert.match(create,/Fotoğraf eklemek isteğe bağlıdır; ilan oluşturulduktan sonra eklenebilir/);
  assert.match(create,/button\("Fotoğraf yükle", \(\) => uploadPhoto\(created, feedback,/);
});
