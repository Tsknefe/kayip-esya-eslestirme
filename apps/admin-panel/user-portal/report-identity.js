"use strict";
/* Step 33.10: owner-reviewed title/brand correction, never AI auto-write.
 * This client check is advisory. The authenticated server enforces its own checks.
 */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipReportIdentity = api;
})(typeof window !== "undefined" ? window : null, function () {
  const known = Object.freeze([
    "JBL", "Samsung", "Sony", "Apple", "Beats", "Anker",
    "Huawei", "Xiaomi", "Lenovo", "Logitech", "Bose", "Skullcandy",
    "Philips", "Sennheiser", "Marshall", "Jabra", "QCY", "Baseus", "Haylou", "Realme"
  ]);
  const normalize = v => String(v || "").toLocaleLowerCase("tr-TR")
    .replace(/ı/g, "i").normalize("NFD").replace(/[\u0300-\u036f]/g, "")
    .replace(/[^\p{L}\p{N}]+/gu, " ").trim().replace(/\s+/g, " ");
  function inspect(title, brand) {
    const words = new Set(normalize(title).split(" ").filter(Boolean));
    const mentioned = known.filter(x => words.has(normalize(x)));
    if (mentioned.length > 1) return { status: "ambiguous_title", requiresCorrection: true,
      message: "Başlıkta birden fazla marka var. Başlığı sadeleştir." };
    if (!mentioned.length) return { status: "not_verifiable", requiresCorrection: false,
      message: "Başlıkta tanınan marka yok. Fotoğraftaki gerçek markayı yine de elle kontrol et." };
    if (!normalize(brand)) return { status: "brand_missing", requiresCorrection: true,
      message: "Başlıkta marka var ancak marka alanı boş." };
    const entered = normalize(brand).split(" ")[0];
    if (entered !== normalize(mentioned[0])) return { status: "possible_conflict", requiresCorrection: true,
      message: `Başlıkta ${mentioned[0]} yazıyor ancak marka alanı farklı. İkisini birlikte düzelt.` };
    return { status: "match", requiresCorrection: false,
      message: "Başlık ve marka metinsel olarak uyumlu; bu fotoğraftaki markayı doğrulamaz." };
  }
  const el = (tag, cls, content) => {
    const element = document.createElement(tag);
    if (cls) element.className = cls;
    if (content !== undefined) element.textContent = String(content);
    return element;
  };
  function field(name, value, max) {
    const label = el("label", "", name);
    const input = el("input");
    input.type = "text";
    input.maxLength = max;
    input.value = value ?? "";
    input.setAttribute("aria-label", name);
    label.append(input);
    return { label, input };
  }
  function open({ report, host, request, refresh }) {
    if (!host || !report?.id || typeof request !== "function" ||
        typeof refresh !== "function") throw new Error("İlan düzenleme oturumu eksik.");
    document.getElementById("report-identity-editor")?.remove();
    const panel = el("section", "panel report-identity-editor");
    panel.id = "report-identity-editor";
    panel.setAttribute("aria-live", "polite");
    const heading = el("div", "section-heading");
    heading.append(el("h2", "", "İlan başlığı ve markasını düzelt"));
    const dismiss = el("button", "btn secondary", "Kapat");
    dismiss.type = "button";
    dismiss.addEventListener("click", () => panel.remove());
    heading.append(dismiss);
    const note = el("p", "warning", "Fotoğrafta görünmeyen bir marka yapay zekâ tarafından kesinleştirilemez. Bu alanları yalnızca eşyanın gerçek bilgilerine göre düzelt. Kayıp eşleşmelerini etkileyebilir.");
    const title = field("İlan başlığı", report.title || "", 120);
    const brand = field("Marka (bilmiyorsan boş bırak)", report.brand || "", 60);
    const grid = el("div", "identity-fields");
    grid.append(title.label, brand.label);
    const status = el("p", "identity-feedback");
    status.setAttribute("role", "status");
    const save = el("button", "btn primary", "Değişiklikleri kaydet");
    save.type = "button";
    let busy = false;
    function refreshFeedback() {
      const result = inspect(title.input.value, brand.input.value);
      const invalid = title.input.value.trim().length < 3 ||
        title.input.value.trim().length > 120 || brand.input.value.trim().length > 60;
      save.disabled = busy || result.requiresCorrection || invalid;
      status.textContent = invalid ? "Başlık 3–120, marka en fazla 60 karakter olmalı." : result.message;
      status.classList.toggle("identity-error", !!result.requiresCorrection || invalid);
    }
    title.input.addEventListener("input", refreshFeedback);
    brand.input.addEventListener("input", refreshFeedback);
    save.addEventListener("click", async () => {
      if (busy || save.disabled) return;
      if (!window.confirm("Başlık ve marka bilgileri güncellenecek. Bu bilgileri fiziksel olarak doğruladın mı?")) return;
      busy = true; refreshFeedback();
      status.textContent = "Güncelleme kaydediliyor...";
      try {
        const response = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/identity`, {
          method: "PATCH",
          body: {
            title: title.input.value.trim(),
            brand: brand.input.value.trim() || null,
            expectedTitle: report.title,
            expectedBrand: report.brand || null
          }
        });
        if (!response || !response.report || typeof response.report.title !== "string")
          throw new Error("Sunucudan geçerli güncelleme onayı gelmedi.");
        await refresh(response.report);
      } catch (error) {
        status.textContent = error instanceof Error ? error.message : "İlan güncellenemedi.";
        status.classList.add("identity-error");
      } finally {
        busy = false;
        if (panel.isConnected) {
          const verdict = inspect(title.input.value, brand.input.value);
          save.disabled = verdict.requiresCorrection || title.input.value.trim().length < 3;
        }
      }
    });
    panel.append(heading, note, grid, status, save,
      el("p", "muted", "Bekleyen veya onaylanmış sahiplik başvurusu bulunan ilanlar bu ekran üzerinden değiştirilemez. Güncelleme fotoğrafı veya sahiplik taleplerini otomatik değiştirmez."));
    host.prepend(panel);
    refreshFeedback();
    panel.scrollIntoView({ block: "nearest", behavior: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth" });
  }
  return Object.freeze({ inspect, normalize, open });
});
