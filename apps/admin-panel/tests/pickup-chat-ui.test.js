"use strict";
const test=require("node:test");
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
const root=path.join(__dirname,"..","user-portal");
const pickup=fs.readFileSync(path.join(root,"pickup-chat.js"),"utf8");
const css=fs.readFileSync(path.join(root,"pickup-chat.css"),"utf8");
const notifications=fs.readFileSync(path.join(root,"notifications.js"),"utf8");
test("pickup conversation UI has concise intro, counts, and accessible active tabs",()=>{
 assert.match(pickup,/class:"cj-pickup-intro"/);
 assert.match(pickup,/node\("p", "cj-pickup-notice"/);
 assert.match(pickup,/records\.length \+ " görüşme"/);
 assert.match(pickup,/aria-pressed/);
 assert.match(pickup,/class:"cj-pickup-heading-actions"/);
});
test("pickup security boundaries and server validation remain unchanged",()=>{
 assert.match(pickup,/messagesOf\(rawMessages\)/);
 assert.match(pickup,/request\(\`\$\{BASE\}\/\$\{id\}\/messages\`/);
 assert.match(pickup,/writeOnce\(\`pickup-message:/);
 assert.match(pickup,/validText\(body\)/);
 assert.match(pickup,/request\(\`\$\{BASE\}\/\$\{id\}\/close\`,\{method:"PATCH"\}/);
 assert.doesNotMatch(pickup,/\.innerHTML\s*=|localStorage\s*\.|sessionStorage\s*\./);
});
test("pickup CSS stays scoped and keeps mobile composition and reduced motion",()=>{
 assert.match(css,/html\[data-campus-journey\] \.pickup-chat \.pickup-chat-thread/);
 assert.match(css,/html\[data-campus-journey\] \.pickup-chat \.pickup-chat-message\.mine/);
 assert.match(css,/@media \(max-width: 520px\)/);
 assert.match(css,/prefers-reduced-motion:reduce/);
 assert.doesNotMatch(css,/(?:^|\n)\s*svg\s*\{/);
});
test("notifications have one visible heading and one empty-state message",()=>{
 assert.match(notifications,/create\("section", \{class:"notification-panel"/);
 assert.doesNotMatch(notifications,/section\("Bildirimlerim"\)/);
 assert.match(notifications,/summary\.hidden = items\.length === 0/);
 assert.match(notifications,/Yeni talepler ve teslim güncellemeleri burada görünecek/);
});
