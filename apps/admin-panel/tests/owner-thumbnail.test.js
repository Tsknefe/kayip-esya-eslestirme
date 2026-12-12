"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
const source=fs.readFileSync(path.join(__dirname,"../user-portal/campus-journey.js"),"utf8");
function harness({published=false, status="Active", isHidden=false}={}) {
  const nodes=[],requests=[],pending=[],closed=[],sharedRequests=[],sharedPending=[];
  class El {
    constructor(tag){this.tag=tag;this.children=[];this.handlers={};this.attributes={};this.dataset={};this.classList={add(){}};this.isConnected=true;this.open=false;nodes.push(this);}
    append(...items){for(const item of items){this.children.push(item);item.parentElement=this;}}
    remove(){this.parentElement.children=this.parentElement.children.filter(x=>x!==this);this.isConnected=false;}
    setAttribute(k,v){this.attributes[k]=v;}
    removeAttribute(k){delete this.attributes[k];}
    addEventListener(k,fn){this.handlers[k]=fn;}
    querySelectorAll(){return [];}
    querySelector(){return null;}
    get childElementCount(){return this.children.length;}
    getContext(){return {drawImage(){}};}
    focus(){}
    fire(k){this.handlers[k]?.({});}
  }
  const nav=new El("nav"),toggle=new El("button"),parent=new El("div");parent.append(toggle);
  const document={documentElement:{hasAttribute:()=>true},getElementById:id=>id==="section-nav"?nav:toggle,createElement:t=>new El(t),createElementNS:(_,t)=>new El(t),querySelectorAll:()=>[],querySelector:()=>null,addEventListener(){}};
  const window={addEventListener(){}};
  vm.runInNewContext(source,{document,window,matchMedia:()=>({matches:true,addEventListener(){}}),createImageBitmap:async blob=>({width:80,height:60,close(){closed.push(blob);}})});
  const load=uri=>{
    if(uri.endsWith("/shared")){
      sharedRequests.push(uri);
      if(!published)return Promise.reject(Object.assign(Error("not shared"),{status:404}));
      return new Promise((resolve,reject)=>sharedPending.push({resolve,reject}));
    }
    requests.push(uri);return new Promise((resolve,reject)=>pending.push({resolve,reject}));
  };
  const uploadButton=new El("button");
  const deleteButton=new El("button");
  const controls={uploadButton,deleteButton};
  const row=window.KayipCampusJourney.reportRow(new El("div"),new El("div"),[],{id:"r 1",title:"Çanta",reportType:"Lost",status,isHidden},load,controls);
  const button=nodes.find(n=>n.textContent==="Küçük fotoğrafı göster");
  const frame=nodes.find(n=>n.className==="cj-owner-thumbnail-frame");
  const feedback=nodes.find(n=>n.attributes.role==="status");
  const open=()=>{row.open=true;row.fire("toggle");};
  const close=()=>{row.open=false;row.fire("toggle");};
  const settle=async()=>{for(let i=0;i<12;i++)await Promise.resolve();};
  const sharedPanel=nodes.find(n=>n.className==="cj-shared-thumbnail-panel");
  const sharedFrame=nodes.find(n=>n.className==="cj-shared-thumbnail-frame");
  const shareFeedback=nodes.find(n=>n.className==="cj-shared-thumbnail-feedback");
  return {row,button,frame,feedback,open,close,requests,pending,closed,settle,uploadButton,deleteButton,controls,sharedPanel,sharedFrame,sharedRequests,sharedPending,shareFeedback};
}
test("owner thumbnail only loads on card expansion, uses private route and can be hidden",async()=>{
  const h=harness();assert.equal(h.requests.length,0);
  h.open();assert.deepEqual(h.requests,["/api/v1/reports/r%201/photo/thumbnail"]);
  h.pending[0].resolve("jpeg");await h.settle();
  assert.equal(h.frame.children.length,1);
  assert.equal(h.frame.children[0].attributes["aria-label"],"Çanta — özel ilan fotoğrafı");
  assert.equal(h.button.textContent,"Küçük fotoğrafı gizle");assert.deepEqual(h.closed,["jpeg"]);
  h.button.fire("click");assert.equal(h.frame.children.length,0);
  h.button.fire("click");assert.equal(h.requests.length,2);
  h.pending[1].resolve("jpeg2");await h.settle();
  h.close();assert.equal(h.frame.children.length,0);
});
test("closing or hiding pending thumbnails rejects stale results",async()=>{
  const h=harness();h.open();h.close();h.open();
  h.pending[0].resolve("old");await h.settle();assert.equal(h.frame.children.length,0);
  h.pending[1].resolve("new");await h.settle();assert.deepEqual(h.closed,["new"]);
  h.close();h.open();h.button.fire("click");
  h.pending[2].resolve("hidden");await h.settle();assert.equal(h.frame.children.length,0);
});
test("unavailable preview stays private, reports failure and allows retry",async()=>{
  const h=harness();h.open();h.pending[0].reject(Error("404"));await h.settle();
  assert.equal(h.frame.children.length,0);
  assert.match(h.feedback.textContent,/görüntülenemiyor/);
  assert.equal(h.button.textContent,"Küçük fotoğrafı tekrar dene");
  h.button.fire("click");assert.equal(h.requests.length,2);
  h.row.isConnected=false;h.pending[1].resolve("late");await h.settle();
  assert.equal(h.frame.children.length,0);
});

