"use strict";
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const portal=(name)=>fs.readFileSync(path.join(__dirname,'../user-portal',name),'utf8');

test('portal loads share editor before main application under restrictive CSP',()=>{
  const html=portal('index.html');
  assert.ok(html.includes('src="./share-editor.js"'));
  assert.ok(html.indexOf('src="./share-editor.js"') < html.indexOf('src="./app.js?v=5.33.10"'));
  assert.ok(html.includes('script-src &#39;self&#39;') || html.includes("script-src 'self'"));
});
test('private image fetch requires bearer token and omits credentials',()=>{
  const js=portal('app.js');
  assert.ok(js.includes('loadPrivateImage(path)'));
  assert.ok(js.includes('Authorization:"Bearer " + state.token'));
  assert.ok(js.includes('credentials:"omit",cache:"no-store"'));
  assert.ok(!js.includes('localStorage.setItem'));
});
test('client exposes both owner editor and public copy viewer without using raw-image URLs as public links',()=>{
  const js=portal('app.js');
  assert.ok(js.includes('Fotoğraf paylaşımı / maskeleme'));
  assert.ok(js.includes('Paylaşılan fotoğrafı gör'));
  const editor=portal('share-editor.js');
  assert.ok(editor.includes('/photo/shared'));
  assert.ok(editor.includes('getContext("2d")'));
});
test('masking controls include keyboard alternative and render via canvas',()=>{
  const editor=portal('share-editor.js');
  assert.ok(editor.includes('input.type="number"'));
  assert.ok(editor.includes('aria-label'));
  assert.ok(editor.includes('ctx.fillRect'));
  assert.ok(!editor.includes('innerHTML'));
});
