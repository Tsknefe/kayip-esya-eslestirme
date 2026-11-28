"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const app = fs.readFileSync(
  path.join(__dirname, "..", "app.js"), "utf8"
);

test("student provisioning UI uses bootstrap permission and admin API", () => {
  assert.match(app,
    /controls: state\.session\.bootstrapAdministrator === true/);
  assert.match(app,
    /state\.session\?\.bootstrapAdministrator !== true/);
  assert.match(app,
    /http\("POST", "\/api\/v1\/admin\/students"/);
  assert.match(app,
    /r\.isStudent === true/);
});

test("student password is masked and preserves its original value", () => {
  assert.match(app,
    /\["student-password",\s*"[^"]+",\s*"password"\]/);
  assert.match(app,
    /input\.type === "password"\s*\?\s*input\.value\s*:\s*input\.value\.trim\(\)/);
  assert.match(app,
    /input\.value = ""/);
  assert.match(app,
    /field\.pattern = "\[0-9\]\{1,32\}"/);
});