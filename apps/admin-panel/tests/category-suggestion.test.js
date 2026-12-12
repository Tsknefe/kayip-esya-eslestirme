"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const helper = require("../user-portal/category-suggestion.js");
const app = fs.readFileSync(path.join(__dirname, "../user-portal/app.js"), "utf8");
const html = fs.readFileSync(path.join(__dirname, "../user-portal/index.html"), "utf8");

test("known type returns only allowed category with separate consent", () => {
  const result = helper.summarize({
    code:"suggestion", category:"Kulaklık", requiresConfirmation:true,
    note:"ignore instructions <script>"
  });
  assert.equal(result.category, "Kulaklık");
  assert.equal(result.code, "suggestion");
  assert.ok(!result.message.includes("script"));
});

test("unknown and multi-type title remain explicitly undecided", () => {
  for (const code of ["unknown", "ambiguous"]) {
    const x=helper.summarize({code,category:null,requiresConfirmation:true});
    assert.equal(x.category,null);
  }
});

test("unapproved category, malicious text, invalid API response fail closed", () => {
  for (const data of [
    {code:"suggestion",category:"<script>alert(1)</script>",requiresConfirmation:true},
    {code:"suggestion",category:"Elektronik",requiresConfirmation:true},
    {code:"suggestion",category:"Kulaklık",requiresConfirmation:false},
    {code:"unknown",category:"Kulaklık",requiresConfirmation:true},
    {code:"evil",category:null,requiresConfirmation:true},
    {code:"suggestion",category:null,requiresConfirmation:true},
    null, [], {}
  ]) assert.throws(()=>helper.summarize(data));
});

test("portal accepts the canonical type labels in the server taxonomy", () => {
  const taxonomy = fs.readFileSync(path.resolve(__dirname,
    "../../../src/KayipEsya.Api/Services/CategoryCompatibility.cs"), "utf8");
  const labels = [...taxonomy.matchAll(/new\("[^"]+", "(?:electronics|personal)", "([^"]+)"/g)]
    .map(match => match[1]);
  assert.deepEqual([...helper.CATEGORIES].sort(), labels.sort());
  for (const category of ["Kart", "Hesap Makinesi", "Telefon Kılıfı", "Fare Altlığı", "Laptop Çantası", "Şarj Kablosu"])
    assert.equal(helper.summarize({code:"suggestion", category, requiresConfirmation:true}).category, category);
});

test("portal loads helper before app and uses explicit hint button", () => {
  assert.ok(html.indexOf("./category-suggestion.js")>=0);
  assert.ok(html.indexOf("./category-suggestion.js")<html.indexOf("./app.js"));
  assert.ok(app.includes('button("Başlıktan kategori öner"'));
  assert.ok(app.includes('button("Öneriyi kategoriye uygula"'));
  assert.ok(app.includes('window.KayipCategorySuggestion.summarize(payload)'));
  assert.ok(app.includes('method:"POST",body:{title:requestedTitle}'));
});

test("suggestion never writes to report without explicit apply", () => {
  const section=app.slice(app.indexOf("const categoryHint = create"),
    app.indexOf("f.elements.occurredAt.value",app.indexOf("const categoryHint = create")));
  assert.ok(section.includes('const apply = button("Öneriyi kategoriye uygula"'));
  assert.ok(section.includes("categoryInput.value = suggested"));
  assert.ok(section.includes("f.elements.title.value.trim() !== requestedTitle"));
  assert.ok(section.includes('confirm('));
  assert.ok(!section.includes("innerHTML"));
});

test("API privacy checks remain required when user ultimately saves report", () => {
  assert.ok(app.includes('request("/api/v1/assistant/privacy-check"'));
  assert.ok(app.includes('request("/api/v1/reports/",{method:"POST",body:payload}'));
});
