"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const helper = require("../user-portal/match-explanation.js");
const app = fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
const html = fs.readFileSync(path.join(__dirname,"../user-portal/index.html"),"utf8");

function payload(code, extra = {}) {
  return {code,partialScan:false,photoComparisonUsed:false,threshold:0.45,...extra};
}
test("helper never trusts free text returned by another API", () => {
  const x=helper.summarize({...payload("below_threshold"),message:"<img onerror=alert(1)> private@example.com"});
  assert.ok(x.lines.some(line=>line.includes("eşiğine")));
  assert.ok(!x.lines.join(" ").includes("<img"));
  assert.ok(!x.lines.join(" ").includes("private@example.com"));
});
test("different reasons are distinguished without listing another user's records",()=>{
  for(const code of ["source_inactive","no_opposite_reports","no_category_candidates","below_threshold","matches_available"]){
    const x=helper.summarize(payload(code));
    assert.equal(x.code,code);
    assert.ok(x.lines.every(line=>typeof line==="string"));
  }
});
test("too-large scan adds explicit limited scope",()=>{
  const x=helper.summarize(payload("no_category_candidates",{partialScan:true}));
  assert.ok(x.lines.some(line=>line.includes("200")));
});
test("visual comparison is not asserted without actual eligible photos",()=>{
  assert.ok(helper.summarize(payload("below_threshold")).lines.some(line=>line.includes("görsel benzerlik kullanılamadı")));
  assert.ok(helper.summarize(payload("below_threshold",{photoComparisonUsed:true})).lines.some(line=>line.includes("görsel benzerlik de kullanıldı")));
});
test("malformed API results fail closed",()=>{
  for(const x of [
    null, {}, payload("unknown"), payload("<script>alert(1)</script>"),
    payload("below_threshold",{threshold:NaN}),
    payload("below_threshold",{threshold:0.1}),
    payload("below_threshold",{partialScan:"false"}),
    payload("below_threshold",{photoComparisonUsed:"true"})
  ]) assert.throws(()=>helper.summarize(x),/doğrulanamadı/);
});
test("portal loads vetted helper before app and only explains when no matches",()=>{
  assert.ok(html.indexOf("./match-explanation.js")>=0);
  assert.ok(html.indexOf("./match-explanation.js")<html.indexOf("./app.js"));
  assert.ok(app.includes('window.KayipMatchExplanation.summarize(payload)'));
  assert.ok(app.includes("if (!data.length)"));
  assert.ok(app.includes("if (hybrid && data.length)"));
  assert.ok(app.includes('hybrid-match-explanation?minScore=0.45'));
  assert.ok(!app.includes("details.innerHTML = payload.message"));
});
