"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const root = path.join(__dirname,"..","user-portal");
const css = file => fs.readFileSync(path.join(root,file),"utf8");
const tokens = css("campus-journey.css");
const type = css("typography-polish.css");
const visual = css("visual-consistency.css");
const notices = css("notifications.css");
const create = css("new-report-polish.css");
const search = css("search-polish.css");
test("theme tokens are canonical and remain scoped to Campus Journey", () => {
  assert.match(tokens,/html\[data-campus-journey\]\s*\{/);
  for (const token of ["--cj-ui-font","--cj-card-bg","--cj-card-border","--cj-focus","--cj-link"]) {
    assert.ok(tokens.includes(token + ":"), "missing " + token);
  }
  assert.match(type,/--cj-polish-panel: var\(--cj-card-bg\)/);
  assert.match(type,/--cj-polish-focus: var\(--cj-focus\)/);
  assert.match(visual,/--cj-surface: var\(--cj-card-bg\)/);
  assert.match(visual,/--cj-border: var\(--cj-card-border\)/);
});
test("privacy links and footer use readable theme colors", () => {
  assert.match(tokens,/:is\(\.hint, \.cj-privacy, footer\) a:not\(\.btn\)/);
  assert.match(tokens,/html\[data-campus-journey\] footer\s*\{\s*color: var\(--cj-muted\)/);
  assert.match(tokens,/outline: 3px solid var\(--cj-focus\)/);
});
test("notifications no longer use blue legacy palette", () => {
  assert.match(notices,/var\(--cj-card-bg/);
  assert.match(notices,/var\(--cj-mint/);
  assert.match(notices,/var\(--cj-focus/);
  for (const legacy of ["#236cac","#edf6ff","#163a61","#3279bb"]) {
    assert.equal(notices.includes(legacy),false,"legacy notification color "+legacy);
  }
});
test("form fields inherit regular-weight values and non-error green focus", () => {
  assert.match(create,/\.cj-create :is\(input,select,textarea\)[\s\S]*?font-weight: 400/);
  assert.match(create,/outline: 3px solid var\(--cj-focus/);
  assert.match(search,/input\[type="search"\]:focus-visible/);
  assert.match(search,/outline: 3px solid var\(--cj-focus/);
});
