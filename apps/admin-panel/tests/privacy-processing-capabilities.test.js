"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const source = fs.readFileSync(path.join(__dirname, "../user-portal/app.js"), "utf8");
const start = source.indexOf("  async function readProcessingCapabilities(");
const end = source.indexOf("  function reportRow(", start);
assert.ok(start >= 0 && end > start);

function reader(request) {
  return vm.runInNewContext("(" + source.slice(start, end).trim() + ")", {
    request, AbortSignal
  });
}
const scope = () => new AbortController().signal;

test("explicit server capabilities allow optional operations", async () => {
  const read = reader(async (url, options) => {
    assert.equal(url, "/api/v1/photos/capabilities");
    assert.ok(options.signal);
    return {reason:"available", analysisAvailable:true, locationPublicationAvailable:true};
  });
  const result = await read(scope());
  assert.equal(result.analysisAvailable, true);
  assert.equal(result.locationPublicationAvailable, true);
});
test("disabled AI does not disable independently available coordinates", async () => {
  const result = await reader(async () => ({
    reason:"disabled", analysisAvailable:false, locationPublicationAvailable:true
  }))(scope());
  assert.equal(result.analysisAvailable, false);
  assert.equal(result.locationPublicationAvailable, true);
});
test("restricted and malformed capability responses fail closed", async () => {
  for (const data of [
    {reason:"approval_required", analysisAvailable:true, locationPublicationAvailable:true},
    {reason:"available", analysisAvailable:"true", locationPublicationAvailable:1},
    {analysisAvailable:true, locationPublicationAvailable:true}, null
  ]) {
    const result = await reader(async () => data)(scope());
    assert.equal(result.analysisAvailable, false);
    assert.equal(result.locationPublicationAvailable, false);
  }
});
test("request failure fails closed but navigation abort propagates", async () => {
  const result = await reader(async () => { throw new Error("offline"); })(scope());
  assert.equal(result.analysisAvailable, false);
  assert.equal(result.locationPublicationAvailable, false);
  const error = new Error("navigation aborted");
  error.name = "AbortError";
  await assert.rejects(reader(async () => { throw error; })(scope()), {name:"AbortError"});
});
