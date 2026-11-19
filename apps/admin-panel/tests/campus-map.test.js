"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const map = require("../user-portal/campus-map.js");
test("valid approved pickup point is preserved", () => {
  const input = [{id:"x",name:"Danışma",buildingName:"Teknoloji Fakültesi", latitude:38,longitude:32.5, staffPhone:"private"}];
  const result = map.publicLocations(input);
  assert.equal(result.length,1);
  assert.equal(result[0].name,"Danışma");
  assert.equal(Object.hasOwn(result[0],"staffPhone"),false);
});
test("unapproved points and malformed coordinates are not plotted", () => {
  const template = {name:"Danışma",buildingName:"Fakülte",latitude:38,longitude:32.5};
  const input = [{...template,isVerified:false},{...template,isActive:false},{...template,latitude:"38"},{...template,longitude:181},{...template,latitude:NaN},{...template,latitude:Infinity}];
  assert.deepEqual(map.publicLocations(input),[]);
});
test("invalid API response fails closed", () => {
  assert.throws(()=>map.publicLocations({}),/geçersiz/);
});
test("public map pins include only valid visible lost and found reports", () => {
  const base = {id:"a",title:"Kulaklık",locationText:"Fakülte",latitude:38.029,longitude:32.509};
  const result = map.publicReportPins([
    {...base,reportType:"Lost",status:"Active"},
    {...base,reportType:"Found",id:"b"},
    {...base,reportType:"Lost",isHidden:true},
    {...base,reportType:"Found",status:"Resolved"},
    {...base,reportType:"Lost",longitude:null},
    {...base,reportType:"Bad"}
  ]);
  assert.equal(result.length, 2);
  assert.equal(result[0].reportType,"Lost");
  assert.equal(result[1].reportType,"Found");
});
test("map pins strip unexpected private fields", () => {
  const result = map.publicReportPins([{
    id:"a", reportType:"Found", title:"Anahtar", locationText:"Spor salonu",
    latitude:38,longitude:32,ownerId:"private-id",email:"private@example.com"
  }]);
  assert.equal(result.length,1);
  assert.equal(Object.hasOwn(result[0],"ownerId"),false);
  assert.equal(Object.hasOwn(result[0],"email"),false);
});
test("map pins response fails closed", () => {
  assert.throws(() => map.publicReportPins({}),/geçersiz/);
});
test("picker rounds coordinates and rejects invalid values", () => {
  assert.deepEqual(map.normalizeSelection(38.028719,32.509317),
    {latitude:38.029,longitude:32.509});
  assert.throws(()=>map.normalizeSelection(NaN,32),/geçersiz/);
  assert.throws(()=>map.normalizeSelection(38,200),/geçersiz/);
});
