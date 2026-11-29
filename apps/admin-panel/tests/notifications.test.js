"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const helper = require("../user-portal/notifications.js");
const root = path.join(__dirname, "..", "user-portal");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const file = fs.readFileSync(path.join(root, "notifications.js"), "utf8");
const guid = "11111111-1111-4111-8111-111111111111";
test("notifications reject arbitrary or malformed payload fields", () => {
  assert.deepEqual(helper.notificationsOf({message:"no"}), []);
  assert.deepEqual(helper.notificationsOf([{
    id: guid, resourceId: guid, kind:"Unknown",isRead:false,createdAtUtc:"2026-11-19T00:00:00Z"
  }]), []);
  assert.deepEqual(helper.notificationsOf([{
    id: guid, resourceId: "bad", kind:"ClaimReceived",isRead:false,createdAtUtc:"2026-11-19T00:00:00Z"
  }]), []);
});
test("notifications expose only safe display fields", () => {
  const items = helper.notificationsOf([{
    id:guid,resourceId:guid,kind:"ClaimMessageReceived",isRead:false,
    createdAtUtc:"2026-11-19T00:00:00Z",
    eventKey:"secret",body:"private text",email:"private@example.com",recipientId:guid
  }]);
  assert.equal(items.length,1);
  assert.deepEqual(Object.keys(items[0]).sort(), ["createdAtUtc","id","isRead","kind","resourceId"]);
});
test("unread count is validated and never negative or fractional", () => {
  assert.equal(helper.unreadCountOf({unreadCount:7}),7);
  assert.equal(helper.unreadCountOf({unreadCount:-1}),0);
  assert.equal(helper.unreadCountOf({unreadCount:1.5}),0);
  assert.equal(helper.unreadCountOf({unreadCount:"12"}),0);
});
test("bell never embeds arbitrary markup and caps visible count at 99+", () => {
  const count={hidden:true,textContent:""};
  const attrs={};
  const bell={setAttribute:(k,v)=>{attrs[k]=v;}};
  helper.setBell(bell,count,140);
  assert.equal(count.textContent,"99+");
  assert.equal(count.hidden,false);
  assert.match(attrs["aria-label"],/140/);
  helper.setBell(bell,count,0);
  assert.equal(count.hidden,true);
  assert.equal(attrs["aria-label"],"Bildirimler");
});
test("portal loads notifications module before app and keeps CSP", () => {
  assert.ok(html.includes('src="./notifications.js?v=5.33.24"'));
  assert.ok(html.indexOf('src="./notifications.js?v=5.33.24"') < html.indexOf('src="./app.js?v=5.33.10"'));
  assert.ok(html.includes('href="./notifications.css"'));
  assert.match(html,/script-src 'self'/);
  assert.match(html,/id="notification-bell"/);
  assert.match(html,/id="notification-count"/);
  assert.match(html,/data-page="notifications"/);
});
test("portal notification API is private and tokens remain in memory", () => {
  assert.ok(file.includes('request(BASE + "/")'));
  assert.ok(file.includes('"/read"') || file.includes("/read"));
  assert.ok(file.includes('method:"POST"'));
  assert.ok(file.includes('host.isConnected'));
  assert.ok(file.includes('node("h3", "", KINDS[item.kind])'));
  assert.doesNotMatch(file,/innerHTML|insertAdjacentHTML|localStorage|sessionStorage|document\.cookie/);
  assert.doesNotMatch(app,/\blocalStorage\s*\.|\bsessionStorage\s*\.|\bdocument\.cookie\s*=/);
  assert.match(app,/KayipNotifications\.open/);
  assert.match(app,/refreshNotificationBadge/);
  assert.match(app,/\$\("notification-bell"\)\.hidden=true/);
});
