"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const root = path.join(__dirname, "..");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const css = fs.readFileSync(path.join(root, "visual-consistency.css"), "utf8");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");

test("admin polish uses a versioned final stylesheet", () => {
  const links = [...html.matchAll(/<link rel="stylesheet" href="([^"]+)">/g)].map(m => m[1]);
  assert.equal(links.at(-1), "./visual-consistency.css?v=5.18.1");
});
test("admin heading hierarchy and metric typography are controlled", () => {
  assert.match(css, /body\[data-view="overview"\] \.app-shell \.heading-row h1\s*\{[^}]*font-size: clamp\(2rem, 2\.75vw, 2\.9rem\)/);
  assert.match(css, /\.app-shell \.metric-group h2\s*\{[^}]*font-family: inherit;[^}]*font-weight: 650/);
  assert.match(css, /\.app-shell \.metric-value\s*\{[^}]*font-variant-numeric: tabular-nums;[^}]*font-family: inherit/);
  assert.match(css, /\.app-shell \.metric-foot\s*\{[^}]*font-weight: 400/);
});
test("admin dashboard actions and mobile table keep accessible sizing", () => {
  assert.match(css, /\.app-shell \.overview-aside \.quick-actions\s*\{[^}]*display: grid/);
  assert.match(css, /\.app-shell \.overview-aside \.route\s*\{\s*display: none;/);
  assert.match(app, /svg\.setAttribute\("aria-hidden", "true"\)/);
  assert.match(css, /@media \(max-width: 900px\)\s*\{\s*\.app-shell \.metrics\s*\{\s*grid-template-columns: minmax\(0, 1fr\)/);
  assert.match(css, /\.app-shell \.table-wrap \.cell-label\s*\{\s*display: block/);
  assert.match(css, /\.app-shell \.action-bar \.button\s*\{\s*min-height: 44px/);
  assert.match(css, /:focus-visible\s*\{[^}]*outline: 3px solid/);
});
