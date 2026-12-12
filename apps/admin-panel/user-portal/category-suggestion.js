"use strict";
/* Display only vetted category names and explanation codes; no model or
 * backend-provided free-form text is rendered to the user. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCategorySuggestion = api;
})(typeof window !== "undefined" ? window : null, function () {
  const CATEGORIES = Object.freeze([
    "Kulaklık", "Telefon", "Bilgisayar", "Tablet",
    "Cüzdan", "Anahtar", "Çanta", "Fare", "Klavye", "Monitör",
    "Fotoğraf Makinesi", "Şarj Cihazı", "Powerbank", "USB Bellek", "Hoparlör",
    "Saat", "Akıllı Saat", "Gözlük", "Şemsiye", "Matara", "Termos",
    "Kalem", "Kitap", "Defter", "Kimlik Kartı", "Mont", "Gitar",
    "Telefon Kılıfı", "Fare Altlığı", "Laptop Çantası", "Şarj Kablosu",
    "Kulaklık Kutusu", "Kamera Çantası", "Kulaklık Standı", "Kulaklık Pedi",
    "Klavye Bilek Desteği", "Kart", "Hesap Makinesi"
  ]);
  const CATEGORY_SET = new Set(CATEGORIES);
  const STATUS_TEXT = Object.freeze({
    suggestion: "Başlıkta belirli bir eşya türü tespit edildi. Öneriyi kontrol edip istersen uygulayabilirsin.",
    ambiguous: "Başlıkta birden fazla eşya türü bulunuyor; kategoriyi kendin seç.",
    unknown: "Başlıktan yeterince açık bir eşya türü çıkarılamadı; kategoriyi kendin seç."
  });
  function summarize(data) {
    if (!data || typeof data !== "object" || Array.isArray(data) ||
        data.requiresConfirmation !== true ||
        !Object.hasOwn(STATUS_TEXT, data.code)) {
      throw new Error("Kategori önerisi doğrulanamadı.");
    }
    if (data.code === "suggestion" && !CATEGORY_SET.has(data.category))
      throw new Error("Önerilen kategori tanınmıyor.");
    if (data.code !== "suggestion" && data.category !== null)
      throw new Error("Belirsiz kategori önerisi doğrulanamadı.");
    return Object.freeze({
      category: data.code === "suggestion" ? data.category : null,
      message: STATUS_TEXT[data.code],
      code: data.code
    });
  }
  return Object.freeze({ summarize, CATEGORIES });
});
