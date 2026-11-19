"use strict";
// Step 35.3.4: private in-app notification UI. No token persistence, no HTML injection.
(function (root) {
  const BASE = "/api/v1/notifications";
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  const KINDS = Object.freeze({
    ClaimReceived: "Yeni sahiplik talebi",
    ClaimReviewed: "Sahiplik talebiniz incelendi",
    ClaimMessageReceived: "Yeni özel mesaj",
    ClaimDelivered: "Eşya teslim işlemi tamamlandı"
  });
  function unreadCountOf(payload) {
    const n = payload && payload.unreadCount;
    return Number.isSafeInteger(n) && n >= 0 ? n : 0;
  }
  function notificationsOf(payload) {
    if (!Array.isArray(payload)) return [];
    return payload.filter(item =>
      item && GUID.test(String(item.id || "")) &&
      GUID.test(String(item.resourceId || "")) &&
      Object.prototype.hasOwnProperty.call(KINDS, item.kind) &&
      typeof item.isRead === "boolean" &&
      typeof item.createdAtUtc === "string"
    ).slice(0, 50).map(item => ({
      id: item.id, resourceId: item.resourceId,
      kind: item.kind, isRead: item.isRead,
      createdAtUtc: item.createdAtUtc
    }));
  }
  function setBell(bell, countElement, count) {
    const safeCount = Number.isSafeInteger(count) && count >= 0 ? count : 0;
    countElement.hidden = safeCount === 0;
    countElement.textContent = safeCount > 99 ? "99+" : String(safeCount);
    bell.setAttribute("aria-label",
      safeCount ? `Bildirimler, ${safeCount} okunmamış` : "Bildirimler");
  }
  async function open(host, ui) {
    const { request, create, attach, node, button, section, empty, message, dt, goto, refreshBadge } = ui;
    const panel = section("Bildirimlerim");
    panel.classList.add("notification-panel");
    panel.append(node("p", "muted",
      "Bu liste yalnızca senin hesabına aittir. Bildirimlerde mesaj içeriği veya karşı tarafın kimliği gösterilmez."));
    const actions = create("div", {class:"notification-actions"});
    const area = create("div", {class:"notification-list", "aria-live":"polite"});
    const reload = button("Bildirimleri yenile", () => load(), "secondary");
    actions.append(reload);
    attach(panel, actions, area);
    host.append(panel);

    let generation = 0;
    async function load() {
      const current = ++generation;
      area.replaceChildren(node("p", "muted", "Bildirimler yükleniyor..."));
      try {
        const raw = await request(BASE + "/");
        if (!host.isConnected || generation !== current) return;
        if (!Array.isArray(raw)) throw new Error("Bildirim yanıtı geçersiz.");
        const items = notificationsOf(raw);
        area.replaceChildren();
        if (!items.length) {
          area.append(empty("Henüz bildirimin bulunmuyor."));
          await refreshBadge();
          return;
        }
        for (const item of items) {
          const card = create("article", {class:item.isRead ? "notification-item read" : "notification-item unread"});
          const details = create("div", {class:"notification-item-details"});
          const title = node("h3", "", KINDS[item.kind]);
          const date = node("p", "muted", dt(item.createdAtUtc));
          const status = node("span", "notification-state",
            item.isRead ? "Okundu" : "Okunmadı");
          attach(details, title, date, status);
          const controls = create("div", {class:"notification-item-actions"});
          if (!item.isRead) {
            const mark = button("Okundu işaretle", async () => {
              mark.disabled = true;
              try {
                await request(`${BASE}/${encodeURIComponent(item.id)}/read`, {method:"POST"});
                if (host.isConnected) await load();
              } catch (err) {
                mark.disabled = false;
                throw err;
              }
            });
            controls.append(mark);
          }
          controls.append(button("Sahiplik taleplerine git", () => goto("claims")));
          attach(card, details, controls);
          area.append(card);
        }
        await refreshBadge();
      } catch (err) {
        if (!host.isConnected || generation !== current) return;
        area.replaceChildren(empty("Bildirimler yüklenemedi. Yenile düğmesiyle tekrar dene."));
        message(err.message || "Bildirimler alınamadı.", true);
      }
    }
    await load();
  }
  const api = Object.freeze({ unreadCountOf, notificationsOf, setBell, open });
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipNotifications = api;
})(typeof window !== "undefined" ? window : null);
