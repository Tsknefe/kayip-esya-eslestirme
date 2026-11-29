"use strict";
const test = require("node:test"), assert = require("node:assert/strict");
const identity = require("../user-portal/report-identity.js");
test("Samsung title with JBL field requires user correction", () => {
  const r = identity.inspect("Siyah Samsung Kulaklık", "JBL");
  assert.equal(r.status,"possible_conflict");
  assert.equal(r.requiresCorrection,true);
});
test("JBL photo cannot be claimed verified from textual match", () => {
  const r = identity.inspect("Siyah JBL Kulaklık", "JBL");
  assert.equal(r.status,"match");
  assert.equal(r.requiresCorrection,false);
  assert.ok(r.message.includes("fotoğraftaki markayı doğrulamaz"));
});
test("Missing or ambiguous brands always need manual correction", () => {
  assert.equal(identity.inspect("JBL kulaklık", null).requiresCorrection,true);
  assert.equal(identity.inspect("Samsung JBL kulaklık", "JBL").requiresCorrection,true);
});
test("Unknown brand is not a confirmed AI prediction", () => {
  const r=identity.inspect("Siyah kablosuz kulaklık", "JBL");
  assert.equal(r.status, "not_verifiable");
  assert.equal(r.requiresCorrection,false);
});
test("substring and Turkish case folding do not invent logo matches", () => {
  assert.equal(identity.inspect("Sonya kulaklık","JBL").status, "not_verifiable");
  assert.equal(identity.inspect("SİYAH SAMSUNG KULAKLIK","Samsung").status, "match");
});
test("module avoids DOM injection or credential storage",()=>{
  const fs = require("node:fs"), path = require("node:path");
  const source=fs.readFileSync(path.join(__dirname,"../user-portal/report-identity.js"),"utf8");
  assert.ok(source.includes('textContent'));
  assert.ok(!source.includes('innerHTML'));
  assert.ok(!source.includes('localStorage'));
  assert.ok(source.includes('expectedTitle: report.title'));
  assert.ok(source.includes('expectedBrand: report.brand || null'));
});
test("new report edit UI loaded before portal and remains owner-only",()=>{
  const fs = require("node:fs"), path=require("node:path");
  const html=fs.readFileSync(path.join(__dirname,"../user-portal/index.html"),"utf8");
  const app=fs.readFileSync(path.join(__dirname,"../user-portal/app.js"),"utf8");
  assert.ok(html.indexOf('src="./report-identity.js"') < html.indexOf('src="./app.js?v=5.33.10"'));
  assert.ok(html.includes('script-src \'self\''));
  assert.ok(app.includes('window.KayipReportIdentity.open'));
  assert.ok(app.includes('if(report.status==="Active"&&!report.isHidden)'));
});
