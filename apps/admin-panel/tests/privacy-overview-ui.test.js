"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const dir=path.join(__dirname,"..","user-portal");
const app=fs.readFileSync(path.join(dir,"app.js"),"utf8");
const css=fs.readFileSync(path.join(dir,"campus-trust.css"),"utf8");
const html=fs.readFileSync(path.join(dir,"index.html"),"utf8");
const start=app.indexOf("  async function privacy(el)");
const end=app.indexOf('  $("tab-login").addEventListener',start);
const privacy=app.slice(start,end);
test("privacy overview clearly labels itself as a draft and never claims saved consent",()=>{
  assert.ok(start>0 && end>start);
  assert.match(privacy,/Henüz kayıtlı onam alınmıyor/);
  assert.match(privacy,/Onam tercihlerini kaydeden backend henüz eklenmedi/);
  assert.match(privacy,/Bu ekranda rıza alınmaz/);
  assert.doesNotMatch(privacy,/method:"POST"|checkbox|type:"submit"|localStorage|sessionStorage/);
});
test("privacy screen preserves all original information categories",()=>{
  for(const name of ["Hesap verileri","İlan verileri","Fotoğraflar","Başvuru mesajları",
    "Yaklaşık konum ve harita","Sesli giriş","İsteğe bağlı AI"])
    assert.ok(privacy.includes('claimInfoRow("'+name+'"'),"Missing "+name);
  assert.match(privacy,/gizlilik-taslagi\.html/);
  assert.match(privacy,/noopener noreferrer/);
  assert.match(privacy,/OpenStreetMap altlığı yalnızca onaydan sonra açılır/);
});
test("privacy presentation uses scoped two column cards and mobile layout",()=>{
  assert.match(css,/html\[data-campus-journey\] \.cj-privacy \.details-grid/);
  assert.match(css,/grid-template-columns: repeat\(2, minmax\(0,1fr\)\)/);
  assert.match(css,/@media \(max-width: 750px\)/);
  assert.match(css,/\.cj-privacy-warning/);
  assert.match(html,/href="\.\/campus-trust\.css"/);
});
