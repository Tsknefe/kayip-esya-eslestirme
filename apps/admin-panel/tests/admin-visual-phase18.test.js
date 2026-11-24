"use strict";
const test=require("node:test");
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const root=path.join(__dirname,"..");
const html=fs.readFileSync(path.join(root,"index.html"),"utf8");
const css=fs.readFileSync(path.join(root,"visual-consistency.css"),"utf8");
const app=fs.readFileSync(path.join(root,"app.js"),"utf8");
test("admin login shows Turkish campus name and optional advanced API settings",()=>{
  assert.match(html,/KAMPÜS KAYIP EŞYA SİSTEMİ/);
  assert.doesNotMatch(html,/>CAMPUS JOURNEY</);
  assert.match(html,/<details class="admin-api-settings">/);
  assert.match(html,/<summary>Gelişmiş bağlantı ayarları<\/summary>/);
  assert.match(html,/id="api-url" name="apiUrl" type="url" value="http:\/\/127\.0\.0\.1:5080"/);
  assert.match(html,/id="login-form"/);
});
test("admin visual changes are scoped and do not replace functional DOM",()=>{
  for (const key of ["overview","reports","claims","moderation","users","audit"])
    assert.ok(html.includes('data-view="'+key+'"'),"missing navigation item "+key);
  assert.match(html,/id="view-content" aria-live="polite"/);
  assert.match(html,/id="action-dialog"/);
  assert.match(css,/\.app-shell \.table-wrap table/);
  assert.match(css,/\.app-shell \.metric-group/);
  assert.match(css,/\.app-shell \.action-bar \.button/);
  assert.match(css,/\.app-shell \.nav-link svg/);
  assert.match(css,/@media \(max-width: 650px\)/);
  assert.match(css,/prefers-reduced-motion:reduce/);
});
test("admin API endpoints and role decisions are still served by existing app code",()=>{
  assert.match(app,/http\("GET", "\/api\/v1\/admin\/summary"\)/);
  assert.match(app,/http\("GET", "\/api\/v1\/admin\/reports"/);
  assert.match(app,/http\("GET", "\/api\/v1\/admin\/claims"/);
  assert.match(app,/ability\("canManageRoles"\)/);
  assert.match(app,/ability\("canReviewModeration"\)/);
});
test("no unbounded global icon style is introduced",()=>{
  assert.doesNotMatch(css,/(?:^|\n)\s*svg\s*\{/);
  assert.match(css,/\.app-shell \.nav-link svg\s*\{/);
  assert.match(css,/width: 19px;/);
  assert.match(css,/max-height: 19px;/);
});
