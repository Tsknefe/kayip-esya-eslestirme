"use strict";
/* Only approved warning codes reach the UI. Never display arbitrary model content.
 * A model not seeing danger does NOT imply that an image is safe to publish. */
(function(root,factory){
  const api=factory();
  if(typeof module!=="undefined" && module.exports) module.exports=api;
  if(root) root.KayipPhotoPrivacy=api;
})(typeof window!=="undefined"?window:null,function(){
  const WARNINGS=Object.freeze({
    identity_document:"Kimlik veya resmî belge bulunuyor olabilir.",
    student_card:"Öğrenci ya da personel kartı bulunuyor olabilir.",
    person_face:"Bir kişinin yüzü görünüyor olabilir.",
    qr_code:"QR kod görünüyor olabilir.",
    barcode:"Barkod görünüyor olabilir.",
    personal_text:"Kişisel bilgi veya iletişim metni görünüyor olabilir.",
    payment_card:"Banka veya ödeme kartı görünüyor olabilir.",
    license_plate:"Araç plakası görünüyor olabilir."
  });
  function summarize(payload){
    if(!payload || typeof payload!=="object" || Array.isArray(payload) ||
      payload.requiresReview!==true || typeof payload.potentialRiskDetected!=="boolean" ||
      !Array.isArray(payload.warnings) || payload.warnings.length>8 ||
      !["potential_risk","no_obvious_risk_detected"].includes(payload.status)) {
      throw new Error("Görsel gizlilik analizi doğrulanamadı. Fotoğrafı güvenli kabul etmeyin.");
    }
    const seen=new Set(),warnings=[];
    for(const item of payload.warnings){
      if(!item || typeof item!=="object" || !Object.hasOwn(WARNINGS,item.code) || seen.has(item.code)) {
        throw new Error("Görsel gizlilik sonucu beklenen biçimde değil. Elle inceleyin.");
      }
      seen.add(item.code);
      warnings.push(WARNINGS[item.code]);
    }
    const risk=warnings.length>0;
    if(risk!==payload.potentialRiskDetected ||
      payload.status!==(risk?"potential_risk":"no_obvious_risk_detected")) {
      throw new Error("Görsel gizlilik sonucu tutarsız. Fotoğrafı güvenli kabul etmeyin.");
    }
    return Object.freeze({potentialRiskDetected:risk,requiresReview:true,warnings,
      headline:risk?"Olası gizlilik riski tespit edildi — fotoğrafı yayımlamayın veya paylaşmayın.":
        "Model belirgin bir risk bulmadı; bu, fotoğrafın güvenli olduğunu kanıtlamaz."});
  }
  return Object.freeze({summarize});
});
