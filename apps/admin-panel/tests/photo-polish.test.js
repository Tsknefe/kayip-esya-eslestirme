"use strict";
const test=require("node:test"),assert=require("node:assert/strict");
const fs=require("node:fs"),path=require("node:path");
const read=p=>fs.readFileSync(path.join(__dirname,"../user-portal",p),"utf8");
const {maskSummary}=require("../user-portal/share-editor.js");
test("mask captions distinguish draft, prepared, published and revoked states",()=>{
  assert.match(maskSummary(1,"draft"),/Yeni önizleme/);
  assert.match(maskSummary(1,"ready"),/önizlemesi hazır/);
  assert.match(maskSummary(1,"published"),/yayımlandı/);
  assert.match(maskSummary(0,"revoked"),/Paylaşım kapalı/);
  assert.doesNotMatch(maskSummary(1,"published"),/paylaşım yapılamaz/);
});
test("owner sharing captions follow successful requests and reset review for a fresh preview",()=>{
  const c=read("share-editor.js");
  assert.match(c,/ready=false;review.checked=false;\s*staged\?\.close/);
  assert.match(c,/ready=true;display\(staged\);\s*maskList.textContent=maskSummary\(masks.length, "ready"\)/);
  assert.match(c,/await request\(path\+"\/share\/publish",\{method:"POST",body:\{confirmManualReview:true\}\}\);\s*maskList.textContent=maskSummary\(masks.length, "published"\)/);
  assert.match(c,/await request\(path\+"\/share\/revoke",\{method:"POST"\}\);\s*ready=false;review.checked=false;\s*maskList.textContent=maskSummary\(masks.length, "revoked"\)/);
  assert.match(c,/if \(busy\) return;\s*busy=true;revoke.disabled=true/);
  assert.ok(c.includes('approved !== true || signal?.aborted || !panel.isConnected || busy || !ready || !review.checked'));
});
test("only a matching existing-photo conflict can be cleared by successful owner photo work",()=>{
  const a=read("app.js"),s=read("share-editor.js");
  assert.match(a,/response.status === 409 && method === "POST"/);
  assert.ok(a.includes('data.message === "Bu bildirim icin bir fotograf zaten var. Once silmelisin."'));
  assert.match(a,/if \(error.code === "PHOTO_ALREADY_EXISTS"\) \{\s*feedback.show\(error.message, "conflict"\)/);
  assert.match(a,/onSuccess:\(\) => \{ if \(!scope.aborted\) feedback.clearConflict\(\)/);
  assert.match(a,/clearConflict\(\) \{\s*if \(container.dataset.state !== "conflict"\) return/);
  assert.equal((s.match(/if \(panel.isConnected && !signal\?\.aborted\) onSuccess\?\.\(\);/g)||[]).length,3);
});
test("photo polish is scoped and loaded after existing styles without changing CSP",()=>{
  const h=read("index.html"),c=read("photo-polish.css"),a=read("app.js");
  assert.ok(h.indexOf("photo-confirm.css")<h.indexOf("photo-polish.css"));
  assert.ok(c.includes("#share-editor .btn.primary"));
  assert.ok(c.includes("var(--cj-green)"));
  assert.ok(c.includes(".vision-review .vision-field"));
  assert.ok(c.includes("forced-colors: active"));
  assert.doesNotMatch(c,/#share-viewer|\.cj-search|\.cj-overview/);
  assert.doesNotMatch(a,/message:"FOTOĞRAF GÜVENLİĞİ:|message:"İSTEĞE BAĞLI YAPAY ZEKÂ:/);
  assert.ok(h.includes("script-src 'self'; style-src 'self'"));
});
