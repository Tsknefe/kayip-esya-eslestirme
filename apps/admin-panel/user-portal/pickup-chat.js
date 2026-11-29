"use strict";
// Step 34.8.7: requester -> approved pickup-point chat. Never persist bearer tokens.
// This is a conventional server-authorized chat, NOT end-to-end encrypted messaging.
(function (root) {
  const BASE = "/api/v1/pickup-conversations";
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  const POLL_TIMEOUT = 8000;
  let sequence = 0;

  // API fields ending in AtUtc may lack the zone suffix when read from SQLite.
  function formatPickupUtc(value) {
    if (typeof value !== "string" || !value.trim()) return "—";
    const raw = value.trim();
    const normalized = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?$/.test(raw) ? raw + "Z" : raw;
    const date = new Date(normalized);
    return Number.isNaN(date.getTime()) ? "—" : date.toLocaleString("tr-TR", {dateStyle:"medium",timeStyle:"short",timeZone:"Europe/Istanbul"});
  }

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

  function mutationMetadata(item) {
    const result = {};
    if (Number.isInteger(item.revision) && item.revision >= 0 && item.revision <= 2147483647) result.revision = item.revision;
    for (const key of ["editedAtUtc", "deletedAtUtc"]) {
      if (item[key] === null || typeof item[key] === "string") result[key] = item[key];
    }
    return result;
  }

  function messagesOf(payload) {
    if (!Array.isArray(payload)) return [];
    return payload.filter(item => item && GUID.test(String(item.id || "")) &&
      typeof item.body === "string" && item.body.length <= 500 &&
      typeof item.isMine === "boolean").slice(0, 100).map(item => ({
        id: item.id, body: item.deletedAtUtc != null ? "" : item.body, isMine: item.isMine,
        createdAtUtc: item.createdAtUtc || null,
        ...mutationMetadata(item)
      }));
  }

  function validText(raw) {
    return typeof raw === "string" && raw.length >= 2 && raw.length <= 500 &&
      raw === raw.trim() && !/[\u0000-\u001F\u007F-\u009F]/.test(raw);
  }

  // Schedule the next read only after the current one settles; abort removes timers.
  function startPolling(tick, {alive, signal, visible = () => !root.document.hidden,
    setTimer = setTimeout, clearTimer = clearTimeout, delay = 3000,
    visibilityTarget = root?.document, immediate = false, timeout = POLL_TIMEOUT} = {}) {
    let stopped = false, timer, active, queued = false;
    const stop = () => {
      if (stopped) return;
      stopped = true;
      clearTimer(timer);
      active?.abort();
      signal?.removeEventListener("abort", stop);
      visibilityTarget?.removeEventListener("visibilitychange", onVisibility);
    };
    function schedule(ms) {
      if (stopped || signal?.aborted || !alive()) return stop();
      clearTimer(timer);
      if (!visibilityTarget || visible()) timer = setTimer(run, ms);
    }
    async function run() {
      if (stopped || signal?.aborted || !alive()) return stop();
      if (!visible()) return schedule(delay);
      if (active) { queued = true; return; }
      clearTimer(timer);
      active = new AbortController();
      const controller = active;
      const deadline = setTimer(() => controller.abort(), timeout);
      controller.signal.addEventListener("abort", () => clearTimer(deadline), {once:true});
      let next = delay;
      try { next = (await tick(controller.signal)) || delay; }
      catch { if (!controller.signal.aborted) next = 15000; }
      finally {
        const interrupted = controller.signal.aborted;
        controller.abort();
        active = null;
        const refresh = queued;
        queued = false;
        schedule(refresh ? 0 : interrupted ? delay : next);
      }
    }
    function onVisibility() {
      if (!visible()) {
        clearTimer(timer);
        active?.abort();
      } else stop.refresh();
    }
    stop.refresh = ({invalidate = false} = {}) => {
      if (active) {
        queued = true;
        if (invalidate) active.abort();
      } else schedule(0);
    };
    signal?.addEventListener("abort", stop, {once:true});
    visibilityTarget?.addEventListener("visibilitychange", onVisibility);
    schedule(immediate ? 0 : delay);
    return stop;
  }

  // Every field from the API enters the DOM via textContent, never innerHTML.
  async function open(host, ui, initialPickupId = null) {
    const { request, create, attach, node, button, section, empty, message, writeOnce, motion } = ui;
    const dt = formatPickupUtc;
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
        "Telefon, e-posta, açık adres veya kimlik bilgisi paylaşma. Mesajlar sunucuda saklanır; uçtan uca şifreli değildir. Açık görüşmeler otomatik yenilenir; arka planda bildirim gönderilmez."));
    panel.append(intro);
    const tabs = create("div", {class:"pickup-chat-tabs"});
    const mineTab = button("Görüşmelerim", () => showList("mine"));
    const staffTab = button("Görevli gelen kutusu", () => showList("assigned"));
    mineTab.hidden = ui.staffMode === true;
    staffTab.hidden = ui.staffMode !== true;
    attach(tabs, mineTab, staffTab);
    const area = create("div", {class:"pickup-chat-area"});
    attach(panel, tabs, area);
    host.append(panel);
    let mode = "mine";
    let revision = 0;
    const alive = (n) => host.isConnected && panel.isConnected && !ui.signal?.aborted && n === revision;
    let stopPolling = () => {};
    const reset = () => { stopPolling(); area.replaceChildren(); return ++revision; };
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
      mode = ui.staffMode === true ? "assigned" : "mine";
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
        area.append(button("Listeyi yenile", () => showList(mode)));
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

    async function startForm(preselectedId = null, onCancel = null) {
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
        const cancel = button("Vazgeç", () => { if (!alive(n)) return; return typeof onCancel === "function" ? onCancel() : showList("mine"); });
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
        const msgs = root.KayipCampusTrust.messageSnapshot(messagesOf(rawMessages));
        area.replaceChildren();
        const top = create("div", {class:"pickup-chat-heading"});
        const title = create("h3", {tabindex:"-1"}, pointNames.get(current.pickupLocationId) || "Teslim noktası");
        const tools = create("div", {class:"cj-pickup-heading-actions"});
        attach(tools, button("Geri", () => showList(mode)),
          button("Yenile", () => mutationOpen ? stopPolling.refresh() : refresh(AbortSignal.timeout(POLL_TIMEOUT))));
        attach(top, title, tools);
        area.append(top);
        title.focus();
        if (notice) area.append(create("p", {role:"status"}, notice));
        const stateLine = node("p", "muted", current.status === "Closed" ?
          "Görüşme kapalıdır. Eski mesajlar okunabilir; yeni mesaj gönderilemez." :
          "Görüşme açık. Mesajlar yaklaşık 3 saniyede bir güncellenir.");
        const live = create("p", {class:"cj-chat-live",role:"status","aria-live":"polite"});
        attach(area,stateLine,live);
        area.append(node("p", "cj-pickup-status", mode === "mine" ? "Başvuran görünümü" : "Görevli görünümü"));
        const thread = create("div", {class:"pickup-chat-thread", role:"log", "aria-live":"polite"});
        let known = msgs, busy = false, reading = false, writeRevision = 0;
        let mutationOpen = current.status === "Open";
        let composer, closeControl;
        const displayed = new WeakMap();
        const noMessages = empty("Henüz mesaj yok. İlk mesajı gönderebilirsin.");
        function renderMessages(items) {
          const atBottom = thread.scrollHeight - thread.scrollTop - thread.clientHeight < 40;
          const previousTop = thread.scrollTop;
          noMessages.remove();
          root.KayipCampusTrust.reconcile(thread, items, (msg, previous) => {
            const old = displayed.get(previous);
            const current = old && (old.message.revision ?? 0) > (msg.revision ?? 0) ? old.message : msg;
            if (old?.editor?.observe(current, mutationOpen && current.isMine)) return previous;
            if (old && old.writable === mutationOpen && !old.editor?.blocked &&
                JSON.stringify(old.message) === JSON.stringify(current)) return previous;
            return renderMessage(current);
          });
          if (!items.length) thread.append(noMessages);
          thread.scrollTop = atBottom ? thread.scrollHeight : previousTop;
        }
        function revokeAccess() {
          mutationOpen = false;
          reset();
          area.append(empty("Görüşmeye artık erişilemiyor."), button("Görüşme listesine dön", () => showList(mode)));
        }
        function renderMessage(msg) {
          const line = create("div", {class:msg.isMine ? "pickup-chat-message mine" : "pickup-chat-message other"});
          const removed = msg.deletedAtUtc != null;
          line.tabIndex = -1;
          attach(line, node("strong", "", msg.isMine ? "Ben" : (mode === "mine" ? "Teslim noktası görevlisi" : "Başvuran")),
            node("p", removed ? "message-deleted-text" : "", removed ? "Bu mesaj silindi." : msg.body),
            create("time", {datetime:msg.createdAtUtc || ""}, msg.createdAtUtc ? dt(msg.createdAtUtc) : "Tarih belirtilmedi"));
          const editor = root.KayipMessageMutation?.decorate(line,msg,{own:msg.isMine,open:mutationOpen,
            base:`${BASE}/${id}/messages`,claim:false,request,
            alive:()=>alive(n) && line.isConnected && mutationOpen,
            acquire:()=>{if(busy || !mutationOpen) return false;busy=true;++writeRevision;return true;},
            release:()=>{busy=false;stopPolling.refresh?.({invalidate:true});},
            onUnavailable:revokeAccess,
            onUpdated:(updated, saved = true)=>{
              const normalized = messagesOf([updated])[0];
              if (!normalized) throw new Error("Mesaj yanıtı geçersiz.");
              known = known.map(item => item.id === msg.id ? normalized : item);
              const next = renderMessage(normalized);
              next.dataset.syncId = msg.id;
              line.replaceWith(next);
              if (saved) live.textContent = normalized.deletedAtUtc != null ? "Mesaj silindi." : "Mesaj güncellendi.";
              next.focus({preventScroll:true});
            }
          });
          displayed.set(line, {message:msg, writable:mutationOpen, editor});
          return line;
        }
        async function refresh(signal) {
          if (!alive(n) || reading || busy) return;
          reading = true;
          const epoch = writeRevision;
          try {
            const [record, rawMessages] = await Promise.all([
              request(`${BASE}/${id}`, {signal}), request(`${BASE}/${id}/messages`, {signal})
            ]);
            if (!alive(n) || signal?.aborted || busy || epoch !== writeRevision) return;
            const next = conversationsOf([record])[0];
            if (!next || next.id !== id || !Array.isArray(rawMessages)) throw new Error("Görüşme yanıtı geçersiz.");
            const items = root.KayipCampusTrust.messageSnapshot(messagesOf(rawMessages));
            const oldIds = new Set(known.map(item => item.id));
            const incoming = items.filter(item => !item.isMine && !oldIds.has(item.id)).length;
            mutationOpen = mutationOpen && next.status === "Open";
            renderMessages(items);
            known = items;
            if (incoming) live.textContent = incoming + " yeni mesaj geldi.";
            else if (live.dataset.error) live.textContent = "Bağlantı yeniden kuruldu.";
            delete live.dataset.error;
            if (!mutationOpen) {
              stateLine.textContent = "Görüşme kapalıdır. Eski mesajlar okunabilir; yeni mesaj gönderilemez.";
              composer?.remove(); closeControl?.remove(); stopPolling();
            } else if (items.length >= 100) {
              composer?.remove();
              stateLine.textContent = "Bu görüşme için 100 mesaj sınırına ulaşıldı.";
            }
          } catch (err) {
            if (!alive(n) || signal?.aborted || err.name === "AbortError") return;
            if (err.status === 403 || err.status === 404) {
              revokeAccess();
              return;
            }
            live.dataset.error = "true";
            live.textContent = "Güncelleme başarısız; yeniden denenecek.";
            return 15000;
          } finally { reading = false; }
        }
        renderMessages(msgs);
        area.append(thread);
        thread.scrollTop = thread.scrollHeight;
        if (current.status === "Open" && msgs.length < 100) {
          const form = create("form", {class:"pickup-chat-compose"});
          composer = form;
          const label = create("label", {}, "Mesaj (2–500 karakter)");
          const textarea = create("textarea", {name:"body", maxlength:"500", required:"required", rows:"3"});
          const submit = create("button", {type:"submit", class:"btn primary"}, "Mesaj gönder");
          label.append(textarea);
          const feedback = create("p", {role:"status",class:"cj-chat-feedback"});
          attach(form, label, submit, feedback);
          form.addEventListener("submit", async event => {
            event.preventDefault();
            if (submit.disabled || busy || !alive(n) || !mutationOpen) return;
            const body = textarea.value.trim();
            if (!validText(body)) return alert(new Error("Mesaj 2–500 karakter olmalı ve tek satırlık olmalıdır."));
            busy = true; ++writeRevision;
            submit.disabled = textarea.disabled = true;
            feedback.textContent = "Mesaj gönderiliyor…";
            try {
              await writeOnce(`pickup-message:${id}`, () => request(`${BASE}/${id}/messages`, {method:"POST",body:{body}}));
              if (alive(n)) await showConversation(id, "Mesaj gönderildi.");
            } catch (err) {
              if (alive(n) && err.name !== "AbortError") feedback.textContent = err.message;
            } finally { busy = false; submit.disabled = textarea.disabled = false; }
          });
          area.append(form);
        }
        if (current.status === "Open" && msgs.length >= 100)
          area.append(node("p", "warning", "Bu görüşme için 100 mesaj sınırına ulaşıldı."));
        if (mode === "mine" && current.status === "Open") {
          const close = button("Görüşmeyi kapat", async () => {
            if (!confirm("Bu görüşme kapatıldığında yeni mesaj gönderilemez ve tekrar açılamaz. Kapatılsın mı?")) return;
            if (close.disabled || busy || !alive(n) || !mutationOpen) return;
            busy = true; ++writeRevision;
            close.disabled = true;
            try {
              await writeOnce(`pickup-close:${id}`, () => request(`${BASE}/${id}/close`,{method:"PATCH"}));
              if (alive(n)) await showConversation(id, "Görüşme kapatıldı.");
            } finally { busy = false; close.disabled = false; }
          }, "danger");
          closeControl = close;
          area.append(close);
        }
        if (current.status === "Open")
          stopPolling = startPolling(refresh, {alive:()=>alive(n),signal:ui.signal});
        motion?.(thread);
      } catch (err) {
        if (!alive(n)) return;
        area.replaceChildren(empty("Mesajlar veya güncel görüşme yetkisi alınamadı."),
          button("Görüşme listesine dön", () => showList(mode)));
        alert(err);
      }
    }

    await getPoints().catch(() => {});
    if (!alive(revision)) return;
    if (typeof initialPickupId === "string" && pointNames.has(initialPickupId)) await startForm(initialPickupId, ui.returnToMap);
    else await showList(ui.staffMode ? "assigned" : "mine");
  }

  const api = Object.freeze({ statusOf, conversationsOf, messagesOf, validText, startPolling, open, formatPickupUtc });
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipPickupChat = api;
})(typeof window !== "undefined" ? window : null);
