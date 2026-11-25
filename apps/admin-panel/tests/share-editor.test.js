"use strict";
const test=require("node:test");
const assert=require("node:assert/strict");
const share=require("../user-portal/share-editor.js");

test("normalized redaction regions validate strictly",()=>{
  assert.equal(share.validate({x:.1,y:.2,width:.4,height:.3}),true);
  for(const r of [{x:-.1,y:0,width:1,height:1}, {x:0,y:0,width:0,height:1}, {x:.9,y:0,width:.2,height:.4},{x:NaN,y:0,width:.1,height:.1},{x:0,y:0,width:Infinity,height:.1},{x:0,y:0,width:1,height:1.1}]){
    assert.equal(!!share.validate(r),false);
  }
});
test("manual keyboard percentage input converts to the same coordinates",()=>{
  assert.deepEqual(share.percentRect(20,10,50,30),{x:.2,y:.1,width:.5,height:.3});
  assert.equal(share.safeRegions([share.percentRect(20,10,50,30)]),true);
  assert.equal(share.safeRegions([share.percentRect(90,10,20,30)]),false);
});
test("no more than 24 redaction areas can be prepared",()=>{
  const r={x:0,y:0,width:.1,height:.1};
  assert.equal(share.safeRegions(Array(24).fill(r)),true);
  assert.equal(share.safeRegions(Array(25).fill(r)),false);
  assert.equal(share.safeRegions(null),false);
});
test("explicit privacy flow has approval, scan and revocation controls",()=>{
  const fs=require('node:fs'),path=require('node:path');
  const c=fs.readFileSync(path.join(__dirname,'../user-portal/share-editor.js'),'utf8');
  for(const phrase of ['confirmManualReview:true','/share/prepare','/share/preview','/share/publish','/share/revoke','root.KayipPhotoConfirm.ask','review.checked'])
    assert.ok(c.includes(phrase),phrase);
  assert.ok(!c.includes('localStorage'));
  assert.ok(!c.includes('innerHTML'));
});
