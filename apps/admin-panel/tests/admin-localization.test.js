"use strict";
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const root = path.join(__dirname, "..");
const app = fs.readFileSync(path.join(root, "app.js"), "utf8");
const css = fs.readFileSync(path.join(root, "visual-consistency.css"), "utf8");
const html = fs.readFileSync(path.join(root, "index.html"), "utf8");
const block = app.slice(app.indexOf("  const adminLabels ="), app.indexOf("  function ability(name)"));
const label = vm.runInNewContext(block + "\nadminLabel", {
  safeText: s => s == null || s === "" ? "—" : String(s)
});
test("known enum values are localized by context and unknown values remain text", () => {
  for (const [raw, tr] of Object.entries({Found:"Bulunan",Lost:"Kayıp",Active:"Aktif",User:"Kullanıcı",Staff:"Görevli",Moderator:"Moderatör",Administrator:"Yönetici",Report:"İlan",OwnershipClaim:"Sahiplik talebi",IncorrectInformation:"Hatalı bilgi",InappropriateContent:"Uygunsuz içerik",SuspectedFraud:"Dolandırıcılık şüphesi",Other:"Diğer"})) assert.equal(label(raw),tr);
  assert.equal(label("Pending","claim"),"Onay bekliyor");
  assert.equal(label("Pending","moderation"),"İnceleme bekliyor");
  assert.equal(label("constructor"),"constructor");
  assert.equal(label("<img>"),"<img>");
});
test("localization does not change protocol values or infer other accounts' effective permissions", () => {
  assert.match(app,/\["User", adminLabel\("User"\)\]/);
  assert.match(app,/role: values\["role-select"\]/);
  assert.match(app,/r\.id === state\.session\.id && state\.session\.bootstrapAdministrator/);
  assert.match(app,/badge\(r\.role\)/);
  assert.match(app,/r\.status === "Pending" && r\.reporterId !== state\.session\.id/);
});
test("dashboard, tables and empty states have consistent presentation", () => {
  assert.match(app,/Hızlı işlemler/);
  assert.match(app,/Bu sayfada kayıt bulunmuyor/);
  assert.match(app,/Henüz teslim edilmedi/);
  assert.match(css,/\.app-shell \.table-wrap td \{ vertical-align: middle/);
  assert.match(css,/\.app-shell \.panel \.empty/);
  assert.match(html,/app\.js\?v=5\.32\.22/);
});
