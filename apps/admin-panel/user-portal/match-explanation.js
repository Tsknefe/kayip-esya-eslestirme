"use strict";
/* Stable, allowlisted explanations; never render server-provided free text or
 * private candidate information in the user's empty-results panel. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipMatchExplanation = api;
})(typeof window !== "undefined" ? window : null, function () {
  const STATUS_TEXT = Object.freeze({
    source_inactive: "Bu ilan pasif veya gizli. Aktif ve görünür ilanlar için eşleştirme yapılabilir.",
    no_opposite_reports: "Karşı türde aktif ve görünür eşya ilanı bulunamadı.",
    no_category_candidates: "İncelenen adaylar arasında aynı kategoride eşya bulunamadı.",
    below_threshold: "Aynı kategoride adaylar var ancak hiçbiri seçilen benzerlik eşiğine ulaşamadı.",
    matches_available: "Eşleşme durumu değişmiş olabilir. Sonuçları yeniden yükleyebilirsin."
  });
  function summarize(payload) {
    if (!payload || typeof payload !== "object" || Array.isArray(payload) ||
        !Object.hasOwn(STATUS_TEXT, payload.code) ||
        typeof payload.partialScan !== "boolean" ||
        typeof payload.photoComparisonUsed !== "boolean" ||
        typeof payload.threshold !== "number" ||
        !Number.isFinite(payload.threshold) ||
        payload.threshold < 0.45 || payload.threshold > 1) {
      throw new Error("Eşleşme açıklaması doğrulanamadı.");
    }
    const lines = [STATUS_TEXT[payload.code]];
    if (payload.partialScan) {
      lines.push("Yalnızca en güncel 200 uygun ilan incelendi; daha eski ilanlar bu sonuçta değerlendirilmedi.");
    }
    if (payload.code === "below_threshold") {
      lines.push(payload.photoComparisonUsed
        ? "En az bir aday için görsel benzerlik de kullanıldı."
        : "İncelenen adaylar için görsel benzerlik kullanılamadı; değerlendirme metinsel özelliklerle yapıldı.");
    }
    lines.push("Bu açıklama sahiplik kanıtı değildir; eşleşme bulunmaması eşyanın sistemde olmadığı anlamına gelmez.");
    return Object.freeze({ code: payload.code, lines: Object.freeze(lines) });
  }
  return Object.freeze({ summarize });
});
