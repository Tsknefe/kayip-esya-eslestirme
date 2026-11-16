"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const guard = require("../user-portal/guard.js");

test("validates output structure and refuses malformed server data", () => {
  assert.throws(() => guard.summarize(null));
  assert.throws(() => guard.summarize({ warnings: "bad" }));
});
test("blocks known sensitive signals without reflecting source values", () => {
  const result = guard.summarize({requiresReview:true, warnings:[
    {field:"description",code:"possible_email",value:"alice@example.com"},
    {field:"location",code:"possible_phone",value:"0532-123-4567"}
  ]});
  assert.equal(result.blocked, true);
  assert.match(result.reasons.join(" "), /e-posta/);
  assert.doesNotMatch(JSON.stringify(result), /alice@example.com|0532/);
});
test("unknown response keys or codes never reflect injected text", () => {
  const a = guard.summarize({requiresReview:true,warnings:[{field:"<script>",code:"<img onerror=x>"}]});
  assert.deepEqual(a.reasons, ["kontrol edilmesi gereken bilgi"]);
});
test("no warning allows submission", () => {
  assert.deepEqual(guard.summarize({requiresReview:false,warnings:[]}), {blocked:false,reasons:[]});
});
test("maps recognized item type to existing top-level categories", () => {
  assert.equal(guard.categoryForType("Kulaklık"), "Elektronik");
  assert.equal(guard.categoryForType("Bilgisayar"), "Elektronik");
  assert.equal(guard.categoryForType("??"), "");
});
test("rejects invalid map coordinates", () => {
  assert.equal(guard.validateCoordinates(39.9,32.8),true);
  assert.equal(guard.validateCoordinates(999,32.8),false);
  assert.equal(guard.validateCoordinates(NaN,0),false);
});
