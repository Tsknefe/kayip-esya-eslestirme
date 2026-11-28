"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const {createAsk} = require("../user-portal/photo-confirm.js");
function harness() {
  class Element extends EventTarget {
    constructor(tag) { super(); this.tag=tag; this.children=[]; this.open=false; this.isConnected=true; this.attributes={}; }
    setAttribute(k,v) { this.attributes[k]=v; }
    append(...els) { this.children.push(...els); }
    focus() { doc.activeElement=this; }
    showModal() { this.open=true; }
    close() { this.open=false; this.dispatchEvent(new Event("close")); }
    remove() { this.isConnected=false; }
  }
  const doc={createElement:tag=>new Element(tag)};
  doc.body=new Element("body");
  const trigger=new Element("button"); doc.activeElement=trigger;
  const ask=createAsk(doc);
  const options={title:"Onay",message:"<b>metin</b>",accept:"Evet"};
  const dialog=()=>doc.body.children.at(-1);
  const buttons=()=>dialog().children.at(-1).children;
  const click=index=>buttons()[index].dispatchEvent(new Event("click"));
  return {doc,trigger,ask,options,dialog,buttons,click};
}
test("photo modal accepts only explicit approval and restores focus",async()=>{
  const h=harness(), result=h.ask(h.options);
  assert.equal(h.dialog().open,true);
  assert.equal(h.dialog().children[2].textContent,"<b>metin</b>");
  assert.equal(h.doc.activeElement,h.buttons()[0]);
  h.click(1);
  assert.equal(await result,true);
  assert.equal(h.dialog().isConnected,false);
  assert.equal(h.doc.activeElement,h.trigger);
});
test("optional AI decline differs from cancel and Escape",async()=>{
  const h=harness();
  let result=h.ask({...h.options,decline:"Atla"});
  h.click(1); assert.equal(await result,false);
  result=h.ask({...h.options,decline:"Atla"});
  h.click(0); assert.equal(await result,null);
  result=h.ask(h.options);
  const event=new Event("cancel",{cancelable:true});
  h.dialog().dispatchEvent(event);
  assert.equal(event.defaultPrevented,true);
  assert.equal(await result,null);
});
test("aborted and concurrent photo confirmations fail closed",async()=>{
  const h=harness(), ac=new AbortController();
  const result=h.ask({...h.options,signal:ac.signal});
  assert.equal(await h.ask(h.options),null);
  ac.abort();
  assert.equal(await result,null);
  assert.equal(h.dialog().isConnected,false);
  assert.equal(await h.ask({...h.options,signal:ac.signal}),null);
  const next=h.ask(h.options);h.click(1);assert.equal(await next,true);
});
test("photo confirmation assets load before app and publication remains explicitly gated",()=>{
  const read=p=>fs.readFileSync(path.join(__dirname,"../user-portal",p),"utf8");
  const html=read("index.html"), app=read("app.js"), share=read("share-editor.js"), css=read("photo-confirm.css");
  assert.ok(html.indexOf('src="./photo-confirm.js"') < html.indexOf('src="./share-editor.js"'));
  assert.ok(html.includes('href="./photo-confirm.css"'));
  assert.equal((app.match(/KayipPhotoConfirm\.ask\(/g)||[]).length,7);
  assert.ok(app.includes('wantsAi === null || scope.aborted'));
  assert.ok(share.includes('approved !== true || signal?.aborted || !panel.isConnected || busy || !ready || !review.checked'));
  assert.ok(share.includes('confirmManualReview:true'));
  assert.ok(css.includes('::backdrop'));
  assert.ok(css.includes('forced-colors: active'));
  assert.ok(!read("photo-confirm.js").includes("innerHTML"));
});

test("report confirmation can use the report management heading",async()=>{
  const h=harness(), result=h.ask({...h.options,eyebrow:"İLAN YÖNETİMİ"});
  assert.equal(h.dialog().children[0].textContent,"İLAN YÖNETİMİ");
  h.click(0);assert.equal(await result,null);
});
