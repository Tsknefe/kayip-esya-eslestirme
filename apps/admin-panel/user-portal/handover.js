"use strict";
// One-use handover workflow, local to the authenticated portal.
// Phase 5.45: QR rendering helpers retained for future scanning support; UI is code-only.
// The opaque code is rendered only after an explicit click; it is never sent to
// external services, URLs, browser storage, analytics, or logs.
(function (root) {
  const TOKEN = /^[A-Za-z0-9_-]{43}$/;
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  const SVG_NS = "http://www.w3.org/2000/svg";

  function validCode(code) {
    return typeof code === "string" && TOKEN.test(code);
  }
  function validClaim(claim) {
    return !!claim && typeof claim.id === "string" && GUID.test(claim.id) &&
      claim.status === "Approved";
  }
  function validateIssued(payload) {
    if (!payload || !validCode(payload.code) ||
        typeof payload.expiresAtUtc !== "string" ||
        !Number.isFinite(Date.parse(payload.expiresAtUtc))) {
      throw new Error("Teslim kodu yanıtı geçersiz.");
    }
    return {code: payload.code, expiresAtUtc: payload.expiresAtUtc};
  }

  function qrMatrix(code, qrFactory) {
    if (!validCode(code)) throw new Error("Teslim kodu geçersiz.");
    if (typeof qrFactory !== "function") {
      throw new Error("Yerel QR oluşturma bileşeni yüklenmedi.");
    }
    const model = qrFactory(0, "M");
    model.addData(code, "Byte");
    model.make();
    const dimension = model.getModuleCount();
    if (!Number.isInteger(dimension) || dimension < 21 || dimension > 177) {
      throw new Error("QR boyutu geçersiz.");
    }
    return model;
  }

  function renderQrSvg(doc, code, qrFactory) {
    const qr = qrMatrix(code, qrFactory);
    const count = qr.getModuleCount();
    const padding = 4; // QR quiet zone, in modules
    const svg = doc.createElementNS(SVG_NS, "svg");
    svg.setAttribute("viewBox", "0 0 " + (count + 2 * padding) + " " + (count + 2 * padding));
    svg.setAttribute("width", "260");
    svg.setAttribute("height", "260");
    svg.setAttribute("role", "img");
    svg.setAttribute("aria-label", "Tek kullanımlık teslim kodunun QR gösterimi");
    svg.setAttribute("class", "handover-qr");
    const backdrop = doc.createElementNS(SVG_NS, "rect");
    backdrop.setAttribute("width", "100%");
    backdrop.setAttribute("height", "100%");
    backdrop.setAttribute("fill", "#ffffff");
    svg.appendChild(backdrop);
    let pathData = "";
    for (let y = 0; y < count; y++) {
      for (let x = 0; x < count; x++) {
        if (qr.isDark(y, x)) {
          pathData += "M" + (x + padding) + " " + (y + padding) + "h1v1h-1z";
        }
      }
    }
    const path = doc.createElementNS(SVG_NS, "path");
    path.setAttribute("fill", "#152c43");
    path.setAttribute("d", pathData);
    svg.appendChild(path);
    return svg;
  }

  function mount(host, title, ui, stage) {
    const {node, button, attach, create, trigger, motion} = ui;
    host.replaceChildren();
    host.hidden = false;
    const heading = create("h2", {tabindex:"-1"}, title);
    const content = create("div", {class:"handover-view"});
    const steps = create("ol", {class:"cj-handover-steps","aria-label":"Teslim adımları"});
    for (const label of ["Talep onaylandı", "Tek kullanımlık kod", "Fiziksel teslim doğrulaması"]) {
      steps.append(node("li", "", label));
    }
    steps.children[stage].setAttribute("aria-current", "step");
    function close() {
      host.replaceChildren();
      host.hidden = true;
      if (trigger?.isConnected) trigger.focus();
    }
    const panel = create("div", {class:"cj-handover"});
    if (ui.claimId) panel.dataset.claimId = ui.claimId;
    panel.addEventListener("handover-unavailable", event => {
      if (panel.dataset.unavailable) return;
      panel.dataset.unavailable = "true";
      const active = host.ownerDocument.activeElement;
      const notice = create("p", {role:"status",tabindex:"-1"}, event.detail || "Talep durumu değişti. Bu teslim işlemi artık kullanılamıyor.");
      content.replaceChildren(notice);
      if (active && !active.isConnected) notice.focus({preventScroll:true});
    });
    panel.addEventListener("keydown", event => {
      if (event.key !== "Escape") return;
      event.preventDefault();
      close();
    });
    attach(panel, heading, steps, content, button("Kapat ve kodu gizle", close));
    host.append(panel);
    heading.focus();
    motion?.(panel);
    return content;
  }

  function openIssue(host, claim, ui) {
    if (!validClaim(claim)) throw new Error("Yalnızca onaylı sahiplik talebi için kod oluşturulur.");
    const {request, node, button, attach, message, create, dt, isActive, writeOnce} = ui;
    const content = mount(host, "Güvenli teslim kodu", ui, 1);
    attach(content,
      node("p", "muted", "Eşyanı bulduğunu belirten kişinin onayı alındıktan sonra fiziksel teslim sırasında kod oluştur."),
      node("p", "warning", "Bu teslim kodu sahiplik kanıtı değildir. Kodunu yalnızca gerçek teslim sırasında yetkili bulan kişiye göster. Başka birine iletme."));
    const secret = create("div", {class:"handover-code-output"});
    const status = create("p", {role:"status",tabindex:"-1"}, "Kod henüz oluşturulmadı.");
    const generate = button("Tek kullanımlık kod oluştur", async () => {
      if (generate.disabled || !generate.isConnected || !isActive()) return;
      if (host.ownerDocument.activeElement === generate) status.focus({preventScroll:true});
      generate.disabled = true;
      // Hide previous challenge before rotation. Previous code is invalidated server-side.
      secret.replaceChildren();
      status.textContent = "Kod oluşturuluyor…";
      try {
        const result = validateIssued(await writeOnce(`handover:${claim.id}`, () => request(
          "/api/v1/claims/" + encodeURIComponent(claim.id) + "/handover-code",
          {method:"POST"})));
        if (!secret.isConnected || !isActive()) return;
        const codeText = node("code", "handover-code-text", result.code);
        const codeLabel = node("p", "muted", "Bu kodu yalnızca fiziksel teslim sırasında yetkili bulan kişinin ekranına gir:");
        const expiry = node("p", "handover-expiry", "Geçerlilik bitişi: " + dt(result.expiresAtUtc));
        secret.replaceChildren(codeLabel, codeText, expiry,
          node("p", "warning", "Kod 10 dakika sonra sona erer. Yeni kod üretmek önceki kodu geçersiz kılar."));
        status.textContent = "Tek kullanımlık kod hazır.";
        generate.textContent = "Yeni kod üret (öncekini iptal et)";
      } catch (err) {
        if (generate.isConnected && isActive()) {
          if ([403,404,409].includes(err.status)) {
            content.parentElement.dispatchEvent(new Event("handover-unavailable"));
            ui.recheck?.();
            return;
          }
          status.textContent = "Teslim kodu oluşturulamadı. Tekrar denemeden önce talebin durumunu kontrol et.";
          if (err.name !== "AbortError") message(status.textContent, true);
        }
      } finally {
        generate.disabled = false;
      }
    }, "primary");
    content.append(generate, status, secret);
  }

  function openRedeem(host, claim, ui) {
    if (!validClaim(claim)) throw new Error("Yalnızca onaylı sahiplik talebi teslim edilebilir.");
    const {request, node, create, attach, message, goto, isActive, writeOnce} = ui;
    const content = mount(host, "Kod ile fiziksel teslimi doğrula", ui, 2);
    attach(content, node("p", "warning",
      "Bu işlem kalıcı teslim kaydı oluşturur. Önce eşyanın ayırt edici özelliklerini bağımsız doğrula ve fiziksel teslimin gerçekten tamamlandığından emin ol."));
    const form = create("form", {class:"handover-form",autocomplete:"off"});
    const codeLabel = node("label", "", "Başvuru sahibinin 43 karakterlik teslim kodu");
    const codeField = create("input", {
      type:"text",required:"required",minlength:"43",maxlength:"43",
      autocomplete:"off",autocapitalize:"off",spellcheck:"false",
      placeholder:"Kodunu buraya gir"
    });
    codeLabel.append(codeField);
    const physicalLabel = create("label", {class:"handover-confirm"});
    const physical = create("input", {type:"checkbox",required:"required"});
    physicalLabel.append(physical, node("span", "",
      "Eşyanın sahipliğini bağımsız olarak kontrol ettim ve fiziksel teslimi gerçekleştirdim."));
    const submit = create("button", {type:"submit",class:"btn primary"}, "Teslimi güvenli şekilde tamamla");
    const feedback = create("p", {role:"status",tabindex:"-1",class:"cj-chat-feedback"});
    form.append(codeLabel, physicalLabel, submit, feedback);
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      if (submit.disabled || !form.isConnected || !isActive()) return;
      if (!validCode(codeField.value.trim())) {
        message("43 karakterlik geçerli teslim kodu gerekli.", true);
        return;
      }
      if (!physical.checked) {
        message("Fiziksel teslim doğrulaması zorunlu.", true);
        return;
      }
      if (!root.confirm("Eşya gerçekten teslim edildi mi? Onaylandıktan sonra işlem geri alınamaz.")) return;
      feedback.textContent = "Teslim doğrulanıyor…";
      feedback.focus({preventScroll:true});
      submit.disabled = codeField.disabled = physical.disabled = true;
      try {
        const updated = await writeOnce(`handover:${claim.id}`, () => request("/api/v1/claims/" + encodeURIComponent(claim.id) + "/deliver", {
          method:"POST",
          body:{code: codeField.value.trim(), physicalHandoverConfirmed: true}
        }));
        codeField.value = "";
        physical.checked = false;
        if (!form.isConnected || !isActive()) return;
        if (ui.onDelivered) ui.onDelivered(updated);
        else await goto("claims", {
          focus:true,
          notice:"Fiziksel teslim doğrulandı. Kod tüketildi ve ilgili ilanlar çözüldü durumuna geçti."
        });
      } catch (error) {
        codeField.value = "";
        physical.checked = false;
        if (form.isConnected && isActive()) {
          if ([403,404].includes(error.status)) content.parentElement.dispatchEvent(new Event("handover-unavailable"));
          if ([403,404,409].includes(error.status)) ui.recheck?.();
          if (error.name !== "AbortError") feedback.textContent = "Teslim doğrulanamadı. Kodu ve talep durumunu kontrol et.";
        }
      } finally {
        submit.disabled = codeField.disabled = physical.disabled = false;
      }
    });
    content.append(form);
  }

  const api = Object.freeze({validCode, validClaim, validateIssued, qrMatrix,
    renderQrSvg, openIssue, openRedeem});
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipHandover = api;
})(typeof window !== "undefined" ? window : null);
