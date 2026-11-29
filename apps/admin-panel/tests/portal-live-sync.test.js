"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const { startPolling } = require("../user-portal/pickup-chat");
const { messageSnapshot } = require("../user-portal/campus-trust");

function clock() {
  let job;
  return {
    setTimer(fn, delay) { job = {fn, delay}; return fn; },
    clearTimer(id) { if (job?.fn === id) job = null; },
    get waiting() { return job?.delay; },
    run() { const fn = job.fn; job = null; return fn(); }
  };
}

test("a hidden tab aborts active reads and restarts only after the old read settles", async () => {
  const timer = clock();
  const events = new EventTarget();
  const view = new AbortController();
  let shown = true, finish;
  const reads = [];
  const poll = startPolling(signal => {
    reads.push(signal);
    return new Promise(resolve => { finish = resolve; });
  }, {...timer, alive:() => true, visible:() => shown, visibilityTarget:events, signal:view.signal});
  assert.equal(timer.waiting, 3000);
  const first = timer.run();
  poll.refresh();
  poll.refresh();
  assert.equal(reads.length, 1);
  shown = false;
  events.dispatchEvent(new Event("visibilitychange"));
  assert.equal(reads[0].aborted, true);
  shown = true;
  events.dispatchEvent(new Event("visibilitychange"));
  assert.equal(timer.waiting, undefined);
  finish();
  await first;
  assert.equal(timer.waiting, 0);
  const second = timer.run();
  assert.equal(reads.length, 2);
  view.abort();
  assert.equal(reads[1].aborted, true);
  finish();
  await second;
  assert.equal(timer.waiting, undefined);
});

test("scheduler backs off after failure and supports an explicit refresh", async () => {
  const timer = clock();
  let count = 0;
  const poll = startPolling(async () => { count++; if (count === 1) throw new Error("offline"); },
    {...timer, alive:() => true, visible:() => true, immediate:true});
  assert.equal(timer.waiting, 0);
  await timer.run();
  assert.equal(timer.waiting, 15000);
  poll.refresh();
  await timer.run();
  assert.equal(count, 2);
  assert.equal(timer.waiting, 3000);
  poll();
});

test("message snapshots deduplicate by identity and keep newer edits and deletions", () => {
  const a = {id:"a", revision:1, body:"edit", createdAtUtc:"2026-11-22T09:00:00Z"};
  const b = {id:"b", revision:2, body:"", deletedAtUtc:"2026-11-22T09:10:00Z",
    createdAtUtc:"2026-11-22T08:00:00Z"};
  assert.deepEqual(messageSnapshot([a, b, {...a,revision:0}, {...b,revision:1,body:"old"}]), [b,a]);
});

test("polling times out a slow read and waits for it to settle before recovery", async () => {
  const timer = clock();
  const view = new AbortController();
  let finish;
  const reads = [];
  const poll = startPolling(signal => {
    reads.push(signal);
    return new Promise(resolve => { finish = resolve; });
  }, {...timer, alive:() => true, visible:() => true, signal:view.signal, immediate:true,
    timeout:100});

  const first = timer.run();
  assert.equal(timer.waiting, 100);
  timer.run();
  assert.equal(reads[0].aborted, true);
  assert.equal(timer.waiting, undefined);
  poll.refresh();
  poll.refresh();
  assert.equal(reads.length, 1);
  finish(15000);
  await first;
  assert.equal(timer.waiting, 0);

  const second = timer.run();
  assert.equal(reads.length, 2);
  assert.equal(reads[1].aborted, false);
  finish();
  await second;
  assert.equal(timer.waiting, 3000);
  view.abort();
  assert.equal(timer.waiting, undefined);
});