test("existing photo disables duplicate upload even when preview is hidden",async()=>{
  const h=harness();assert.equal(h.uploadButton.disabled,true);
  h.open();assert.equal(h.uploadButton.textContent,"Fotoğraf kontrol ediliyor…");
  h.pending[0].resolve("jpeg");await h.settle();
  assert.equal(h.uploadButton.disabled,true);assert.equal(h.uploadButton.textContent,"Fotoğraf mevcut");
  h.button.fire("click");assert.equal(h.uploadButton.disabled,true);
  assert.equal(h.uploadButton.textContent,"Fotoğraf mevcut");
});
test("404 enables upload while network failure and stale results do not",async()=>{
  const h=harness();h.open();h.pending[0].reject(Error("network"));await h.settle();
  assert.equal(h.uploadButton.disabled,true);assert.equal(h.uploadButton.textContent,"Fotoğraf durumu belirsiz");
  h.button.fire("click");h.pending[1].reject(Object.assign(Error("missing"),{status:404}));await h.settle();
  assert.equal(h.uploadButton.disabled,false);assert.equal(h.uploadButton.textContent,"Fotoğraf yükle");
  h.button.fire("click");h.close();h.open();
  h.pending[2].reject(Object.assign(Error("stale"),{status:404}));await h.settle();
  assert.equal(h.uploadButton.disabled,true);
  h.pending[3].resolve("new");await h.settle();assert.equal(h.uploadButton.textContent,"Fotoğraf mevcut");
});
test("upload completion refreshes only an open connected card",async()=>{
  const h=harness();h.open();h.pending[0].reject(Object.assign(Error("missing"),{status:404}));await h.settle();
  h.controls.refresh();assert.equal(h.requests.length,2);assert.equal(h.uploadButton.disabled,true);
  h.pending[1].resolve("new");await h.settle();assert.equal(h.frame.children.length,1);
  h.close();h.controls.refresh();assert.equal(h.requests.length,2);
  h.row.isConnected=false;h.controls.refresh();assert.equal(h.requests.length,2);
});

