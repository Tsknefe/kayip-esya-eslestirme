"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
const source=fs.readFileSync(path.join(__dirname,"../user-portal/campus-journey.js"),"utf8");
function harness() {
  const nodes=[],requests=[],pending=[],closed=[];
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
  const load=uri=>{requests.push(uri);return new Promise((resolve,reject)=>pending.push({resolve,reject}));};
  const row=window.KayipCampusJourney.reportRow(new El("div"),new El("div"),[],{id:"r 1",title:"Çanta",reportType:"Lost",status:"Active"},load);
  const button=nodes.find(n=>n.textContent==="Küçük fotoğrafı göster");
  const frame=nodes.find(n=>n.className==="cj-owner-thumbnail-frame");
  const feedback=nodes.find(n=>n.attributes.role==="status");
  const open=()=>{row.open=true;row.fire("toggle");};
  const close=()=>{row.open=false;row.fire("toggle");};
  const settle=async()=>{for(let i=0;i<12;i++)await Promise.resolve();};
  return {row,button,frame,feedback,open,close,requests,pending,closed,settle};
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
