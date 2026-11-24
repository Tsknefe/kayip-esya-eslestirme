"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const dir=path.join(__dirname,"..","user-portal");
const html=fs.readFileSync(path.join(dir,"index.html"),"utf8");
const app=fs.readFileSync(path.join(dir,"app.js"),"utf8");
const css=fs.readFileSync(path.join(dir,"search-polish.css"),"utf8");
const start=app.indexOf("  async function search(el)");
const end=app.indexOf("\n  function claimInfoRow(",start);
const search=app.slice(start,end);
test("search stylesheet loads after previous UI styles and stays scoped",()=>{
  assert.match(html,/href="\.\/search-polish\.css"/);
  assert.ok(html.indexOf("new-report-polish.css")<html.indexOf("search-polish.css"));
  assert.match(css,/\.cj-search \.cj-search-item/);
  assert.match(css,/\.cj-search \.cj-search-group-heading/);
  assert.match(css,/@media \(prefers-reduced-motion:reduce\)/);
  assert.doesNotMatch(css,/\.cj-overview\s*\{/);
});
test("search presentation keeps API query, abort and visible-only privacy",()=>{
  assert.match(search,/class:"cj-search-intro"/);
  assert.match(search,/Yalnızca görünür ilanlar listelenir/);
  assert.match(search,/pending\?\.abort\(\)/);
  assert.match(search,/request\("\/api\/v1\/search\/reports\?q="/);
  assert.match(search,/const group = create\("section", \{class:"cj-search-group"/);
  assert.match(search,/items\.length \+ " ilan"/);
});
test("result details and shared photo retain safe DOM and participant permission behavior",()=>{
  assert.match(search,/const row = create\("details", \{class:"cj-search-item"\}\)/);
  assert.match(search,/window\.KayipPhotoShare\.viewShared/);
  assert.match(search,/loadPhoto:loadPrivateImage/);
  assert.match(search,/node\("strong", "", item\.title\)/);
  assert.doesNotMatch(search,/innerHTML\s*=\s*item\./);
});
test("responsive search and form remain independent",()=>{
  assert.match(css,/@media \(max-width: 900px\)/);
  assert.match(css,/@media \(max-width: 570px\)/);
  assert.doesNotMatch(css,/\.cj-create\s*\{/);
});

test("advanced search sends only nonempty allowlisted filters and guards stale results",()=>{
  for(const name of ["reportType","category","brand","color","location"]){
    assert.ok(search.includes('name="'+name+'"'));
  }
  assert.match(search,/new URLSearchParams\(\)/);
  assert.match(search,/if \(value\) filters\.set\(name, value\)/);
  assert.match(search,/signal\.aborted \|\| !results\.isConnected/);
  assert.match(search,/form\.addEventListener\("reset"/);
  assert.match(search,/İlk 30 ilan gösteriliyor/);
  assert.match(css,/\.cj-search \.cj-search-filters/);
});

test("search results show event dates and an explicit empty state",()=>{
  assert.match(search,/cj-search-date/);
  assert.match(search,/cj-search-empty/);
  assert.match(search,/autocomplete:"off"/);
  assert.match(css,/-webkit-autofill/);
  assert.match(css,/\.cj-search-group:only-child/);
  assert.match(css,/\.cj-search-empty/);
});
