"use strict";
/* Phase 5.7: Local development preview ONLY.
 * sessionStorage is script-readable. Never use this in a live/KVKK deployment:
 * switch to a server-managed session with Secure/HttpOnly/SameSite cookies.
 * Stores only the access token and a timestamp, never credentials or user data.
 */
(() => {
  const location = window.location;
  const isLocalPreview = location.protocol === "http:" &&
    location.hostname === "127.0.0.1" && location.port === "5173";
  const MAX_AGE_MS = 45 * 60 * 1000;
  const validScope = (scope) =>
    scope === "portal" ? /^\/user-portal\/(?:index\.html)?$/.test(location.pathname) && !["?mode=staff","?mode=student"].includes(location.search) :
    scope === "student" ? /^\/user-portal\/(?:index\.html)?$/.test(location.pathname) && location.search === "?mode=student" :
    scope === "staff" ? /^\/user-portal\/(?:index\.html)?$/.test(location.pathname) && location.search === "?mode=staff" :
    scope === "admin" ? /^\/(?:index\.html)?$/.test(location.pathname) : false;
  const keyFor = scope => "kayipesya.local-preview.session." + scope + ".v1";
  function clear(scope) {
    if (!isLocalPreview || !validScope(scope)) return;
    try { sessionStorage.removeItem(keyFor(scope)); } catch { /* blocked browser storage */ }
  }
  function save(scope, token) {
    if (!isLocalPreview || !validScope(scope) ||
        typeof token !== "string" || !token || token.length > 16000) return;
    try {
      sessionStorage.setItem(keyFor(scope),
        JSON.stringify({token, savedAt: Date.now()}));
    } catch { /* storage disabled; memory-only login still works */ }
  }
  function read(scope) {
    if (!isLocalPreview || !validScope(scope)) return null;
    try {
      const raw = sessionStorage.getItem(keyFor(scope));
      if (!raw || raw.length > 18000) { clear(scope); return null; }
      const value = JSON.parse(raw);
      const age = Date.now() - value.savedAt;
      if (typeof value.token !== "string" || !value.token ||
          value.token.length > 16000 ||
          !Number.isFinite(age) || age < 0 || age > MAX_AGE_MS) {
        clear(scope);
        return null;
      }
      return value.token;
    } catch {
      clear(scope);
      return null;
    }
  }
  window.KayipPreviewSession = Object.freeze({
    enabled: isLocalPreview, save, read, clear
  });
})();
