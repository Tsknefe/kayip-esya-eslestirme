"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
const file=path.join(__dirname,"../user-portal/share-editor.js");
const {controlState}=require(file);
test("sharing controls require an original, current preview and explicit review",()=>{
  const state=(overrides={})=>controlState({hasPhoto:true,busy:false,ready:false,reviewed:false,count:1,...overrides});
  assert.equal(state({hasPhoto:false,ready:true,reviewed:true}).publish,true);
  assert.equal(state().publish,true);
  assert.equal(state({ready:true}).publish,true);
  assert.equal(state({ready:true,reviewed:true}).publish,false);
  assert.equal(state({ready:false,reviewed:true}).review,true);
  assert.equal(state({count:0}).clear,true);
  assert.equal(state({count:24}).add,true);
  assert.equal(state({count:0}).prepare,false);
  assert.equal(state({hasPhoto:false}).revoke,false);
  assert.ok(Object.values(state({busy:true,ready:true,reviewed:true})).every(Boolean));
});
function harness({failPrepare=false,failPublish=false}={}) {
  const nodes=[],requests=[],confirmations=[];
  class El {
    constructor(tag){this.tag=tag;this.children=[];this.handlers={};this.disabled=false;this.checked=false;this.textContent="";nodes.push(this);}
    append(...children){this.children.push(...children);}
    prepend(...children){this.children.unshift(...children);}
    setAttribute(){}
    addEventListener(name,fn){this.handlers[name]=fn;}
    scrollIntoView(){}
    get isConnected(){return true;}
    getContext(){return {drawImage(){},fillRect(){}};}
    closest(){return {querySelector:()=>nodes.find(n=>n.className==="share-status")};}
    fire(name){if(!this.disabled)this.handlers[name]?.({});}
  }
  const host=new El("main"),doc={createElement:t=>new El(t),createTextNode:t=>t,getElementById:()=>null};
  const root={matchMedia:()=>({matches:true}),KayipPhotoConfirm:{ask:async()=>{confirmations.push(true);return true;}}};
  vm.runInNewContext(fs.readFileSync(file,"utf8"),{window:root,document:doc,createImageBitmap:async()=>({width:100,height:100,close(){}})});
  const loadPhoto=async()=>({size:100,type:"image/jpeg"});
  let pending=null;
  const request=async p=>{
    const action=p.split("/").pop();requests.push(action);
    if (action==="prepare" && failPrepare) throw Error("preview error");
    if (action==="publish" && failPublish) throw Error("scan error");
    if(action==="publish")await new Promise(resolve=>{pending=resolve;});
  };
  const settle=async()=>{for(let i=0;i<16;i++)await Promise.resolve();};
  const find=t=>nodes.find(n=>n.textContent===t);
  const open=()=>root.KayipPhotoShare.open({report:{id:"test"},host,request,loadPhoto});
  const review=()=>nodes.find(n=>n.type==="checkbox");
  return {find,open,review,settle,requests,confirmations,status:()=>nodes.find(n=>n.className==="share-status"),finish:()=>pending?.()};
}
test("owner UI disables sharing until reviewed, locks pending work and resets after publish and revoke",async()=>{
  const h=harness();await h.open();
  const add=h.find("Gizleme alanı ekle"),prepare=h.find("Maskeli önizlemeyi hazırla"),publish=h.find("Onaylayarak paylaş"),revoke=h.find("Paylaşımı durdur"),clear=h.find("Seçimleri temizle"),review=h.review();
  assert.equal(publish.disabled,true);assert.equal(review.disabled,true);
  publish.fire("click");assert.equal(h.confirmations.length,0);
  add.fire("click");prepare.fire("click");assert.equal(add.disabled,true);assert.equal(revoke.disabled,true);
  await h.settle();assert.equal(review.disabled,false);assert.equal(publish.disabled,true);
  review.checked=true;review.fire("change");assert.equal(publish.disabled,false);assert.match(h.status().textContent,/İnceleme onayı alındı/);
  review.checked=false;review.fire("change");assert.equal(publish.disabled,true);
  review.checked=true;review.fire("change");publish.fire("click");await h.settle();
  assert.equal(publish.disabled,true);assert.equal(revoke.disabled,true);assert.equal(clear.disabled,true);assert.equal(review.disabled,true);
  h.finish();await h.settle();assert.equal(publish.disabled,true);assert.equal(review.checked,false);assert.equal(revoke.disabled,false);
  assert.match(h.status().textContent,/Paylaşım açıldı/);
  revoke.fire("click");await h.settle();assert.equal(publish.disabled,true);assert.match(h.status().textContent,/Paylaşım kaldırıldı/);
  assert.deepEqual(h.requests,["prepare","publish","revoke"]);
});
test("changing masks invalidates the review and a fresh preview is mandatory",async()=>{
  const h=harness();await h.open();
  const prepare=h.find("Maskeli önizlemeyi hazırla"),publish=h.find("Onaylayarak paylaş"),add=h.find("Gizleme alanı ekle"),review=h.review();
  prepare.fire("click");await h.settle();review.checked=true;review.fire("change");assert.equal(publish.disabled,false);
  add.fire("click");assert.equal(publish.disabled,true);assert.equal(review.checked,false);
  prepare.fire("click");await h.settle();assert.equal(review.checked,false);assert.equal(publish.disabled,true);
});
test("failed preview or publish never leaves an enabled stale review",async()=>{
  const h=harness({failPrepare:true});await h.open();h.find("Maskeli önizlemeyi hazırla").fire("click");await h.settle();
  assert.equal(h.review().disabled,true);assert.equal(h.find("Onaylayarak paylaş").disabled,true);
  const p=harness({failPublish:true});await p.open();p.find("Maskeli önizlemeyi hazırla").fire("click");await p.settle();
  p.review().checked=true;p.review().fire("change");p.find("Onaylayarak paylaş").fire("click");await p.settle();
  assert.equal(p.review().checked,false);assert.equal(p.find("Onaylayarak paylaş").disabled,true);
  assert.equal(p.find("Paylaşımı durdur").disabled,false);assert.match(p.status().textContent,/Paylaşım doğrulanamadı/);
});
