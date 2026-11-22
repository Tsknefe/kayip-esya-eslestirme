"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const {claimHistory, chronological, createWriteGate} = require("../user-portal/campus-trust.js");

test("claim history includes only dated server events and keeps chronological order", () => {
  const data = {status:"Delivered", createdAtUtc:"2026-11-20T12:00:00Z",
    reviewedAtUtc:"2026-11-21T09:00:00Z", deliveredAtUtc:"2026-11-21T10:00:00Z"};
  assert.deepEqual(claimHistory(data).map(event => event.title),
    ["Talep oluşturuldu", "Talep incelendi", "Teslim doğrulandı"]);
});

test("cancelled and pending claims do not fabricate missing events", () => {
  const data = {status:"Cancelled", createdAtUtc:"2026-11-21T10:00:00Z",
    reviewedAtUtc:null, deliveredAtUtc:"invalid"};
  assert.deepEqual(claimHistory(data).map(event => event.title), ["Talep oluşturuldu"]);
  assert.deepEqual(claimHistory({status:"Pending"}), []);
});

test("message ordering is chronological and does not mutate the API array", () => {
  const data = [{id:1, date:"2026-11-21T12:00:00Z"}, {id:2, date:"2026-11-21T10:00:00Z"},
    {id:3, date:"2026-11-21T12:00:00Z"}];
  assert.deepEqual(chronological(data, item => item.date).map(item => item.id), [2,1,3]);
  assert.deepEqual(data.map(item => item.id), [1,2,3]);
});

test("concurrent same-resource actions invoke only one request", async () => {
  const run = createWriteGate();
  let finish;
  const response = run("claim:1", () => new Promise(resolve => { finish = resolve; }));
  await assert.rejects(run("claim:1", () => assert.fail("Repeated write")), /devam ediyor/);
  finish(201);
  assert.equal(await response, 201);
  assert.equal(await run("claim:1", () => 200), 200);
});

test("pending action does not block a different resource", async () => {
  const run = createWriteGate();
  let finish;
  const response = run("claim:1", () => new Promise(resolve => { finish = resolve; }));
  assert.equal(await run("claim:2", () => 201), 201);
  finish(200);
  assert.equal(await response, 200);
});

test("an aborted or failed request releases its gate without retrying", async () => {
  const run = createWriteGate();
  let calls = 0;
  await assert.rejects(run("claim:1", () => { calls++; throw new Error("failed"); }), /failed/);
  assert.equal(calls, 1);
  assert.equal(await run("claim:1", () => 201), 201);
});
