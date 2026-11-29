"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const app = fs.readFileSync(path.join(__dirname, "..", "app.js"), "utf8");
const html = fs.readFileSync(path.join(__dirname, "..", "index.html"), "utf8");
test("student applications navigation and API require bootstrap permission", () => {
  assert.match(html, /data-view="studentApplications"[^>]*hidden/);
  assert.match(app, /name === "bootstrapStudentApplications"\)[\s\S]*?return state.session\?\.bootstrapAdministrator === true/);
  assert.match(app, /http\("GET", "\/api\/v1\/admin\/student-applications"/);
  assert.match(app, /http\("PUT", "\/api\/v1\/admin\/student-applications\/"/);
  assert.doesNotMatch(app, /http\("POST", "\/api\/v1\/admin\/students"/);
  assert.match(app, /r\.isStudent === true/);
});
test("student review requires both attestations and explicit rejection reason", () => {
  assert.match(app, /values\["review-identity"\] !== "yes" \|\| values\["review-control"\] !== "yes"/);
  assert.match(app, /identityVerified: true, applicantControlVerified: true/);
  assert.match(app, /!Object\.hasOwn\(studentReasons, reason\)/);
  assert.match(app, /studentStatus\(item.status\) !== "Pending"/);
});
test("student application details do not render credential data", () => {
  const block = app.slice(app.indexOf("  function inspectStudentApplication("), app.indexOf("  function reviewStudentApplication("));
  assert.doesNotMatch(block, /password|token|innerHTML/i);
  assert.match(block, /privacyAcknowledgedAtUtc/);
  assert.match(block, /termsAcceptedAtUtc/);
});
