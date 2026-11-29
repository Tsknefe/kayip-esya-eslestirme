const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const chat = require("../user-portal/pickup-chat.js");
const read = name => fs.readFileSync(path.join(__dirname,"../user-portal",name),"utf8");
test("pickup UTC timestamps with missing zone and explicit offsets agree in Istanbul", () => {
  const utc = "2026-11-29T10:46:00Z";
  const expected = new Date(utc).toLocaleString("tr-TR", {dateStyle:"medium",timeStyle:"short",timeZone:"Europe/Istanbul"});
  assert.equal(chat.formatPickupUtc(utc), expected);
  assert.match(expected,/13:46/);
  assert.equal(chat.formatPickupUtc("2026-11-29T10:46:00.1234567"), expected);
  assert.equal(chat.formatPickupUtc("2026-11-29T13:46:00+03:00"), expected);
  assert.equal(chat.formatPickupUtc(null), "—");
  assert.equal(chat.formatPickupUtc("not-a-date"), "—");
});
test("pickup mutation feedback distinguishes deletion from editing", () => {
  assert.ok(read("pickup-chat.js").includes('live.textContent=normalized.deletedAtUtc != null ? "Mesaj silindi." : "Mesaj güncellendi.";'));
});
test("mobile chat has a single scroll surface and a non-overlay launcher", () => {
  const css = read("message-visual-polish.css");
  const mobile = css.split("/* Phase 5.33.18:")[1];
  assert.ok(mobile);
  assert.match(mobile,/max-height: none;[\s\S]*?overflow: visible;/);
  assert.match(mobile,/#quick-chat-launch\.cj-quick-chat-launch\s*\{[^}]*position: static;/);
  assert.match(mobile,/#quick-chat-launch\[hidden\]\s*\{[^}]*display: none !important;/);
  assert.match(mobile,/\.message-mutation-form > \.btn[^}]*min-height: 44px;/);
  assert.match(read("index.html"),/message-visual-polish\.css\?v=5\.33\.18/);
  assert.match(read("index.html"),/pickup-chat\.js\?v=5\.33\.18/);
});
