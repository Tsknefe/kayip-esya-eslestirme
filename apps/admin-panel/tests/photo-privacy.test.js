"use strict";
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const photo=require('../user-portal/photo-privacy.js');
const root=path.join(__dirname,'..','user-portal');
const base=()=>({requiresReview:true,potentialRiskDetected:false,status:'no_obvious_risk_detected',warnings:[]});
test('no findings still requires manual review and never says safe',()=>{
  const value=photo.summarize(base());
  assert.equal(value.requiresReview,true);
  assert.equal(value.potentialRiskDetected,false);
  assert.match(value.headline,/kanıtlamaz/);
});
test('identity, QR and personal text have fixed safe warning labels',()=>{
  const payload={...base(),potentialRiskDetected:true,status:'potential_risk',warnings:[{code:'identity_document',message:'SECRET TC'}, {code:'qr_code'}, {code:'personal_text'}]};
  const result=photo.summarize(payload);
  assert.equal(result.warnings.length,3);
  assert.doesNotMatch(JSON.stringify(result),/SECRET|TC\b/);
});
test('reject unknown warnings and injected scripts without HTML reflection',()=>{
  const payload={...base(),potentialRiskDetected:true,status:'potential_risk',warnings:[{code:'<img src=x onerror=alert(1)>',message:'x'}]};
  assert.throws(()=>photo.summarize(payload));
});
test('malformed, inconsistent, missing results fail closed',()=>{
  assert.throws(()=>photo.summarize(null));
  assert.throws(()=>photo.summarize({...base(),requiresReview:false}));
  assert.throws(()=>photo.summarize({...base(),potentialRiskDetected:true}));
  assert.throws(()=>photo.summarize({...base(),status:'safe'}));
  assert.throws(()=>photo.summarize({...base(),warnings:[{code:'qr_code'}]}));
});
test('duplicate warning codes never silently succeed',()=>{
  const p={...base(),potentialRiskDetected:true,status:'potential_risk',warnings:[{code:'qr_code'},{code:'qr_code'}]};
  assert.throws(()=>photo.summarize(p));
});
test('portal includes local-only privacy button and sanitizer before app',()=>{
  const html=fs.readFileSync(path.join(root,'index.html'),'utf8');
  const app=fs.readFileSync(path.join(root,'app.js'),'utf8');
  assert.ok(html.indexOf('src="./photo-privacy.js"')<html.indexOf('src="./app.js?v=5.33.10"'));
  assert.match(app,/Fotoğraf gizliliğini denetle/);
  assert.match(app,/\/photo\/privacy-check/);
  assert.match(app,/yalnızca bilgisayarındaki Ollama/);
  assert.doesNotMatch(app.slice(app.indexOf('async function checkExistingPhotoPrivacy'),app.indexOf('async function matches')),/innerHTML\s*=/);
  assert.doesNotMatch(app,/\blocalStorage\s*\.|\bsessionStorage\s*\./);
});
