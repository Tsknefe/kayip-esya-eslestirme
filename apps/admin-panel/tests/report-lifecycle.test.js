"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const vm = require("node:vm");
const fs = require("node:fs");
const path = require("node:path");
const app = fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
const code = app.slice(app.indexOf("  async function changeReportStatus("),app.indexOf("  function beginPhotoOperation("));
function harness({approved=true, outcome={id:"r 1",status:"Resolved"}, hold=false}={}) {
  const events=[];
  let release, markStarted;
  const writeStarted = new Promise(resolve => { markStarted = resolve; });
  const ctx={
    view:new AbortController(),pendingReportStatus:undefined,pendingPhotoDeletion:undefined,photoOperations:new Map(),
    window:{KayipPhotoConfirm:{ask:async options=>{events.push("confirm");ctx.options=options;return approved;}}},
    resetView:()=>{events.push("reset");ctx.view.abort();ctx.view=new AbortController();return {append(){}};},
    node:()=>({setAttribute(){}}),
    request:async (...args)=>{
      events.push("write");ctx.args=args;
      markStarted();
      if(hold)await new Promise(resolve=>{release=resolve;});
      if(outcome instanceof Error)throw outcome;
      return outcome;
    },
    goto:async (page,options)=>{events.push("refresh");ctx.page=page;ctx.notice=options;}
  };
  const change=vm.runInNewContext("("+code.trim()+")",ctx);
  const report={id:"r 1",title:"Test",status:"Active",isHidden:false};
  return {ctx,events,report,change,writeStarted,release:()=>release()};
}
test("active owner closure confirms, clears stale view, sends exact PATCH and reloads",async()=>{
  const h=harness();
  await h.change(h.report,"Resolved");
  assert.deepEqual(h.events,["confirm","reset","write","refresh"]);
  assert.equal(h.ctx.args[0],"/api/v1/reports/r%201/status");
  assert.equal(h.ctx.args[1].method,"PATCH");
  assert.equal(h.ctx.args[1].body.status,"Resolved");
  assert.equal(h.ctx.args[2],null);
  assert.equal(h.ctx.notice.noticeError,false);
  assert.equal(h.ctx.page,"mine");
  assert.equal(h.ctx.pendingReportStatus,undefined);
  assert.match(h.ctx.options.message,/geri alınamaz/);
});
test("cancel, hidden, terminal and unknown target do not write",async()=>{
  const h=harness({approved:null});
  await h.change(h.report,"Cancelled");
  assert.deepEqual(h.events,["confirm"]);
  for(const [report,target] of [[{...h.report,isHidden:true},"Resolved"],[{...h.report,status:"Cancelled"},"Resolved"],[h.report,"Active"]]){
    await h.change(report,target);
  }
  assert.deepEqual(h.events,["confirm"]);
});
test("conflict or unverified response reloads without claiming success",async()=>{
  for(const outcome of [Object.assign(new Error("conflict"),{status:409}),new Error("offline"),{id:"other",status:"Resolved"}]){
    const h=harness({outcome});await h.change(h.report,"Resolved");
    assert.deepEqual(h.events,["confirm","reset","write","refresh"]);
    assert.equal(h.ctx.notice.noticeError,true);
  }
});
test("pending report closure blocks duplicates and navigation prevents stale success",{timeout:5000},async()=>{
  const h=harness({hold:true});
  const first=h.change(h.report,"Resolved");
  // A promise from a different VM realm may require extra microtask turns.
  // Synchronize with the actual write rather than assuming a single turn.
  await Promise.race([h.writeStarted, first.then(() => {
    throw new Error("Closure finished before issuing the expected write");
  })]);
  try {
    assert.ok(h.ctx.pendingReportStatus);
    await h.change(h.report,"Cancelled");
    assert.deepEqual(h.events,["confirm","reset","write"]);
  } finally {
    h.ctx.view.abort();
    h.release();
    await first;
  }
  assert.deepEqual(h.events,["confirm","reset","write"]);
  assert.equal(h.ctx.pendingReportStatus,undefined);
});
test("cancelled status is sent and acknowledged separately",async()=>{
  const h=harness({outcome:{id:"r 1",status:"Cancelled"}});
  await h.change(h.report,"Cancelled");
  assert.equal(h.ctx.args[1].body.status,"Cancelled");
  assert.equal(h.ctx.notice.noticeError,false);
  assert.match(h.ctx.notice.notice,/iptal edildi/);
});
test("returning to mine waits for a submitted status write",async()=>{
  let release;
  const ctx={view:new AbortController(),pendingPhotoDeletion:undefined,
    pendingReportStatus:new Promise(resolve=>{release=resolve;}),calls:0,
    request:async()=>{ctx.calls++;throw new Error("stop");}};
  const source=app.slice(app.indexOf("  async function mine(el)"),app.indexOf("  function openMap(place)"));
  const mine=vm.runInNewContext("("+source.trim()+")",ctx);
  const pending=mine({isConnected:true});
  assert.equal(ctx.calls,0);release();
  await assert.rejects(pending,/stop/);assert.equal(ctx.calls,1);
});
