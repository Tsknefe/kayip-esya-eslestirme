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
  assert.match(search,/&limit=12&page=/);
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

test("mobile filters are an accessible native disclosure and retain selected values",()=>{
  assert.match(search,/<details class="cj-search-filter-panel">/);
  assert.match(search,/filterPanel\.open = window\.matchMedia/);
  assert.match(search,/filterNames\.filter\(name => form\.elements\[name\]\.value\.trim\(\)\)/);
  assert.match(search,/form\.addEventListener\("input", updateFilterCount\)/);
  assert.match(search,/const values = formValues\(form\)/);
  assert.doesNotMatch(search,/filterPanel\.[\w]+\s*=\s*[^;]*disabled/);
});
test("result details do not repeat the event date and photo close stays readable",()=>{
  // Date filter labels are independent of the result card's event date.
  const cardStart=search.indexOf('const row = create("details", {class:"cj-search-item"});');
  const cardEnd=search.indexOf("group.append(attach(row, summary, detail));",cardStart);
  assert.ok(cardStart>=0 && cardEnd>cardStart, "Result card block must exist");
  const card=search.slice(cardStart,cardEnd);
  assert.equal((card.match(/Olay tarihi/g)||[]).length,1);
  assert.equal((card.match(/item\.occurredAt/g)||[]).length,1);
  assert.match(card,/node\("span", "cj-search-date", "Olay tarihi · " \+ dt\(item\.occurredAt\)\)/);
  assert.match(search,/class:"cj-search-facts"/);
  assert.match(css,/#share-viewer \.section-heading button\s*\{[^}]*min-width: 76px;[^}]*white-space: nowrap;/s);
  assert.match(css,/\.cj-search-item\[open\]\s*\{\s*grid-column: 1 \/ -1;/);
  assert.match(html,/rel="icon" type="image\/svg\+xml" href="\.\/favicon\.svg"/);
  assert.ok(fs.existsSync(path.join(dir,"favicon.svg")));
});

test("search date inputs and paginated navigation preserve applied query and abort stale requests",()=>{
  for (const name of ["dateFrom","dateTo"]) assert.ok(search.includes('name="'+name+'"'));
  assert.match(search,/values\.dateFrom > values\.dateTo/);
  assert.match(search,/appliedQuery = \{q, suffix\}/);
  assert.match(search,/void loadPage\(1\)/);
  assert.match(search,/response\.page !== page/);
  assert.match(search,/previous\.disabled = page === 1/);
  assert.match(search,/next\.disabled = !response\.hasNext/);
  assert.match(css,/\.cj-search-pagination\[hidden\]/);
});

test("search visual refinements keep native dates and safely render applied filter labels",()=>{
  assert.match(search,/<div class="cj-search-date-range">\s*<label for="cj-search-date-from">/);
  assert.match(search,/showAppliedFilters\(q, filters\);/);
  assert.match(search,/appliedFilters\.append\(node\("li", "", labels\[name\] \+ ": " \+ display\)\)/);
  assert.match(search,/appliedFilters\.hidden = true/);
  assert.match(css,/\.cj-search-applied\[hidden\]\s*\{\s*display: none;/);
  assert.match(search,/categoryIcon\(item\.category\)/);
  assert.match(search,/kinds\.get\(key\) \|\| "box"/);
  assert.match(css,/\.cj-search-group\[data-kind="Lost"\]/);
  assert.match(search,/button\("Yeni arama", \(\) => \{ form\.reset\(\); form\.elements\.q\.focus\(\); \}\)/);
  assert.match(search,/current\.setAttribute\("aria-current", "page"\)/);
  assert.match(css,/@media \(prefers-reduced-motion: no-preference\)/);
});

test("keyboard focus stays visible inside clipped search cards including forced colors",()=>{
  assert.match(css,/\.cj-search \.cj-search-item\s*\{[^}]*overflow: hidden;/);
  assert.match(css,/\.cj-search \.cj-search-item > summary:focus-visible\s*\{[^}]*outline: 3px solid var\(--cj-focus, #277154\);[^}]*outline-offset: -4px;/);
  assert.match(css,/@media \(forced-colors: active\)\s*\{[^{}]*\.cj-search-item > summary:focus-visible\s*\{\s*outline-color: Highlight;/);
  assert.match(search,/const row = create\("details", \{class:"cj-search-item"\}\)/);
});
