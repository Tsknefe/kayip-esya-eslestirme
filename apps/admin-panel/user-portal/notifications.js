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
  // Notification timestamps are UTC even when SQLite omits the zone suffix.
  function notificationUtc(value) {
    if (typeof value !== "string") return null;
    const raw = value.trim();
    if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})?$/i.test(raw)) return null;
    const normalized = /(?:Z|[+-]\d{2}:\d{2})$/i.test(raw) ? raw : raw + "Z";
    const date = new Date(normalized);
    return Number.isNaN(date.getTime()) ? null : date;
  }
  function formatNotificationUtc(value) {
    const date = notificationUtc(value);
    return date ? date.toLocaleString("tr-TR", {dateStyle:"medium",timeStyle:"short",timeZone:"Europe/Istanbul"}) : "—";
  }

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
    const countLabel = safeCount > 99 ? "99+" : String(safeCount);
    if (countElement.textContent !== countLabel) countElement.textContent = countLabel;
    const bellLabel = safeCount ? `Bildirimler, ${safeCount} okunmamış` : "Bildirimler";
    if (bell.getAttribute?.("aria-label") !== bellLabel) bell.setAttribute("aria-label", bellLabel);
  }
  function iconOf(kind, doc) {
    const paths = {
      ClaimReceived:"M4 4h16v16H4z M12 8v8 M8 12h8",
      ClaimReviewed:"M4 6h16v13H4z M8 12l3 3 5-5",
      ClaimMessageReceived:"M4 5h16v12H9l-5 4z M8 10h8 M8 13h6",
      ClaimDelivered:"M4 8l8-4 8 4v9l-8 4-8-4z M4 8l8 4 8-4 M12 12v9"
    };
    const ns = "http://www.w3.org/2000/svg";
    const svg = doc.createElementNS(ns, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("class", "cj-notification-icon");
    const path = doc.createElementNS(ns, "path");
    path.setAttribute("d", paths[kind]);
    svg.append(path);
    return svg;
  }
  async function open(host, ui) {
    const { request, create, attach, node, button, empty, goto, refreshBadge, writeOnce } = ui;
    const panel = create("section", {class:"notification-panel", "aria-label":"Bildirim merkezi"});
    const intro = create("div", {class:"cj-notification-intro"});
    attach(intro,
      node("p", "cj-notification-eyebrow", "HESABINA ÖZEL BİLDİRİMLER"),
      node("p", "cj-notification-lead", "Başvurularını ve güvenli teslim sürecini buradan takip et."),
      node("p", "cj-notification-privacy",
        "Bildirimlerde mesaj içeriği veya karşı tarafın kimliği gösterilmez."));
    panel.append(intro);
    const actions = create("div", {class:"notification-actions"});
    const area = create("div", {class:"notification-list", "aria-live":"polite"});
    const reload = button("Bildirimleri yenile", () => poll.refresh(), "secondary");
    const feedback = create("p", {role:"status",class:"cj-chat-feedback"});
    const summary = create("p", {class:"cj-notification-summary",role:"status"});
    actions.append(reload);
    attach(panel, actions, summary, feedback, area);
    host.append(panel);

    let generation = 0, writing = 0;
    const statusLine = create("p", {role:"status"}, "Bildirimler yükleniyor…");
    const placeholder = empty("Henüz bildirimin bulunmuyor. Yeni talepler ve teslim güncellemeleri burada görünecek.");
    placeholder.hidden = true;
    const displayed = new WeakMap();
    attach(panel, statusLine, placeholder);
    const groups = [[false,"Okunmamış"],[true,"Okunmuş"]].map(([read,heading]) => {
      const group = create("section", {class:"cj-notification-group", "aria-label":heading + " bildirimler"});
      const count = node("span", "cj-notification-group-count", "");
      const header = attach(create("div", {class:"cj-notification-group-header"}), node("h3", "", heading), count);
      const list = create("div");
      attach(group, header, list);
      group.hidden = true;
      area.append(group);
      return {read, group, count, list};
    });
    const poll = root.KayipPickupChat.startPolling(async signal => {
      const current = generation;
      if (writing) return;
      try {
        const raw = await request(BASE + "/", {signal});
        if (signal.aborted || !host.isConnected || generation !== current || writing) return;
        if (!Array.isArray(raw)) throw new Error("Bildirim yanıtı geçersiz.");
        const items = notificationsOf(raw);
        statusLine.textContent = "";
        const unread = items.filter(item => !item.isRead).length;
        summary.hidden = items.length === 0;
        const label = items.length ? `${items.length} bildirim · ${unread} okunmamış` : "";
        if (summary.textContent !== label) summary.textContent = label;
        placeholder.hidden = !!items.length;
        const active = document.activeElement;
        for (const {read, group, count, list} of groups) {
          const groupItems = items.filter(item => item.isRead === read);
          group.hidden = !groupItems.length;
          const label = groupItems.length + " bildirim";
          if (count.textContent !== label) count.textContent = label;
          root.KayipCampusTrust.reconcile(list, groupItems, (item, existing) => {
            if (existing && JSON.stringify(displayed.get(existing)) === JSON.stringify(item)) return existing;
            const card = create("article", {class:item.isRead ? "notification-item read" : "notification-item unread"});
            const details = create("div", {class:"notification-item-details"});
            const title = node("h3", "", KINDS[item.kind]);
            const instant = notificationUtc(item.createdAtUtc);
            const date = create("time", instant ? {datetime:instant.toISOString()} : {}, formatNotificationUtc(item.createdAtUtc));
            const status = node("span", "notification-state", item.isRead ? "Okundu" : "Okunmadı");
            attach(details, title, date, status);
            const controls = create("div", {class:"notification-item-actions"});
            if (!item.isRead) {
              const mark = button("Okundu işaretle", async () => {
                if (mark.disabled) return;
                mark.disabled = true;
                writing++; generation++;
                try {
                  await writeOnce(`notification-read:${item.id}`, () =>
                    request(`${BASE}/${encodeURIComponent(item.id)}/read`, {method:"POST"}));
                  if (host.isConnected) {
                    feedback.textContent = "Bildirim okundu olarak işaretlendi.";
                    if (document.activeElement === mark || document.activeElement === document.body) reload.focus();
                    refreshBadge();
                  }
                } finally { writing--; mark.disabled = false; poll.refresh(); }
              });
              controls.append(mark);
            }
            controls.append(button("Sahiplik taleplerine git", () => goto("claims", {focus:true})));
            attach(card, iconOf(item.kind, host.ownerDocument), details, controls);
            displayed.set(card, item);
            return card;
          });
        }
        if (active && !active.isConnected) reload.focus({preventScroll:true});
      } catch (err) {
        if (signal.aborted || !host.isConnected || err.name === "AbortError") return;
        statusLine.textContent = "Bildirimler güncellenemedi. Yeniden denenecek.";
        if (err.status === 403 || err.status === 404) {
          summary.hidden = placeholder.hidden = true;
          for (const {group, list} of groups) { group.hidden = true; list.replaceChildren(); }
        }
        return 15000;
      }
    }, {alive:() => panel.isConnected, signal:ui.signal, immediate:true});
  }
  const api = Object.freeze({ unreadCountOf, notificationsOf, setBell, open, notificationUtc, formatNotificationUtc });
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipNotifications = api;
})(typeof window !== "undefined" ? window : null);