test("delete is enabled only for an existing photo and stays available when hidden",async()=>{
  const h=harness();assert.equal(h.deleteButton.disabled,true);
  h.open();assert.equal(h.deleteButton.disabled,true);
  h.pending[0].resolve("jpeg");await h.settle();
  assert.equal(h.deleteButton.disabled,false);
  h.button.fire("click");assert.equal(h.deleteButton.disabled,false);
  h.button.fire("click");h.pending[1].reject(Object.assign(Error("missing"),{status:404}));await h.settle();
  assert.equal(h.deleteButton.disabled,true);
});
const appSource=fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
function deletionHarness(approval,fail=false){
  const events=[],oldView=new AbortController();
  const ctx={view:oldView,pendingPhotoDeletion:undefined,pendingReportStatus:undefined,photoOperations:new Map(),
    window:{KayipPhotoConfirm:{ask:async options=>{events.push("confirm");assert.match(options.message,/İlan silinmez/);return approval;}}},
    resetView(){events.push("reset");ctx.view.abort();ctx.view=new AbortController();return {append(){}};},
    node(){return {setAttribute(){}};},
    async request(uri,options,scope){events.push("delete");assert.equal(uri,"/api/v1/reports/r%201/photo/");assert.equal(options.method,"DELETE");assert.equal(scope,null);assert.equal(oldView.signal.aborted,true);if(fail)throw Error("offline");},
    async goto(page,options){events.push("refresh");assert.equal(page,"mine");ctx.notice=options;}
  };
  const code=appSource.slice(appSource.indexOf("  async function deletePhoto("),appSource.indexOf("  async function uploadPhoto("));
  const run=vm.runInNewContext("("+code.trim()+")",ctx);
  return {ctx,events,run:()=>run({id:"r 1",title:"test"})};
}
test("cancelled deletion never submits a write or resets the view",async()=>{
  const h=deletionHarness(null);await h.run();assert.deepEqual(h.events,["confirm"]);
});
test("confirmed deletion invalidates old view before one DELETE and refreshes on success",async()=>{
  const h=deletionHarness(true);await h.run();assert.deepEqual(h.events,["confirm","reset","delete","refresh"]);
  assert.equal(h.ctx.notice.noticeError,false);assert.match(h.ctx.notice.notice,/Fotoğraf silindi/);
  assert.equal(h.ctx.pendingPhotoDeletion,undefined);
});
test("failed deletion refreshes actual state without claiming success",async()=>{
  const h=deletionHarness(true,true);await h.run();assert.deepEqual(h.events,["confirm","reset","delete","refresh"]);
  assert.equal(h.ctx.notice.noticeError,true);assert.match(h.ctx.notice.notice,/doğrulanamadı/);
});

