"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const app = fs.readFileSync(path.join(__dirname, "..", "app.js"), "utf8");
const section = app.slice(app.indexOf("  function claimReportTitle("), app.indexOf("  async function showModeration("));
const title = vm.runInNewContext(section.slice(0, section.indexOf("  async function showClaims()")) + "\nclaimReportTitle");
test("admin claim title fallback is honest and does not invent a title", () => {
  assert.equal(title("  Kayıp çanta  "), "Kayıp çanta");
  for (const value of [undefined, null, "", "  ", 123, {}]) assert.equal(title(value), "İlan başlığı mevcut değil");
  assert.equal(title("<img>"), "<img>");
});
test("admin claim list uses report titles while retaining IDs in read-only detail", () => {
  assert.match(section, /label: "KAYIP EŞYA", render: \(r\) => claimReportTitle\(r\.lostReportTitle\)/);
  assert.match(section, /label: "BULUNAN EŞYA", render: \(r\) => claimReportTitle\(r\.foundReportTitle\)/);
  assert.match(section, /showReadOnly\("Talep detayı"/);
  assert.match(section, /\["Kayıp ilan kimliği",r\.lostReportId\]/);
  assert.match(section, /\["Bulunan ilan kimliği",r\.foundReportId\]/);
  assert.doesNotMatch(section, /innerHTML|http\("(PUT|POST|DELETE|PATCH)"/);
  assert.match(app, /element\.textContent = String\(text\)/);
});
