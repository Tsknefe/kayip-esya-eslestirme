"use strict";
(function (root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.KayipRegistration = api;
})(typeof globalThis !== "undefined" ? globalThis : this, function () {
  function documentOf(value) {
    if (!value || typeof value.version !== "string" || !value.version.trim() || value.version.length > 64 ||
        typeof value.sha256 !== "string" || !/^[a-f0-9]{64}$/.test(value.sha256) ||
        typeof value.text !== "string" || !value.text.trim()) throw new Error("Hukuki belge bilgileri geçersiz.");
    return Object.freeze({version:value.version, sha256:value.sha256, text:value.text});
  }
  function documentsOf(value) {
    // Only the explicitly enabled draft flow is supported at this stage.
    if (!value || value.isDraft !== true) throw new Error("Kayıt belgeleri doğrulanamadı.");
    return Object.freeze({privacyNotice:documentOf(value.privacyNotice), terms:documentOf(value.terms)});
  }
  function payloadOf(values, docs, student, privacyAcknowledged, termsAccepted) {
    if (!docs || privacyAcknowledged !== true || termsAccepted !== true) throw new Error("İki zorunlu teyidi de tamamlayın.");
    const verified = documentsOf({isDraft:true, ...docs});
    const payload = {
      displayName:values.displayName, email:values.email, password:values.password,
      privacyAcknowledged:true, termsAccepted:true,
      privacyNoticeVersion:verified.privacyNotice.version,
      privacyNoticeSha256:verified.privacyNotice.sha256,
      termsVersion:verified.terms.version, termsSha256:verified.terms.sha256
    };
    if (student) {
      if (typeof values.studentNumber !== "string" || !/^[0-9]{1,32}$/.test(values.studentNumber)) throw new Error("Geçerli bir öğrenci numarası girin.");
      payload.studentNumber = values.studentNumber;
    }
    return payload;
  }
  return Object.freeze({documentsOf, payloadOf});
});
