"use strict";
const test=require("node:test"),assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path");
const brand=require("../user-portal/brand-focus.js");
test("normalized logo region rejects out of bounds and unknown numbers",()=>{
  assert.equal(brand.validRegion(brand.regionFromPercent(15,10,65,60)),true);
  for(const r of [{x:.9,y:.1,width:.3,height:.3},{x:-.1,y:0,width:.3,height:.3},{x:0,y:0,width:0,height:1},{x:NaN,y:0,width:.3,height:.3}])
    assert.equal(brand.validRegion(r),false);
});
test("brand result accepts only allowlisted names and explicit evidence",()=>{
  const r=brand.parseSuggestion({brand:"JBL",evidence:"visible_logo",method:"ollama_brand_focus_v1",requiresReview:true});
  assert.equal(r.brand,"JBL");assert.ok(r.headline.includes("kesin"));
});
test("model uncertainty is never converted to positive brand identification",()=>{
  const r=brand.parseSuggestion({brand:null,evidence:"unverified",method:"ollama_brand_focus_v1",requiresReview:true});
  assert.equal(r.brand,null);
  assert.ok(r.headline.includes("okunamadı"));
  assert.throws(()=>brand.parseSuggestion({brand:"Samsung",evidence:"unverified",method:"ollama_brand_focus_v1",requiresReview:true}));
});
test("unexpected brand, evidence or model method is rejected",()=>{
  for(const r of [
    {brand:"<img>",evidence:"visible_logo",method:"ollama_brand_focus_v1",requiresReview:true},
    {brand:"JBL",evidence:"unknown",method:"ollama_brand_focus_v1",requiresReview:true},
    {brand:"JBL",evidence:"visible_logo",method:"fake",requiresReview:true}
  ])assert.throws(()=>brand.parseSuggestion(r));
});
test("portal loads focus helper before app and avoids secrets, raw OCR and inline JS",()=>{
  const html=fs.readFileSync(path.join(__dirname,"../user-portal/index.html"),"utf8");
  const js=fs.readFileSync(path.join(__dirname,"../user-portal/brand-focus.js"),"utf8");
  const app=fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
  assert.ok(html.indexOf('src="./brand-focus.js"')<html.indexOf('src="./app.js?v=5.33.10"'));
  assert.ok(js.includes('photo/brand-focus'));
  assert.ok(app.includes('Markayı yakından incele'));
  assert.ok(js.includes('createImageBitmap'));
  assert.ok(js.includes('ctx.strokeRect'));
  assert.ok(!js.includes('innerHTML'));
  assert.ok(!js.includes('localStorage'));
});
