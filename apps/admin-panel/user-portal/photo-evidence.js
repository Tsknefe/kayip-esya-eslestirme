"use strict";
/* Review messages are a closed allowlist; never render server-controlled text.
 * A pixel/hash comparison cannot establish identity, ownership, or fraud. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipPhotoEvidence = api;
})(typeof window !== "undefined" ? window : null, function () {
  const STATES = Object.freeze({
    photo_unavailable: {
      text: "İki kullanılabilir fotoğraf olmadığından görsel kıyaslama yapılmadı.",
      warning: false
    },
    visual_below_text: {
      text: "Görsel puan, metin puanından belirgin düşük. Fotoğrafları elle karşılaştırın; yüksek toplam puan aynı eşyayı kanıtlamaz.",
      warning: true
    },
    visual_unverified: {
      text: "Görsel benzerlik hesaplandı; bu, aynı eşya veya sahiplik doğrulaması değildir.",
      warning: false
    }
  });
  function summarize(result) {
    if (!result || typeof result !== "object" || Array.isArray(result) ||
      typeof result.photoUsed !== "boolean" ||
      !Number.isFinite(result.textScore) ||
      result.textScore < 0 || result.textScore > 1 ||
      !Object.hasOwn(STATES, result.photoReviewCode))
      throw new Error("Görsel inceleme durumu doğrulanamadı.");
    if (result.photoUsed) {
      if (!Number.isFinite(result.imageScore) ||
          result.imageScore < 0 || result.imageScore > 1 ||
          result.photoReviewCode === "photo_unavailable")
        throw new Error("Görsel bileşen tutarsız.");
    } else if (result.imageScore !== null ||
      result.photoReviewCode !== "photo_unavailable") {
      throw new Error("Görsel bileşen tutarsız.");
    }
    return Object.freeze({
      code: result.photoReviewCode,
      text: STATES[result.photoReviewCode].text,
      warning: STATES[result.photoReviewCode].warning
    });
  }
  return Object.freeze({ summarize });
});
