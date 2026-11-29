"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.join(__dirname, "..", "user-portal");
const portal = fs.readFileSync(path.join(root, "app.js"), "utf8");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");

test("messages are only presented in the authenticated claim section", () => {
  assert.ok(portal.includes('function claimConversation(item, isReceived)'));
  assert.ok(portal.includes('request(`/api/v1/claims/${encodeURIComponent(item.id)}/messages/`, {signal}, scope)'));
  assert.ok(portal.includes('actions.append(button("Güvenli mesajlar"'));
  assert.ok(portal.includes('if (state.page !== "claims") return;'));
});

test("messages are rendered as text, not HTML, and no personal identifier is displayed", () => {
  const a = portal.indexOf("  async function claimConversation(item, isReceived)");
  const b = portal.indexOf("  function openHandover(item, receive)", a);
  assert.ok(a >= 0 && b > a, "Claim chat must precede secure handover handler");
  const source = portal.slice(a, b);
  assert.ok(source.includes('node("p", removed ? "message-deleted-text" : "", removed ? "Bu mesaj silindi." : m.body)'));
  assert.ok(!source.includes("innerHTML"));
  assert.ok(!source.includes("insertAdjacentHTML"));
  assert.ok(source.includes('m.senderRole === ownRole'));
  assert.ok(source.includes('own ? "Ben" : "Karşı taraf"'));
  assert.ok(!source.includes("m.senderId"));
  assert.ok(!source.includes("m.email"));
});

test("message submission requires explicit privacy checkbox and 500-character limit", () => {
  const a = portal.indexOf("  async function claimConversation(item, isReceived)");
  const b = portal.indexOf("  function openHandover(item, receive)", a);
  assert.ok(a >= 0 && b > a, "Claim chat must precede secure handover handler");
  const source = portal.slice(a, b);
  assert.ok(source.includes('maxlength:"500"'));
  assert.ok(source.includes('type:"checkbox",required:"required"'));
  assert.ok(source.includes('if (!confirmInput.checked) return;'));
  assert.ok(source.includes('method:"POST",body:{body,privacyReviewed:true,messageId}'));
  assert.ok(source.includes('send.disabled = true'));
});

test("read-only claims do not render a send form", () => {
  const a = portal.indexOf("  async function claimConversation(item, isReceived)");
  const b = portal.indexOf("  function openHandover(item, receive)", a);
  assert.ok(a >= 0 && b > a, "Claim chat must precede secure handover handler");
  const source = portal.slice(a, b);
  assert.ok(source.includes("if (data.canSend)"));
  assert.ok(source.includes("mesaj gönderme kapalıdır"));
  assert.ok(source.includes('claimPanel("Güvenli başvuru mesajları")'));
});

test("browser retains prior no-persistence and strong CSP constraints", () => {
  assert.doesNotMatch(portal, /\blocalStorage\s*\.|\bsessionStorage\s*\.|\bdocument\.cookie\s*=/);
  assert.match(html,/Content-Security-Policy/);
  assert.match(html,/script-src 'self'/);
  assert.match(html,/connect-src http:\/\/127\.0\.0\.1:5080/);
});

test("claim message retries keep an ephemeral UUID per draft until acknowledged", () => {
  const a = portal.indexOf("  async function claimConversation(item, isReceived)");
  const b = portal.indexOf("  function openHandover(item, receive)", a);
  const source = portal.slice(a, b);
  assert.ok(portal.includes("const pendingClaimMessageIds = new Map()"));
  assert.ok(portal.includes("pendingClaimMessageIds.clear();"));
  assert.ok(source.includes("pending?.body === body ? pending.id : window.crypto?.randomUUID?.()"));
  assert.ok(source.includes("pendingClaimMessageIds.set(item.id, attempt)"));
  assert.ok(source.includes("pendingClaimMessageIds.delete(item.id)"));
  assert.ok(source.includes("if (pending?.inFlight)"));
  assert.ok(!source.includes("localStorage"));
  assert.ok(!source.includes("sessionStorage"));
});
