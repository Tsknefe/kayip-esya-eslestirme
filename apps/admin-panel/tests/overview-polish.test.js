"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const root = path.join(__dirname, "..", "user-portal");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const journey = fs.readFileSync(path.join(root, "campus-journey.js"), "utf8");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const css = fs.readFileSync(path.join(root, "overview-polish.css"), "utf8");

test("overview statistics keep backend-provided counts, routes, and accessible buttons", () => {
  assert.match(app, /core\.overview\(mine, sent, received, notifications\?\.unreadCount\)/);
  assert.match(app, /class:"cj-stat-card", "data-kind":kind/);
  assert.match(app, /\["Aktif ilanlar", data\.active, "mine", "report"\]/);
  assert.match(app, /\["Gönderilen talepler", data\.sent, "claims", "sent"\]/);
  assert.match(app, /\["Alınan talepler", data\.received, "claims", "received"\]/);
  assert.match(app, /\["Okunmamış bildirimler", data\.unread, "notifications", "notification"\]/);
  assert.match(app, /action\.prepend\(overviewIcon\(kind\)\)/);
  assert.match(app, /svg\.setAttribute\("aria-hidden", "true"\)/);
});
test("visual campus route remains illustrative and does not replace real map", () => {
  assert.match(journey, /An abstract campus journey illustration, not a geographic map/);
  assert.match(journey, /function overviewScene\(\)/);
  assert.match(journey, /"İlan oluştur"/);
  assert.match(journey, /"Eşleşmeyi incele"/);
  assert.match(journey, /"Güvenle teslim et"/);
  assert.match(app, /window\.KayipCampusMap/);
});
test("activity cards retain source dates and safe DOM text rendering", () => {
  assert.match(app, /class:"cj-activity-item"/);
  assert.match(app, /create\("time", \{datetime:event\.date\}, dt\(event\.date\)\)/);
  assert.match(app, /button\(event\.label, \(\) => goto\(event\.page, \{focus:true\}\)\)/);
  // Existing create/search forms use static HTML templates; the new activity
  // rendering deliberately uses text nodes instead of untrusted HTML.
  const start = app.indexOf('const kind = event.page === "mine"');
  const end = app.indexOf("list.append(entry);", start);
  assert.ok(start >= 0 && end > start);
  assert.doesNotMatch(app.slice(start, end), /innerHTML\s*=/);
});
test("responsive 2-by-2 summary and reduced-motion fallback are present", () => {
  assert.match(html, /href="\.\/overview-polish\.css"/);
  assert.match(css, /grid-template-columns: repeat\(2, minmax\(0, 1fr\)\)/);
  assert.match(css, /@media \(max-width: 480px\)/);
  assert.match(css, /@media \(prefers-reduced-motion: reduce\)/);
});
