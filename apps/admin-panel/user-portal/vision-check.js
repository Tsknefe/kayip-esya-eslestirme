"use strict";
/* Advisory-only labels for photo/report consistency; never trust model text as HTML.
 * Unknown model predictions MUST NEVER become a match or a confirmed conflict. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipVisionCheck = api;
})(typeof window !== "undefined" ? window : null, function () {
  const FIELDS = Object.freeze({ category: "Kategori / eşya türü", color: "Renk", brand: "Marka" });
  const STATES = Object.freeze({
    match: "Benzer görünüyor (kesin doğrulama değil)",
    possible_conflict: "Olası tutarsızlık — kullanıcı kontrolü gerekli",
    unverified: "Model belirleyemedi — elle kontrol edilmeli",
    missing_in_report: "İlan alanı boş — öneriyi elle değerlendir"
  });
  function read(value) {
    return typeof value === "string" && value.length <= 60 && !/[<>\x00-\x1f]/.test(value) ? value : "";
  }
  function summarize(payload) {
    const result = payload && payload.consistency;
    if (!result || typeof result !== "object" || !Array.isArray(result.fields) ||
        typeof result.hasPotentialConflict !== "boolean" || result.requiresUserReview !== true) {
      throw new Error("Fotoğraf incelemesinin güvenilir biçimi alınamadı; sonuçları doğrulanmış saymayın.");
    }
    const checks = [];
    const seen = new Set();
    for (const x of result.fields.slice(0, 10)) {
      if (!x || !Object.hasOwn(FIELDS, x.field) || !Object.hasOwn(STATES, x.status) || seen.has(x.field)) continue;
      seen.add(x.field);
      checks.push({
        name: FIELDS[x.field],
        key: x.field,
        status: x.status,
        statusText: STATES[x.status],
        reportValue: read(x.reportValue),
        suggestedValue: read(x.suggestedValue)
      });
    }
    if (checks.length !== 3) throw new Error("Görsel inceleme alanları eksik; doğrulama yapılmadı.");
    const actualConflict = checks.some(x => x.status === "possible_conflict");
    if (actualConflict !== result.hasPotentialConflict) {
      throw new Error("Görsel inceleme sonuçları tutarsız; manuel kontrol gerekiyor.");
    }
    return {
      requiresUserReview: true,
      hasPotentialConflict: actualConflict,
      checks,
      headline: actualConflict
        ? "Fotoğraf ve ilan arasında olası farklar var. Kaydı değiştirmeden önce incele."
        : "Model bazı alanlarda benzerlik bulmuş olabilir; bu, doğruluk veya sahiplik kanıtı değildir."
    };
  }
  return Object.freeze({ summarize });
});
