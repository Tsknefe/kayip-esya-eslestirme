"use strict";
// Preview-only: JWT can survive a reload in tab-scoped sessionStorage on loopback. No production persistence.
// The authenticated user's own reports are the ONLY source IDs passed to matches.
(() => {
  const API = "http://127.0.0.1:5080";
  const $ = (id) => document.getElementById(id);
  const journey = window.KayipCampusJourney;
  const core = window.KayipCampusCore;
  const trust = window.KayipCampusTrust;
  const previewSession = window.KayipPreviewSession;
  function loginModeOf(search) {
    const modes = new URLSearchParams(search).getAll("mode");
    return modes.length === 1 && ["staff", "student"].includes(modes[0]) ? modes[0] : "normal";
  }
  const loginMode = loginModeOf(window.location.search);
  const staffMode = loginMode === "staff";
  const studentMode = loginMode === "student";
  const sessionScope = staffMode ? "staff" : studentMode ? "student" : "portal";
  let writeOnce = trust.createWriteGate();
  const claimTriggers = new WeakMap();
  const claimPanels = new WeakMap();
  const startPolling = window.KayipPickupChat.startPolling;
  // Ephemeral per-session retry identities; never saved in browser storage.
  const pendingClaimMessageIds = new Map();
  let reportDraft, reportWrite;
  let view = new AbortController();
  let badgeRevision = 0;
  const state = { token: "", user: null, page: "home", reports: [], sent: [], received: [] };
  const create = (tag, attrs = {}, content = undefined) => {
    const el = document.createElement(tag);
    for (const [k,v] of Object.entries(attrs)) {
      if (k === "class") el.className = v;
      else if (k === "type") el.type = v;
      else el.setAttribute(k, String(v));
    }
    if (content !== undefined) el.textContent = String(content);
    return el;
  };
  const attach = (parent, ...children) => { for (const item of children) if (item != null) parent.append(item); return parent; };
  const node = (tag, cl, text) => create(tag, {class:cl}, text);
  const clear = el => el.replaceChildren();
  const val = (v, fallback = "—") => v == null || v === "" ? fallback : String(v);
  const dt = v => { const n = new Date(v); return Number.isNaN(n.getTime()) ? "—" : n.toLocaleString("tr-TR", {dateStyle:"medium",timeStyle:"short"}); };
  const pct = n => typeof n === "number" && Number.isFinite(n) ? "%"+(n*100).toFixed(1) : "—";
  const scrollMotion = () => matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth";
  let pendingPhotoDeletion, pendingReportStatus;
  const photoOperations = new Map();
  const photoControlsByReport = new Map();
  const photoBusyMessage = "Bu ilan için başka bir fotoğraf işlemi sürüyor.";
  const clearNotice = () => { $("notice").className=""; $("notice").textContent=""; };
  const noticeTimer = core.createNoticeTimer(clearNotice);
  const message = (s, error=false, autoDismiss=false, scroll=true) => {
    const n=$("notice");
    n.textContent=s;
    n.className="show"+(error?" error":"");
    if (scroll) n.scrollIntoView({block:"nearest",behavior:scrollMotion()});
    noticeTimer.show(!error && autoDismiss);
  };
  const hideMessage=()=>{noticeTimer.clear();clearNotice();};
  const statusNames = {Active:"Aktif",Resolved:"Çözüldü",Cancelled:"İptal",Pending:"Beklemede",Approved:"Onaylandı",Rejected:"Reddedildi",Delivered:"Teslim edildi"};
  function button(label, fn, kind="secondary") {
    const b = create("button", {class:"btn " + kind, type:"button"}, label);
    b.addEventListener("click", async () => {
      try { await fn(); }
      catch (error) { if (b.isConnected && error.name !== "AbortError") message(error.message, true); }
    });
    return b;
  }
  const badge = (value) => node("span","badge "+String(value).toLowerCase(),statusNames[value] || (value==="Lost"?"Kayıp":value==="Found"?"Bulunan":String(value)));

  // Compatibility for Android WebView versions below 116.
  function combineAbortSignals(signals) {
    if (typeof AbortSignal.any === "function") {
      return AbortSignal.any(signals);
    }

    const controller = new AbortController();
    const listeners = [];

    const cleanup = () => {
      for (const [signal, listener] of listeners) {
        signal.removeEventListener("abort", listener);
      }
      listeners.length = 0;
    };

    const abortFrom = (signal) => {
      cleanup();
      controller.abort(signal.reason);
    };

    for (const signal of signals) {
      if (signal.aborted) {
        abortFrom(signal);
        return controller.signal;
      }
    }

    for (const signal of signals) {
      const listener = () => abortFrom(signal);
      listeners.push([signal, listener]);
      signal.addEventListener("abort", listener, {once:true});
    }

    return controller.signal;
  }

  async function request(path, {method="GET",body,form,signal}={},
    scope = state.token && !path.startsWith("/api/v1/auth/") ? view.signal : null) {
    const token = state.token;
    const checkCurrent = () => {
      if (token !== state.token) throw new DOMException("Oturum değişti.", "AbortError");
      scope?.throwIfAborted();
      signal?.throwIfAborted();
    };
    checkCurrent();
    // Navigation cancels reads. A submitted write can still finish on the server.
    const readScope = method === "GET" && scope;
    const fetchSignal = readScope && signal ? combineAbortSignals([readScope, signal]) : (readScope || signal || undefined);
    const headers = {"Accept":"application/json"};
    if (state.token) headers.Authorization = "Bearer " + state.token;
    if (body !== undefined) headers["Content-Type"]="application/json; charset=utf-8";
    let response;
    try { response = await fetch(API+path,{method,headers,signal:fetchSignal,body:form ?? (body === undefined ? undefined : JSON.stringify(body)),credentials:"omit",cache:"no-store",referrerPolicy:"no-referrer"}); }
    catch {
      checkCurrent();
      throw new Error("API bağlantısı kurulamadı. Yerel API çalışıyor mu?");
    }
    checkCurrent();
    if (!response.ok) {
      if (response.status === 401 && token) {
        logout();
        message("Oturum süresi doldu; tekrar giriş yapın.", true);
        throw new DOMException("Oturum sona erdi.", "AbortError");
      }
      const data = await response.json().catch(()=>({}));
      checkCurrent();
      let reason = typeof data.message === "string" ? data.message : (typeof data.title==="string" ? data.title : "HTTP "+response.status);
      if (response.status === 401 && !token &&
          ["/api/v1/auth/token", "/api/v1/auth/student-token"].includes(path)) {
        // Same response for wrong password, unknown, pending and rejected accounts.
        reason = "Giriş yapılamadı. Giriş bilgilerinizi ve hesap türünü kontrol edip tekrar deneyin.";
      }
      if (response.status===403) reason="Bu işlem için erişim izniniz yok.";
      if (response.status===409) reason=path.includes("/identity") ? (typeof data.message === "string" ? data.message : "İlanın son sürümü değişti.") : path.includes("/photo/share/") ? (typeof data.message==="string" ? data.message : "Paylaşım güvenlik kontrolü nedeniyle reddedildi.") : "İşlem çakışması: kayıt zaten var veya durumu değişti.";
      if (response.status===429) reason="Çok fazla istek yapıldı; daha sonra tekrar deneyin.";
      const existingPhoto = response.status === 409 && method === "POST" &&
        /^\/api\/v1\/reports\/[^/]+\/photo\/\?autoRecognize=(true|false)$/.test(path) &&
        data.message === "Bu bildirim icin bir fotograf zaten var. Once silmelisin.";
      const error = new Error(existingPhoto ? "Bu ilanda zaten bir fotoğraf var. Mevcut fotoğrafı korumak için yeniden yükleme yapılmadı." : reason);
      error.status = response.status;
      if (existingPhoto) error.code = "PHOTO_ALREADY_EXISTS";
      throw error;
    }
    if (response.status===204)return null;
    const data = await response.json();
    checkCurrent();
    return data;
  }
  async function refreshNotificationBadge(signal) {
    if (!state.token || !window.KayipNotifications) return;
    const tokenAtStart = state.token;
    const revision = ++badgeRevision;
    try {
      const payload = await request("/api/v1/notifications/unread-count", {signal}, null);
      if (tokenAtStart !== state.token || revision !== badgeRevision) return;
      const unread = window.KayipNotifications.unreadCountOf(payload);
      window.KayipNotifications.setBell($("notification-bell"), $("notification-count"), unread);
      const count = $("content").querySelector('.cj-stat-card[data-kind="notification"] dd');
      if (count && count.textContent !== String(unread)) count.textContent = String(unread);
    } catch (error) {
      if (error.name === "AbortError" || tokenAtStart !== state.token || revision !== badgeRevision) return;
      return 15000;
    }
  }
  function formValues(form) {return Object.fromEntries(new FormData(form).entries());}
  const registration = window.KayipRegistration;
  let registrationDocs = null, registrationLoad = null, registrationBusy = false;
  function refreshRegistrationSubmit() {
    $("registration-submit").disabled = registrationBusy || !registrationDocs ||
      !$("registration-privacy-check").checked || !$("registration-terms-check").checked;
  }
  function clearRegistrationDocuments() {
    registrationLoad?.abort();
    registrationLoad = null;
    registrationDocs = null;
    $("registration-privacy-check").checked = false;
    $("registration-terms-check").checked = false;
    $("registration-legal-fields").disabled = true;
    $("registration-legal-fields").hidden = true;
    $("registration-legal-fields").querySelectorAll("details").forEach(d=>d.open=false);
    for (const id of ["registration-privacy-text", "registration-terms-text", "registration-privacy-version", "registration-terms-version"]) $(id).textContent = "";
    $("registration-form-status").textContent = "";
    $("registration-retry").hidden = true;
    refreshRegistrationSubmit();
  }
  async function loadRegistrationDocuments() {
    clearRegistrationDocuments();
    const controller = new AbortController();
    registrationLoad = controller;
    $("registration-form-status").textContent = "Hukuki belgeler yükleniyor…";
    try {
      const data = await request("/api/v1/auth/student-registration-documents", {signal:controller.signal}, null);
      if (registrationLoad !== controller || $("register-form").hidden) return;
      registrationDocs = registration.documentsOf(data);
      $("registration-privacy-text").textContent = registrationDocs.privacyNotice.text;
      $("registration-terms-text").textContent = registrationDocs.terms.text;
      $("registration-privacy-version").textContent = "Sürüm: " + registrationDocs.privacyNotice.version;
      $("registration-terms-version").textContent = "Sürüm: " + registrationDocs.terms.version;
      $("registration-legal-fields").hidden = false;
      $("registration-legal-fields").disabled = false;
      $("registration-form-status").textContent = "Belgeler inceleme taslağıdır. Bu kayıt akışı yalnızca geliştirme testi içindir; gerçek kişisel veri girmeyin.";
    } catch (err) {
      if (registrationLoad !== controller || controller.signal.aborted) return;
      $("registration-form-status").textContent = err.status === 503
        ? "Yeni kayıtlar şu anda kapalı. Mevcut hesabınızla giriş yapabilirsiniz."
        : "Hukuki belgeler yüklenemedi. Kayıt göndermek için tekrar deneyin.";
      $("registration-retry").hidden = false;
    } finally {
      if (registrationLoad === controller) refreshRegistrationSubmit();
    }
  }
  function setAuth(register) {
    if (registrationBusy) return;
    register = !staffMode && register;
    $("tab-register").classList.toggle("active",register);
    $("tab-login").classList.toggle("active",!register);
    $("tab-login").setAttribute("aria-pressed",String(!register));
    $("tab-register").setAttribute("aria-pressed",String(register));
    if (!staffMode) $("login-heading").textContent = studentMode
      ? (register ? "Öğrenci başvurusu" : "Öğrenci girişi")
      : (register ? "Normal kullanıcı kaydı" : "Normal kullanıcı girişi");
    $("register-form").hidden = !register;
    $("login-form").hidden = register;
    hideMessage();
    if (register) {
      $("login-form").reset();
      loadRegistrationDocuments();
    } else {
      $("register-form").reset();
      clearRegistrationDocuments();
    }
  }
  function showPortalUser() {
    $("identity").textContent = state.user.displayName;
    $("logout").hidden = false;
    $("notification-bell").hidden = false;
    $("auth-view").hidden = true;
    $("workspace").hidden = false;
  }
  async function signin(identifier, password) {
    const path = studentMode
      ? "/api/v1/auth/student-token"
      : "/api/v1/auth/token";

    const body = studentMode
      ? {studentNumber:identifier,password}
      : {email:identifier,password};

    const res = await request(path,{method:"POST",body});
    state.token = res.accessToken;
    try {
      state.user = await request("/api/v1/auth/me");
      if (state.user.isStudent !== studentMode) {
        const error = new Error("Bu hesap için doğru giriş türünü seçin.");
        error.status = 403;
        throw error;
      }
      if (staffMode) await request("/api/v1/pickup-conversations/assigned", {}, null);
      previewSession?.save(sessionScope, state.token);
      showPortalUser();
      await goto("home", {focus:true});
      if (state.token && state.user) window.scrollTo({top:0, behavior:"instant"});
    } catch (error) {
      logout();
      throw error;
    }
  }
  async function restoreLocalPreviewSession() {
    const savedToken = previewSession?.read(sessionScope);
    if (!savedToken) return;
    state.token = savedToken;
    try {
      // The backend is authoritative. An expired/revoked token never opens the UI.
      state.user = await request("/api/v1/auth/me");
      if (state.user.isStudent !== studentMode) {
        const error = new Error("Bu hesap için doğru giriş türünü seçin.");
        error.status = 403;
        throw error;
      }
      if (staffMode) await request("/api/v1/pickup-conversations/assigned", {}, null);
      if (state.token !== savedToken) return;
      showPortalUser();
      await goto("home");
    } catch (error) {
      // 401 already calls logout(), which clears the preview storage.
      // Keep the stored token on a transient API outage for the next reload.
      if (error.status === 403 && state.token === savedToken) {
        logout();
        message("Bu giriş türü için erişim yetkiniz bulunmuyor.", true);
        return;
      }
      if (state.token === savedToken) {
        state.token = "";
        state.user = null;
        if (error.name !== "AbortError")
          message("Kaydedilen oturum doğrulanamadı. API bağlantısını kontrol edin.", true);
      }
    }
  }
  function logout(){pendingPhotoDeletion=undefined;pendingReportStatus=undefined;previewSession?.clear(sessionScope);clear($("content"));writeOnce=trust.createWriteGate();pendingClaimMessageIds.clear();reportDraft=undefined;reportWrite=undefined;resetView();journey?.closeNavigation();state.page="home";state.token="";state.user=null;state.reports=[];state.sent=[];state.received=[];$("identity").textContent="Giriş yapılmadı";$("logout").hidden=true;$("notification-bell").hidden=true;$("notification-count").hidden=true;$("notification-count").textContent="0";$("workspace").hidden=true;$("auth-view").hidden=false;$("login-form").reset();journey?.welcome();}
  const section = title => attach(node("section","panel"),node("h2","",title));
  const empty = text => node("div","empty",text);
  let quickChatScope;
  function closeQuickChat(restoreFocus = false) {
    quickChatScope?.abort();
    quickChatScope = undefined;
    const shell = $("quick-chat-shell"), launch = $("quick-chat-launch");
    if (!shell || !launch) return;
    shell.hidden = true;
    $("quick-chat-content").replaceChildren();
    launch.setAttribute("aria-expanded","false");
    if (restoreFocus && !launch.hidden) launch.focus();
  }
  async function toggleQuickChat() {
    if (!state.token || state.page === "pickup-chat") return;
    const shell = $("quick-chat-shell"), launch = $("quick-chat-launch");
    if (!shell.hidden) return closeQuickChat(true);
    const controller = new AbortController();
    quickChatScope = controller;
    const scope = controller.signal;
    shell.hidden = false;
    launch.setAttribute("aria-expanded","true");
    $("quick-chat-close").focus();
    const host = $("quick-chat-content");
    const scopedRequest = (path, options) => request(path, options, scope);
    const scopedMessage = (text, error) => {
      if (!scope.aborted) {
        const status = $("quick-chat-status");
        status.textContent = text;
        status.classList.toggle("error", !!error);
      }
    };
    $("quick-chat-status").textContent = "";
    try {
      await window.KayipPickupChat.open(host, {request:scopedRequest,create,attach,node,button,section,
        empty,message:scopedMessage,dt,writeOnce,signal:scope,staffMode});
    } catch (error) { if (!scope.aborted) scopedMessage(error.message,true); }
  }
  function resetView() {
    closeQuickChat();
    view.abort();
    view = new AbortController();
    const previous = $("content");
    const content = previous.cloneNode(false);
    previous.replaceWith(content);
    journey?.stop();
    window.KayipCampusMap?.dispose();
    if (state.recognition) {
      const recognition = state.recognition;
      state.recognition = null;
      try { recognition.abort(); } catch { /* Recognition may already have ended. */ }
    }
    window.speechSynthesis?.cancel();
    return content;
  }

  async function goto(page, {focus = false, notice, noticeError = false, pickupLocationId = null, campusPlace = ""} = {}) {
    if (staffMode && page !== "privacy") page = "pickup-chat";
    const content = resetView();
    const scope = view.signal;
    const scopedRequest = (path, options) => request(path, options, scope);
    const scopedMessage = (...args) => { if (!scope.aborted) message(...args); };
    const scopedGoto = (...args) => { if (!scope.aborted) return goto(...args); };
    hideMessage();
    state.page = page;
    if ($("quick-chat-launch")) $("quick-chat-launch").hidden = staffMode || page === "pickup-chat";
    for (const b of document.querySelectorAll("[data-page]")) {
      const current = b.dataset.page === page;
      b.classList.toggle("active", current);
      if (current) b.setAttribute("aria-current", "page");
      else b.removeAttribute("aria-current");
    }
    const heading = document.querySelector("#workspace .heading");
    const title = heading.querySelector("h1");
    heading.dataset.portalPage = page;
    title.textContent = page === "home" ? "Kampüste bugün" :
      document.querySelector('#section-nav [aria-current="page"]').textContent;
    journey?.closeNavigation();
    if (focus) title.focus();
    journey?.transitionHeading(heading);
    const startBadgePoll = () => startPolling(refreshNotificationBadge,
      {alive:() => !!state.token, signal:scope, immediate:page !== "home"});
    const badgePoll = page === "home" ? null : startBadgePoll();
    const ui = {request:scopedRequest,create,attach,node,button,section,empty,message:scopedMessage,dt,writeOnce,motion:journey?.settle,signal:scope,staffMode,returnToMap:page === "pickup-chat" && pickupLocationId ? () => scopedGoto("map",{focus:true}) : undefined};
    try {
      if (page === "home") await home(content);
      else if (page === "mine") await mine(content);
      else if (page === "create") await newReport(content);
      else if (page === "search") await search(content);
      else if (page === "claims") await claims(content);
      else if (page === "notifications") await window.KayipNotifications.open(content,{...ui,goto:scopedGoto,refreshBadge:() => badgePoll.refresh({invalidate:true})});
      else if (page === "map") await campusMap(content, campusPlace);
      else if (page === "pickup-chat") await window.KayipPickupChat.open(content,ui,pickupLocationId);
      else if (page === "privacy") await privacy(content);
    } catch (error) {
      if (error.name !== "AbortError") scopedMessage(error.message, true);
    }
    if (scope.aborted) return;
    if (page === "home") startBadgePoll();
    if (notice) { message(notice, noticeError, !noticeError); journey?.settle($("notice")); }
  }
  // Decorative SVG icons are assembled with DOM APIs; no HTML injection.
  function overviewIcon(kind, extraClass = "") {
    const strokes = {
      report: "M5 4.5h9l5 5v10H5z M14 4.5v5h5 M8 13h8 M8 16h6",
      sent: "M4 12.5 20 4l-4.5 16-3.4-6.3L4 12.5z M12.1 13.7 20 4",
      received: "M4 5h16v12H4z M4 13h5l2 3h2l2-3h5 M8 9h8",
      notification: "M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9 M10 20h4",
      headphones: "M4 13v-2a8 8 0 0 1 16 0v2 M4 12h3a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z M20 12h-3a2 2 0 0 0-2 2v4a2 2 0 0 0 2 2h1a2 2 0 0 0 2-2z",
      phone: "M7 3h10v18H7z M10 6h4 M11 18h2",
      bag: "M5 8h14l1 13H4z M9 8V6a3 3 0 0 1 6 0v2",
      wallet: "M4 6h16v14H4z M4 6l12-3v3 M20 11h-6v5h6 M16 13.5h.1",
      key: "M14 5a5 5 0 1 1-4 8l-7 7v-4l5-5a5 5 0 0 1 6-6z M15 8h.1",
      book: "M4 5h6a2 2 0 0 1 2 2v13a4 4 0 0 0-3-2H4z M20 5h-6a2 2 0 0 0-2 2v13a4 4 0 0 1 3-2h5z",
      box: "M4 7l8-4 8 4v10l-8 4-8-4z M4 7l8 4 8-4 M12 11v10",
      search: "M10 4a6 6 0 1 0 0 12 6 6 0 0 0 0-12z M14.5 14.5 20 20"
    };
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("fill", "none");
    svg.setAttribute("stroke", "currentColor");
    svg.setAttribute("stroke-width", "1.7");
    svg.setAttribute("stroke-linecap", "round");
    svg.setAttribute("stroke-linejoin", "round");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");
    svg.setAttribute("class", "cj-overview-icon " + extraClass);
    const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
    path.setAttribute("d", strokes[kind] || strokes.report);
    svg.append(path);
    return svg;
  }

  async function home(el) {
    const unreadCount = request("/api/v1/notifications/unread-count").catch(error => {
      if (error.name === "AbortError") throw error;
      return null;
    });
    const [mine, sent, received, notifications] = await Promise.all([
      request("/api/v1/reports/mine"), request("/api/v1/claims/mine"),
      request("/api/v1/claims/received"), unreadCount
    ]);
    if (!el.isConnected) return;
    state.reports = mine;
    state.sent = sent;
    state.received = received;
    const data = core.overview(mine, sent, received, notifications?.unreadCount);
    if (notifications) window.KayipNotifications.setBell($("notification-bell"), $("notification-count"),
      window.KayipNotifications.unreadCountOf(notifications));
    const main = create("section", {class:"cj-overview cj-core", "aria-label":"Hesap özeti"});
    const summary = create("div", {class:"cj-overview-summary"});
    const links = create("div", {class:"actions cj-quick"});
    attach(links, button("Yeni ilan oluştur", () => goto("create", {focus:true}), "primary"),
      button("İlan ara", () => goto("search", {focus:true})));
    const records = create("dl", {class:"cj-ledger"});
    for (const [label, value, page, kind] of [
      ["Aktif ilanlar", data.active, "mine", "report"],
      ["Gönderilen talepler", data.sent, "claims", "sent"],
      ["Alınan talepler", data.received, "claims", "received"],
      ["Okunmamış bildirimler", data.unread, "notifications", "notification"]
    ]) {
      const stat = create("div", {class:"cj-stat-card", "data-kind":kind});
      const name = create("dt");
      const action = button(label, () => goto(page, {focus:true}));
      action.prepend(overviewIcon(kind));
      name.append(action);
      attach(stat, name, node("dd", "", value === null ? "Alınamadı" : value));
      records.append(stat);
    }
    attach(summary, links, records);
    const side = create("div", {class:"cj-overview-side"});
    if (journey) side.append(journey.strip("Kampüs rotası",
      "İlan, eşleşme ve teslim işlemlerine buradan ulaş."));
    if (data.activity.length) {
      const list = create("ol", {class:"cj-activity"});
      for (const event of data.activity) {
        const kind = event.page === "mine" ? "report" :
          event.label.includes("gönderdin") ? "sent" : "received";
        const entry = create("li", {class:"cj-activity-item", "data-kind":kind});
        const badge = create("span", {class:"cj-activity-symbol", "aria-hidden":"true"});
        badge.append(overviewIcon(kind));
        const info = create("div", {class:"cj-activity-copy"});
        attach(info, create("time", {datetime:event.date}, dt(event.date)),
          button(event.label, () => goto(event.page, {focus:true})));
        attach(entry, badge, info);
        list.append(entry);
      }
      attach(side, node("h2", "", "Son hareketler"), list);
    }
    attach(main, summary, side);
    el.append(main);
    journey?.settle(main);
  }

  async function campusMap(el, initialPlace) {
    if (!window.KayipCampusMap) throw new Error("Harita modülü bulunamadı.");
    const panel = create("section", {class:"cj-core cj-map"});
    const intro = node("p", "muted", "Gerçek OpenStreetMap haritasında onaylı teslim noktaları ve yalnızca yaklaşık koordinatı işaretlenmiş ilanlar gösterilir.");
    const status = create("p", {role:"status",class:"cj-inline-status"}, "Konumlar yükleniyor…");
    attach(panel, intro, status);
    el.append(panel);
    const [points, reports] = await Promise.allSettled([
      request("/api/v1/pickup-locations/"), request("/api/v1/reports/map-pins")
    ]);
    if (!el.isConnected) return;
    const locations = points.status === "fulfilled" ? window.KayipCampusMap.publicLocations(points.value) : [];
    const pins = reports.status === "fulfilled" ? window.KayipCampusMap.publicReportPins(reports.value) : [];
    const incomplete = points.status === "rejected" || reports.status === "rejected";
    const count = create("p", {class:"cj-map-summary",role:"status","aria-live":"polite"});
    status.textContent = incomplete ?
      "Bazı harita verileri alınamadı; yalnızca doğrulanabilen kayıtlar görüntüleniyor." :
      locations.length + pins.length === 0 ?
      "Henüz yaklaşık koordinatı olan ilan veya onaylı teslim noktası yok. İstersen kampüsü işaretsiz olarak haritada inceleyebilirsin." : "";
    const list = create("div", {id:"campus-location-list",class:"cj-map-list"});
    const map = create("div", {id:"campus-location-map",class:"campus-map cj-campus-map",role:"region",
      "aria-label":"Kayıp, bulunan ve teslim noktaları haritası"});
    map.hidden = true;
    let mapView;
    const directory = window.KayipCampusDirectory;
    const lookup = create("form", {class:"cj-campus-directory"});
    const search = create("input", {id:"campus-directory-search", list:"campus-directory-names", maxlength:"140"});
    const label = create("label", {for:search.id}, "Kampüs konumu veya eski adı");
    const names = create("datalist", {id:"campus-directory-names"});
    for (const name of directory.names) names.append(create("option",{value:name}));
    const find = create("button", {type:"submit", class:"btn secondary"}, "Kampüs dizininde ara");
    const directoryStatus = create("p", {role:"status",class:"muted"});
    let directoryPoint = null;
    const center = button("Kampüs haritasında göster", () => {
      if (!directoryPoint) return;
      if (map.hidden) mapButton.click();
      mapView?.focus(directoryPoint);
    });
    center.hidden = true;
    function lookupPlace() {
      const place = directory.find(search.value);
      directoryPoint = place?.point ?? null;
      center.hidden = !directoryPoint;
      directoryStatus.textContent = place
        ? [place.name, place.historical ? "Tarihî ad. Aynı bina olduğu doğrulanmadı." : "", place.note,
           place.point ? "" : "İşaret ekleyeceksen ilanında konumu elle seç ve doğrula."].filter(Boolean).join(" · ")
        : "Bu ad dizinde doğrulanamadı. Konumu ilanında elle doğrula.";
    }
    lookup.addEventListener("submit", event => { event.preventDefault(); lookupPlace(); });
    search.addEventListener("input", () => {
      directoryPoint = null;
      center.hidden = true;
      directoryStatus.textContent = "";
    });
    attach(lookup, label, search, names, find, directoryStatus, center);
    if (initialPlace) {
      search.value = initialPlace;
      lookupPlace();
    }
    const filterBar = create("div", {class:"cj-map-filters"});
    const kind = create("select", {id:"campus-kind"});
    for (const [value,label] of [["all","Tüm konumlar"],["Lost","Kayıp eşyalar"],["Found","Bulunan eşyalar"],["pickup","Teslim noktaları"]])
      kind.append(create("option",{value},label));
    const category = create("select",{id:"campus-category"});
    category.append(create("option",{value:""},"Tüm kategoriler"));
    for (const value of [...new Set(pins.map(pin=>pin.category).filter(Boolean))].sort((a,b)=>a.localeCompare(b,"tr")))
      category.append(create("option",{value},value));
    const kindLabel = create("label",{for:kind.id},"Konum türü");
    const categoryLabel = create("label",{for:category.id},"İlan kategorisi (teslim noktaları etkilenmez)");
    kindLabel.append(kind);categoryLabel.append(category);
    attach(filterBar,kindLabel,categoryLabel);
    const legend = create("div",{class:"cj-map-legend"});
    for (const [type,label] of [["Lost","Kayıp"],["Found","Bulunan"],["pickup","Teslim noktası"]])
      legend.append(create("span",{"data-kind":type},label));
    const openPickup = id => {
      if (!el.isConnected || !locations.some(item=>item.id===id)) return;
      return goto("pickup-chat",{focus:true,pickupLocationId:id});
    };
    let filtered;
    function updateFilters() {
      filtered = window.KayipCampusMap.filterPoints(locations,pins,kind.value,category.value);
      count.textContent = `${filtered.locations.length} onaylı teslim noktası · ${filtered.pins.filter(x => x.reportType === "Lost").length} kayıp · ${filtered.pins.filter(x => x.reportType === "Found").length} bulunan işareti`;
      list.replaceChildren();
      const groups = [
        {title:"Onaylı teslim noktaları", type:"pickup", items:filtered.locations},
        ...core.partitionReports(filtered.pins)
      ];
    for (const {title, type, items} of groups) {
      const region = create("section", {class:"cj-map-group", "data-kind":type});
      const rows = create("ul");
      for (const item of items) {
        const row = create("li");
        attach(row, node("strong", "", item.name || item.title),
          node("p", "", [item.buildingName || item.locationText, item.floorDescription,
            item.publicDirections, item.openingHours].filter(Boolean).join(" · ")));
        if (type === "pickup" && item.id)
          row.append(button("Teslim noktasıyla mesajlaş", () => openPickup(item.id)));
        rows.append(row);
      }
      attach(region, node("h2", "", title), items.length ? rows :
        node("p", "muted", incomplete ? "Bu grupta gösterilebilen konum yok." : "Bu grupta henüz konum yok."));
      list.append(region);
    }
      mapView?.update(filtered.locations, filtered.pins);
    }
    const controls = create("div", {class:"actions cj-map-controls"});
    const listButton = button("Konum listesi", () => {
      map.hidden = true;
      window.KayipCampusMap.dispose();
      mapView = undefined;
      list.hidden = false;
      listButton.setAttribute("aria-pressed", "true");
      mapButton.setAttribute("aria-pressed", "false");
    });
    const mapButton = button("Haritayı aç (OpenStreetMap)", () => {
      if (!map.hidden) return;
      if (!confirm("Harita altlığı OpenStreetMap'e bağlanır. IP adresin ve baktığın harita bölgesi bu hizmetçe görülebilir. Devam edilsin mi?")) return;
      status.textContent = incomplete ? "Bazı harita verileri alınamadı." :
        "İşaretler yaklaşık konumları gösterir." ;
      map.hidden = false;
      list.hidden = true;
      listButton.setAttribute("aria-pressed", "false");
      mapButton.setAttribute("aria-pressed", "true");
      const fallback = () => {
        if (!map.isConnected || map.hidden) return;
        const restore = map.contains(document.activeElement);
        listButton.click();
        if (restore) listButton.focus();
        status.textContent = "Harita altlığı yüklenemedi. Konumları listeden inceleyebilirsin.";
      };
      try { mapView = window.KayipCampusMap.render(map, filtered.locations, filtered.pins, fallback, openPickup); }
      catch { fallback(); }
    });
    kind.addEventListener("change",updateFilters);
    category.addEventListener("change",updateFilters);
    updateFilters();
    listButton.setAttribute("aria-controls", list.id);
    mapButton.setAttribute("aria-controls", map.id);
    listButton.setAttribute("aria-pressed", "true");
    mapButton.setAttribute("aria-pressed", "false");
    // The real base map can display the campus even without any approved pins.
    attach(controls, listButton, mapButton);
    attach(panel, lookup, filterBar, legend, count, controls, list, map, node("p", "campus-map-caption",
      "Altlık © OpenStreetMap katkıda bulunanlar. Altlıktaki bina adları eski olabilir. İşaretler yaklaşık konumu gösterir."));
  }

  async function editMapLocation(report, capabilities) {
    const canPublishLocation = capabilities?.locationPublicationAvailable === true &&
      report.status === "Active" && !report.isHidden;
    if (!window.KayipCampusMap) throw new Error("Harita modülü eksik.");
    const content=$("content");
    const existing=content.querySelector(".report-map-edit");
    if(existing) existing.remove();
    const panel=section("İlan konumunu haritada düzenle");
    panel.classList.add("report-map-edit");
    const explanation=node("p","warning","Bu konum diğer giriş yapmış kullanıcılara yaklaşık olarak gösterilecek. Ev, yurt odası veya kişisel adres işaretleme. Haritayı açmak dış OpenStreetMap sunucusuna bağlantı kurar.");
    const info=node("p","muted","Haritaya dokun: mavi nokta tam seçimini, yeşil kesikli daire paylaşılacak yaklaşık bölgeyi gösterir. Önceden kaydedilen konum yalnızca yaklaşık bölge olarak görünür. Seçim ayrıca kaydedilmelidir.");
    const host=create("div",{class:"campus-map"});host.hidden=true;
    let selection = null;
    const save=button("Seçilen yaklaşık konumu kaydet",async()=>{
      if (!canPublishLocation) throw new Error("Yeni harita konumu şu anda paylaşılamıyor.");
      if(!selection) throw new Error("Önce haritadan nokta seç.");
      if(!confirm("Yaklaşık konum diğer giriş yapmış kullanıcılara gösterilecek. Kaydedilsin mi?")) return;
      await request(`/api/v1/reports/${encodeURIComponent(report.id)}/map-location`,{method:"PATCH",body:selection});
      if (panel.isConnected) await goto("mine",{focus:true,notice:"Yaklaşık harita konumu kaydedildi."});
    },"primary");save.disabled=true;
    const start=button("Konumu haritada seç",()=>{
      if (!canPublishLocation) return;
      if(!confirm("Tarayıcın OpenStreetMap harita sunucusuna bağlanacak. Bu harita cihaz konumunu okumaz. Devam edilsin mi?"))return;
      host.hidden=false;
      window.KayipCampusMap.pick(host,p=>{selection=p;info.textContent=`Paylaşılacak yaklaşık konum: ${p.latitude}, ${p.longitude}. Mavi nokta seçimini gösterir; kesin koordinat gönderilmez.`;save.disabled=false;},
        typeof report.latitude==="number" && typeof report.longitude==="number" ? report : null);
      start.disabled=true;
    });
    const remove=button("İlan harita işaretini kaldır",async()=>{
      if(!confirm("Harita işareti kaldırılsın mı? Konum açıklaması silinmeyecek."))return;
      await request(`/api/v1/reports/${encodeURIComponent(report.id)}/map-location`,{method:"PATCH",body:{latitude:null,longitude:null}});
      if (panel.isConnected) await goto("mine",{focus:true,notice:"İlanın harita işareti kaldırıldı."});
    });
    const cancel=button("Vazgeç",()=>{window.KayipCampusMap.dispose();panel.remove();});
    if (!canPublishLocation) {
      start.disabled = true;
      explanation.textContent = "Yeni harita konumu şu anda paylaşılamıyor. Mevcut işareti kaldırabilir, konum açıklamasını koruyabilirsin.";
      info.textContent = "Yeni konum seçimi kapalı.";
    }
    attach(panel,node("p","muted",report.title),explanation,info,start,host,save,remove,cancel);
    content.prepend(panel);
    panel.scrollIntoView({block:"start"});
  }
  async function changeReportStatus(report, target) {
    const scope = view.signal;
    if (scope.aborted || pendingReportStatus || pendingPhotoDeletion || photoOperations.has(report.id) ||
        report.status !== "Active" || report.isHidden ||
        !["Resolved","Cancelled"].includes(target)) return;
    const resolved = target === "Resolved";
    const approved = await window.KayipPhotoConfirm.ask({
      eyebrow:"İLAN YÖNETİMİ",
      title:resolved ? "İlanı çözüldü olarak kapat" : "İlanı iptal et",
      message:`${report.title} ilanı aktif arama ve eşleştirmeden çıkarılacak. Paylaşılan fotoğraf artık sunucudan görüntülenemeyecek; ilan kaydı ve özel fotoğraf silinmez. Bu işlem geri alınamaz. Devam eden bir sahiplik talebi varsa işlem reddedilir.`,
      accept:resolved ? "İlanı kapat" : "İlanı iptal et", signal:scope
    });
    if (approved !== true || scope.aborted || pendingReportStatus || pendingPhotoDeletion || photoOperations.has(report.id)) return;
    // Remove stale controls and private/share panels before submitting the write.
    const content = resetView();
    const mutationScope = view.signal;
    const progress = node("p", "hint", "İlan durumu güncelleniyor…");
    progress.setAttribute("role", "status");
    content.append(progress);
    const task = request(`/api/v1/reports/${encodeURIComponent(report.id)}/status`,
      {method:"PATCH",body:{status:target}}, null);
    pendingReportStatus = task;
    let confirmed = false, conflict = false;
    try {
      const result = await task;
      confirmed = result?.id === report.id && result?.status === target;
    } catch (error) {
      conflict = error.status === 409;
    } finally {
      if (pendingReportStatus === task) pendingReportStatus = undefined;
    }
    if (mutationScope.aborted) return;
    await goto("mine", {focus:true, noticeError:!confirmed,
      notice:confirmed ? (resolved ? "İlan çözüldü olarak kapatıldı." : "İlan iptal edildi.") :
        conflict ? "İlan kapatılamadı. Devam eden sahiplik talebi veya değişen ilan durumu olabilir. Güncel ilanı ve sahiplik taleplerini kontrol et." :
        "İlan durum değişikliği doğrulanamadı. Yeniden denemeden önce güncel durumu kontrol et."});
  }
  function beginPhotoOperation(reportId) {
    if (photoOperations.has(reportId) || pendingPhotoDeletion || pendingReportStatus) return null;
    const operation = {};
    photoOperations.set(reportId, operation);
    photoControlsByReport.get(reportId)?.(true);
    return () => {
      if (photoOperations.get(reportId) !== operation) return;
      photoOperations.delete(reportId);
      photoControlsByReport.get(reportId)?.(false);
    };
  }
  function bindPhotoControls(reportId, sync) {
    const scope = view.signal;
    photoControlsByReport.set(reportId, sync);
    scope.addEventListener("abort", () => {
      if (photoControlsByReport.get(reportId) === sync) photoControlsByReport.delete(reportId);
    }, {once:true});
    sync(photoOperations.has(reportId));
  }
  async function guardedPhotoRequest(reportId, send) {
    const release = beginPhotoOperation(reportId);
    if (!release) throw new Error(photoBusyMessage);
    try { return await send(); }
    finally { release(); }
  }
  function photoFeedback() {
    const container = create("div", {class:"cj-photo-operation"});
    const track = create("div", {class:"cj-photo-progress", role:"progressbar"});
    track.hidden = true;
    const status = create("p", {role:"status", "aria-atomic":"true", tabindex:"-1"});
    const result = create("div");
    attach(container, status, track, result);
    return {
      container, result,
      show(text, kind = "success") {
        container.dataset.state = kind;
        if (kind === "pending") track.setAttribute("aria-label", text);
        track.hidden = kind !== "pending";
        if (status.textContent !== text) status.textContent = text;
      },
      focus() { status.focus({preventScroll:true}); },
      clearConflict() {
        if (container.dataset.state !== "conflict") return;
        delete container.dataset.state;
        status.textContent = "";
      }
    };
  }
  async function shareMutation(scopedRequest, photoControls, path, options) {
    photoControls.shareChanging?.();
    let published = false;
    try {
      const result = await scopedRequest(path, options);
      published = path.endsWith("/share/publish") && result?.status === "shared";
      return result;
    } finally {
      // Keep the editor busy until the visible comparison has been refreshed.
      await photoControls.shareSettled?.(published);
    }
  }
  async function readProcessingCapabilities(scope) {
    try {
      const data = await request("/api/v1/photos/capabilities",
        {signal:AbortSignal.timeout(5000)}, scope);
      const reason = ["available", "disabled", "approval_required"].includes(data?.reason)
        ? data.reason : "unknown";
      return {
        analysisAvailable: reason === "available" && data?.analysisAvailable === true,
        locationPublicationAvailable: (reason === "available" || reason === "disabled") &&
          data?.locationPublicationAvailable === true,
        reason
      };
    } catch (error) {
      if (scope.aborted || error.name === "AbortError") throw error;
      return {analysisAvailable:false, locationPublicationAvailable:false, reason:"unknown"};
    }
  }
  function reportRow(report, capabilities) {
    const canAnalyze = capabilities?.analysisAvailable === true;
    const aiUnavailable = capabilities?.reason === "approval_required"
      ? "Onaylı fotoğraf işleme yetkisi bulunmadığından yapay zekâ analizi kullanılamıyor."
      : capabilities?.reason === "disabled"
        ? "Yerel yapay zekâ analizi şu anda etkin değil."
        : "Yapay zekâ analizinin kullanılabilirliği doğrulanamadı.";
    const wrap = create("div", {class:"record"});
    const info = create("div");
    attach(info, node("h3", "", report.title), badge(report.reportType), badge(report.status),
      report.isHidden ? badge("hidden") : null,
      node("p", "", `${val(report.category)} • ${val(report.locationText)} • ${dt(report.occurredAt)}`));
    const actions = create("div", {class:"actions"});
    const map = [];
    const analysis = [];
    const identity = [];
    const privacy = [];
    const lifecycle = [];
    const feedback = photoFeedback();
    const photoControls = { feedback:feedback.container };
    const host = $("content");
    const scope = view.signal;
    const scopedRequest = (path, options) => request(path, options, scope);
    if (report.locationText) map.push(button("Haritada ara", () => openMap(report.locationText)));
    if(report.status==="Active"&&!report.isHidden) {
      lifecycle.push(
        node("p", "hint", "İlanı kapatma ve iptal işlemleri geri alınamaz. Devam eden sahiplik talepleri varsa önce ilgili süreci tamamlamalısın."),
        button("Çözüldü olarak kapat", () => changeReportStatus(report, "Resolved")),
        button("İlanı iptal et", () => changeReportStatus(report, "Cancelled"), "danger"));
      const editIdentity = (confirmation) => window.KayipReportIdentity.open({
        report,host,request:scopedRequest,refresh:async () => {
          if (!host.isConnected) return;
          await goto("mine", {focus:true, notice:confirmation});
        }
      });
      photoControls.uploadButton = button("Fotoğraf yükle",
        () => uploadPhoto(report, feedback, photoControls.refresh), "secondary cj-photo-action");
      photoControls.deleteButton = button("Fotoğrafı sil", () => deletePhoto(report), "danger");
      photoControls.deleteButton.disabled = true;
      attach(actions,
        button("Eşleşmeleri gör", () => matches(report,"matches"), "primary"),
        button("Hibrit eşleştirme", () => matches(report,"hybrid-matches")),
        photoControls.uploadButton, photoControls.deleteButton);
      map.push(button("Harita konumunu seç / düzenle", () => editMapLocation(report, capabilities)));
      analysis.push(button("Fotoğrafı analiz et", () => analyzeExistingPhoto(report, feedback), "secondary cj-photo-action"));
      identity.push(
        button("Markayı yakından incele", () => window.KayipBrandFocus.open({
          report,host,request:(path, options) => guardedPhotoRequest(report.id, () => scopedRequest(path, options)),
          loadPhoto:loadPrivateImage,
          onEdit:() => editIdentity("İlan düzeltmesi kaydedildi.")
        })),
        button("İlan bilgilerini düzelt", () => editIdentity(
          "İlan başlığı ve marka alanı güncellendi. Fotoğraf markası AI tarafından doğrulanmış sayılmaz.")));
      privacy.push(
        button("Fotoğraf gizliliğini denetle", () => checkExistingPhotoPrivacy(report), "secondary cj-photo-action"),
        button("Fotoğraf paylaşımı / maskeleme", () => window.KayipPhotoShare.open({
          report,host,request:(path, options) => guardedPhotoRequest(report.id,
            () => shareMutation(scopedRequest, photoControls, path, options)),
          loadPhoto:loadPrivateImage,signal:scope,
          onSuccess:() => { if (!scope.aborted) feedback.clearConflict(); }
        }), "secondary cj-photo-action"));
    }
    if (!canAnalyze && analysis.length) {
      for (const control of [analysis[0], identity[0], privacy[0]]) {
        control.dataset.aiUnavailable = "true";
        control.disabled = true;
        control.title = aiUnavailable;
      }
      analysis.push(node("p", "hint", aiUnavailable + " Fotoğraf yükleme ve manuel maskeleme kullanılabilir."));
    }
    if (capabilities?.reason === "approval_required" &&
        (report.status !== "Active" || report.isHidden) &&
        (report.latitude != null || report.longitude != null)) {
      map.push(button("Kayıtlı harita işaretini kaldır", () => editMapLocation(report, capabilities)));
    }
    const groups = [
      ["Harita ve konum", map], ["Fotoğraf analizi", analysis],
      ["Marka ve ilan bilgileri", identity], ["Gizlilik ve maskeleme", privacy],
      ["İlan durumunu yönet", lifecycle]
    ];
    let row;
    if (journey) row = journey.reportRow(info, actions, groups, report, loadPrivateImage, photoControls);
    else {
      for (const [, items] of groups) actions.append(...items);
      row = attach(wrap, info, actions, feedback.container);
    }
    if (photoControls.uploadButton) bindPhotoControls(report.id, busy => {
      photoControls.busy = busy;
      photoControls.syncAvailability?.();
      for (const control of [...analysis, ...privacy, identity[0]]) {
        if (control?.tagName === "BUTTON")
          control.disabled = busy || control.dataset.aiUnavailable === "true";
      }
    });
    return row;
  }
  async function mine(el) {
    const scope = view.signal;
    // Returning to this page while a submitted delete is pending must not show stale photos.
    if (pendingPhotoDeletion) await pendingPhotoDeletion.catch(() => {});
    if (pendingReportStatus) await pendingReportStatus.catch(() => {});
    if (scope.aborted || !el.isConnected) return;
    const reports = await request("/api/v1/reports/mine", {}, scope);
    if (!el.isConnected) return;
    state.reports = reports;
    const heading = create("div", {class:"section-heading"});
    const createAction = button("Yeni ilan oluştur",
      () => goto("create", {focus:true}), "primary");
    if (journey) {
      heading.classList.add("journey-ledger-heading");
      const info = create("div", {class:"cj-mine-heading-copy"});
      attach(info,
        node("p", "cj-mine-summary",
          "Kayıp ve bulunan ilanlarını incele, eşleşmeleri takip et ve fotoğraf işlemlerini yönet."),
        node("span", "cj-mine-count", reports.length + " ilan kaydı"));
      attach(heading, info, createAction);
    } else {
      attach(heading, node("h2", "", "İlanlarım"), createAction);
    }
    el.append(heading);
    if (!reports.length) {
      el.append(empty("Henüz kayıp veya bulunan eşya ilanın yok."));
      return;
    }
    const list = create("div", {class:"stack"});
    const capabilities = await readProcessingCapabilities(scope);
    if (scope.aborted || !el.isConnected) return;
    reports.forEach(report => list.append(reportRow(report, capabilities)));
    if (!journey) { el.append(list); return; }
    list.classList.add("journey-ledger");
    el.append(attach(node("div", "journey-ledger-layout"),
      list,
      journey.strip("İlan yönetimi",
        "İlan kartını açarak eşleşmeleri, fotoğrafı ve gizlilik araçlarını yönetebilirsin.")));
  }
  function openMap(place) {
    if (window.KayipCampusDirectory.find(place)) return goto("map", {focus:true, campusPlace:place});
    // Deliberately no geolocation API, no background location sharing.
    if(!confirm("Konum metnin OpenStreetMap adlı HARİCİ siteye arama amacıyla gönderilecek. Kişisel konumunu içermediğini kontrol et. Devam edilsin mi?"))return;
    const url="https://www.openstreetmap.org/search?query="+encodeURIComponent(place);
    window.open(url,"_blank","noopener,noreferrer");
  }
  async function loadPrivateImage(path) {
    if (!state.token) throw new Error("Giriş gerekli.");
    const scope = view.signal;
    const response = await fetch(API + path, {
      headers:{Authorization:"Bearer " + state.token,Accept:"image/jpeg"},signal:scope,
      credentials:"omit",cache:"no-store",referrerPolicy:"no-referrer"
    });
    if (!response.ok) {
      const error = new Error(response.status === 404 ? "Fotoğraf bulunamadı veya paylaşılmadı." : "Fotoğrafa erişilemiyor.");
      error.status = response.status;
      throw error;
    }
    if (!(response.headers.get("Content-Type") || "").startsWith("image/jpeg")) throw new Error("Beklenmeyen fotoğraf türü.");
    const blob=await response.blob();
    scope.throwIfAborted();
    if (blob.size > 6*1024*1024) throw new Error("Fotoğraf beklenenden büyük.");
    return blob;
  }
  async function deletePhoto(report) {
    const scope = view.signal;
    if (pendingPhotoDeletion || pendingReportStatus || photoOperations.has(report.id) || scope.aborted) return;
    const approved = await window.KayipPhotoConfirm.ask({
      title:"Fotoğrafı kalıcı olarak sil",
      message:`${report.title} ilanının fotoğrafı, küçük önizlemesi ve varsa maskelenmiş taslak ve paylaşılan kopyası silinecek. İlan silinmez. Sonradan yeni fotoğraf yükleyebilirsin. Daha önce başkalarının kaydettiği kopyalar geri alınamaz. Bu işlem geri alınamaz.`,
      accept:"Fotoğrafı sil", signal:scope
    });
    if (approved !== true || scope.aborted || pendingPhotoDeletion || pendingReportStatus || photoOperations.has(report.id)) return;
    // Invalidate all old view callbacks and remove private image/AI/share panels before the write.
    const content = resetView();
    const deletionScope = view.signal;
    const status = node("p", "hint", "Fotoğraf silme işlemi sürüyor…");
    status.setAttribute("role", "status");
    content.append(status);
    const task = request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/`,
      {method:"DELETE"}, null);
    pendingPhotoDeletion = task;
    let deleted = false;
    try {
      await task;
      deleted = true;
    } catch {
      // A lost response does not prove that the server did not delete the photo.
    } finally {
      if (pendingPhotoDeletion === task) pendingPhotoDeletion = undefined;
    }
    if (deletionScope.aborted) return;
    await goto("mine", {focus:true, noticeError:!deleted,
      notice:deleted ? "Fotoğraf silindi. Yeni fotoğraf yükleyebilirsin." :
        "Fotoğraf silme işlemi doğrulanamadı. Güncel durumu kontrol et."});
  }
  async function uploadPhoto(report, feedback, refreshPhoto) {
    function releaseMobilePhoto(file) {
      // The native side only accepts opaque names it issued for this WebView.
      if (!file || !/^ke-[0-9a-f]{32}\.(jpg|jpeg|png|webp)$/.test(file.name)) return;
      try { window.KayipMobilePhotoRelease?.postMessage(file.name); } catch { /* restart fallback */ }
    }

    const scope = view.signal;
    const release = beginPhotoOperation(report.id);
    if (!release) return;
    const picker = create("input", {type:"file", accept:"image/jpeg,image/png,image/webp"});
    picker.hidden = true;
    document.body.append(picker);
    function discardPicker() {
      scope.removeEventListener("abort", cancelPicker);
      picker.remove();
    }
    function cancelPicker() {
      discardPicker();
      release();
    }
    scope.addEventListener("abort", cancelPicker, {once:true});
    picker.addEventListener("cancel", cancelPicker, {once:true});
    picker.addEventListener("change", async () => {
      const file = picker.files?.[0];
      discardPicker();
      let uploadDeadline;
      try {
        if (!file || scope.aborted) return;
        if (!["image/jpeg","image/png","image/webp"].includes(file.type)) {
          feedback.show("Yalnızca JPEG, PNG veya WebP kullanılabilir.", "error");
          return;
        }
        if (file.size <= 0 || file.size > 5*1024*1024) {
          feedback.show("Fotoğraf en fazla 5 MB olabilir.", "error");
          return;
        }
        if ((await window.KayipPhotoConfirm.ask({title:"Fotoğraf güvenliği",message:"Bu sürümde fotoğraflardaki kimlik, öğrenci numarası, yüz, QR kod ve özel bilgiler otomatik maskelenmiyor. Bunları fotoğraftan kendin kaldırdın mı? Onaylarsan fotoğraf saklanır.",accept:"Kontrol ettim",signal:scope})) !== true || scope.aborted) return;
        const capabilities = await readProcessingCapabilities(scope);
        if (scope.aborted) return;
        const wantsAi = capabilities.analysisAvailable ? await window.KayipPhotoConfirm.ask({title:"İsteğe bağlı yapay zekâ",message:"Fotoğrafın yalnızca yerel yapılandırılmış görsel modelle analiz edilmesini ister misin? Reddetmen fotoğraf yüklemeyi engellemez. Yapay zekâ henüz etkin olmayabilir.",accept:"Analiz et",signal:scope,decline:"Analiz etmeden devam et"}) : false;
        if (wantsAi === null || scope.aborted) return;
        if ((await window.KayipPhotoConfirm.ask({title:"Fotoğrafı yükle",message:`${report.title} ilanına fotoğraf yüklensin mi? Fotoğraf özel depoya kaydedilir; otomatik paylaşılmaz.`,accept:"Fotoğrafı yükle",signal:scope})) !== true || scope.aborted) return;
        clear(feedback.result);
        feedback.show(wantsAi ? "Fotoğraf yükleniyor. Kaydedildikten sonra yapay zekâ analizi başlayacak." :
          "Fotoğraf yükleniyor…", "pending");
        feedback.focus();
        const form = new FormData();
        form.append("file", file, file.name);
        uploadDeadline = AbortSignal.timeout(60000);
        const response = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/?autoRecognize=false`,
          {method:"POST", form, signal:uploadDeadline}, null);
        if (scope.aborted) return;
        if (response?.reportId !== report.id) throw new Error("Fotoğrafın kaydedildiği doğrulanamadı.");
        refreshPhoto?.();
        if (wantsAi) await runPhotoAnalysis(report, feedback, scope, true);
        else feedback.show("Fotoğraf özel depoya kaydedildi. Yapay zekâ analizi yapılmadı.");
      } catch (error) {
        if (scope.aborted) return;
        if (error.code === "PHOTO_ALREADY_EXISTS") {
          feedback.show(error.message, "conflict");
          refreshPhoto?.();
        } else if (uploadDeadline?.aborted || photoTimedOut(error)) {
          feedback.show("Yükleme yanıtı zaman aşımına uğradı. Yeniden yüklemeden önce fotoğrafın durumunu kontrol et.", "error");
        } else {
          feedback.show("Fotoğraf yüklemesi doğrulanamadı. Yeniden denemeden önce fotoğrafın durumunu kontrol et.", "error");
        }
      } finally {
        releaseMobilePhoto(file);
        release();
      }
    }, {once:true});
    picker.click();
  }
  function photoTimedOut(error) {
    return error.name === "TimeoutError" || error.status === 408 || error.status === 504;
  }
  async function runPhotoAnalysis(report, feedback, scope, uploaded = false) {
    const saved = uploaded ? "Fotoğraf özel depoya kaydedildi. " : "";
    clear(feedback.result);
    feedback.show(saved + "Yapay zekâ analizi yanıtı bekleniyor…", "pending");
    // The local model has a server timeout of up to three minutes.
    const analysisDeadline = AbortSignal.timeout(190000);
    try {
      const payload = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/recognize`,
        {method:"POST", signal:analysisDeadline}, null);
      if (scope.aborted) return;
      renderVisionComparison(report, payload, feedback.result);
      feedback.show(saved + "Analiz tamamlandı. Önerileri inceleyebilirsin; ilan bilgileri değişmedi.");
    } catch (error) {
      if (scope.aborted) return;
      const reason = analysisDeadline.aborted || photoTimedOut(error) ? "Yapay zekâ analizi zaman aşımına uğradı." :
        error.status === 403 ? "Fotoğraf işleme yetkisi bulunmadığından yapay zekâ analizi yapılamıyor." :
        error.status === 503 ? "Yerel yapay zekâ modeli şu anda kullanılamıyor." :
        error.status === 404 ? "Analiz için erişilebilir fotoğraf bulunamadı." :
        "Yapay zekâ analizi tamamlanamadı.";
      feedback.show(saved + reason, "error");
    }
  }
  function renderVisionComparison(report, payload, host) {
    // All display strings go through textContent; never interpret model output as HTML.
    const safe = window.KayipVisionCheck.summarize(payload);
    const panel = create("section", {class:"panel vision-review"});
    const header = create("div", {class:"section-heading"});
    attach(header, node("h2", "", "Fotoğraf–ilan tutarlılık kontrolü"), button("Kapat", () => panel.remove()));
    attach(panel, header, node("p", safe.hasPotentialConflict ? "vision-alert" : "muted", safe.headline),
      node("p", "hint", `İlan: ${report.title}. Model yalnızca öneri verir; kayıttaki bilgileri değiştirmedi.`));
    const list = create("div", {class:"vision-fields"});
    for (const field of safe.checks) {
      const item = create("div", {class:"vision-field"});
      attach(item,
        node("strong", "", field.name),
        node("p", field.status === "possible_conflict" ? "vision-alert" : "muted", field.statusText),
        node("p", "", `İlan: ${field.reportValue || "belirtilmedi"} · Model: ${field.suggestedValue || "belirleyemedi"}`));
      list.append(item);
    }
    attach(panel,list,node("p", "warning", "Marka tespit edilemediyse, ilandaki marka doğrulanmış sayılmaz. Gerekli düzeltmeler kullanıcı tarafından ve ayrıca yapılmalıdır."));
    host.replaceChildren(panel);
  }
  async function analyzeExistingPhoto(report, feedback) {
    const scope = view.signal;
    const release = beginPhotoOperation(report.id);
    if (!release) return;
    try {
      if ((await window.KayipPhotoConfirm.ask({title:"Fotoğrafı yeniden analiz et",message:"Bu ilan için daha önce yüklediğin fotoğraf, yalnızca yerel Ollama modeliyle yeniden analiz edilsin mi? Sonuç otomatik kaydedilmeyecek.",accept:"Analizi başlat",signal:scope})) !== true || scope.aborted) return;
      const pending = runPhotoAnalysis(report, feedback, scope);
      feedback.focus();
      await pending;
    } finally { release(); }
  }
  async function checkExistingPhotoPrivacy(report) {
    const scope = view.signal;
    if ((await window.KayipPhotoConfirm.ask({title:"Fotoğraf gizlilik denetimi",message:"Bu fotoğraf, yalnızca bilgisayarındaki Ollama görsel modeliyle olası gizlilik riskleri için incelenecek. Bu denetim kesin güvenlik garantisi vermez. Devam edilsin mi?",accept:"Denetimi başlat",signal:scope})) !== true || scope.aborted) return;
    const release = beginPhotoOperation(report.id);
    if (!release) return;
    message("Fotoğrafın gizlilik riskleri yerel modelle inceleniyor...");
    let safe;
    try {
      const result = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/privacy-check`, {method:"POST"});
      safe = window.KayipPhotoPrivacy.summarize(result);
    } catch(e) {
      if (scope.aborted) return;
      message("Gizlilik incelemesi tamamlanamadı. Fotoğraf güvenli sayılmıyor. " + (e.message.includes("503") || e.message.includes("unavailable") ? "Yerel model kullanılamıyor." : "Lütfen tekrar deneyin."),true);
      return;
    } finally { release(); }
    if(scope.aborted || state.page!=="mine") return;
    document.getElementById("photo-privacy-review")?.remove();
    const panel=create("section",{class:"panel photo-privacy-review",id:"photo-privacy-review"});
    panel.setAttribute("aria-live","polite");
    const header=create("div",{class:"section-heading"});
    attach(header,node("h2","","Fotoğraf gizlilik incelemesi"),button("Kapat",()=>panel.remove()));
    attach(panel,header,node("p",safe.potentialRiskDetected?"vision-alert":"warning",safe.headline));
    if(safe.warnings.length) {
      const list=create("ul",{class:"photo-privacy-flags"});
      for(const warning of safe.warnings) list.append(create("li",{},warning));
      panel.append(list);
    }
    attach(panel,node("p","warning","Bu otomatik tarama bütün hassas bilgileri tespit edemez. Fotoğrafta kimlik, iletişim bilgisi, QR/barkod veya yüz varsa, paylaşmadan önce bunları kendin maskele ya da farklı fotoğraf yükle."),
      node("p","muted","Fotoğraf zaten özel depoda tutuluyor ve mevcut API fotoğrafı yalnızca ilan sahibine gösteriyor. Bu işlem fotoğrafı otomatik maskelemez veya yayımlamaz."));
    $("content").prepend(panel);
    panel.scrollIntoView({block:"nearest",behavior:scrollMotion()});
    message(safe.potentialRiskDetected?"Fotoğrafta olası gizlilik riskleri bulundu. Aşağıdaki uyarıları incele.":"Belirgin risk saptanmadı; fotoğraf yine de manuel kontrol gerektiriyor.", false, !safe.potentialRiskDetected);
  }
  async function matches(report, route) {
    const trigger = document.activeElement;
    const hybrid = route === "hybrid-matches";
    const mode = hybrid ? "Hibrit eşleştirme" : "Metinsel eşleştirme";
    // Keep the current report list and replace only the previous results panel.
    if (state.page !== "mine") await goto("mine");
    if (state.page !== "mine" || !state.token) return;
    const previous = document.getElementById("match-results");
    previous?.dispatchEvent(new Event("close-results"));
    const pending = new AbortController();
    const group = create("section", {class:"panel", id:"match-results"});
    group.setAttribute("aria-live", "polite");
    group.setAttribute("aria-label", mode);
    const hd = create("div", {class:"section-heading"});
    attach(hd, node("h2", "", `${mode}: ${report.title}`),
      button("Kapat", () => closeResults(true)));
    function closeResults(restoreFocus) {
      pending.abort();
      journey?.stop(group);
      group.remove();
      if (restoreFocus && trigger?.isConnected) {
        const row = trigger.closest(".journey-report");
        (row && !row.open ? row.querySelector("summary") : trigger).focus();
      }
    }
    group.addEventListener("close-results", () => closeResults(false));
    group.addEventListener("keydown", event => {
      if (event.key === "Escape") closeResults(true);
    });
    attach(group, hd, node("p", "muted", hybrid
      ? "Yöntem: metinsel özellikler ve varsa karşılaştırılabilir fotoğraflar."
      : "Yöntem: metin ve ilan özelliklerinin karşılaştırılması."));
    const feedback = node("p", "muted", "Eşleşmeler yükleniyor...");
    group.append(feedback);
    $("content").prepend(group);
    group.scrollIntoView({block:"nearest", behavior:scrollMotion()});
    if (journey) {
      group.tabIndex = -1;
      group.focus({preventScroll:true});
    }
    try {
      const data = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/${route}?minScore=0.45&limit=20`, {signal:pending.signal});
      if (!group.isConnected) return;
      feedback.remove();
      if (!data.length) {
        group.append(empty("Eşik üzerinde eşleşme bulunamadı."));
        if (hybrid) {
          const details = create("section", {class:"panel match-explanation", "aria-label":"Eşleştirme açıklaması"});
          details.append(node("h3", "", "Neden eşleşme bulunamadı?"));
          group.append(details);
          try {
            const payload = await request(
              `/api/v1/reports/${encodeURIComponent(report.id)}/hybrid-match-explanation?minScore=0.45`, {signal:pending.signal});
            if (!window.KayipMatchExplanation) throw new Error("Açıklama modülü yok.");
            const explanation = window.KayipMatchExplanation.summarize(payload);
            explanation.lines.forEach(line => details.append(node("p", "muted", line)));
          } catch {
            if (!details.isConnected) return;
            details.append(node("p", "warning", "Eşleşme nedeni şu an görüntülenemiyor; sonuçlar doğrulanamadı."));
          }
        }
      } else {
        for (const result of data) {
          const r = create("div", {class:"record result"});
          const info = create("div"), acts = create("div", {class:"actions"});
          attach(info,
            node("h3", "", result.candidate.title),
            node("div", "score", `Toplam eşleşme: ${pct(result.score)}`),
            node("p", "", `${val(result.candidate.category)} • ${val(result.candidate.color)} • ${val(result.candidate.locationText)}`));
          if (hybrid) {
            attach(info, node("p", "muted", `Metin: ${pct(result.textScore)} · Görsel: ${result.photoUsed ? pct(result.imageScore) : "kullanılmadı"}`));
            try {
              if (!window.KayipPhotoEvidence) throw new Error("Missing safe review helper.");
              const review = window.KayipPhotoEvidence.summarize(result);
              attach(info, node("p", review.warning ? "warning" : "hint", review.text));
            } catch {
              attach(info, node("p", "warning",
                "Görsel inceleme bilgisi doğrulanamadı. Eşleşme puanını sahiplik veya nesne kimliği kanıtı saymayın."));
            }
          }
          if (report.reportType === "Lost" && result.candidate.reportType === "Found") {
            acts.append(button("Sahiplik talebi oluştur", () => createClaim(report.id, result.candidate.id), "primary"));
          }
          group.append(r);
          if (journey) journey.matchPair(r, report, result.candidate, info, acts, result === data[0]);
          else attach(r, info, acts);
        }
      }
      if (hybrid && data.length) {
        group.append(node("p", "hint", data.some(item => item.photoUsed)
          ? "Görsel karşılaştırma en az bir sonuçta kullanıldı."
          : "Bu sonuçlarda görsel karşılaştırma kullanılmadı; fotoğraf bileşeni yoksa hibrit puan metinsel verilerle hesaplanır."));
      }
      group.append(node("p", "warning", "Eşleşme puanı sahiplik doğrulaması değildir."));
    } catch (error) {
      if (!group.isConnected || error.name === "AbortError") return;
      feedback.textContent = `${mode} hatası: ${error.message}`;
      feedback.className = "warning";
      if (!feedback.isConnected) group.append(feedback);
    }
  }
  async function createClaim(lost, found) {
    await writeOnce(`claim-create:${lost}:${found}`, async () => {
      if (!confirm("Bu bulunan eşya için sahiplik talebi oluşturulsun mu? Talep kayıt altına alınacaktır.")) return;
      await request("/api/v1/claims/", {method:"POST",body:{lostReportId:lost,foundReportId:found}});
      message("Sahiplik talebi oluşturuldu. Karar verilmeden önce bağımsız doğrulama gerekir.");
    });
  }
  async function newReport(el) {
    const pan = create("section", {class:"cj-core cj-create", "aria-label":"Yeni ilan formu"});
    el.append(pan);
    if (reportWrite) {
      pan.append(create("p", {role:"status"}, "İlan kaydediliyor…"));
      return;
    }
    const intro = create("div", {class:"cj-create-lead"});
    attach(intro,
      node("p", "cj-create-eyebrow", "ÜÇ ADIMDA GÜVENLİ İLAN"),
      node("p", "cj-create-subtitle",
        "Eşyanı tanımla, konum ve tarihi belirt, bilgileri kontrol ederek ilanını oluştur."),
      node("p", "cj-create-caption",
        "Fotoğraf eklemek isteğe bağlıdır; ilan oluşturulduktan sonra eklenebilir."));
    pan.append(intro);
    const scope = view.signal;
    const capabilities = await readProcessingCapabilities(scope);
    if (scope.aborted || !el.isConnected) return;
    const canPublishLocation = capabilities.locationPublicationAvailable;
    const draftState = reportDraft ??= {step:0};
    const voice = create("details", {class:"cj-draft-tool"});
    voice.append(node("summary", "", "Sesli veya metinle taslak"));
    attach(voice,node("h3","","Sesli / metinle akıllı taslak"),
      node("p","muted","Konuşmayı metne dönüştürme tarayıcıya bağlıdır ve bazı tarayıcılarda dış hizmet kullanılabilir. Mikrofon ancak düğmeye basılınca açılır; uygulama ses dosyası saklamaz."));
    const transcript=create("textarea",{id:"speech-transcript",maxlength:"500",rows:"2",placeholder:"Örnek: Teknoloji Fakültesi kütüphanesinde siyah Samsung kulaklığımı kaybettim."});
    transcript.setAttribute("aria-label","Sesli komut ya da elle yazılan eşya açıklaması");
    transcript.value = draftState.transcript ?? "";
    transcript.addEventListener("input", () => { draftState.transcript = transcript.value; });
    const toolbar=create("div",{class:"actions"});
    const mic=button("Mikrofonu aç",async()=>{
      const Recognition=window.SpeechRecognition||window.webkitSpeechRecognition;
      if(!Recognition){message("Tarayıcın ses tanımayı desteklemiyor. Metni elle yazıp analiz edebilirsin.",true);return;}
      if(!confirm("Mikrofon kullanımı için tarayıcı izni istenebilir. Bazı tarayıcılar sesi kendi hizmetlerinde işler. Sesli komutu başlatmak istiyor musun?"))return;
      const recognition=new Recognition();
      recognition.lang="tr-TR";recognition.continuous=false;recognition.interimResults=false;
      mic.disabled=true;
      recognition.onresult=(e)=>{
        if (!el.isConnected) return;
        transcript.value=String(e.results[0][0].transcript||"").slice(0,500);
        draftState.transcript = transcript.value;
      };
      recognition.onerror=()=>{if (el.isConnected) message("Ses tanınamadı. Lütfen metni elle gir.",true);};
      recognition.onend=()=>{mic.disabled=false;if (state.recognition === recognition) state.recognition=null;};
      state.recognition=recognition;
      try{recognition.start();}catch{mic.disabled=false;state.recognition=null;message("Mikrofon başlatılamadı.",true);}
    });
    const draft=button("Metinden alanları öner",async()=>{
      const text=transcript.value.trim();
      if(text.length<2||text.length>500)throw new Error("En az 2, en fazla 500 karakter gir.");
      const previous = formValues(f);
      const data=await request("/api/v1/assistant/draft",{method:"POST",body:{text}});
      if (transcript.value.trim() !== text || Object.entries(formValues(f)).some(([key,value]) => value !== previous[key])) {
        message("Taslak hazırlanırken alanlar değişti. Güncel metinle yeniden dene.");
        return;
      }
      if (Object.entries(previous).some(([key, value]) => !["reportType","occurredAt"].includes(key) && value) &&
          !confirm("Taslak önerilerinin dolu alanlara uygulanmasına izin veriyor musun?")) return;
      const updates={reportType:data.reportType,category:window.KayipPrivacyGuard.categoryForType(data.category),title:data.suggestedTitle,color:data.color,brand:data.brand,locationText:data.locationText};
      for(const [name,value] of Object.entries(updates)){
        if (name === "category" && categoryUnknown.checked) continue;
        if(value&&f.elements[name])f.elements[name].value=value;
      }
      remember();
      f.elements.title.dispatchEvent(new Event("input"));
      message("Taslak alanlar önerildi. Kategori, konum, tarih ve diğer bilgileri kontrol ederek tamamla; hiçbir kayıt otomatik oluşturulmadı.");
    },"primary");
    const read=button("Yönergeyi sesli oku",()=>{
      if(!window.speechSynthesis||!window.SpeechSynthesisUtterance){message("Bu tarayıcı sesli okumayı desteklemiyor.",true);return;}
      window.speechSynthesis.cancel();
      const speech=new SpeechSynthesisUtterance("Fotoğraf olmadan da ilan oluşturabilirsin. Eşyanı ve kaybettiğin yeri yaz veya mikrofonla söyle. Önerilen alanları kontrol et ve kaydet.");
      speech.lang="tr-TR";speech.rate=0.92;window.speechSynthesis.speak(speech);
    });
    attach(toolbar,mic,draft,read);attach(voice,transcript,toolbar);
    const f = create("form", {id:"new-report", novalidate:"novalidate"});
    f.innerHTML = `
      <fieldset class="cj-step" data-title="Eşya bilgileri">
        <legend tabindex="-1">Eşya bilgileri</legend>
        <div class="form-grid">
          <label class="full">İlan türü<select name="reportType" required><option value="Lost">Kayıp eşya</option><option value="Found">Bulunan eşya</option></select></label>
          <label class="full">Eşya adı<input name="title" required minlength="3" maxlength="120" placeholder="Örn. siyah kablosuz kulaklık"></label>
          <label class="full">Açıklama<textarea name="description" maxlength="2000" placeholder="Eşyayı tarif et. Kimlik veya iletişim bilgisi paylaşma."></textarea></label>
          <div class="full cj-create-category">
            <label>Kategori<input name="category" required minlength="2" maxlength="60" placeholder="Örn. elektronik"></label>
            <label class="cj-category-choice">
              <input name="categoryUnknown" type="checkbox" value="true" aria-describedby="cj-category-unknown-help">
              Kategoriyi bilmiyorum
            </label>
            <p id="cj-category-unknown-help" class="muted">Bu seçenekle kategori “Belirtilmemiş” olarak kaydedilir.</p>
          </div>
          <label>Renk<input name="color" maxlength="40"></label>
          <label>Marka<input name="brand" maxlength="60"></label>
        </div>
      </fieldset>
      <fieldset class="cj-step" data-title="Konum ve tarih">
        <legend tabindex="-1">Konum ve tarih</legend>
        <div class="form-grid">
          <label>Konum<input name="locationText" required minlength="3" maxlength="140" placeholder="Örn. kütüphane giriş katı"></label>
          <label>Olay tarihi ve saati<input type="datetime-local" name="occurredAt" required></label>
        </div>
      </fieldset>
      <fieldset class="cj-step" data-title="Kontrol ve fotoğraf">
        <legend tabindex="-1">Kontrol ve fotoğraf</legend>
        <dl class="cj-review"></dl>
        <p>İlanı oluşturduktan sonra isteğe bağlı olarak bir fotoğraf yükleyebilirsin.</p>
        <p class="warning">Kaydetmeden önce ad, telefon, öğrenci numarası veya kişisel adres paylaşmadığını kontrol et.</p>
      </fieldset>
    `;
    const categoryInput = f.elements.category;
    const categoryUnknown = f.elements.categoryUnknown;
    function syncCategoryChoice() {
      categoryInput.disabled = categoryUnknown.checked;
      categoryInput.setCustomValidity("");
    }
    function reportValues() {
      const values = formValues(f);
      values.category = categoryUnknown.checked ? "Belirtilmemiş" : categoryInput.value;
      return values;
    }
    categoryUnknown.addEventListener("change", syncCategoryChoice);
    const steps = [...f.querySelectorAll(".cj-step")];
    const overview = create("ol", {class:"cj-steps", "aria-label":"İlan oluşturma adımları"});
    for (const step of steps) overview.append(node("li", "", step.dataset.title));
    steps[0].querySelector(".form-grid").prepend(voice);
    voice.classList.add("full");
    // Explicit preview only: never overwrite a category without a separate
    // user action, and never auto-store a server-generated suggestion.
    const categoryHint = create("div", {class:"full category-hint"});
    const categoryButton = button("Başlıktan kategori öner", async () => {
      const requestedTitle = f.elements.title.value.trim();
      if (requestedTitle.length < 3 || requestedTitle.length > 120) {
        throw new Error("Önce 3-120 karakterlik bir ilan başlığı gir.");
      }
      // Discard any previous apply button before requesting a new preview.
      categoryHint.querySelectorAll("button").forEach(b => {
        if (b !== categoryButton) b.remove();
      });
      categoryButton.disabled = true;
      categoryHintText.textContent = "Kategori önerisi kontrol ediliyor...";
      try {
        const payload = await request("/api/v1/reports/category-suggestion", {
          method:"POST",body:{title:requestedTitle}
        });
        if (f.elements.title.value.trim() !== requestedTitle) {
          categoryHintText.textContent = "Başlık değişti. Öneriyi yeniden iste.";
          return;
        }
        if (!window.KayipCategorySuggestion) throw new Error("Kategori öneri modülü yok.");
        const suggestion = window.KayipCategorySuggestion.summarize(payload);
        categoryHintText.textContent = suggestion.category
          ? `Önerilen kategori: ${suggestion.category}. ${suggestion.message}`
          : suggestion.message;
        if (suggestion.category) {
          const suggested = suggestion.category;
          const apply = button("Öneriyi kategoriye uygula", () => {
            if (f.elements.title.value.trim() !== requestedTitle) {
              categoryHintText.textContent = "Başlık değişti. Öneriyi yeniden iste.";
              apply.remove();
              return;
            }
            const existing = categoryUnknown.checked ? "" : categoryInput.value.trim();
            if (existing && existing !== suggested &&
                !confirm(`Mevcut kategori değiştirilsin mi? Yeni kategori: ${suggested}`)) return;
            categoryUnknown.checked = false;
            categoryInput.value = suggested;
            syncCategoryChoice();
            remember();
            categoryHintText.textContent =
              `Kategori ${suggested} olarak forma yazıldı. İlan henüz kaydedilmedi; bilgileri kontrol et.`;
            apply.remove();
          });
          categoryHint.append(apply);
        }
      } finally { categoryButton.disabled = false; }
    });
    const categoryHintText = node("p", "muted",
      "Öneriler kural tabanlıdır; otomatik kaydedilmez ve fotoğraftaki eşyanın doğrulandığı anlamına gelmez.");
    categoryHint.append(categoryButton, categoryHintText);
    categoryInput.closest(".cj-create-category").after(categoryHint);
    let pickedPoint = canPublishLocation ? (draftState.point ?? null) : null;
    if (!canPublishLocation) draftState.point = null;
    const pointBox=create("div",{class:"full report-location-choice"});
    const pointInfo=node("p","muted","İsteğe bağlı: olayın yaklaşık konumunu haritadan seç. Ev adresi, yurt odası veya kişisel bir konum seçme. Mavi nokta tam seçimini, yeşil kesikli daire yaklaşık paylaşım bölgesini gösterir. Yalnızca yaklaşık 100 metre hassasiyetindeki koordinatlar giriş yapmış kullanıcıların haritasında görünür.");
    const pointView=create("div",{class:"campus-map"});pointView.hidden=true;
    const selectPoint=button("Haritadan yaklaşık konum seç",()=>{
      if (!canPublishLocation) return;
      if(!confirm("Konumu seçmek için tarayıcın OpenStreetMap sunucusuna bağlanır. Harita cihaz konumunu okumaz. Devam edilsin mi?"))return;
      pointView.hidden=false;
      window.KayipCampusMap.pick(pointView,p=>{
        pickedPoint=p;
        draftState.point = p;
        pointInfo.textContent=`Paylaşılacak yaklaşık konum: ${p.latitude}, ${p.longitude}. Mavi nokta yalnızca seçim önizlemesidir. İlan kaydedilene kadar paylaşılmaz.`;
      }, pickedPoint);
      selectPoint.disabled=true;
    });
    const clearPoint=button("Konum seçimini temizle",()=>{
      pickedPoint=null;
      draftState.point = null;
      pointInfo.textContent="Haritada konum seçilmedi. İlan yalnızca konum açıklamasıyla oluşturulabilir.";
      if(!pointView.hidden){window.KayipCampusMap.dispose();pointView.hidden=true;selectPoint.disabled=false;}
    });
    if (!canPublishLocation) {
      selectPoint.disabled = true;
      clearPoint.disabled = true;
      pointInfo.textContent = "Yaklaşık konum paylaşımı şu anda kullanılamıyor. İlanını konum açıklamasıyla oluşturabilirsin; harita işareti gönderilmeyecek.";
    }
    attach(pointBox,pointInfo,selectPoint,clearPoint,pointView);
    steps[1].append(pointBox);
    if (pickedPoint) pointInfo.textContent = `Seçilen yaklaşık konum: ${pickedPoint.latitude}, ${pickedPoint.longitude}.`;

    f.elements.title.addEventListener("input", () => {
      categoryHint.querySelectorAll("button").forEach(button => {
        if (button !== categoryButton) button.remove();
      });
      categoryHintText.textContent = "Başlık değişti. Güncel öneri için butona yeniden bas.";
    });
    f.elements.occurredAt.value = localDate(new Date());
    const {categoryUnknown: unknown, ...savedFields} = draftState.fields ?? {};
    for (const [name, value] of Object.entries(savedFields)) f.elements[name].value = value;
    categoryUnknown.checked = unknown === "true";
    syncCategoryChoice();
    const remember = () => { draftState.fields = {...formValues(f),category:categoryInput.value}; };
    f.addEventListener("input", remember);
    f.addEventListener("change", remember);
    const error = create("p", {class:"cj-form-error",role:"alert"});
    const controls = create("div", {class:"actions cj-step-controls"});
    const back = button("Geri", () => showStep(draftState.step - 1, true));
    const next = button("Devam et", advance, "primary");
    const save = create("button", {class:"btn primary", type:"submit"}, "Gizlilik kontrolü ve ilanı kaydet");
    let submitting = false;
    function renderReview() {
      const review = f.querySelector(".cj-review");
      const v = reportValues();
      clear(review);
      for (const [label, value] of [
        ["İlan türü", v.reportType === "Lost" ? "Kayıp eşya" : "Bulunan eşya"],
        ["Eşya adı", v.title], ["Açıklama", v.description], ["Kategori", v.category],
        ["Renk", v.color], ["Marka", v.brand], ["Konum", v.locationText], ["Olay tarihi", dt(v.occurredAt)],
        ["Harita konumu", pickedPoint ? "Yaklaşık işaret seçildi" : "Seçilmedi"]
      ]) {
        if (value) attach(review, node("dt", "", label), node("dd", "", value));
      }
    }
    function showStep(index, focus) {
      const last = index === steps.length - 1;
      draftState.step = index;
      error.textContent = "";
      if (!pointView.hidden && index !== 1) {
        window.KayipCampusMap.dispose();
        pointView.hidden = true;
        selectPoint.disabled = false;
      }
      steps.forEach((step, i) => {
        step.hidden = i !== index;
        if (i === index) overview.children[i].setAttribute("aria-current", "step");
        else overview.children[i].removeAttribute("aria-current");
      });
      back.hidden = index === 0;
      next.hidden = last;
      save.hidden = !last;
      if (last) renderReview();
      if (focus) {
        steps[index].querySelector("legend").focus();
        journey?.settle(steps[index]);
      }
    }
    function valid(field) {
      if (!field.willValidate) return true;
      field.setCustomValidity("");
      const short = field.required && field.minLength > 0 && field.value.trim().length < field.minLength;
      if (short) field.setCustomValidity(`En az ${field.minLength} karakter gir.`);
      if (field.name === "occurredAt" && Date.parse(field.value) > Date.now() + 86400000) {
        field.setCustomValidity("Olay tarihi en fazla bir gün ileride olabilir.");
      }
      return field.validity.valid;
    }
    function revealError(index) {
      showStep(index, false);
      const field = [...steps[index].elements].find(input => !valid(input));
      error.textContent = `${field.labels[0].textContent.trim()} — ${field.validationMessage}`;
      field.focus();
      field.reportValidity();
    }
    function advance() {
      if (core.firstInvalidStep([steps[draftState.step]], valid) === 0) revealError(draftState.step);
      else showStep(draftState.step + 1, true);
    }
    attach(controls, back, next, save);
    attach(f, error, controls);
    attach(pan, overview, f);
    showStep(draftState.step, false);
    f.addEventListener("submit", async event => {
      event.preventDefault();
      if (submitting) return;
      if (draftState.step !== steps.length - 1) { advance(); return; }
      const invalid = core.firstInvalidStep(steps, valid);
      if (invalid >= 0) { revealError(invalid); return; }
      submitting = true;
      back.disabled = save.disabled = true;
      error.textContent = "";
      const v = reportValues();
      let write;
      try {
        const when = new Date(v.occurredAt);
        // Fail closed if the authenticated backend preflight endpoint is unavailable.
        const check=await request("/api/v1/assistant/privacy-check",{method:"POST",body:{title:v.title,description:v.description,locationText:v.locationText}});
        const result=window.KayipPrivacyGuard.summarize(check);
        if(result.blocked)throw new Error("Hassas bilgi olasılığı: "+result.reasons.join("; ")+". Lütfen alanları düzenle; ilan kaydedilmedi.");
        if(!confirm("Otomatik metin kontrolü tüm riskleri yakalayamaz. İlan başlığı, konum ve açıklamanda kişisel bilgi olmadığını kontrol ettin mi? Kaydedilsin mi?"))return;
        const payload={reportType:v.reportType,category:v.category,title:v.title,description:v.description,color:v.color||null,brand:v.brand||null,locationText:v.locationText,occurredAt:when.toISOString(),latitude:pickedPoint?.latitude??null,longitude:pickedPoint?.longitude??null};
        // Let the original write settle even if the form was left.
        write = reportWrite = request("/api/v1/reports/",{method:"POST",body:payload},null);
        const created = await write;
        if (reportDraft === draftState) reportDraft = undefined;
        if (!el.isConnected) {
          if (state.token && state.page === "create") await goto("mine", {focus:true,notice:"İlan kaydedildi."});
          return;
        }
        clear(pan);
        const title = create("h2", {tabindex:"-1"}, "İlan kaydedildi");
        const actions = create("div", {class:"actions cj-quick"});
        const feedback = photoFeedback();
        let stored = false;
        const upload = button("Fotoğraf yükle", () => uploadPhoto(created, feedback, () => {
          stored = true;
          upload.textContent = "Fotoğraf mevcut";
        }), "primary");
        bindPhotoControls(created.id, busy => { upload.disabled = busy || stored; });
        attach(actions, upload, button("İlanlarıma git", () => goto("mine", {focus:true})));
        attach(pan, title, node("p", "", created.title),
          node("p", "muted", "Fotoğraf önce özel alanda saklanır. Paylaşımı ilan detayından yönetebilirsin."), actions, feedback.container);
        title.focus();
      } catch (errorResponse) {
        if (errorResponse.name === "AbortError") return;
        if (el.isConnected) error.textContent = errorResponse.message;
        else if (write === reportWrite && state.token && state.page === "create") {
          reportWrite = undefined;
          await goto("create", {focus:true});
          if (state.page === "create") message(errorResponse.message, true);
        }
      } finally {
        if (write && write === reportWrite) reportWrite = undefined;
        submitting = false;
        back.disabled = save.disabled = false;
      }
    });
  }
  function localDate(d){const off=d.getTimezoneOffset();return new Date(d.getTime()-off*60000).toISOString().slice(0,16);}
  async function search(el) {
    const panel = create("section", {class:"cj-core cj-search", "aria-label":"Görünür ilanları ara"});
    const intro = create("div", {class:"cj-search-intro"});
    attach(intro,
      node("p","cj-search-eyebrow","KAMPÜSTE EŞYA BUL"),
      node("p","cj-search-lead",
        "Eşya adı, kampüs konumu veya ayrıntılı filtrelerle aradığın ilanı bul."),
      node("p","cj-search-privacy",
        "Yalnızca görünür ilanlar listelenir. İlan fotoğrafları, paylaşım izni varsa açılır."));
    const form = create("form", {class:"cj-search-form",role:"search", "aria-label":"İlan arama",autocomplete:"off"});
    form.innerHTML = `<label class="cj-search-query" for="cj-search-q">Eşya adı veya konum<input id="cj-search-q" type="search" name="q" minlength="2" maxlength="120" placeholder="Örn. kulaklık veya kütüphane"></label>
      <button class="btn primary" type="submit">İlanları ara</button>
      <details class="cj-search-filter-panel">
        <summary>Aramayı daralt <span class="cj-search-filter-count" aria-live="polite">Filtre yok</span></summary>
        <fieldset class="cj-search-filters">
        <legend>İlan özellikleri</legend>
        <label for="cj-search-type">İlan türü<select id="cj-search-type" name="reportType"><option value="">Tümü</option><option value="Lost">Kayıp eşya</option><option value="Found">Bulunan eşya</option></select></label>
        <label for="cj-search-category">Kategori<input id="cj-search-category" name="category" maxlength="80" placeholder="Örn. Kulaklık"></label>
        <label for="cj-search-brand">Marka<input id="cj-search-brand" name="brand" maxlength="80" placeholder="Örn. JBL"></label>
        <label for="cj-search-color">Renk<input id="cj-search-color" name="color" maxlength="80" placeholder="Örn. Siyah"></label>
        <label for="cj-search-location">Konum<input id="cj-search-location" name="location" maxlength="80" placeholder="Örn. Kütüphane"></label>
        <button class="btn cj-search-reset" type="reset">Filtreleri temizle</button>
        <div class="cj-search-date-range">
          <label for="cj-search-date-from">Olay tarihi – başlangıç<input id="cj-search-date-from" type="date" name="dateFrom" min="1900-01-01" max="9998-12-31"></label>
          <label for="cj-search-date-to">Olay tarihi – bitiş<input id="cj-search-date-to" type="date" name="dateTo" min="1900-01-01" max="9998-12-31"></label>
          <p class="cj-search-date-note">Tarih aralığı Türkiye saatine (UTC+03:00) göre değerlendirilir. Takvim biçimi tarayıcı ayarlarına bağlıdır.</p>
        </div>
      </fieldset></details>`;
    const filterPanel = form.querySelector(".cj-search-filter-panel");
    filterPanel.open = window.matchMedia("(min-width: 901px)").matches;
    const filterCount = form.querySelector(".cj-search-filter-count");
    const filterNames = ["reportType", "category", "brand", "color", "location", "dateFrom", "dateTo"];
    function updateFilterCount() {
      const count = filterNames.filter(name => form.elements[name].value.trim()).length;
      filterCount.textContent = count ? count + " filtre seçili" : "Filtre yok";
    }
    form.addEventListener("input", updateFilterCount);
    form.addEventListener("change", updateFilterCount);
    const status = create("p", {class:"cj-inline-status",role:"status",tabindex:"-1"},
      "Eşya adı veya konum yazabilir ya da en az bir filtre seçebilirsin.");
    // Only applied filters are shown; edits are not reflected until a new search.
    const appliedFilters = create("ul", {class:"cj-search-applied","aria-label":"Uygulanan arama ölçütleri",hidden:""});
    const labels = {reportType:"İlan türü",category:"Kategori",brand:"Marka",color:"Renk",location:"Konum",dateFrom:"Başlangıç",dateTo:"Bitiş"};
    function showAppliedFilters(q, filters) {
      clear(appliedFilters);
      if (q) appliedFilters.append(node("li", "", "Arama: " + q));
      for (const [name,value] of filters) {
        const display = name === "reportType" ? (value === "Lost" ? "Kayıp eşya" : "Bulunan eşya") :
          name === "dateFrom" || name === "dateTo" ? value.split("-").reverse().join(".") : value;
        appliedFilters.append(node("li", "", labels[name] + ": " + display));
      }
      appliedFilters.hidden = !appliedFilters.childElementCount;
    }
    function categoryIcon(category) {
      const key = String(category || "").toLowerCase().normalize("NFD").replace(/[\u0300-\u036f]/g,"").replace(/ı/g,"i").trim();
      const kinds = new Map([["kulaklik","headphones"],["headphones","headphones"],["telefon","phone"],
        ["phone","phone"],["cep telefonu","phone"],["canta","bag"],["bag","bag"],
        ["cuzdan","wallet"],["wallet","wallet"],["anahtar","key"],["key","key"],
        ["kitap","book"],["book","book"]]);
      return overviewIcon(kinds.get(key) || "box", "cj-search-category-icon");
    }
    const results = create("div", {class:"cj-search-results"});
    const pagination = create("nav", {class:"cj-search-pagination","aria-label":"Arama sonuçları sayfaları",hidden:""});
    let pending;
    let appliedQuery = null;
    form.addEventListener("reset", () => {
      pending?.abort();
      clear(results);
      clear(pagination);
      pagination.hidden = true;
      appliedQuery = null;
      clear(appliedFilters);
      appliedFilters.hidden = true;
      results.removeAttribute("aria-busy");
      status.textContent = "Filtreler temizlendi. Yeni bir arama yapabilirsin.";
      filterCount.textContent = "Filtre yok";
    });
    form.addEventListener("submit", (event) => {
      event.preventDefault();
      pending?.abort();
      clear(results);
      clear(pagination);
      pagination.hidden = true;
      appliedQuery = null;
      clear(appliedFilters);
      appliedFilters.hidden = true;
      results.removeAttribute("aria-busy");
      updateFilterCount();
      const values = formValues(form);
      const q = values.q.trim();
      const filters = new URLSearchParams();
      for (const name of filterNames) {
        const value = values[name].trim();
        if (value) filters.set(name, value);
      }
      const suffix = filters.size ? "&" + filters.toString() : "";
      if (q.length === 1 || (!q && !suffix)) {
        status.textContent = "En az iki karakter yaz veya bir filtre seç.";
        form.elements.q.focus();
        return;
      }
      if (values.dateFrom && values.dateTo && values.dateFrom > values.dateTo) {
        filterPanel.open = true;
        status.textContent = "Başlangıç tarihi bitiş tarihinden sonra olamaz.";
        form.elements.dateTo.focus();
        return;
      }
      appliedQuery = {q, suffix};
      showAppliedFilters(q, filters);
      void loadPage(1);
    });
    async function loadPage(page, moveFocus = false) {
      if (!appliedQuery || !results.isConnected) return;
      const {q, suffix} = appliedQuery;
      pending?.abort();
      pending = new AbortController();
      const signal = pending.signal;
      clear(results);
      clear(pagination);
      pagination.hidden = true;
      status.textContent = "İlanlar aranıyor…";
      if (moveFocus) status.focus();
      results.setAttribute("aria-busy", "true");
      try {
        const response = await request("/api/v1/search/reports?q=" + encodeURIComponent(q) + "&limit=12&page=" + page + suffix, {signal});
        if (signal.aborted || !results.isConnected) return;
        if (!Array.isArray(response?.items) || response.page !== page ||
            response.pageSize !== 12 || typeof response.hasNext !== "boolean")
          throw new Error("Invalid paginated search response");
        const data = response.items;
        status.textContent = data.length ? `${data.length} ilan listelendi · Sayfa ${page}.` :
          "0 ilan listelendi.";
        if (!data.length) {
          const empty = create("section", {class:"cj-search-empty","aria-label":"Arama sonucu yok"});
          const emptyIcon = create("div", {class:"cj-search-empty-icon","aria-hidden":"true"});
          emptyIcon.append(overviewIcon("search", "cj-search-category-icon"));
          const emptyCopy = create("div", {class:"cj-search-empty-copy"});
          attach(emptyCopy, node("h2", "", "Aramana uygun ilan bulunamadı"),
            node("p", "", "Filtrelerden birini kaldırarak veya farklı bir eşya adı yazarak yeniden deneyebilirsin."),
            button("Yeni arama", () => { form.reset(); form.elements.q.focus(); }));
          attach(empty, emptyIcon, emptyCopy);
          results.append(empty);
        }
        for (const {type, title, items} of core.partitionReports(data)) {
          if (!items.length) continue;
          const group = create("section", {class:"cj-search-group","data-kind":type});
          const header = create("div", {class:"cj-search-group-heading"});
          attach(header, node("h2", "", title),
            node("span", "cj-search-group-count", items.length + " ilan"));
          group.append(header);
          for (const item of items) {
            const row = create("details", {class:"cj-search-item"});
            const summary = create("summary");
            attach(summary, categoryIcon(item.category), node("strong", "", item.title),
              node("span", "", [item.category, item.locationText].filter(Boolean).join(" · ")),
              node("span", "cj-search-date", "Olay tarihi · " + dt(item.occurredAt)));
            const detail = create("div", {class:"cj-search-detail"});
            const photoHost = create("div");
            const preview = button("Paylaşılan fotoğrafı gör", () => window.KayipPhotoShare.viewShared({
              report:item, host:photoHost, loadPhoto:loadPrivateImage, trigger:preview
            }));
            const facts = create("dl", {class:"cj-search-facts"});
            for (const [label, value] of [["Marka", item.brand], ["Renk", item.color]]) {
              const fact = create("div");
              attach(fact, node("dt", "", label), node("dd", "", value || "Belirtilmedi"));
              facts.append(fact);
            }
            attach(detail, facts, preview, photoHost);
            row.addEventListener("keydown", event => {
              if (event.key !== "Escape" || !row.open) return;
              row.open = false;
              summary.focus();
            });
            group.append(attach(row, summary, detail));
          }
          results.append(group);
        }
        if (page > 1 || response.hasNext) {
          const previous = button("← Önceki", () => void loadPage(page - 1, true));
          const next = button("Sonraki →", () => void loadPage(page + 1, true));
          previous.disabled = page === 1;
          next.disabled = !response.hasNext;
          const current = node("span", "cj-search-page-current", "Sayfa " + page);
          current.setAttribute("aria-current", "page");
          attach(pagination, previous, current, next);
          pagination.hidden = false;
        }
        if (results.childElementCount) journey?.settle(results);
      } catch (error) {
        if (!signal.aborted && form.isConnected && error.name !== "AbortError") {
          status.textContent = "Arama tamamlanamadı. Bağlantıyı kontrol edip tekrar dene.";
        }
      } finally {
        if (!signal.aborted) results.removeAttribute("aria-busy");
      }
    }
    attach(panel, intro, form, status, appliedFilters, results, pagination);
    el.append(panel);
  }
  function claimInfoRow(title, value) {
    const row = create("div", {class:"details-item"});
    attach(row, node("strong", "", title), node("span", "", val(value)));
    return row;
  }
  function claimPanel(title) {
    const host = $("claim-detail");
    if (!host) return null;
    claimPanels.get(host)?.abort();
    const controller = new AbortController();
    claimPanels.set(host, controller);
    const active = document.activeElement;
    if (active?.closest(".cj-claim-row")) claimTriggers.set(host, active);
    const trigger = claimTriggers.get(host);
    const panel = create("div");
    const heading = create("h2", {tabindex:"-1"}, title);
    function close() {
      controller.abort();
      clear(host);
      host.hidden = true;
      if (trigger?.isConnected) trigger.focus();
    }
    panel.addEventListener("keydown", event => {
      if (event.key !== "Escape") return;
      event.preventDefault();
      close();
    });
    attach(panel, heading, button("Kapat", close));
    host.replaceChildren(panel);
    host.hidden = false;
    heading.focus();
    journey?.settle(panel);
    return panel;
  }

  function claimTimeline(claim) {
    const list = create("ol", {class:"cj-claim-timeline","aria-label":"Kayıtlı talep geçmişi"});
    for (const event of trust.claimHistory(claim)) {
      const step = create("li");
      attach(step, node("strong", "", event.title),
        create("time", {datetime:event.date}, dt(event.date)));
      list.append(step);
    }
    return list;
  }

  async function claimDetail(item, isReceived) {
    if (state.page !== "claims") return;
    const panel = claimPanel("Başvuru ayrıntıları");
    if (!panel) return;
    const loading = create("p", {role:"status"}, "Ayrıntılar yükleniyor…");
    panel.append(loading);
    try {
      const data = await request(`/api/v1/claims/${encodeURIComponent(item.id)}`);
      if (!panel.isConnected) return;
      const ownId = isReceived ? data.foundReportId : data.lostReportId;
      const otherId = isReceived ? data.lostReportId : data.foundReportId;
      const ownReport = await request(`/api/v1/reports/${encodeURIComponent(ownId)}`)
        .catch(error => { if (error.name === "AbortError") throw error; return null; });
      if (!panel.isConnected) return;
      let otherReport;
      if (ownReport?.status === "Active" && !ownReport.isHidden) {
        const candidates = await request(`/api/v1/reports/${encodeURIComponent(ownId)}/matches?minScore=0.45&limit=50`)
          .catch(error => { if (error.name === "AbortError") throw error; return []; });
        if (!panel.isConnected) return;
        otherReport = candidates.find(match => match.candidate.id === otherId)?.candidate;
      }
      const compare = create("div", {class:"cj-claim-compare"});
      for (const [title, report] of [
        ["Kayıp ilanı", isReceived ? otherReport : ownReport],
        ["Bulunan ilanı", isReceived ? ownReport : otherReport]
      ]) {
        const card = create("section");
        attach(card, node("h3", "", title),
          node("strong", "", report?.title || "İlan bilgisi gizli veya erişilemiyor."),
          report ? node("p", "", [report.category, report.locationText].filter(Boolean).join(" · ")) :
            node("p", "muted", "İlanın önizlemesi yalnızca yetkili erişimde gösterilir."));
        compare.append(card);
      }
      loading.remove();
      panel.dataset.claimDetailId = item.id;
      const currentBadge = badge(data.status);
      currentBadge.dataset.status = data.status;
      attach(panel, currentBadge, compare, node("h3", "", "Kayıtlı geçmiş"), claimTimeline(data),
        node("p", "warning", "Eşleşme puanı sahiplik kanıtı değildir."));
    } catch (error) {
      if (loading.isConnected && error.name !== "AbortError") loading.textContent = "Başvuru ayrıntıları alınamadı.";
    }
  }
  // Step 33.18: claim participants only. Never cache chats in browser storage.
  // All messages are plain text DOM nodes, never innerHTML.
  async function claimConversation(item, isReceived) {
    if (state.page !== "claims") return;
    const host = claimPanel("Güvenli başvuru mesajları");
    if (!host) return;
    const loading = create("p", {role:"status",tabindex:"-1"}, "Mesajlar yükleniyor…");
    host.append(loading);
    const scope = combineAbortSignals([view.signal, claimPanels.get(host.parentElement).signal]);
    const thread = create("div", {class:"conversation-thread",role:"log"});
    const ownRole = isReceived ? "finder" : "requester";
    const mutation = window.KayipMessageMutation;
    const mutationBase = `/api/v1/claims/${encodeURIComponent(item.id)}/messages`;
    const displayed = new WeakMap();
    let data, poll, form, submitButton, generation = 0, mutationBusy = false;
    let terminal = false;
    host.dataset.claimConversationId = item.id;
    const readOnly = node("p", "warning",
      "Bu başvuru için mesaj gönderme kapalıdır. Önceki kayıtlar yalnızca yetkili taraflara açıktır.");
    readOnly.hidden = true;
    const refresh = button("Yenile", () => poll.refresh());
    const emptyThread = node("p", "muted", "Bu başvuruda henüz mesaj bulunmuyor.");
    attach(host,
      node("p", "muted", "Yalnızca talebin iki tarafı erişebilir. Kimlik veya iletişim bilgisi paylaşmayın. Mesajlar sahiplik kanıtı değildir."),
      thread, emptyThread, readOnly, refresh);
    emptyThread.hidden = true;

    function renderClaimMessage(m) {
      const own = m.senderRole === ownRole;
      const bubble = create("div", {class:"conversation-message" + (own ? " own" : ""),tabindex:"-1"});
      const removed = m.deletedAtUtc != null;
      attach(bubble,
        node("strong", "", own ? "Ben" : "Karşı taraf"),
        node("p", removed ? "message-deleted-text" : "", removed ? "Bu mesaj silindi." : m.body),
        create("time", {datetime:m.createdAtUtc}, dt(m.createdAtUtc)));
      const editor = mutation?.decorate(bubble,m,{own,open:data.canSend === true,base:mutationBase,claim:true,
        request:(path,options) => request(path,options,scope),
        alive:()=>!scope.aborted && host.isConnected && bubble.isConnected && data?.canSend === true,
        acquire:()=>{
          if (!data?.canSend || mutationBusy || pendingClaimMessageIds.get(item.id)?.inFlight) return false;
          generation++;
          mutationBusy = true;
          return true;
        },
        release:()=>{mutationBusy=false;poll.refresh({invalidate:true});},
        onUnavailable:()=>{ if (data) paint({...data,canSend:false}); },
        onUpdated:updated=>{
          const next=renderClaimMessage(updated);
          next.dataset.syncId=updated.id;
          bubble.replaceWith(next);
          next.focus();
        }
      });
      displayed.set(bubble, {message:m, writable:data.canSend, editor});
      return bubble;
    }
    function ensureComposer() {
      if (form) return;
      if (data.canSend) {
        form = create("form", {class:"conversation-form"});
        const label = node("label", "", "Mesaj (2–500 karakter, tek satır)");
        const field = create("textarea", {
          rows:"2",maxlength:"500",required:"required",
          placeholder:"Örneğin: Kulaklığın ayırt edici özelliğini tarif edebilir misiniz?"
        });
        label.append(field);
        const confirmLabel = create("label", {class:"conversation-confirm"});
        const confirmInput = create("input", {type:"checkbox",required:"required"});
        confirmLabel.append(confirmInput, node("span", "",
          "Mesajı kontrol ettim; kişisel iletişim, kimlik, adres veya ödeme bilgisi paylaşmıyorum."));
        const send = create("button", {type:"submit",class:"btn primary"}, "Mesaj gönder");
        submitButton = send;
        const feedback = create("p", {role:"status",class:"cj-chat-feedback"});
        form.append(label, confirmLabel, send, feedback);
        form.addEventListener("submit", async e => {
          e.preventDefault();
          if (!confirmInput.checked) return;
          if (scope.aborted || !form.isConnected || !data?.canSend || send.disabled || mutationBusy) return;
          const body = field.value.trim();
          if (body.length < 2 || body.length > 500 || /[\r\n]/.test(body)) {
            feedback.textContent = "Mesaj 2–500 karakterlik tek satır olmalı.";
            return;
          }
          // Keep this UUID after an unknown HTTP result. A retry of the same
          // draft reuses the same database message identity.
          const pending = pendingClaimMessageIds.get(item.id);
          if (pending?.inFlight) {
            feedback.textContent = "Önceki gönderim hâlâ sürüyor.";
            return;
          }
          const messageId = pending?.body === body ? pending.id : window.crypto?.randomUUID?.();
          if (!messageId) {
            feedback.textContent = "Güvenli işlem kimliği üretilemiyor. HTTPS bağlantısı gerekli.";
            return;
          }
          const attempt = {id:messageId, body, inFlight:true};
          pendingClaimMessageIds.set(item.id, attempt);
          generation++;
          send.disabled = true;
          field.disabled = confirmInput.disabled = refresh.disabled = true;
          feedback.textContent = "Mesaj gönderiliyor…";
          try {
            await writeOnce(`claim-message:${item.id}`, () =>
              request(`/api/v1/claims/${encodeURIComponent(item.id)}/messages/`, {
                method:"POST",body:{body,privacyReviewed:true,messageId}
              }, scope));
            if (pendingClaimMessageIds.get(item.id) === attempt)
              pendingClaimMessageIds.delete(item.id);
            if (form.isConnected) {
              field.value = "";
              confirmInput.checked = false;
              feedback.textContent = "Mesaj gönderildi.";
            }
          } catch(err) {
            if (form.isConnected && err.name !== "AbortError") {
              if ([403,404,409].includes(err.status) && data) paint({...data,canSend:false});
              feedback.textContent = err.message;
            }
          } finally {
            attempt.inFlight = false;
            field.disabled = confirmInput.disabled = refresh.disabled = false;
            send.disabled = !data?.canSend;
            poll.refresh({invalidate:true});
          }
        });
        host.append(form);
        journey?.settle(thread);
      }
    }

    function paint(next) {
      data = {...next,canSend:next.canSend && !terminal};
      const previousScroll = thread.scrollTop;
      const focused = document.activeElement;
      const focusedRow = focused?.closest("[data-sync-id]");
      const selected = document.getSelection();
      let restore;
      const messages = trust.messageSnapshot(data.messages);
      trust.reconcile(thread, messages, (m, previous) => {
        const old = displayed.get(previous);
        const current = old && (old.message.revision ?? 0) > (m.revision ?? 0) ? old.message : m;
        if (old?.editor?.observe(current, data.canSend && current.senderRole === ownRole)) return previous;
        if (old && old.writable === data.canSend && !old.editor?.blocked &&
            (JSON.stringify(old.message) === JSON.stringify(current) ||
             (current.senderRole !== ownRole && !current.deletedAtUtc &&
              selected && !selected.isCollapsed && previous.contains(selected.anchorNode)))) return previous;
        const nextRow = renderClaimMessage(current);
        if (previous && focusedRow === previous) restore = nextRow;
        return nextRow;
      });
      thread.scrollTop = previousScroll;
      if (restore) restore.focus({preventScroll:true});
      else if (focusedRow && !focusedRow.isConnected) refresh.focus({preventScroll:true});
      emptyThread.hidden = messages.length !== 0;
      readOnly.hidden = data.canSend;
      ensureComposer();
      if (submitButton) submitButton.disabled = !data.canSend;
    }

    function revokeAccess() {
      const focused = document.activeElement;
      data = null;
      clear(thread);
      form?.remove();
      emptyThread.hidden = readOnly.hidden = refresh.hidden = true;
      loading.textContent = "Bu görüşmeye artık erişilemiyor.";
      if (focused && (!focused.isConnected || focused === refresh)) loading.focus({preventScroll:true});
      poll();
    }
    function lockConversation() {
      terminal = true;
      if (data?.canSend) paint(data);
    }
    host.addEventListener("claim-read-only", lockConversation);
    host.addEventListener("claim-unavailable", revokeAccess);
    if (!["Pending","Approved"].includes(item.status)) lockConversation();

    poll = startPolling(async signal => {
      const epoch = generation;
      if (mutationBusy || pendingClaimMessageIds.get(item.id)?.inFlight) return;
      try {
        const next = await request(`/api/v1/claims/${encodeURIComponent(item.id)}/messages/`, {signal}, scope);
        if (signal.aborted || !host.isConnected || epoch !== generation) return;
        if (!Array.isArray(next?.messages) || typeof next.canSend !== "boolean") throw new Error("Geçersiz görüşme yanıtı.");
        if (loading.textContent) loading.textContent = "";
        paint(next);
      } catch (error) {
        if (signal.aborted || !host.isConnected || error.name === "AbortError") return;
        if (error.status === 403 || error.status === 404) {
          revokeAccess();
          return;
        }
        loading.textContent = "Mesajlar güncellenemedi. Yeniden denenecek.";
        return 15000;
      }
    }, {alive:() => host.isConnected, signal:scope, immediate:true});
  }

  function openHandover(item, receive) {
    if (!window.KayipHandover) throw new Error("Güvenli teslim arayüzü yüklenmedi.");
    const host = $("claim-detail");
    claimPanels.get(host)?.abort();
    const scope = view.signal;
    const ui = {
      request:(path, options) => request(path, options, scope), create, attach, node, button, message, dt,
      writeOnce, claimId:item.id, trigger:document.activeElement, motion:journey?.settle,
      onDelivered:claim => host.dispatchEvent(new CustomEvent("claim-delivered", {detail:claim})),
      recheck:() => host.dispatchEvent(new Event("claim-recheck")),
      goto:(...args) => { if (!scope.aborted) return goto(...args); },
      isActive: () => !scope.aborted && host.isConnected
    };
    if (receive) window.KayipHandover.openRedeem(host, item, ui);
    else window.KayipHandover.openIssue(host, item, ui);
  }
  async function claims(el) {
    const ownReportResponse = await request("/api/v1/reports/mine").catch(error => {
      if (error.name === "AbortError") throw error;
      return null;
    });
    if (!el.isConnected) return;
    const ownReports = Array.isArray(ownReportResponse) ? ownReportResponse : [];
    const details = create("section", {class:"panel claim-details cj-trust-detail", id:"claim-detail"});
    details.hidden = true;
    const refresh = button("Talepleri yenile", () => poll.refresh());
    const feedback = create("p", {role:"status"});
    attach(el, refresh, feedback, details);
    const lanes = [
      ["Gönderdiğim başvurular", false],
      ["Bulunan eşyalarım için gelen başvurular", true]
    ].map(([heading, isReceived]) => {
      const lane = create("section", {class:"cj-claim-lane","data-lane":isReceived ? "received" : "sent"});
      const laneHeader = create("div", {class:"cj-claim-lane-header"});
      const count = node("span", "cj-claim-count", "");
      const blank = empty("Bu bölümde henüz kayıt yok.");
      blank.hidden = true;
      const list = create("div", {class:"stack"});
      attach(laneHeader, node("h2", "", heading), count);
      attach(lane, laneHeader, blank, list);
      el.append(lane);
      return {isReceived, list, blank, count};
    });
    const renderers = new WeakMap();
    let epoch = 0, writes = 0, poll;
    function syncConversation(claims) {
      const panel = details.querySelector("[data-claim-conversation-id]");
      if (!panel) return;
      const current = claims.find(claim => claim.id === panel.dataset.claimConversationId);
      // Claim lists are capped. Use the conversation endpoint to decide read access.
      if (current && !["Pending","Approved"].includes(current.status))
        panel.dispatchEvent(new Event("claim-read-only"));
    }
    details.addEventListener("claim-recheck", () => { epoch++; poll.refresh({invalidate:true}); });
    details.addEventListener("claim-delivered", event => {
      epoch++;
      details.querySelector(".cj-handover")?.dispatchEvent(new CustomEvent("handover-unavailable",
        {detail:"Fiziksel teslim doğrulandı. Kod tüketildi."}));
      const updated = event.detail;
      if (updated?.status === "Delivered") {
        const row = [...el.querySelectorAll(".cj-claim-row")].find(row => row.dataset.syncId === updated.id);
        if (row) renderers.get(row)(updated);
      }
      poll.refresh({invalidate:true});
    });

    function renderClaim(c, isReceived) {
      const context = trust.claimContext(c, isReceived, ownReports);
      const row=create("article", {class:"record cj-claim-row"});
      const info=create("div", {class:"cj-claim-content"});
      const actions=create("div", {class:"actions cj-claim-actions"});
      const history=create("details", {class:"cj-claim-history"});
      const summary = create("summary", {}, "Başvuru geçmişini görüntüle");
      attach(history, summary, claimTimeline(c));
      let stateBadge = badge(c.status);
      attach(info,
        node("p", "cj-claim-role", context.relationship),
        node("h3", "", context.title),
        stateBadge,
        context.meta ? node("p", "cj-claim-meta", context.meta) : null,
        node("p", "cj-claim-date", "Başvuru tarihi: " + dt(c.createdAtUtc)),
        history
      );
      actions.append(button("Detayları gör", () => claimDetail(c, isReceived)));
      actions.append(button("Güvenli mesajlar", () => claimConversation(c, isReceived)));
      const detailsButton = actions.firstElementChild;
      const fixed = actions.childElementCount;
      let signature;
      function update(next) {
        const nextSignature = JSON.stringify([next.status, next.reviewedAtUtc, next.deliveredAtUtc]);
        if (signature === nextSignature) return;
        signature = nextSignature;
        c = next;
        const active = document.activeElement;
        const restore = [...actions.children].slice(fixed).some(child => child.contains(active));
        while (actions.childElementCount > fixed) actions.lastElementChild.remove();
        const newBadge = badge(c.status);
        stateBadge.replaceWith(newBadge);
        stateBadge = newBadge;
        history.lastElementChild.replaceWith(claimTimeline(c));
        function change(label, question, path, body, notice, kind) {
          const control = button(label, async () => {
            if (control.disabled || !control.isConnected) return;
            const controls = [...actions.querySelectorAll("button")];
            controls.forEach(item => { item.disabled = true; });
            writes++; epoch++;
            try {
              await writeOnce(`claim-decision:${c.id}`, async () => {
                if (!confirm(question)) return;
                const updated = await request(`/api/v1/claims/${encodeURIComponent(c.id)}/${path}`, {method:"POST", body});
                if (!row.isConnected) return;
                if (updated?.id === c.id) {
                  update(updated);
                  const conversation = details.querySelector("[data-claim-conversation-id]");
                  if (conversation?.dataset.claimConversationId === c.id &&
                      !["Pending","Approved"].includes(updated.status))
                    conversation.dispatchEvent(new Event("claim-read-only"));
                }
                message(notice,false,true,false);
              });
            } catch (error) {
              if (row.isConnected && [403,404,409].includes(error.status)) {
                while (actions.childElementCount > fixed) actions.lastElementChild.remove();
                signature = undefined;
                detailsButton.focus({preventScroll:true});
                const conversation = details.querySelector("[data-claim-conversation-id]");
                if ([403,404].includes(error.status) && conversation?.dataset.claimConversationId === c.id)
                  conversation.dispatchEvent(new Event("claim-unavailable"));
                feedback.textContent = error.message;
              } else throw error;
            } finally {
              controls.forEach(item => { item.disabled = false; });
              writes--; poll.refresh({invalidate:true});
            }
          }, kind);
          actions.append(control);
        }
        if (!isReceived && c.status === "Pending") change("Talebi iptal et",
          "Bekleyen sahiplik talebini iptal etmek istiyor musun?", "cancel", undefined, "Talep iptal edildi.", "danger");
        if (isReceived && c.status === "Pending") {
          change("Reddet", "Sahiplik talebini reddetmek istiyor musun?", "review",
            {decision:"Reject",ownershipVerified:false}, "Talep reddedildi.", "danger");
          change("Doğrulamadan sonra onayla",
            "Sahiplik bağımsız ayırt edici kanıtlarla doğrulandı mı? Eşleşme puanı kanıt değildir.", "review",
            {decision:"Approve",ownershipVerified:true}, "Talep onaylandı. Teslim işlemi ayrı bir aşamadır.", "primary");
        }
        if (c.status === "Approved") {
          const label = isReceived ? "Teslim kodu ile doğrula" : "Güvenli teslim kodu oluştur";
          const handover = button(label, () => {
            if (handover.isConnected) openHandover(c, isReceived);
          }, "primary");
          actions.append(handover);
        }
        if (restore) detailsButton.focus({preventScroll:true});
      }
      attach(row,info,actions);
      renderers.set(row, update);
      update(c);
      return row;
    }
    poll = startPolling(async signal => {
      const started = epoch;
      if (writes) return;
      try {
        const [sent, received] = await Promise.all([
          request("/api/v1/claims/mine", {signal}), request("/api/v1/claims/received", {signal})
        ]);
        if (signal.aborted || !el.isConnected || writes || started !== epoch) return;
        if (!Array.isArray(sent) || !Array.isArray(received)) throw new Error("Geçersiz talep yanıtı.");
        state.sent = sent; state.received = received;
        feedback.textContent = "";
        for (const {isReceived, list, blank, count} of lanes) {
          const items = isReceived ? received : sent;
          const label = items.length + " başvuru";
          if (count.textContent !== label) count.textContent = label;
          blank.hidden = items.length > 0;
          const active = document.activeElement;
          trust.reconcile(list, items, (item, row) => {
            if (!row) return renderClaim(item, isReceived);
            renderers.get(row)(item);
            return row;
          });
          if (active && !active.isConnected && document.activeElement === document.body)
            refresh.focus({preventScroll:true});
        }
        syncConversation([...sent, ...received]);
        const openDetail = details.querySelector("[data-claim-detail-id]");
        if (openDetail) {
          const current = [...sent, ...received].find(claim => claim.id === openDetail.dataset.claimDetailId);
          const currentBadge = openDetail.querySelector("[data-status]");
          if (current && currentBadge && current.status !== currentBadge.dataset.status) {
            const nextBadge = badge(current.status);
            nextBadge.dataset.status = current.status;
            currentBadge.replaceWith(nextBadge);
            openDetail.querySelector(".cj-claim-timeline").replaceWith(claimTimeline(current));
          }
        }
        const handoverId = details.querySelector(".cj-handover")?.dataset.claimId;
        if (handoverId && ![...sent, ...received].some(claim => claim.id === handoverId && claim.status === "Approved"))
          details.querySelector(".cj-handover").dispatchEvent(new Event("handover-unavailable"));
      } catch (error) {
        if (signal.aborted || !el.isConnected || error.name === "AbortError") return;
        feedback.textContent = "Talepler güncellenemedi. Yeniden denenecek.";
        if (error.status === 403 || error.status === 404) {
          for (const lane of lanes) { clear(lane.list); lane.count.textContent = ""; }
          claimPanels.get(details)?.abort();
          clear(details);
          details.hidden = true;
        }
        return 15000;
      }
    }, {alive:() => el.isConnected, signal:view.signal, immediate:true});
    el.append(node("p", "warning", "Sahiplik yalnızca gerçek ve bağımsız doğrulama sonrası onaylanmalıdır. Teslim kaydı sadece fiziksel teslim gerçekleştikten sonra oluşturulmalıdır."));
  }
  async function privacy(el) {
    // Preserve informational content; draft preferences are loaded only from the API.
    const sectionOne = create("section", {class:"cj-privacy",
      "aria-label":"Kişisel veri işleme ve izinler hakkında bilgi"});
    const intro = create("header", {class:"cj-privacy-intro"});
    attach(intro,
      node("p", "cj-privacy-eyebrow", "VERİ GÜVENLİĞİ VE ŞEFFAFLIK"),
      node("h2", "", "Verilerin nasıl kullanılıyor?"),
      node("p", "cj-privacy-lead",
        "Hesap bilgileri, ilanlar, konum ve iletişim özellikleri hakkında bilgilendirme."),
      node("p", "cj-privacy-preview-state",
        "Taslak bilgilendirme · Gerçek hukuki açık rıza alınmıyor"));
    const info = create("section", {class:"cj-privacy-data", "aria-label":"Veri kategorileri"});
    const details = create("div", {class:"details-grid"});
    attach(details,
      claimInfoRow("Hesap verileri", "Ad, e-posta ve güvenli parola özeti"),
      claimInfoRow("İlan verileri", "Açıklama, kategori, konum metni, tarih"),
      claimInfoRow("Fotoğraflar", "Orijinali yalnızca ilan sahibi görebilir. Diğer giriş yapmış kullanıcılar yalnızca sahibi onayladıktan sonra yayımlanan maskeli kopyayı görebilir."),
      claimInfoRow("Başvuru mesajları", "Başvurunun iki tarafına açık kısa, kalıcı metin yazışmaları; fotoğraf ve iletişim bilgisi paylaşımı yok"),
      claimInfoRow("Yaklaşık konum ve harita", "İşaret isteğe bağlıdır ve yaklaşık konumu paylaşır. OpenStreetMap altlığı yalnızca onaydan sonra açılır. Dış hizmet IP adresini ve görüntülenen harita bölgesini görebilir."),
      claimInfoRow("Sesli giriş", "Mikrofon yalnızca kullanıcı başlattığında açılır. Tarayıcı sesi kendi dış hizmetinde işleyebilir. Portal ses dosyası saklamaz."),
      claimInfoRow("İsteğe bağlı AI", "Yerel fotoğraf tanıma; açıkça talep edildiğinde ve etkinleştirildiğinde")
    );
    attach(info,
      node("h3", "", "İşlenebilen veri kategorileri"),
      node("p", "cj-privacy-helper",
        "Kullanılan özelliklere göre ilgili veri kategorileri değişebilir."),
      details);
    const documentPanel = create("section", {class:"cj-privacy-document",
      "aria-label":"Taslak aydınlatma metni"});
    const link = create("a", {href:"./gizlilik-taslagi.html",
      target:"_blank", rel:"noopener noreferrer", class:"btn secondary"},
      "Aydınlatma taslağını yeni sekmede aç");
    attach(documentPanel,
      node("h3", "", "Bilgilendirme belgesi"),
      node("p", "", "Kişisel veri işleme bilgilendirmesinin mevcut taslağını inceleyebilirsin. Bu belge henüz nihai metin değildir."),
      link);
    const notice = create("aside", {class:"cj-privacy-warning",
      "aria-label":"Onam altyapısı durumu"});
    attach(notice,
      node("strong", "", "Henüz hukuki onam alınmıyor"),
      node("p", "",
        "Yalnızca özel olarak etkinleştirilmiş geliştirme ortamında sentetik tercih kayıtları denenebilir. Gerçek veri sorumlusu, saklama süreleri ve hak başvurusu kanalları henüz onaylanmamıştır."));
    attach(sectionOne, intro, info, documentPanel, notice);
    el.append(sectionOne);
    const scope = view.signal;
    if (window.KayipPrivacyConsent && !scope.aborted)
      await window.KayipPrivacyConsent.mount(sectionOne,
        (path, options) => request(path, options, scope), scope);
  }
  $("tab-login").addEventListener("click",()=>setAuth(false));$("tab-register").addEventListener("click",()=>setAuth(true));
  $("login-form").addEventListener("submit",async e=>{e.preventDefault();const f=e.currentTarget;const b=f.querySelector("button[type=submit]");b.disabled=true;try{const v=formValues(f);await signin(studentMode ? v.studentNumber : v.email,v.password);}catch(err){message(err.message,true);}finally{b.disabled=false;}});
  $("registration-privacy-check").addEventListener("change",refreshRegistrationSubmit);
  $("registration-terms-check").addEventListener("change",refreshRegistrationSubmit);
  $("registration-retry").addEventListener("click",()=>{if (!registrationBusy) loadRegistrationDocuments();});
  $("register-form").addEventListener("submit",async e=>{
    e.preventDefault();
    const f = e.currentTarget;
    if (staffMode || f.hidden || registrationBusy || !registrationDocs || !f.reportValidity()) return;
    let payload;
    try {
      payload = registration.payloadOf(formValues(f), registrationDocs, studentMode,
        $("registration-privacy-check").checked, $("registration-terms-check").checked);
    } catch (err) { message(err.message,true); return; }
    registrationBusy = true;
    $("tab-login").disabled = $("tab-register").disabled = true;
    refreshRegistrationSubmit();
    let accepted = false, reloadDocs = false;
    try {
      await request(studentMode ? "/api/v1/auth/student-register" : "/api/v1/auth/register",{method:"POST",body:payload});
      accepted = true;
    } catch (err) {
      reloadDocs = err.status === 409 || err.status === 503;
      message(err.status === 409 ? "Belge sürümleri değişmiş olabilir. Belgeleri yeniden inceleyin." :
        err.status === 503 ? "Yeni kayıtlar şu anda kapalı." : err.message,true);
    } finally {
      registrationBusy = false;
      $("tab-login").disabled = $("tab-register").disabled = false;
      f.elements.password.value = "";
      refreshRegistrationSubmit();
    }
    if (accepted) {
      setAuth(false);
      $("login-identifier").focus({preventScroll:true});
      message(studentMode ? "Başvuru isteği alındı. Yeni öğrenci hesabı için yönetici onayı gerekir." :
        "Kayıt isteği alındı. Hesabınız varsa mevcut şifrenizle giriş yapabilirsiniz.", false, true, false);
      window.scrollTo({top:0, behavior:"instant"});
    } else if (reloadDocs) loadRegistrationDocuments();
  });
  $("quick-chat-launch")?.addEventListener("click",toggleQuickChat);
  $("quick-chat-close")?.addEventListener("click",()=>closeQuickChat(true));
  $("quick-chat-shell")?.addEventListener("keydown",event=>{
    if (event.key === "Escape" && !event.defaultPrevented) {event.preventDefault();closeQuickChat(true);}
  });
  $("notification-bell").addEventListener("click",()=>goto("notifications", {focus:true}));
  $("logout").addEventListener("click", () => {
    logout();
    hideMessage();
    setAuth(false);
    $("login-identifier").focus();
  });
  document.querySelectorAll("[data-page]").forEach(b=>b.addEventListener("click",()=>goto(b.dataset.page, {focus:true})));
  if (staffMode) {
    $("login-heading").textContent = "Teslim noktası görevlisi girişi";
    $("tab-register").closest(".tabs").hidden = true;
    document.querySelector(".brand").href = "./?mode=staff";
    document.querySelectorAll("#section-nav [data-page]").forEach(b => {
      b.hidden = !["pickup-chat","privacy"].includes(b.dataset.page);
    });
  }
  if (studentMode) {
    $("login-heading").textContent = "Öğrenci girişi";
    $("login-identifier-label").textContent = "Öğrenci numarası";

    const input = $("login-identifier");
    input.type = "text";
    input.name = "studentNumber";
    input.inputMode = "numeric";
    input.pattern = "[0-9]{1,32}";
    input.maxLength = 32;
    // Preserve leading zeroes; hint that this is not an email field.
    input.autocomplete = "off";
    input.autocapitalize = "off";
    input.spellcheck = false;

    $("registration-student-field").hidden = false;
    const studentNumber = $("registration-student-field").querySelector("input");
    studentNumber.disabled = false;
    studentNumber.required = true;
    $("registration-intro").textContent = "Öğrenci numaranı ve bilgilerini gir. Başvurun yönetici incelemesine alınır; onaydan önce giriş yapamazsın.";
    $("registration-submit").textContent = "Başvuru gönder";
    document.querySelector(".brand").href = "./?mode=student";
  }

  const activeLoginMode =
    studentMode ? "student" : staffMode ? "staff" : "normal";

  document.querySelectorAll("#login-modes [data-login-mode]")
    .forEach(link => {
      if (link.dataset.loginMode === activeLoginMode) {
        link.setAttribute("aria-current", "page");
      } else {
        link.removeAttribute("aria-current");
      }
    });

  restoreLocalPreviewSession().catch(()=>{});
})();
