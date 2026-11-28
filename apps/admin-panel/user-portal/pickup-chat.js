"use strict";
// Step 34.8.7: requester -> approved pickup-point chat. Never persist bearer tokens.
// This is a conventional server-authorized chat, NOT end-to-end encrypted messaging.
(function (root) {
  const BASE = "/api/v1/pickup-conversations";
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  let sequence = 0;

  function statusOf(raw) {
    if (raw === 1 || raw === "1" || raw === "Open") return "Open";
    if (raw === 2 || raw === "2" || raw === "Closed") return "Closed";
    return null;
  }

  function conversationsOf(payload) {
    if (!Array.isArray(payload)) return [];
    return payload.filter(item => item && GUID.test(String(item.id || "")) &&
      GUID.test(String(item.pickupLocationId || "")) && statusOf(item.status))
      .slice(0, 100).map(item => ({
        id: item.id, pickupLocationId: item.pickupLocationId,
        status: statusOf(item.status), createdAtUtc: item.createdAtUtc || null,
        closedAtUtc: item.closedAtUtc || null
      }));
  }

  function messagesOf(payload) {
    if (!Array.isArray(payload)) return [];
    return payload.filter(item => item && GUID.test(String(item.id || "")) &&
      typeof item.body === "string" && item.body.length <= 500 &&
      typeof item.isMine === "boolean").slice(0, 100).map(item => ({
        id: item.id, body: item.body, isMine: item.isMine,
        createdAtUtc: item.createdAtUtc || null
      }));
  }

  function validText(raw) {
    return typeof raw === "string" && raw.length >= 2 && raw.length <= 500 &&
      raw === raw.trim() && !/[\u0000-\u001F\u007F-\u009F]/.test(raw);
  }

  // Every field from the API enters the DOM via textContent, never innerHTML.
  async function open(host, ui, initialPickupId = null) {
    const { request, create, attach, node, button, section, empty, message, dt, writeOnce, motion } = ui;
    const panel = section("Teslim noktasıyla güvenli mesajlaşma");
    panel.classList.add("pickup-chat");
    const intro = create("div", {class:"cj-pickup-intro"});
    attach(intro,
      node("p", "cj-pickup-eyebrow", "GÜVENLİ TESLİM İLETİŞİMİ"),
      node("p", "cj-pickup-lead",
        "Onaylı teslim noktasıyla yazışmalarını burada yönet."),
      node("p", "cj-pickup-explainer",
        "Görüşmeler yalnızca sana ve o noktada aktif olarak görevlendirilen personele açıktır."),
      node("p", "cj-pickup-notice",
        "Telefon, e-posta, açık adres veya kimlik bilgisi paylaşma. Mesajlar sunucuda saklanır; uçtan uca şifreli değildir. Bildirim ve canlı yenileme yoktur."));
    panel.append(intro);
    const tabs = create("div", {class:"pickup-chat-tabs"});
    const mineTab = button("Görüşmelerim", () => showList("mine"));
    const staffTab = button("Görevli gelen kutusu", () => showList("assigned"));
    attach(tabs, mineTab, staffTab);
    const area = create("div", {class:"pickup-chat-area"});
    attach(panel, tabs, area);
    host.append(panel);
    let mode = "mine";
    let revision = 0;
    const alive = (n) => host.isConnected && n === revision;
    const reset = () => { area.replaceChildren(); return ++revision; };
    const alert = (err) => message(err.message || String(err), true);
    const pointNames = new Map();
    let pointsLoaded = false;

    async function getPoints() {
      if (pointsLoaded) return;
      const payload = await request("/api/v1/pickup-locations/");
      if (!Array.isArray(payload)) throw new Error("Teslim noktaları alınamadı.");
      for (const p of payload) if (p && GUID.test(String(p.id || ""))) {
        pointNames.set(p.id, typeof p.name === "string" && p.name.trim() ? p.name : "Teslim noktası");
      }
      pointsLoaded = true;
    }

    async function showList(nextMode = "mine") {
      mode = nextMode;
      const n = reset();
      mineTab.classList.toggle("primary", mode === "mine");
      staffTab.classList.toggle("primary", mode === "assigned");
      mineTab.setAttribute("aria-pressed", String(mode === "mine"));
      staffTab.setAttribute("aria-pressed", String(mode === "assigned"));
      area.append(node("p", "muted", "Görüşmeler yükleniyor..."));
      try {
        const payload = await request(`${BASE}/${mode}`);
        if (!alive(n)) return;
        const records = conversationsOf(payload);
        area.replaceChildren();
        const titleRow = create("div", {class:"cj-pickup-list-heading"});
        const heading = node("h3", "", mode === "mine" ? "Başlattığım görüşmeler" : "Görevli gelen kutusu");
        attach(titleRow, heading, node("span", "cj-pickup-count", records.length + " görüşme"));
        area.append(titleRow);
        if (mode === "mine") area.append(button("Yeni görüşme başlat", startForm, "primary"));
        if (mode === "assigned") area.append(node("p", "muted", "Yalnızca güncel görevli rolü ve aktif nokta ataması olan kişiler bu listeyi görüntüleyebilir."));
        if (!records.length) area.append(empty(mode === "mine" ? "Henüz bir görüşmen bulunmuyor." : "Yetkili olduğun teslim noktasına gelen görüşme bulunmuyor."));
        const list = create("div", {class:"pickup-chat-list"});
        for (const item of records) {
          const card = create("article", {class:"pickup-chat-record"});
          const details = create("div", {class:"cj-pickup-record-details"});
          attach(details,
            node("h4", "", pointNames.get(item.pickupLocationId) || "Teslim noktası"),
            node("span", "cj-pickup-status", item.status === "Closed" ? "Kapalı · geçmiş okunabilir" : "Açık görüşme"),
            create("time", {datetime:item.createdAtUtc || ""}, item.createdAtUtc ? dt(item.createdAtUtc) : "Tarih belirtilmedi"));
          attach(card, details, button("Mesajları aç", () => showConversation(item.id)));
          list.append(card);
        }
        area.append(list);
      } catch (err) {
        if (!alive(n)) return;
        area.replaceChildren();
        area.append(empty(mode === "assigned" ? "Görevli rolün yoksa bu listeye erişemezsin. Yetki durumun değişmiş de olabilir." : "Görüşmeler alınamadı."));
        alert(err);
      }
    }

    async function startForm(preselectedId = null) {
      const n = reset();
      area.append(node("p", "muted", "Onaylı teslim noktaları yükleniyor..."));
      try {
        await getPoints();
        if (!alive(n)) return;
        area.replaceChildren();
        const title = node("h3", "", "Yeni teslim noktası görüşmesi");
        const form = create("form", {class:"pickup-chat-start"});
        const key = `pickup-chat-location-${++sequence}`;
        const label = create("label", {for:key}, "Teslim noktası");
        const select = create("select", {id:key, required:"required"});
        for (const [id, name] of pointNames) {
          const opt = create("option", {value:id}, name);
          select.append(opt);
        }
        if (typeof preselectedId === "string" && pointNames.has(preselectedId)) select.value = preselectedId;
        label.append(select);
        const submit = create("button", {type:"submit", class:"btn primary"}, "Görüşme aç");
        const cancel = button("Vazgeç", () => showList("mine"));
        attach(form, label, submit, cancel);
        if (!pointNames.size) {
          submit.disabled = true;
          area.append(empty("Görüşme başlatılabilecek onaylı ve aktif teslim noktası yok."));
        }
        form.addEventListener("submit", async event => {
          event.preventDefault();
          if (submit.disabled) return;
          if (!pointNames.has(select.value)) return alert(new Error("Geçerli teslim noktası seç."));
          submit.disabled = true;
          try {
            const result = await writeOnce(`pickup-start:${select.value}`, () =>
              request(BASE + "/", {method:"POST", body:{pickupLocationId:select.value}}));
            if (!alive(n)) return;
            if (!result || !GUID.test(String(result.id || ""))) throw new Error("Görüşme yanıtı geçersiz.");
            await showConversation(result.id);
          } catch (err) { if (alive(n)) {alert(err); submit.disabled = false;} }
        });
        attach(area, title, form);
        select.focus();
      } catch (err) {
        if (alive(n)) { area.replaceChildren(empty("Teslim noktaları alınamadı.")); alert(err); }
      }
    }

    async function showConversation(id, notice) {
      if (!GUID.test(String(id || ""))) return alert(new Error("Görüşme kimliği geçersiz."));
      const n = reset();
      area.append(node("p", "muted", "Mesajlar yükleniyor..."));
      try {
        // Re-read current status and authorization on every view, never trust the list status.
        const [record, rawMessages] = await Promise.all([
          request(`${BASE}/${id}`), request(`${BASE}/${id}/messages`)
        ]);
        if (!alive(n)) return;
        const records = conversationsOf([record]);
        if (records.length !== 1) throw new Error("Görüşme yanıtı geçersiz.");
        const current = records[0];
        const msgs = root.KayipCampusTrust.chronological(messagesOf(rawMessages), item => item.createdAtUtc);
        area.replaceChildren();
        const top = create("div", {class:"pickup-chat-heading"});
        const title = create("h3", {tabindex:"-1"}, pointNames.get(current.pickupLocationId) || "Teslim noktası");
        const tools = create("div", {class:"cj-pickup-heading-actions"});
        attach(tools, button("Geri", () => showList(mode)),
          button("Yenile", () => showConversation(id)));
        attach(top, title, tools);
        area.append(top);
        title.focus();
        if (notice) area.append(create("p", {role:"status"}, notice));
        area.append(node("p", "muted", current.status === "Closed" ?
          "Görüşme kapalıdır. Eski mesajlar okunabilir; yeni mesaj gönderilemez." :
          "Görüşme açık. Yanıtları görmek için Yenile düğmesini kullan."));
        area.append(node("p", "cj-pickup-status", mode === "mine" ? "Başvuran görünümü" : "Görevli görünümü"));
        const thread = create("div", {class:"pickup-chat-thread", role:"log", "aria-live":"polite"});
        if (!msgs.length) thread.append(empty("Henüz mesaj yok. İlk mesajı gönderebilirsin."));
        for (const msg of msgs) {
          const line = create("div", {class:msg.isMine ? "pickup-chat-message mine" : "pickup-chat-message other"});
          attach(line, node("strong", "", msg.isMine ? "Ben" : (mode === "mine" ? "Teslim noktası görevlisi" : "Başvuran")),
            node("p", "", msg.body), create("time", {datetime:msg.createdAtUtc || ""}, msg.createdAtUtc ? dt(msg.createdAtUtc) : "Tarih belirtilmedi"));
          thread.append(line);
        }
        area.append(thread);
        if (current.status === "Open" && msgs.length < 100) {
          const form = create("form", {class:"pickup-chat-compose"});
          const label = create("label", {}, "Mesaj (2–500 karakter)");
          const textarea = create("textarea", {name:"body", maxlength:"500", required:"required", rows:"3"});
          const submit = create("button", {type:"submit", class:"btn primary"}, "Mesaj gönder");
          label.append(textarea);
          const feedback = create("p", {role:"status",class:"cj-chat-feedback"});
          attach(form, label, submit, feedback);
          form.addEventListener("submit", async event => {
            event.preventDefault();
            if (submit.disabled) return;
            const body = textarea.value.trim();
            if (!validText(body)) return alert(new Error("Mesaj 2–500 karakter olmalı ve tek satırlık olmalıdır."));
            submit.disabled = textarea.disabled = true;
            feedback.textContent = "Mesaj gönderiliyor…";
            try {
              await writeOnce(`pickup-message:${id}`, () => request(`${BASE}/${id}/messages`, {method:"POST",body:{body}}));
              if (alive(n)) await showConversation(id, "Mesaj gönderildi.");
            } catch (err) {
              if (alive(n) && err.name !== "AbortError") feedback.textContent = err.message;
            } finally { submit.disabled = textarea.disabled = false; }
          });
          area.append(form);
        }
        if (current.status === "Open" && msgs.length >= 100)
          area.append(node("p", "warning", "Bu görüşme için 100 mesaj sınırına ulaşıldı."));
        if (mode === "mine" && current.status === "Open") {
          const close = button("Görüşmeyi kapat", async () => {
            if (!confirm("Bu görüşme kapatıldığında yeni mesaj gönderilemez ve tekrar açılamaz. Kapatılsın mı?")) return;
            if (close.disabled) return;
            close.disabled = true;
            try {
              await writeOnce(`pickup-close:${id}`, () => request(`${BASE}/${id}/close`,{method:"PATCH"}));
              if (alive(n)) await showConversation(id, "Görüşme kapatıldı.");
            } finally { close.disabled = false; }
          }, "danger");
          area.append(close);
        }
        motion?.(thread);
      } catch (err) {
        if (!alive(n)) return;
        area.replaceChildren(empty("Mesajlar veya güncel görüşme yetkisi alınamadı."),
          button("Görüşme listesine dön", () => showList(mode)));
        alert(err);
      }
    }

    await getPoints().catch(() => {});
    if (!host.isConnected) return;
    if (typeof initialPickupId === "string" && pointNames.has(initialPickupId)) await startForm(initialPickupId);
    else await showList("mine");
  }

  const api = Object.freeze({ statusOf, conversationsOf, messagesOf, validText, open });
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipPickupChat = api;
})(typeof window !== "undefined" ? window : null);
