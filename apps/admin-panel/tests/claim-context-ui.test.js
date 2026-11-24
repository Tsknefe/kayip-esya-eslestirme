"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const root=path.join(__dirname,"..","user-portal");
const app=fs.readFileSync(path.join(root,"app.js"),"utf8");
const css=fs.readFileSync(path.join(root,"campus-trust.css"),"utf8");
const html=fs.readFileSync(path.join(root,"index.html"),"utf8");
const start=app.indexOf("  async function claims(el)");
const end=app.indexOf("\n  async function privacy(",start);
const source=app.slice(start,end);
test("claim list uses own report titles and never exposes truncated IDs",()=>{
  assert.match(source,/request\("\/api\/v1\/reports\/mine"\)/);
  assert.match(source,/trust\.claimContext\(c, isReceived, ownReports\)/);
  assert.match(source,/context\.title/);
  assert.match(source,/context\.relationship/);
  assert.doesNotMatch(source,/c\.id\.slice\(0,8\)/);
  assert.doesNotMatch(source,/(?:c\.lostReportId|c\.foundReportId)\.slice/);
});
test("claim actions retain owner-only decisions, chat, and QR flow",()=>{
  assert.match(source,/claimDetail\(c, isReceived\)/);
  assert.match(source,/claimConversation\(c, isReceived\)/);
  assert.match(source,/if \(!isReceived && c\.status === "Pending"\)/);
  assert.match(source,/if \(isReceived && c\.status === "Pending"\)/);
  assert.match(source,/ownershipVerified:true/);
  assert.match(source,/if \(c\.status === "Approved"\)/);
  assert.match(source,/openHandover\(c, true\)/);
  assert.match(source,/openHandover\(c, false\)/);
});
test("detail hides raw technical IDs while preserving secure counterpart access",()=>{
  const detail=app.slice(app.indexOf("  async function claimDetail("),app.indexOf("  async function claimConversation("));
  assert.match(detail,/ownReport = await request/);
  assert.match(detail,/matches\?minScore=0\.45&limit=50/);
  assert.doesNotMatch(detail,/İlan numarası/);
  assert.match(detail,/İlanın önizlemesi yalnızca yetkili erişimde gösterilir/);
});
test("claim card stylesheet stays inside existing trust CSS and mobile friendly",()=>{
  assert.match(css,/\.cj-claim-actions/);
  assert.match(css,/@media \(max-width: 570px\)/);
  assert.match(css,/prefers-reduced-motion: reduce/);
  assert.match(html,/href="\.\/campus-trust\.css"/);
  assert.doesNotMatch(html,/claims-polish\.css/);
});
