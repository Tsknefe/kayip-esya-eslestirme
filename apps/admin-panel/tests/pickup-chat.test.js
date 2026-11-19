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
  assert.match(source,/node\("p", "", msg\.body\)/);
});
