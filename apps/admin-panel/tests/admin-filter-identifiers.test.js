"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const app = fs.readFileSync(path.join(__dirname, "..", "app.js"), "utf8");
test("admin filter identifiers are stable, distinct and preserve protocol keys", () => {
  const state = { view: "reports", filters: {}, offset: 20 };
  const loads = [];
  const make = () => ({
    dataset: {}, options: [], attributes: {},
    setAttribute(key, value) { this.attributes[key] = value; },
    append(option) { this.options.push(option); },
    addEventListener(event, handler) { this[event] = handler; }
  });
  const source = app.slice(app.indexOf("  function filterSelect("), app.indexOf("  function makeTable("));
  const create = vm.runInNewContext(source + "\nfilterSelect", {
    state, make, document: { createElement: () => ({}) },
    loadView: options => loads.push(options)
  });
  const status = create("İlan durumu", "status", [["Active", "Aktif"]]);
  const type = create("İlan türü", "reportType", [["Found", "Bulunan"]]);
  const hidden = create("Görünürlük", "isHidden", [["false", "Görünür"]]);
  assert.equal(new Set([status.id, type.id, hidden.id]).size, 3);
  assert.equal(status.id, "admin-filter-reports-status");
  assert.equal(status.name, "status");
  assert.equal(status.attributes["aria-label"], "İlan durumu");
  assert.equal(status.options[0].value, "Active");
  status.value = "Active";
  status.change();
  assert.equal(state.filters.status, "Active");
  assert.equal(state.offset, 0);
  assert.equal(loads[0].focusSelector, "[data-filter=status]");
  state.offset = 20;
  status.change();
  assert.equal(loads.length, 1);
  assert.equal(state.offset, 20);
  state.view = "claims";
  assert.equal(create("Talep durumu", "status", []).id, "admin-filter-claims-status");
  state.view = "moderation";
  assert.equal(create("Şikâyet durumu", "status", []).id, "admin-filter-moderation-status");
});
