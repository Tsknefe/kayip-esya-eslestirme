"use strict";
const test=require("node:test"), assert=require("node:assert/strict");
const api=require("../user-portal/privacy-consent.js");
const keys=["LocalPhotoAnalysis","MaskedPhotoPublication","ApproximateLocationPublication"];
const docs={isDraft:true,canRecord:true,documents:keys.map((purpose,i)=>({purpose,isDraft:true,version:"review-draft-v2",sha256:String(i+1).repeat(64),text:"Synthetic only"}))};
const states={isDraft:true,canRecord:true,states:keys.map(purpose=>({purpose,revision:0,lastAction:null,documentVersion:null,documentSha256:null,recordedAtUtc:null}))};
test("draft only; exact unique purposes and matching write flags",()=>{
  assert.equal(api.parse(docs,states).rows.length,3);
  assert.throws(()=>api.parse({...docs,isDraft:false},states));
  assert.throws(()=>api.parse(docs,{...states,canRecord:false}));
  assert.throws(()=>api.parse({...docs,documents:[docs.documents[0],docs.documents[0],docs.documents[2]]},states));
  assert.throws(()=>api.parse(docs,{...states,states:states.states.slice(0,2)}));
});
test("grant requires explicit confirmation and sends only current evidence",()=>{
  const row=api.parse(docs,states).rows[0];
  assert.throws(()=>api.grantBody(row,false));
  assert.deepEqual(api.grantBody(row,true),{expectedRevision:0,documentVersion:"review-draft-v2",documentSha256:"1".repeat(64),confirmed:true});
  assert.equal(api.statusOf(row),"Henüz tercih kaydı yok");
});
test("prior grants and withdrawals are not mislabeled as current permission",()=>{
  const s={...states.states[0],revision:1,lastAction:"Grant",documentVersion:"review-draft-v1",documentSha256:"a".repeat(64),recordedAtUtc:"2026-12-06T12:00:00Z"};
  const row=api.parse(docs,{...states,states:[s,...states.states.slice(1)]}).rows[0];
  assert.equal(api.statusOf(row),"Eski belgeye ait test kaydı");
  assert.equal(api.statusOf({...row,state:{...s,lastAction:"Withdraw"}}),"Geri çekildi (test kaydı)");
  assert.throws(()=>api.parse(docs,{...states,states:[{...s,recordedAtUtc:null},...states.states.slice(1)]}));
});
test("history rejects malformed, out of order or repeated cursor",()=>{
  const item={revision:2,action:"Grant",documentVersion:"v1",documentSha256:"a".repeat(64),recordedAtUtc:"2026-12-06T12:00:00Z"};
  const page={isDraft:true,items:[item,{...item,revision:1}],nextBeforeRevision:null};
  assert.equal(api.historyOf(page).items.length,2);
  assert.throws(()=>api.historyOf({...page,items:[item,item]}));
  assert.throws(()=>api.historyOf(page,2));
  assert.throws(()=>api.historyOf({...page,nextBeforeRevision:1}));
});
