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
const consent=fs.readFileSync(path.join(dir,"privacy-consent.js"),"utf8");
test("privacy overview distinguishes legal information from synthetic draft preference records",()=>{
  assert.ok(start>0 && end>start);
  assert.match(privacy,/Gerçek hukuki açık rıza alınmıyor/);
  assert.match(privacy,/Henüz hukuki onam alınmıyor/);
  assert.match(privacy,/Yalnızca özel olarak etkinleştirilmiş geliştirme ortamında sentetik tercih kayıtları denenebilir/);
  assert.doesNotMatch(privacy,/method:"POST"|checkbox|type:"submit"|localStorage|sessionStorage/);
  assert.match(privacy,/const scope = view\.signal/);
  assert.match(privacy,/KayipPrivacyConsent\.mount\(sectionOne,/);
  assert.match(privacy,/request\(path, options, scope\), scope\)/);
  assert.ok(html.indexOf('src="./privacy-consent.js?v=')>=0);
  assert.ok(html.indexOf('src="./privacy-consent.js?v=')<html.indexOf('src="./app.js?v='));
});
test("synthetic consent panel retains explicit confirmation and does not claim processing authorization",()=>{
  assert.match(consent,/Yalnızca sentetik hesaplarla deneyin/);
  assert.match(consent,/Bu kayıtlar gerçek açık rıza veya özellik kullanım yetkisi sağlamaz/);
  assert.match(consent,/Geri çekme henüz ilgili veri işleme işlemlerini durdurmaz/);
  assert.match(consent,/Temel hizmetler bu tercihlere bağlı değildir/);
  assert.match(consent,/documents\?\.isDraft !== true/);
  assert.match(consent,/documents\.canRecord !== states\.canRecord/);
  assert.match(consent,/if \(canRecord\)/);
  assert.match(consent,/confirm\.checked = false/);
  assert.match(consent,/grant\.disabled = true/);
  assert.match(consent,/if \(!confirm\.checked \|\| busy\) return/);
  assert.match(consent,/if \(!live\(\) \|\| busy\) return/);
  assert.match(consent,/method:"POST",body:data/);
  assert.match(consent,/await load\(true,resultText\)/);
  assert.match(consent,/!signal\.aborted && panel\.isConnected/);
  assert.doesNotMatch(consent,/localStorage|sessionStorage|innerHTML|insertAdjacentHTML/);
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
