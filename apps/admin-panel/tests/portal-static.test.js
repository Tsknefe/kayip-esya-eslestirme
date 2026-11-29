"use strict";
const test=require("node:test"), assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const root=path.join(__dirname,"..","user-portal");
const html=fs.readFileSync(path.join(root,"index.html"),"utf8");
const app=fs.readFileSync(path.join(root,"app.js"),"utf8");
test("portal has CSP limiting script origins and API connection",()=>{
  assert.match(html,/Content-Security-Policy/);
  assert.match(html,/script-src 'self'/);
  assert.match(html,/connect-src http:\/\/127\.0\.0\.1:5080/);
  assert.match(html,/object-src 'none'/);
});
test("explicit privacy guard loads before portal app",()=>{
  assert.ok(html.indexOf('src="./guard.js"') < html.indexOf('src="./app.js?v=5.33.10"'));
});
test("portal never writes JWT to localStorage or cookies",()=>{
  assert.doesNotMatch(app,/\blocalStorage\s*\.|\bsessionStorage\s*\.|\bdocument\.cookie\s*=/);
  assert.match(app,/previewSession\?\.save\(sessionScope, state\.token\)/);
  assert.match(app,/previewSession\?\.clear\(sessionScope\)/);
  assert.match(app,/await request\("\/api\/v1\/auth\/me"\)/);
});
test("server privacy preflight precedes report creation",()=>{
  const start=app.indexOf('async function newReport(el)');
  const end=app.indexOf('function localDate(d)',start);
  const f=app.slice(start,end);
  // A category-suggestion preview is NOT report creation.
  // The privacy preflight must precede the actual persistent POST.
  const preflight = f.indexOf('request("/api/v1/assistant/privacy-check"');
  const create = f.indexOf('request("/api/v1/reports/",{method:"POST",body:payload}');
  assert.ok(preflight >= 0);
  assert.ok(create > preflight);
});
