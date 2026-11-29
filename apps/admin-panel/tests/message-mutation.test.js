const test = require("node:test");
const assert = require("node:assert/strict");
const m = require("../user-portal/message-mutation.js");
const pickup = require("../user-portal/pickup-chat.js");
const id="00000000-0000-4000-8000-000000000001";
const msg={id,body:"Merhaba",revision:0,deletedAtUtc:null,editedAtUtc:null,isMine:true};
test("only own open versioned nondeleted messages can mutate",()=>{
 assert.equal(m.canMutate(msg,true,true),true);
 for(const [v,own,open] of [[msg,false,true],[msg,true,false],[{...msg,revision:undefined},true,true],[{...msg,deletedAtUtc:"2026-11-29T00:00:00Z"},true,true]]) assert.equal(m.canMutate(v,own,open),false);
});
test("claim edit includes current revision and privacy acknowledgement",()=>{
 assert.deepEqual(m.mutationRequest("/claim/messages/",msg,"Yeni metin",true,false),["/claim/messages/"+id,{method:"PATCH",body:{body:"Yeni metin",revision:0,privacyReviewed:true}}]);
});
test("pickup edit and delete use the revision contract",()=>{
 assert.deepEqual(m.mutationRequest("/pickup/messages",msg,"Yeni metin",false,false)[1],{method:"PATCH",body:{body:"Yeni metin",revision:0}});
 assert.deepEqual(m.mutationRequest("/pickup/messages",{...msg,revision:2},null,false,true),["/pickup/messages/"+id+"?revision=2",{method:"DELETE"}]);
});
test("pickup normalization preserves mutation metadata and erases deleted body",()=>{
 const v=pickup.messagesOf([{...msg,deletedAtUtc:"2026-11-29T00:00:00Z",senderId:"private"}])[0];
 assert.equal(v.body,"");assert.equal(v.revision,0);assert.equal(m.deleted(v),true);assert.equal(v.senderId,undefined);
});
test("edit text rejects controls and invalid lengths",()=>{
 for(const s of ["x"," x ","a\nb","a\u0085b","x".repeat(501)]) assert.equal(m.validText(s),false);
 assert.equal(m.validText("Yeni metin"),true);
});
