"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const core = require("../user-portal/campus-core.js");

test("overview uses active status rather than total report count", () => {
  const data = core.overview([{status:"Active"}, {status:"Resolved"}, {status:"Cancelled"}], [{}], [{}, {}], 3);
  assert.deepEqual(data, {active:1, sent:1, received:2, unread:3, activity:[]});
});

test("zero unread and unavailable notifications are distinct", () => {
  assert.equal(core.overview([], [], [], 0).unread, 0);
  for (const unknown of [undefined, null, -1, "4", 2.5]) {
    assert.equal(core.overview([], [], [], unknown).unread, null);
  }
});

test("recent activity uses only valid API timestamps and preserves order by time", () => {
  const initial = [{title:"İlan", createdAt:"2026-11-01T12:00:00Z"}, {title:"Tarih yok"}];
  const inbox = [{createdAtUtc:"2026-11-02T11:00:00Z"}];
  const outbox = [{createdAtUtc:"2026-11-01T10:00:00Z"}];
  const {activity} = core.overview(initial, outbox, inbox, 1);
  assert.deepEqual(activity.map(item => [item.label, item.page]), [
    ["Sahiplik talebi aldın", "claims"], ["İlan", "mine"], ["Sahiplik talebi gönderdin", "claims"]
  ]);
});

test("activity omits hidden reports and caps the list to four real entries", () => {
  const reports = Array.from({length: 7}, (_, i) => ({
    title:String(i), createdAt:`2026-11-0${i + 1}T10:00:00Z`, isHidden:i === 6
  }));
  assert.deepEqual(core.overview(reports, [], [], 0).activity.map(item => item.label), ["5","4","3","2"]);
});

test("search and map partition only the categories used by the API without reordering hits", () => {
  const lost = {reportType:"Lost", title:"Kayıp"};
  const first = {reportType:"Found", title:"İlk bulunan"};
  const next = {reportType:"Found", title:"Sonraki bulunan"};
  const results = core.partitionReports([first, lost, {reportType:"Unknown"}, next]);
  assert.deepEqual(results.map(group => [group.type, group.items]), [
    ["Lost",[lost]], ["Found",[first,next]]
  ]);
});

test("empty API results create no placeholder records", () => {
  assert.deepEqual(core.partitionReports([]).map(group => group.items), [[], []]);
  assert.deepEqual(core.overview([], [], [], 0).activity, []);
});

test("review returns to the first invalid wizard step", () => {
  const steps = [{elements:[true,true]}, {elements:[false]}, {elements:[false,true]}];
  assert.equal(core.firstInvalidStep(steps, Boolean), 1);
  assert.equal(core.firstInvalidStep([{elements:[true]}, {elements:[]}], Boolean), -1);
});
