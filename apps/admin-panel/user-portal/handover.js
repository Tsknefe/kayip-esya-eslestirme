"use strict";
// 35.4.6: QR and one-use handover workflow, all local to the authenticated portal.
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

  function mount(host, title, ui) {
    const {node, button, attach} = ui;
    host.replaceChildren();
    host.hidden = false;
    host.scrollIntoView({block:"nearest",behavior:window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth"});
    attach(host, node("h2", "", title));
    const content = ui.create("div", {class:"handover-view"});
    host.append(content);
    const close = button("Kapat ve kodu gizle", () => {
      host.replaceChildren();
      host.hidden = true;
    });
    host.append(close);
    return content;
  }

  function openIssue(host, claim, ui) {
    if (!validClaim(claim)) throw new Error("Yalnızca onaylı sahiplik talebi için kod oluşturulur.");
    const {request, node, button, attach, message, create, dt, isActive} = ui;
    const content = mount(host, "Teslim kodu ve QR", ui);
    attach(content,
      node("p", "muted", "Eşyanı bulduğunu belirten kişinin onayı alındıktan sonra fiziksel teslim sırasında kod oluştur."),
      node("p", "warning", "Bu QR sahiplik kanıtı değildir. Kodunu yalnızca gerçek teslim sırasında yetkili bulan kişiye göster. Başka birine iletme."));
    const secret = create("div", {class:"handover-code-output",role:"status","aria-live":"polite"});
    const status = node("p", "muted", "Kod henüz oluşturulmadı.");
    secret.append(status);
    const generate = button("Tek kullanımlık kod oluştur", async () => {
      generate.disabled = true;
      // Hide previous challenge before rotation. Previous code is invalidated server-side.
      secret.replaceChildren(node("p", "muted", "Kod oluşturuluyor..."));
      try {
        const result = validateIssued(await request(
          "/api/v1/claims/" + encodeURIComponent(claim.id) + "/handover-code",
          {method:"POST"}));
        if (!content.isConnected || !isActive()) return;
        const codeText = node("code", "handover-code-text", result.code);
        const codeLabel = node("p", "muted", "QR okunmazsa bu kodu karşı tarafın ekranına elle gir:");
        const qr = renderQrSvg(host.ownerDocument, result.code, root && root.qrcode);
        const expiry = node("p", "handover-expiry", "Geçerlilik bitişi: " + dt(result.expiresAtUtc));
        secret.replaceChildren(codeLabel, codeText, qr, expiry,
          node("p", "warning", "Kod 10 dakika sonra sona erer. Yeni kod üretmek önceki kodu geçersiz kılar."));
        generate.textContent = "Yeni kod üret (öncekini iptal et)";
      } catch (err) {
        if (content.isConnected && isActive()) {
          secret.replaceChildren(node("p", "warning",
            "Teslim kodu oluşturulamadı. Tekrar denemeden önce talebin durumunu kontrol et."));
          message(err.message || "Kod oluşturulamadı.", true);
        }
      } finally {
        generate.disabled = false;
      }
    }, "primary");
    content.append(generate, secret);
  }

  function openRedeem(host, claim, ui) {
    if (!validClaim(claim)) throw new Error("Yalnızca onaylı sahiplik talebi teslim edilebilir.");
    const {request, node, create, attach, message, goto, isActive} = ui;
    const content = mount(host, "Kod ile fiziksel teslimi doğrula", ui);
    attach(content, node("p", "warning",
      "Bu işlem kalıcı teslim kaydı oluşturur. Önce eşyanın ayırt edici özelliklerini bağımsız doğrula ve fiziksel teslimin gerçekten tamamlandığından emin ol."));
    const form = create("form", {class:"handover-form",autocomplete:"off"});
    const codeLabel = node("label", "", "Başvuru sahibinin QR kodundaki 43 karakterlik teslim kodu");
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
    form.append(codeLabel, physicalLabel, submit);
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      if (!validCode(codeField.value.trim())) {
        message("43 karakterlik geçerli teslim kodu gerekli.", true);
        return;
      }
      if (!physical.checked) {
        message("Fiziksel teslim doğrulaması zorunlu.", true);
        return;
      }
      if (!root.confirm("Eşya gerçekten teslim edildi mi? Onaylandıktan sonra işlem geri alınamaz.")) return;
      submit.disabled = true;
      try {
        await request("/api/v1/claims/" + encodeURIComponent(claim.id) + "/deliver", {
          method:"POST",
          body:{code: codeField.value.trim(), physicalHandoverConfirmed: true}
        });
        codeField.value = "";
        physical.checked = false;
        if (!content.isConnected || !isActive()) return;
        await goto("claims", {
          focus:true,
          notice:"Fiziksel teslim doğrulandı. Kod tüketildi ve ilgili ilanlar çözüldü durumuna geçti."
        });
      } catch (error) {
        codeField.value = "";
        physical.checked = false;
        if (content.isConnected && isActive()) {
          message(error.message || "Teslim doğrulanamadı.", true);
        }
      } finally {
        submit.disabled = false;
      }
    });
    content.append(form);
  }

  const api = Object.freeze({validCode, validClaim, validateIssued, qrMatrix,
    renderQrSvg, openIssue, openRedeem});
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipHandover = api;
})(typeof window !== "undefined" ? window : null);
