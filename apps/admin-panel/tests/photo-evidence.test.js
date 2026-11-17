"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const helper = require("../user-portal/photo-evidence.js");
const app = fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
const html = fs.readFileSync(path.join(__dirname,"../user-portal/index.html"),"utf8");

const photo = (textScore,imageScore,photoReviewCode="visual_unverified")=>({
  textScore,imageScore,photoUsed:true,photoReviewCode
});
test("low visual score vs high textual score is a warning without identity claims",()=>{
  const view=helper.summarize(photo(.948,.6,"visual_below_text"));
  assert.equal(view.code,"visual_below_text");
  assert.equal(view.warning,true);
  assert.match(view.text,/manuel|elle/i);
  assert.match(view.text,/kanıtlamaz/);
});
test("exact same photo is still unverified object and ownership",()=>{
  const view=helper.summarize(photo(.948,1));
  assert.equal(view.code,"visual_unverified");
  assert.equal(view.warning,false);
  assert.match(view.text,/doğrulaması değildir/);
});
test("no usable photo does not imply agreement",()=>{
  const result=helper.summarize({
    textScore:.948,imageScore:null,photoUsed:false,photoReviewCode:"photo_unavailable"
  });
  assert.equal(result.code,"photo_unavailable");
  assert.match(result.text,/yapılmadı/);
});
test("malformed code or contradictory photo flag is rejected",()=>{
  const bad=[
    photo(.948,.6,"<img onerror=alert(1)>"),
    photo(.948,.6,"an_unapproved_state"),
    photo(.948,undefined),
    photo(.948,Number.NaN),
    photo(1.1,.6),
    {...photo(.948,.6),photoUsed:false},
    {textScore:.948,imageScore:null,photoUsed:true,photoReviewCode:"visual_unverified"},
    {textScore:.948,imageScore:.3,photoUsed:false,photoReviewCode:"photo_unavailable"},
    null,[],{}
  ];
  for(const x of bad) assert.throws(()=>helper.summarize(x));
});
test("backend free-text injection is ignored and portal renders DOM text",()=>{
  const view=helper.summarize({...photo(.948,.3,"visual_below_text"),note:"<script>secret</script>"});
  assert.doesNotMatch(view.text,/secret|<script>/);
  assert.ok(app.includes('window.KayipPhotoEvidence.summarize(result)'));
  assert.ok(app.includes('node("p", review.warning ? "warning" : "hint", review.text)'));
  assert.ok(!app.includes('innerHTML = result.photoReviewCode'));
});
test("helper loads before application and the match request remains owner-scoped",()=>{
  assert.ok(html.indexOf("./photo-evidence.js")>=0);
  assert.ok(html.indexOf("./photo-evidence.js")<html.indexOf("./app.js"));
  assert.ok(app.includes('/api/v1/reports/${encodeURIComponent(report.id)}/${route}'));
  assert.ok(app.includes('group.append(node("p", "warning", "Eşleşme puanı sahiplik doğrulaması değildir."))'));
});
