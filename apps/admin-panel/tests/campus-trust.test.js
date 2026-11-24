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

test("claim context resolves only the signed-in user's own report", () => {
  const {claimContext} = require("../user-portal/campus-trust.js");
  const claim = {id:"claim-secret",lostReportId:"lost-1",foundReportId:"found-2"};
  const ownReports = [
    {id:"lost-1",title:"Siyah kablosuz kulaklık",category:"Elektronik",locationText:"Kütüphane"},
    {id:"found-2",title:"Bulunan eşya",category:"Diğer",locationText:"Merkez"}
  ];
  const sent = claimContext(claim,false,[ownReports[0]]);
  const received = claimContext(claim,true,[ownReports[1]]);
  assert.deepEqual(sent,{
    title:"Siyah kablosuz kulaklık",
    relationship:"Kayıp eşyan için gönderdiğin başvuru",
    meta:"Elektronik · Kütüphane",
    hasOwnReport:true
  });
  assert.equal(received.title,"Bulunan eşya");
  assert.equal(received.relationship,"Bulduğun eşya için gelen başvuru");
});
test("claim context never leaks opponent details, raw UUID or fabricated titles", () => {
  const {claimContext} = require("../user-portal/campus-trust.js");
  const claim = {
    id:"11111111-1111-4111-8111-111111111111",
    lostReportId:"lost-hidden",foundReportId:"found-own"
  };
  const sent = claimContext(claim,false,[{
    id:"found-own",title:"Gizli bulunan eşya"
  }]);
  assert.equal(sent.hasOwnReport,false);
  assert.equal(sent.title,"Kayıp eşyam için başvuru");
  assert.equal(sent.meta,"");
  assert.doesNotMatch(JSON.stringify(sent),/11111111|lost-hidden|Gizli bulunan/);
  const missing = claimContext(claim,true,null);
  assert.equal(missing.title,"Bulduğum eşyaya başvuru");
  const emptyTitle = claimContext(claim,true,[{id:"found-own",title:"   "}]);
  assert.equal(emptyTitle.title,"Bulduğum eşyaya başvuru");
});
