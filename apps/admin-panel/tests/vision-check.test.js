"use strict";
const test=require("node:test");
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const check=require("../user-portal/vision-check.js");
const portal=path.join(__dirname,"..","user-portal");
function response(c="match",co="match",b="unverified",conflict=false) {
  return { consistency:{
    requiresUserReview:true,hasPotentialConflict:conflict,
    fields:[
      {field:"category",status:c,reportValue:"Elektronik",suggestedValue:"Kulaklık"},
      {field:"color",status:co,reportValue:"Siyah",suggestedValue:"Siyah"},
      {field:"brand",status:b,reportValue:"Samsung",suggestedValue:null}
    ]
  }};
}
test("JBL user test: unknown model brand never counted as a confirmed match",()=>{
  const output=check.summarize(response());
  assert.equal(output.hasPotentialConflict,false);
  assert.equal(output.requiresUserReview,true);
  assert.equal(output.checks.find(x=>x.key==="brand").status,"unverified");
});
test("known incompatible brand is visibly flagged",()=>{
  const r=response("match","match","possible_conflict",true);
  r.consistency.fields[2].suggestedValue="JBL";
  const output=check.summarize(r);
  assert.equal(output.hasPotentialConflict,true);
  assert.match(output.checks[2].statusText,/Olası tutarsızlık/);
});
test("missing/invalid consistency response is never presented as successful",()=>{
  assert.throws(()=>check.summarize({}));
  assert.throws(()=>check.summarize({consistency:{...response().consistency,requiresUserReview:false}}));
  assert.throws(()=>check.summarize({consistency:{...response().consistency,hasPotentialConflict:true}}));
});
test("unknown server status and embedded markup do not get rendered",()=>{
  const r=response();
  r.consistency.fields[0].status="<img src=x>";
  assert.throws(()=>check.summarize(r));
  const next=response();
  next.consistency.fields[2].reportValue="<script>alert(1)</script>";
  const o=check.summarize(next);
  assert.equal(o.checks[2].reportValue,"");
});
test("schema requires all three known fields exactly once",()=>{
  const r=response();
  r.consistency.fields[1].field="brand";
  assert.throws(()=>check.summarize(r));
});
test("portal adds explicit reanalysis button and loads sanitizer before main app",()=>{
  const html=fs.readFileSync(path.join(portal,"index.html"),"utf8");
  const app=fs.readFileSync(path.join(portal,"app.js"),"utf8");
  assert.ok(html.indexOf('src="./vision-check.js"')<html.indexOf('src="./app.js?v=5.33.10"'));
  assert.match(app,/Fotoğrafı analiz et/);
  assert.match(app,/\/photo\/recognize/);
  assert.doesNotMatch(app,/\blocalStorage\s*\.|\bsessionStorage\s*\.|\bdocument\.cookie\s*=/);
});
