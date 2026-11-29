const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const notifications = require("../user-portal/notifications.js");
test("notification UTC timestamps agree in Istanbul regardless of zone suffix", () => {
  const expected = notifications.formatNotificationUtc("2026-11-29T10:46:00Z");
  assert.match(expected, /13:46/);
  assert.equal(notifications.formatNotificationUtc("2026-11-29T10:46:00.1234567"), expected);
  assert.equal(notifications.formatNotificationUtc("2026-11-29T13:46:00+03:00"), expected);
  assert.equal(notifications.notificationUtc("2026-11-29T10:46:00").toISOString(), "2026-11-29T10:46:00.000Z");
  assert.match(notifications.formatNotificationUtc("2026-11-29T22:30:00Z"), /30.*01:30/);
});
test("invalid notification timestamps are not rendered as real dates", () => {
  for (const value of [null, "", "invalid", "2026-99-99T10:46:00", "2026-11-29", 0]) {
    assert.equal(notifications.notificationUtc(value), null);
    assert.equal(notifications.formatNotificationUtc(value), "—");
  }
});
test("notification card uses normalized UTC date and versioned module", () => {
  const read = n => fs.readFileSync(path.join(__dirname,"../user-portal",n),"utf8");
  assert.ok(read("notifications.js").includes('create("time", instant ? {datetime:instant.toISOString()} : {}, formatNotificationUtc(item.createdAtUtc))'));
  assert.ok(read("index.html").includes('src="./notifications.js?v=5.33.24"'));
});
