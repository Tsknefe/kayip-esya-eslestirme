"use strict";
const test = require("node:test"), assert = require("node:assert/strict");
const fs = require("node:fs"), path = require("node:path");
const root = path.join(__dirname, "..");
const app = fs.readFileSync(path.join(root,"user-portal","app.js"),"utf8");
const map = fs.readFileSync(path.join(root,"user-portal","campus-map.js"),"utf8");
const pc = fs.readFileSync(path.join(root,"user-portal","visual-consistency.css"),"utf8");
const ac = fs.readFileSync(path.join(root,"visual-consistency.css"),"utf8");
test("campus base map remains available with no invented markers",()=>{
  assert.match(map,/CAMPUS_CENTER = \[38\.0287, 32\.5093\]/);
  assert.match(map,/if \(bounds\.length\) map\.fitBounds/);
  assert.match(map,/else map\.setView\(CAMPUS_CENTER, 15\)/);
  const section = app.slice(app.indexOf("async function campusMap"),app.indexOf("async function editMapLocation"));
  assert.doesNotMatch(section,/mapButton\.disabled\s*=/);
  assert.match(section,/confirm\("Harita altlığı OpenStreetMap/);
});
test("map resizes with host and cleans observer on disposal",()=>{
  assert.match(map,/resizeObserver = new root\.ResizeObserver/);
  assert.match(map,/resizeObserver\.disconnect\(\)/);
  assert.match(map,/instance\.invalidateSize\(\{pan:false\}\)/);
  assert.match(map,/synchronizeSize\(host, map\)/);
});
test("UI announces real marker counts and zero state",()=>{
  assert.match(app,/cj-map-summary/);
  assert.match(app,/Henüz yaklaşık koordinatı olan ilan/);
  assert.match(app,/OpenStreetMap/);
});
test("layout styles provide restrained headings and map responsiveness",()=>{
  assert.match(pc,/--cj-heading-xl/);
  assert.match(pc,/\.cj-campus-map\[hidden\]/);
  assert.match(pc,/prefers-reduced-motion/);
  assert.match(ac,/body\[data-view="overview"\] \.heading-row h1/);
});
