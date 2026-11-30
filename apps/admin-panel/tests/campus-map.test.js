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

test("type and category filters keep only eligible pins and preserve approved pickup points",()=>{
  const base={title:"Test",latitude:38,longitude:32.5};
  const locations=[{...base,id:"p",name:"Danışma",buildingName:"Fakülte"},{...base,name:"Gizli",buildingName:"Fakülte",isVerified:false}];
  const reports=[{...base,id:"l",reportType:"Lost",category:"Kırtasiye"},{...base,id:"f",reportType:"Found",category:"Elektronik"},{...base,id:"x",reportType:"Lost",category:"Kırtasiye",status:"Cancelled"}];
  const all=map.filterPoints(locations,reports,"all","Kırtasiye");
  assert.deepEqual(all.pins.map(x=>x.id),["l"]);
  assert.deepEqual(all.locations.map(x=>x.id),["p"]);
  assert.deepEqual(map.filterPoints(locations,reports,"Found").pins.map(x=>x.id),["f"]);
  assert.equal(map.filterPoints(locations,reports,"Found").locations.length,0);
  assert.equal(map.filterPoints(locations,reports,"pickup").pins.length,0);
  assert.equal(map.filterPoints(locations,reports,"invalid").pins.length,0);
});
test("category is a bounded public string; private fields stay excluded",()=>{
  const base={title:"Test",reportType:"Lost",latitude:38,longitude:32.5,ownerId:"secret"};
  const result=map.publicReportPins([{...base,category:"a".repeat(200)},{...base,category:{private:"secret"}}]);
  assert.equal(result[0].category.length,120);
  assert.equal(result[1].category,"");
  assert.equal(Object.hasOwn(result[0],"ownerId"),false);
});
test("map chat navigation preselects an approved point but requires explicit submission",()=>{
  const fs=require("node:fs"), path=require("node:path");
  const read=name=>fs.readFileSync(path.join(__dirname,"../user-portal",name),"utf8");
  const app=read("app.js"),chat=read("pickup-chat.js");
  assert.match(app,/pickupLocationId:id/); assert.match(app,/scopedGoto\("map",\{focus:true\}\)/); assert.match(chat,/typeof onCancel === "function" \? onCancel\(\) : showList\("mine"\)/);
  assert.match(app,/KayipPickupChat\.open\(content,ui,pickupLocationId\)/);
  assert.match(chat,/pointNames\.has\(initialPickupId\)\) await startForm\(initialPickupId, ui\.returnToMap\)/);
  assert.match(chat,/pointNames\.has\(preselectedId\)\) select\.value = preselectedId/);
  assert.match(chat,/form\.addEventListener\("submit"/);
});

test("picker keeps exact marker local and sends only rounded coordinates",()=>{
  const vm=require("node:vm"), fs=require("node:fs"), path=require("node:path");
  const source=fs.readFileSync(path.join(__dirname,"../user-portal/campus-map.js"),"utf8");
  const layers=[], events={};
  const fakeMap={setView(){},on(name,fn){events[name]=fn;},remove(){},invalidateSize(){}};
  function layer(kind,point,options) {
    const item={kind,point:Array.from(point),options,addTo(){layers.push(this);return this;},
      setLatLng(p){this.point=Array.from(p);},bringToFront(){}};
    return item;
  }
  const window={L:{map:()=>fakeMap,tileLayer:()=>({addTo(){}}),
    circle:(p,o)=>layer("area",p,o),circleMarker:(p,o)=>layer("marker",p,o)}};
  vm.runInNewContext(source,{window,setTimeout,clearTimeout});
  const picker=window.KayipCampusMap, selections=[];
  picker.pick({isConnected:true},p=>selections.push(JSON.parse(JSON.stringify(p))),
    {latitude:38.029,longitude:32.509});
  try {
    assert.equal(layers.length,1);
    assert.equal(layers[0].kind,"area");
    assert.deepEqual(layers[0].point,[38.029,32.509]);
    assert.equal(layers[0].options.radius,80);
    events.click({latlng:{lat:38.028719,lng:32.509317}});
    assert.deepEqual(layers[1].point,[38.028719,32.509317]);
    assert.deepEqual(selections[0],{latitude:38.029,longitude:32.509});
    events.click({latlng:{lat:38.02812,lng:32.51041}});
    assert.equal(layers.length,2);
    assert.deepEqual(layers[1].point,[38.02812,32.51041]);
    assert.deepEqual(layers[0].point,[38.028,32.51]);
    assert.deepEqual(selections[1],{latitude:38.028,longitude:32.51});
  } finally { picker.dispose(); }
});

test("screen-space grouping includes identical, nearby and transitive overlapping records", () => {
  const items = [
    {id:"lost", kind:"Lost", x:0, y:0},
    {id:"found", kind:"Found", x:0, y:0},
    {id:"pickup", kind:"pickup", x:32, y:0},
    {id:"near", kind:"Lost", x:65, y:0},
    {id:"apart", kind:"Found", x:125, y:0}
  ];
  const ids = groups => groups.map(group => group.map(item => item.id));
  assert.deepEqual(ids(map.groupMarkers(items, point => point)),
    [["lost","found","pickup","near"],["apart"]]);
  assert.deepEqual(ids(map.groupMarkers(items, point => ({x:2*point.x,y:point.y}))),
    [["lost","found"],["pickup"],["near"],["apart"]]);
  assert.deepEqual(map.groupMarkers([], point => point), []);
});

test("campus directory keeps unverified buildings and historical aliases without pins", () => {
  const directory = require("../user-portal/campus-directory.js");
  assert.deepEqual(directory.find("ALÂEDDİN KEYKUBAT YERLEŞKESİ").point,
    {latitude:38.024,longitude:32.505});
  assert.equal(directory.find("Selcuk Universitesi Teknoloji Fakultesi").point, null);
  assert.equal(directory.find("Teknik Eğitim Fakültesi").historical, true);
  assert.equal(directory.find("Selçuk Üniversitesi Teknik Eğitim Fakültesi").point, null);
  assert.equal(directory.find("Konya Teknik Üniversitesi Teknoloji Fakültesi"), null);
  assert.equal(directory.find("Teknoloji Fakültesi arka kapı"), null);
});