test("published masked comparison uses only the shared route and preserves the private thumbnail",async()=>{
  const h=harness({published:true});
  assert.equal(h.sharedRequests.length,0);
  h.open();h.pending[0].resolve("original");await h.settle();
  assert.deepEqual(h.sharedRequests,["/api/v1/reports/r%201/photo/shared"]);
  assert.equal(h.sharedPanel.hidden,true);
  h.sharedPending[0].resolve("masked");await h.settle();
  assert.equal(h.sharedPanel.hidden,false);
  assert.equal(h.sharedFrame.children[0].attributes["aria-label"],"Çanta — paylaşılan maskeli fotoğraf");
  assert.equal(h.frame.children.length,1);
  assert.deepEqual(h.closed,["original","masked"]);
  h.button.fire("click");
  assert.equal(h.sharedPanel.hidden,true);
  assert.equal(h.sharedFrame.children.length,0);
});
test("unpublished or hidden reports do not present a public preview",async()=>{
  const h=harness();h.open();h.pending[0].resolve("original");await h.settle();
  assert.equal(h.sharedPanel.hidden,true);assert.equal(h.sharedFrame.children.length,0);
  assert.equal(h.shareFeedback.textContent,"");
  for(const opts of [{status:"Resolved"},{isHidden:true}]){
    const p=harness({published:true,...opts});p.open();p.pending[0].resolve("original");await p.settle();
    assert.equal(p.sharedRequests.length,0);assert.equal(p.sharedPanel.hidden,true);
  }
});
test("share writes clear the old copy and recheck the server after the last write settles",async()=>{
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.sharedPending[0].resolve("first");await h.settle();
  h.controls.shareChanging();h.controls.shareChanging();
  assert.equal(h.sharedPanel.hidden,true);assert.equal(h.frame.children.length,1);
  h.controls.shareSettled();assert.equal(h.sharedRequests.length,1);
  h.controls.shareSettled();assert.equal(h.sharedRequests.length,2);
  h.sharedPending[1].resolve("new masked");await h.settle();assert.equal(h.sharedPanel.hidden,false);
  h.controls.shareChanging();h.controls.shareSettled();
  h.sharedPending[2].reject(Object.assign(Error("revoked"),{status:404}));await h.settle();
  assert.equal(h.sharedPanel.hidden,true);assert.equal(h.sharedFrame.children.length,0);
});
test("late shared reads cannot restore stale copies after mutation, collapse or detach",async()=>{
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.controls.shareChanging();h.controls.shareSettled();
  h.sharedPending[0].resolve("stale");await h.settle();assert.equal(h.sharedPanel.hidden,true);
  h.close();h.sharedPending[1].resolve("closed");await h.settle();assert.equal(h.sharedFrame.children.length,0);
  h.open();h.pending[1].resolve("current");await h.settle();
  h.row.isConnected=false;h.sharedPending[2].resolve("detached");await h.settle();
  assert.equal(h.sharedPanel.hidden,true);
});
test("shared read failure does not change private upload/delete controls or claim publication",async()=>{
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.sharedPending[0].reject(Error("offline"));await h.settle();
  assert.equal(h.sharedPanel.hidden,true);
  assert.equal(h.frame.children.length,1);assert.equal(h.deleteButton.disabled,false);
  assert.equal(h.uploadButton.disabled,true);assert.match(h.shareFeedback.textContent,/doğrulanamadı/);
});
test("owner editor awaits refresh after actual share mutation, without reopening the card",async()=>{
  const code=appSource.slice(appSource.indexOf("  async function shareMutation("),appSource.indexOf("  async function readProcessingCapabilities("));
  const run=vm.runInNewContext("("+code.trim()+")",{});
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.sharedPending[0].reject(Object.assign(Error("not shared"),{status:404}));await h.settle();
  let finished=false;
  const result=run(async()=>({status:"shared"}),h.controls,"/photo/share/publish",{method:"POST"}).then(value=>{finished=true;return value;});
  await h.settle();
  assert.equal(finished,false);
  assert.match(h.shareFeedback.textContent,/yükleniyor/);
  h.sharedPending[1].resolve("masked");await result;
  assert.equal(h.sharedPanel.hidden,false);assert.equal(h.requests.length,1);
  assert.equal(h.frame.children.length,1);assert.equal(h.shareFeedback.textContent,"");
  assert.match(appSource,/request:\(path, options\) => guardedPhotoRequest\(report.id,\s*\(\) => shareMutation\(scopedRequest, photoControls, path, options\)\)/);
});
test("publish acknowledgement with unavailable shared bytes exposes a verification message",async()=>{
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.sharedPending[0].reject(Object.assign(Error("not shared"),{status:404}));await h.settle();
  h.controls.shareChanging();const refresh=h.controls.shareSettled(true);
  h.sharedPending[1].reject(Object.assign(Error("missing"),{status:404}));await refresh;
  assert.equal(h.sharedPanel.hidden,true);assert.match(h.shareFeedback.textContent,/doğrulanamadı/);
  assert.equal(h.frame.children.length,1);
});
test("intentional hiding is preserved when a share write settles",async()=>{
  const h=harness({published:true});h.open();h.pending[0].resolve("original");await h.settle();
  h.controls.shareChanging();h.button.fire("click");await h.controls.shareSettled(true);
  h.sharedPending[0].resolve("stale");await h.settle();
  assert.equal(h.sharedPanel.hidden,true);assert.equal(h.frame.children.length,0);
  assert.equal(h.sharedRequests.length,1);
});
