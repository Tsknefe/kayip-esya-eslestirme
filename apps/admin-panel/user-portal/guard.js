"use strict";
/* Independent output sanitizer for the privacy preflight API.
 * A deliberately small, reviewable module, with Node tests.
 * Never renders user content as HTML or exports raw matched data. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipPrivacyGuard = api;
})(typeof window !== "undefined" ? window : null, function () {
  const LABELS = Object.freeze({
    possible_email: "e-posta adresi",
    possible_phone: "telefon numarası",
    possible_iban: "IBAN / banka bilgisi",
    possible_tckn: "kimlik numarası"
  });
  const FIELDS = Object.freeze({ title: "başlık", description: "açıklama", location: "konum" });
  function summarize(data) {
    if (!data || typeof data !== "object" || !Array.isArray(data.warnings))
      throw new Error("Gizlilik kontrolü yanıtı geçersiz.");
    // Only use known server-issued codes; never put a raw server string in the UI.
    const unique = new Set();
    for (const w of data.warnings.slice(0, 20)) {
      if (!w || !Object.hasOwn(FIELDS, w.field) || !Object.hasOwn(LABELS, w.code)) continue;
      unique.add(`${FIELDS[w.field]} alanında ${LABELS[w.code]}`);
    }
    if (data.requiresReview && !unique.size) unique.add("kontrol edilmesi gereken bilgi");
    return { blocked: Boolean(data.requiresReview) || unique.size > 0, reasons: [...unique] };
  }
  function categoryForType(item) {
    const group = {
      "Kulaklık": "Elektronik", "Telefon": "Elektronik", "Bilgisayar": "Elektronik",
      "Saat": "Kişisel Eşya", "Cüzdan": "Kişisel Eşya", "Anahtar": "Kişisel Eşya",
      "Çanta": "Kişisel Eşya", "Kart": "Kişisel Eşya", "Gözlük": "Kişisel Eşya",
      "Şemsiye": "Kişisel Eşya", "Kitap": "Kitap / Kırtasiye", "Mont": "Giyim"
    };
    return Object.hasOwn(group, item) ? group[item] : "";
  }
  function validateCoordinates(latitude, longitude) {
    return Number.isFinite(latitude) && Number.isFinite(longitude) &&
      latitude >= -90 && latitude <= 90 && longitude >= -180 && longitude <= 180;
  }
  return Object.freeze({ summarize, categoryForType, validateCoordinates });
});
