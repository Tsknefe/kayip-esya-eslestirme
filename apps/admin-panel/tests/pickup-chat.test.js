"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const chat = require("../user-portal/pickup-chat.js");
const guid = "11111111-1111-4111-8111-111111111111";
const other = "22222222-2222-4222-8222-222222222222";

test("API enum status handles numeric and string values and rejects unknown", () => {
  assert.equal(chat.statusOf(1), "Open");
  assert.equal(chat.statusOf(2), "Closed");
  assert.equal(chat.statusOf("Closed"), "Closed");
  assert.equal(chat.statusOf("999"), null);
});
test("conversation summary accepts only known safe fields", () => {
  const item = {id:guid,pickupLocationId:other,status:1,requesterEmail:"person@invalid.test",accessToken:"secret"};
  assert.deepEqual(chat.conversationsOf([item]), [{id:guid,pickupLocationId:other,status:"Open",createdAtUtc:null,closedAtUtc:null}]);
});
test("conversation summary fails closed for malformed records", () => {
  assert.deepEqual(chat.conversationsOf([{},null,{id:guid,pickupLocationId:other,status:999},{id:"x",pickupLocationId:other,status:1}]),[]);
});
test("messages expose only text, time and ownership, never email or sender ID", () => {
  assert.deepEqual(chat.messagesOf([{id:guid,body:"Merhaba",isMine:false,senderEmail:"private",senderId:other}]),
    [{id:guid,body:"Merhaba",isMine:false,createdAtUtc:null}]);
});
test("message response malformed entries rejected", () => {
  assert.deepEqual(chat.messagesOf([{id:guid,body:123,isMine:true},{id:guid,body:"x",isMine:"true"}]), []);
});
test("message validation follows backend 2–500 character and control rules", () => {
  assert.equal(chat.validText("Merhaba"),true);
  assert.equal(chat.validText("x".repeat(500)),true);
  for(const bad of ["", "x", "x".repeat(501), " a", "a ", "a\nb", "a\tb", "ab\u007f", null]) assert.equal(chat.validText(bad),false);
});
test("no HTML injection, token persistence, or geolocation introduced", () => {
  const source = fs.readFileSync(path.join(__dirname,"../user-portal/pickup-chat.js"),"utf8");
  assert.doesNotMatch(source,/\.innerHTML\s*=|\.outerHTML\s*=|localStorage\s*\.|sessionStorage\s*\.|navigator\.geolocation/);
  assert.match(source,/node\("p", removed \? "message-deleted-text" : "", removed \? "Bu mesaj silindi\." : msg\.body\)/);
});

test("polling waits for the current read and cancels pending timers on abort", async () => {
  const pending = new Map(); let seq = 0, calls = 0, finish;
  const controller = new AbortController();
  const stop = chat.startPolling(() => {calls++; return new Promise(r=>{finish=r;});}, {
    alive:()=>true, signal:controller.signal, visible:()=>true,
    setTimer:(fn,ms)=>{pending.set(++seq,{fn,ms});return seq;},
    clearTimer:id=>pending.delete(id)
  });
  assert.equal(pending.size,1);
  const [id, job] = [...pending][0]; pending.delete(id);
  assert.equal(job.ms,3000);
  const run = job.fn();
  assert.equal(calls,1); assert.deepEqual([...pending.values()].map(job => job.ms), [8000]);
  finish(15000); await run;
  assert.equal([...pending.values()][0].ms,15000);
  controller.abort(); assert.equal(pending.size,0); stop();
});
test("polling skips hidden views and stops after detachment", async () => {
  let current, calls=0, active=true, cleared=false;
  const stop=chat.startPolling(()=>{calls++;}, {
    alive:()=>active,visible:()=>false,setTimer:fn=>{current=fn;return 1;},
    clearTimer:()=>{cleared=true;}
  });
  await current(); assert.equal(calls,0);
  active=false; await current(); assert.equal(cleared,true); stop();
});
test("quick chat reuses authorized API and clears its scope when closed",()=>{
  const portal=fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
  const html=fs.readFileSync(path.join(__dirname,"../user-portal/index.html"),"utf8");
  assert.match(portal,/quickChatScope\?\.abort\(\)/);
  assert.match(portal,/request\(path, options, scope\)/);
  assert.match(portal,/if \(!state\.token \|\| state\.page === "pickup-chat"\) return/);
  assert.match(html,/id="quick-chat-shell"[^>]*hidden/);
});
