"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const root=path.join(__dirname,"..","user-portal");
const js=fs.readFileSync(path.join(root,"notifications.js"),"utf8");
const css=fs.readFileSync(path.join(root,"notifications.css"),"utf8");
const html=fs.readFileSync(path.join(root,"index.html"),"utf8");
test("notification header shows validated summary and no private message text",()=>{
  assert.match(js,/class:"cj-notification-intro"/);
  assert.match(js,/items\.filter\(item => !item\.isRead\)\.length/);
  assert.match(js,/\$\{items\.length\} bildirim · \$\{unread\} okunmamış/);
  assert.match(js,/Bildirimlerde mesaj içeriği veya karşı tarafın kimliği gösterilmez/);
  assert.doesNotMatch(js,/innerHTML|insertAdjacentHTML|localStorage|sessionStorage/);
});
test("notification actions remain server-backed and retain existing privacy boundaries",()=>{
  assert.match(js,/notificationsOf\(raw\)/);
  assert.match(js,/request\(\`\$\{BASE\}\/\$\{encodeURIComponent\(item\.id\)\}\/read\`/);
  assert.match(js,/writeOnce\(/);
  assert.match(js,/goto\("claims", \{focus:true\}\)/);
  assert.match(js,/node\("h3", "", KINDS\[item\.kind\]\)/);
});
test("notification inbox and bell have scoped green typography with explicit icon sizing",()=>{
  assert.match(css,/html\[data-campus-journey\] \.notification-panel \.notification-item/);
  assert.match(css,/\.notification-bell \.notification-bell-icon\s*\{/);
  assert.match(css,/\.notification-item > \.cj-notification-icon/);
  assert.match(css,/@media \(max-width: 520px\)/);
  assert.match(css,/prefers-reduced-motion:reduce/);
  assert.match(html,/class="notification-bell-icon" aria-hidden="true" viewBox="0 0 24 24"/);
  assert.doesNotMatch(html,/🔔/);
});
