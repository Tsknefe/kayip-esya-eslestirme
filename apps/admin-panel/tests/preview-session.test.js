"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const script = fs.readFileSync(path.join(__dirname, "..", "preview-session.js"), "utf8");

function demoSession(pathname, {protocol = "http:", hostname = "127.0.0.1", port = "5173", clock = 1000000, storage} = {}) {
  const items = storage ?? new Map();
  const sessionStorage = {
    getItem: key => items.has(key) ? items.get(key) : null,
    setItem: (key, value) => items.set(key, value),
    removeItem: key => items.delete(key)
  };
  const window = {location:{protocol,hostname,port,pathname}};
  vm.runInNewContext(script,{window,sessionStorage,Date:{now:()=>clock},JSON,Number,Object});
  return {session:window.KayipPreviewSession,items};
}
test("demo preview token survives reload in the same tab and is cleared by logout",()=>{
  const items=new Map();
  demoSession("/user-portal/",{storage:items}).session.save("portal","header.payload.signature");
  assert.equal(demoSession("/user-portal/",{storage:items}).session.read("portal"),
    "header.payload.signature");
  demoSession("/user-portal/",{storage:items}).session.clear("portal");
  assert.equal(demoSession("/user-portal/",{storage:items}).session.read("portal"),null);
});
test("preview token does not survive a 45-minute inactivity window",()=>{
  const items=new Map();
  demoSession("/user-portal/",{storage:items}).session.save("portal","token");
  assert.equal(demoSession("/user-portal/",{storage:items,clock:1000000+46*60000}).session.read("portal"),null);
  assert.equal(items.size,0);
});
test("preview persistence is unavailable outside the local 127.0.0.1 port 5173",()=>{
  for(const env of [{hostname:"example.com"},{protocol:"https:"},{port:"3000"},{pathname:"/unrelated"}]){
    const {session,items}=demoSession(env.pathname??"/user-portal/",env);
    session.save("portal","token");
    assert.equal(items.size,0);
    assert.equal(session.read("portal"),null);
  }
});
test("separate admin/portal scopes cannot be read from the opposite page",()=>{
  const items=new Map();
  demoSession("/",{storage:items}).session.save("admin","admin-token");
  assert.equal(demoSession("/user-portal/",{storage:items}).session.read("admin"),null);
  assert.equal(demoSession("/",{storage:items}).session.read("admin"),"admin-token");
});
