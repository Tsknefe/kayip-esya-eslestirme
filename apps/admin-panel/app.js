"use strict";
/* No build tools, external packages or cookies. JWT persists only for local preview reloads.
 * This demo deliberately uses DOM textContent for ALL server-originated data.
 * The API always authorizes independently of these presentation flags. */
(() => {
  const $ = (id) => document.getElementById(id);
  const previewSession = window.KayipPreviewSession;
  const state = {
    token: null,
    session: null,
    base: "",
    view: "overview",
    offset: 0,
    limit: 20,
    filters: {},
    dialogAction: null,
    dialogTrigger: null,
    dialogPending: false,
    detailAbort: null,
    viewLoadSerial: 0,
    viewLoad: null,
    viewAbort: null
  };
  const mobile = matchMedia("(max-width: 820px)");
  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  const animations = new Set();
  const portableDemo = window.location.hostname === "127.0.0.1" &&
    window.location.pathname.startsWith("/demo/admin/");
  const viewCapabilities = {
    overview: "canViewDashboard", reports: "canViewReports", claims: "canViewClaims",
    moderation: "canReviewModeration", users: "canViewUsers", audit: "canViewAudit", studentApplications: "bootstrapStudentApplications"
  };
  const titles = {
    overview: ["KONTROL MERKEZİ", "Genel bakış", "Kayıp eşya kayıtları ve teslim süreçlerinin özeti"],
    reports: ["KAYIT YÖNETİMİ", "Eşya ilanları", "İlan görünürlüğünü ve eşya durumlarını inceleyin"],
    claims: ["TESLİM SÜREÇLERİ", "Sahiplik talepleri", "Bekleyen ve tamamlanan sahiplik başvuruları"],
    moderation: ["GÜVENLİK", "Moderasyon", "Şikâyetleri bağımsız biçimde değerlendirin"],
    users: ["ERİŞİM YÖNETİMİ", "Kullanıcılar", "Görevli ve yönetici rollerini inceleyin"],
    studentApplications: ["ERİŞİM YÖNETİMİ", "Öğrenci başvuruları", "Öğrenci kayıt başvurularını inceleyin ve sonuçlandırın"],
    audit: ["DENETİM", "Denetim kayıtları", "Hesap, ilan görünürlüğü ve öğrenci başvuru kararları"]
  };

  function make(tag, className, text) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined && text !== null) element.textContent = String(text);
    return element;
  }
  function put(parent, ...children) {
    children.forEach((child) => {
      if (child === null || child === undefined) return;
      parent.append(child instanceof Node ? child : document.createTextNode(String(child)));
    });
    return parent;
  }
  function clear(element) { element.replaceChildren(); return element; }
  function date(value) {
    if (!value) return "—";
    const parsed = new Date(value);
    if (Number.isNaN(parsed.getTime())) return "—";
    return new Intl.DateTimeFormat("tr-TR", {
      year: "numeric", month: "short", day: "2-digit",
      hour: "2-digit", minute: "2-digit"
    }).format(parsed);
  }
  const shortId = (s) => (typeof s === "string" ? s.slice(0, 8) : "—");
  const safeText = (s) => (s === null || s === undefined || s === "" ? "—" : String(s));
  // Translate only known protocol values at explicit presentation sites.
  const adminLabels = Object.freeze({
    Found: "Bulunan", Lost: "Kayıp", Active: "Aktif", Resolved: "Çözüldü",
    Cancelled: "İptal edildi", Pending: "Bekliyor", Approved: "Onaylandı",
    Rejected: "Reddedildi", Delivered: "Teslim edildi", Dismissed: "Reddedildi",
    Escalated: "Üst incelemede", User: "Kullanıcı", Staff: "Görevli",
    Moderator: "Moderatör", Administrator: "Yönetici", Report: "İlan",
    OwnershipClaim: "Sahiplik talebi", IncorrectInformation: "Hatalı bilgi",
    InappropriateContent: "Uygunsuz içerik", SuspectedFraud: "Dolandırıcılık şüphesi",
    Other: "Diğer"
  });
  function adminLabel(value, context = "") {
    if (value === "Pending" && context === "claim") return "Onay bekliyor";
    if (value === "Pending" && context === "moderation") return "İnceleme bekliyor";
    return Object.hasOwn(adminLabels, value) ? adminLabels[value] : safeText(value);
  }
  function ability(name) {
    if (name === "bootstrapStudentApplications")
      return state.session?.bootstrapAdministrator === true;
    return !!(state.session && state.session.capabilities[name]);
  }
  function settle(element) {
    if (reduced.matches || typeof element.animate !== "function") return;
    const animation = element.animate([{transform:"translateY(5px)"}, {transform:"none"}],
      {duration:190, easing:"ease-out"});
    animations.add(animation);
    const clean = () => animations.delete(animation);
    animation.finished.then(clean, clean);
  }
  function stopMotion() {
    for (const animation of animations) animation.cancel();
    animations.clear();
  }
  function feedbackKind(status) {
    return status === 403 ? "denied" : status === 409 ? "conflict" : "error";
  }
  function toast(message, failed = false, status) {
    const target = $("toast");
    target.textContent = message;
    target.className = failed ? "error" : "";
    if (failed) target.dataset.kind = feedbackKind(status);
    else delete target.dataset.kind;
  }
  function moveToastOutsideView() {
    const content = $("view-content");
    const notice = $("toast");
    if (content.contains(notice)) content.before(notice);
  }
  function abortDetail() {
    state.detailAbort?.abort();
    state.detailAbort = null;
  }
  function closeMenu(restoreFocus = false) {
    document.querySelector(".sidebar").classList.remove("open");
    $("menu-toggle").setAttribute("aria-expanded", "false");
    if (restoreFocus) $("menu-toggle").focus();
  }
  function normalizeBase(urlText) {
    if (portableDemo) return window.location.origin;
    const url = new URL(urlText);
    if (url.username || url.password || url.search || url.hash ||
        (url.protocol !== "https:" && url.protocol !== "http:") ||
        (url.protocol === "http:" && !["localhost", "127.0.0.1", "[::1]"].includes(url.hostname))) {
      throw new Error("API HTTPS kullanmalı; HTTP yalnızca yerel geliştirmede kullanılabilir.");
    }
    if (url.pathname !== "/" && url.pathname !== "") {
      throw new Error("API adresi yol içermemeli (örnek: http://127.0.0.1:5080).");
    }
    return url.origin;
  }
  async function http(method, path, body, authorized = true, detailSignal) {
    if (authorized && !state.token) throw new Error("Oturum bulunamadı.");
    const token = state.token;
    const viewSignal = authorized && method === "GET" ? state.viewAbort?.signal : undefined;
    const signal = viewSignal && detailSignal ? AbortSignal.any([viewSignal, detailSignal]) : viewSignal || detailSignal;
    function assertCurrent() {
      if (authorized && token !== state.token) throw new DOMException("Oturum değişti.", "AbortError");
      signal?.throwIfAborted();
    }
    let response;
    try {
      response = await fetch(state.base + path, {
        method,
        headers: Object.assign(
          { Accept: "application/json" },
          authorized ? { Authorization: "Bearer " + token } : {},
          body === undefined ? {} : { "Content-Type": "application/json" }
        ),
        body: body === undefined ? undefined : JSON.stringify(body),
        credentials: "omit",
        cache: "no-store",
        referrerPolicy: "no-referrer",
        redirect: "error",
        signal
      });
    } catch (error) {
      assertCurrent();
      if (error?.name === "AbortError") throw error;
      throw new Error("API'ye bağlanılamadı. Backend adresini ve CORS ayarını kontrol edin.");
    }
    assertCurrent();
    if (!response.ok) {
      if (response.status === 401) throw Object.assign(
        new Error("Oturum geçersiz veya süresi dolmuş. Tekrar giriş yapın."),
        { status: 401 }
      );
      if (response.status === 403) throw Object.assign(
        new Error("Bu işlem için yetkiniz bulunmuyor."), { status: 403 }
      );
      if (response.status === 409) throw Object.assign(
        new Error("Kayıt başka bir işlemle değişmiş olabilir. Yenileyip tekrar deneyin."), { status: 409 }
      );
      if (response.status === 429) throw Object.assign(
        new Error("İstek sınırına ulaşıldı. Daha sonra tekrar deneyin."), { status: 429 }
      );
      throw Object.assign(new Error("API isteği başarısız (HTTP " + response.status + ")."),
        { status: response.status });
    }
    if (response.status === 204) return null;
    const data = await response.json();
    assertCurrent();
    return data;
  }
  async function refreshIdentity() {
    state.session = await http("GET", "/api/v1/admin/me");
    $("account-name").textContent = state.session.displayName;
    $("account-role").textContent = state.session.bootstrapAdministrator ?
      "Başlangıç Yöneticisi" : adminLabel(state.session.role);
    for (const button of document.querySelectorAll("[data-view]")) {
      button.hidden = !ability(viewCapabilities[button.dataset.view]);
    }
    if (!ability(viewCapabilities[state.view])) state.view = "overview";
    $("api-status").textContent = new URL(state.base).protocol === "https:" ?
      "API yanıt verdi · HTTPS" : "API yanıt verdi · Yerel HTTP";
  }
  function resetSession() {
    previewSession?.clear("admin");
    state.viewLoadSerial++;
    state.viewLoad = null;
    abortDetail();
    stopMotion();
    closeMenu();
    state.viewAbort?.abort();
    state.viewAbort = null;
    state.token = null;
    state.session = null;
    $("api-status").textContent = "Oturum bekleniyor";
    state.view = "overview";
    state.filters = {};
    state.offset = 0;
    $("password").value = "";
    $("app-shell").hidden = true;
    $("skip-link").hidden = true;
    $("sign-in").hidden = false;
    closeDialog(false);
    moveToastOutsideView();
    clear($("view-content")).setAttribute("aria-busy", "false");
    toast("");
    $("email").focus();
  }
  async function signIn(event) {
    event.preventDefault();
    const button = $("login-button");
    if (button.disabled) return;
    button.disabled = true;
    $("login-error").textContent = "";
    try {
      state.base = normalizeBase($("api-url").value.trim());
      const login = await http("POST", "/api/v1/auth/token", {
        email: $("email").value.trim(),
        password: $("password").value
      }, false);
      if (!login || typeof login.accessToken !== "string" || !login.accessToken) {
        throw new Error("API giriş anahtarı döndürmedi.");
      }
      state.token = login.accessToken;
      state.view = "overview";
      await refreshIdentity();
      previewSession?.save("admin", state.token);
      $("sign-in").hidden = true;
      $("app-shell").hidden = false;
      $("skip-link").hidden = false;
      $("password").value = "";
      setView("overview");
    } catch (error) {
      state.token = null;
      state.session = null;
      $("login-error").textContent = error.message || "Giriş başarısız.";
    } finally {
      button.disabled = false;
    }
  }
  function setView(view) {
    if (!titles[view] || !ability(viewCapabilities[view]) || state.dialogPending) return;
    if (document.body.dataset.view !== view) {
      state.offset = 0;
      state.filters = {};
    }
    state.view = view;
    $("menu").querySelectorAll("[data-view]").forEach((button) => {
      const active = button.dataset.view === view;
      button.classList.toggle("active", active);
      if (active) button.setAttribute("aria-current", "page");
      else button.removeAttribute("aria-current");
    });
    closeMenu();
    loadView();
    $("section-title").focus();
  }
  function loadView({focusSelector, force = false} = {}) {
    if (!state.session) return;
    if (state.view === "studentApplications") state.filters.status ??= "pending";
    if (state.view === "moderation") state.filters.status ??= "Pending";
    const key = JSON.stringify([state.view, state.offset, state.filters]);
    if (!force && state.viewLoad?.key === key) return state.viewLoad.promise;
    const promise = renderView(focusSelector);
    state.viewLoad = {key, promise};
    const finish = () => { if (state.viewLoad?.promise === promise) state.viewLoad = null; };
    promise.then(finish, finish);
    return promise;
  }
  async function renderView(focusSelector) {
    const serial = ++state.viewLoadSerial;
    abortDetail();
    stopMotion();
    state.viewAbort?.abort();
    state.viewAbort = new AbortController();
    const content = $("view-content");
    const results = filteredResults();
    const loadingRegion = results || content;
    if (!results) moveToastOutsideView();
    loadingRegion.setAttribute("aria-busy", "true");
    document.body.dataset.view = state.view;
    const [eyebrow, title, desc] = titles[state.view];
    $("section-eyebrow").textContent = eyebrow;
    $("section-title").textContent = title;
    $("section-description").textContent = desc;
    toast("");
    toast("Veriler yükleniyor…");
    clear(loadingRegion).append(make("div", "loading", "Kayıtlar hazırlanıyor…"));
    const currentView = state.view;
    try {
      // Permission changes take effect immediately in the API; UI also refreshes
      // its capabilities on navigation and manual refresh.
      try {
        await refreshIdentity();
      } catch (error) {
        if (serial !== state.viewLoadSerial || error.name === "AbortError") return;
        if (error.status === 401 || error.status === 403) {
          resetSession();
          $("login-error").textContent = error.message;
          return;
        }
        throw error;
      }
      if (serial !== state.viewLoadSerial) return;
      if (!ability(viewCapabilities[state.view])) {
        resetSession();
        $("login-error").textContent = "Bu işlem için yetkiniz bulunmuyor.";
        return;
      }
      if (state.view !== currentView) { setView(state.view); return; }
      if (currentView === "overview") await showOverview();
      if (currentView === "reports") await showReports();
      if (currentView === "claims") await showClaims();
      if (currentView === "moderation") await showModeration();
      if (currentView === "users") await showUsers();
      if (currentView === "studentApplications") await showStudentApplications();
      if (currentView === "audit") await showAudit();
      if (serial !== state.viewLoadSerial) return;
      toast("");
      settle(filteredResults() || content);
      if (focusSelector && document.activeElement === document.body) {
        ($("view-content").querySelector(focusSelector + ":not(:disabled)") || $("section-title")).focus();
      }
    } catch (error) {
      if (serial !== state.viewLoadSerial || error?.name === "AbortError") return;
      if (error.status === 401 || (error.status === 403 && currentView === "overview")) {
        resetSession();
        $("login-error").textContent = error.message;
        return;
      }
      if (error.status === 403) moveToastOutsideView();
      clear(error.status === 403 ? content : loadingRegion).append(make("div", "empty", "Veriler yüklenemedi."));
      toast(error.message || "Bilinmeyen hata.", true, error.status);
    } finally {
      if (serial === state.viewLoadSerial) {
        loadingRegion.setAttribute("aria-busy", "false");
        content.setAttribute("aria-busy", "false");
      }
    }
  }
  function badge(text, context = "") {
    const content = safeText(text);
    let color = "";
    if (["Active", "Approved", "Delivered", "Resolved", "Found"].includes(content)) color = "green";
    if (["Pending", "Escalated", "Staff", "Lost"].includes(content)) color = "amber";
    if (["Rejected", "Dismissed", "Cancelled", "Gizli"].includes(content)) color = "red";
    if (["Moderator", "Administrator", "Görünür"].includes(content)) color = "blue";
    return make("span", "badge " + color, adminLabel(content, context));
  }
  function actionButton(label, handler, destructive = false) {
    const button = make("button", "button small " + (destructive ? "danger" : "secondary"), label);
    button.type = "button";
    button.addEventListener("click", handler);
    return button;
  }
  function pageBar(count) {
    const wrapper = make("div", "pager");
    const start = count ? state.offset + 1 : 0;
    put(wrapper, make("span", "", count ? start + "–" + (state.offset + count) + " kayıt görüntüleniyor" : "Bu sayfada kayıt bulunmuyor"));
    const controls = make("div", "pager-actions");
    const prev = actionButton("← Önceki", () => {
      state.offset = Math.max(0, state.offset - state.limit);
      loadView({focusSelector:"[data-page-action=prev]"});
    });
    prev.dataset.pageAction = "prev";
    prev.disabled = state.offset === 0;
    const next = actionButton("Sonraki →", () => {
      state.offset += state.limit;
      loadView({focusSelector:"[data-page-action=next]"});
    });
    next.dataset.pageAction = "next";
    next.disabled = count < state.limit || state.offset + state.limit > 10000;
    put(controls, prev, next);
    return put(wrapper, controls);
  }
  function filterSelect(label, key, options) {
    const select = make("select");
    // Stable identifiers for browser form recognition; preserve API filter keys.
    select.id = `admin-filter-${state.view}-${key}`;
    select.name = key;
    select.setAttribute("aria-label", label);
    select.dataset.filter = key;
    for (const [value, title] of options) {
      const option = document.createElement("option");
      option.value = value;
      option.textContent = title;
      option.selected = (state.filters[key] || "") === value;
      select.append(option);
    }
    select.addEventListener("change", () => {
      if (state.dialogPending || (state.filters[key] ?? "") === select.value) return;
      state.filters[key] = select.value;
      state.offset = 0;
      loadView({focusSelector:`[data-filter=${key}]`});
    });
    return select;
  }
  function makeTable(heading, description, cols, rows, options = {}) {
    const panel = make("section", "panel");
    const top = make("div", "panel-top");
    const headingBox = make("div");
    put(headingBox, make("h2", "panel-title", heading), make("p", "panel-subtitle", description));
    put(top, headingBox);
    if (options.controls && options.controls.length) {
      const controls = make("div", "toolbar");
      options.controls.forEach((item) => put(controls, item));
      put(top, controls);
    }
    panel.append(top);
    const results = options.filtered ? make("div", "filter-results") : panel;
    if (options.filtered) {
      panel.dataset.filterView = state.view;
      panel.append(results);
    }
    renderTableRows(results, heading, cols, rows, options);
    return panel;
  }
  function filteredResults() {
    const panel = $("view-content").firstElementChild;
    return panel?.dataset.filterView === state.view ? panel.querySelector(".filter-results") : null;
  }
  function renderFilteredTable(heading, description, columns, rows, controls) {
    const results = filteredResults();
    if (results) {
      renderTableRows(clear(results), heading, columns, rows, {filtered:true, paged:true});
      return;
    }
    const panel = makeTable(heading, description, columns, rows, {controls:controls(), filtered:true, paged:true});
    // Loading and result feedback must not shift native selects above it.
    panel.querySelector(".filter-results").before($("toast"));
    clear($("view-content")).append(panel);
  }
  function renderTableRows(results, heading, cols, rows, options) {
    if (!rows.length) {
      const empty = make("div", "empty");
      const symbol = make("span", "empty-symbol", "≡");
      symbol.setAttribute("aria-hidden", "true");
      put(empty, symbol, put(make("div"), make("strong", "", "Kayıt bulunamadı"),
        make("span", "", (options.filtered || options.controls?.length) ? "Bu filtreye uygun veri bulunmuyor." : "Bu bölümde görüntülenecek kayıt bulunmuyor.")));
      results.append(empty);
    } else {
      const wrap = make("div", "table-wrap");
      const table = make("table");
      table.setAttribute("aria-label", heading);
      table.setAttribute("role", "table");
      const thead = make("thead");
      const heads = make("tr");
      thead.setAttribute("role", "rowgroup");
      heads.setAttribute("role", "row");
      for (const column of cols) {
        const th = make("th", "", column.label);
        th.scope = "col";
        th.setAttribute("role", "columnheader");
        put(heads, th);
      }
      thead.append(heads);
      const tbody = make("tbody");
      tbody.setAttribute("role", "rowgroup");
      for (const row of rows) {
        const tr = make("tr");
        tr.setAttribute("role", "row");
        for (const column of cols) {
          const td = make("td", column.important ? "primary-cell" : "");
          td.setAttribute("role", "cell");
          const value = column.render(row);
          const label = make("span", "cell-label", column.label);
          label.setAttribute("aria-hidden", "true");
          put(td, label, put(make("div", "cell-value"), value ?? "—"));
          tr.append(td);
        }
        tbody.append(tr);
      }
      put(table, thead, tbody);
      wrap.append(table);
      results.append(wrap);
    }
    if (options.paged) results.append(pageBar(rows.length));
  }
  function query(filters) {
    const params = new URLSearchParams();
    params.set("offset", String(state.offset));
    params.set("limit", String(state.limit));
    Object.entries(filters).forEach(([key, value]) => {
      if (value !== undefined && value !== null && value !== "") params.set(key, String(value));
    });
    return "?" + params.toString();
  }
  function routeLine() {
    const ns = "http://www.w3.org/2000/svg";
    const svg = document.createElementNS(ns, "svg");
    svg.setAttribute("viewBox", "0 0 240 65");
    svg.setAttribute("class", "route");
    svg.setAttribute("aria-hidden", "true");
    const path = document.createElementNS(ns, "path");
    path.setAttribute("class", "plan-route");
    path.setAttribute("pathLength", "1");
    path.setAttribute("fill", "none");
    path.setAttribute("d", "M15 31C62 31 59 13 98 13S143 53 176 45 204 27 225 29");
    svg.append(path);
    for (const [x, y] of [[15,31],[225,29]]) {
      const dot = document.createElementNS(ns, "circle");
      dot.setAttribute("class", "plan-stop");
      dot.setAttribute("cx", x);
      dot.setAttribute("cy", y);
      dot.setAttribute("r", "4");
      svg.append(dot);
    }
    return svg;
  }
  async function showOverview() {
    const summary = await http("GET", "/api/v1/admin/summary");
    const groups = [
      ["İlan durumu", [
        ["Kayıp ilanlar", summary.activeLost, "Aktif ve görünür"],
        ["Bulunan ilanlar", summary.activeFound, "Aktif ve görünür"],
        ["Gizli ilanlar", summary.hiddenReports, "Görünürlük denetimi"],
        ["Çözümlenmiş ilanlar", summary.resolvedReports, "Teslim veya çözüm kaydı"]
      ]],
      ["Sahiplik ve hesaplar", [
        ["Bekleyen talepler", summary.pendingClaims, "Sahiplik başvuruları"],
        ["Onaylanan talepler", summary.approvedClaims, "Teslim öncesi onaylanan"],
        ["Tamamlanan teslimler", summary.deliveredClaims, "Teslim edildi"],
        ["Kayıtlı kullanıcı", summary.users, "Toplam hesap"]
      ]]
    ];
    const layout = make("div", "overview-spread");
    const grid = make("div", "metrics");
    for (const [heading, entries] of groups) {
      const group = make("section", "metric-group");
      const ledger = make("dl", "metric-ledger");
      for (const [name, value, detail] of entries) {
        const term = put(make("dt", "metric-title"), make("span", "", name), make("p", "metric-foot", detail));
        ledger.append(put(make("div", "metric"), term, make("dd", "metric-value", safeText(value))));
      }
      grid.append(put(group, make("h2", "", heading), ledger));
    }
    const aside = make("aside", "overview-aside");
    const actions = put(make("div", "quick-actions"),
      actionButton("İlan kuyruğunu aç", () => setView("reports")),
      actionButton("Başvurulara git", () => setView("claims")));
    const queue = put(make("section", "queue-note"),
      make("h2", "", "İnceleme önceliği"),
      make("p", "muted", "Eşleşme puanı sahiplik kanıtı değildir. Gizleme ve teslim onayı ayrı işlemlerdir."));
    if (ability("canReviewModeration")) {
      actions.append(actionButton("Şikâyet kuyruğuna git", () => setView("moderation")));
      try {
        const [pending, escalated] = await Promise.all(["Pending", "Escalated"].map(status =>
          http("GET", "/api/v1/admin/moderation?limit=5&offset=0&status=" + status)));
        const count = list => list.length === 5 ? "En az 5" : String(list.length);
        put(queue, make("p", "", "Bekleyen dosya · " + count(pending)),
          make("p", "", "Üst incelemedeki dosya · " + count(escalated)));
      } catch (error) {
        if (error.name === "AbortError" || error.status === 401) throw error;
        queue.append(make("p", "muted", "Moderasyon kuyruk özeti alınamadı."));
      }
    }
    put(aside, routeLine(), make("h2", "quick-heading", "Hızlı işlemler"), actions, queue);
    clear($("view-content")).append(put(layout, grid, aside));
  }
  async function showReports() {
    const status = state.filters.status || "";
    const reportType = state.filters.reportType || "";
    const hidden = state.filters.isHidden || "";
    const filters = { status, reportType, isHidden: hidden };
    const rows = await http("GET", "/api/v1/admin/reports" + query(filters));
    const columns = [
      { label: "İLAN", important: true, render: (r) => safeText(r.title) },
      { label: "KATEGORİ", render: (r) => safeText(r.category) },
      { label: "TÜR", render: (r) => badge(r.reportType) },
      { label: "DURUM", render: (r) => badge(r.status) },
      { label: "GÖRÜNÜRLÜK", render: (r) => badge(r.isHidden ? "Gizli" : "Görünür") },
      { label: "TARİH", render: (r) => date(r.createdAtUtc) },
      { label: "İŞLEM", render: (r) => {
        const bar = put(make("div", "action-bar"), actionButton("İlan detayı", () =>
          showReadOnly("İlan detayı", "Yönetim listesinde sunulan ilan bilgileri.", [
            ["İlan",r.title],["İlan kimliği",r.id],["Kategori",r.category],["Tür",adminLabel(r.reportType)],
            ["Konum",r.locationText],["Kayıt tarihi",date(r.createdAtUtc)],["Durum",adminLabel(r.status)],
            ["Görünürlük",r.isHidden ? "Gizli" : "Görünür"]
          ])));
        if (r.isHidden && ability("canRestoreReports") && r.ownerId !== state.session.id)
          bar.append(actionButton("Geri aç", () => changeVisibility(r, false)));
        if (!r.isHidden && ability("canHideReports") && r.ownerId !== state.session.id)
          bar.append(actionButton("Gizle", () => changeVisibility(r, true), true));
        return bar;
      } }
    ];
    const controls = () => [
      filterSelect("İlan durumu", "status", [
        ["", "Tüm durumlar"], ["Active", "Aktif"], ["Resolved", "Çözüldü"], ["Cancelled", "İptal"]
      ]),
      filterSelect("İlan türü", "reportType", [
        ["", "Tüm türler"], ["Lost", "Kayıp"], ["Found", "Bulunan"]
      ]),
      filterSelect("Görünürlük", "isHidden", [
        ["", "Görünürlük: Tümü"], ["false", "Görünür"], ["true", "Gizli"]
      ])
    ];
    renderFilteredTable("İlan kayıtları", "Filtrelenmiş ve yetkili görünüm", columns, rows, controls);
  }
  // Do not invent a title when connected to an older API or incomplete data.
  function claimReportTitle(value) {
    return typeof value === "string" && value.trim() ? value.trim() : "İlan başlığı mevcut değil";
  }
  async function showClaims() {
    const rows = await http("GET", "/api/v1/admin/claims" + query({ status: state.filters.status || "" }));
    const columns = [
      { label: "TALEP", important: true, render: (r) => shortId(r.id) },
      { label: "KAYIP EŞYA", render: (r) => claimReportTitle(r.lostReportTitle) },
      { label: "BULUNAN EŞYA", render: (r) => claimReportTitle(r.foundReportTitle) },
      { label: "DURUM", render: (r) => badge(r.status, "claim") },
      { label: "OLUŞTURULDU", render: (r) => date(r.createdAtUtc) },
      { label: "TESLİM", render: (r) => r.deliveredAtUtc ? date(r.deliveredAtUtc) : "Henüz teslim edilmedi" },
      { label: "AYRINTI", render: (r) => actionButton("Talep detayı", () =>
        showReadOnly("Talep detayı", "Sahiplik doğrulaması ve teslim işlemi yetkili taraflarca yapılır.", [
          ["Kayıp eşya",claimReportTitle(r.lostReportTitle)],["Bulunan eşya",claimReportTitle(r.foundReportTitle)],
          ["Talep kimliği",r.id],["Kayıp ilan kimliği",r.lostReportId],["Bulunan ilan kimliği",r.foundReportId],
          ["Başvuran kimliği",r.requesterId],["Durum",adminLabel(r.status, "claim")],["Oluşturuldu",date(r.createdAtUtc)],
          ["İncelendi",r.reviewedAtUtc ? date(r.reviewedAtUtc) : "Henüz incelenmedi"],["Teslim",r.deliveredAtUtc ? date(r.deliveredAtUtc) : "Henüz teslim edilmedi"]
        ])) }
    ];
    const controls = () => [filterSelect("Sahiplik talebi durumu", "status", [
      ["", "Tüm talepler"], ["Pending", "Bekleyen"], ["Approved", "Onaylanan"],
      ["Rejected", "Reddedilen"], ["Cancelled", "İptal"], ["Delivered", "Teslim"]
    ])];
    renderFilteredTable("Sahiplik başvuruları",
      "Bu ekranda sahiplik doğrulama veya teslim onayı verilemez.", columns, rows, controls);
  }
  async function showModeration() {
    const status = state.filters.status || "Pending";
    const rows = await http("GET", "/api/v1/admin/moderation" + query({ status }));
    const cols = [
      { label: "DOSYA", important: true, render: (r) => shortId(r.id) },
      { label: "HEDEF", render: (r) => badge(r.targetType) },
      { label: "GEREKÇE", render: (r) => adminLabel(r.reason) },
      { label: "DURUM", render: (r) => badge(r.status, "moderation") },
      { label: "OLUŞTURULDU", render: (r) => date(r.createdAtUtc) },
      { label: "İNCELENDİ", render: (r) => r.reviewedAtUtc ? date(r.reviewedAtUtc) : "Henüz incelenmedi" },
      { label: "İŞLEMLER", render: (r) => {
        const wrap = make("div", "action-bar");
        put(wrap, actionButton("İncele", () => showCaseDetail(r.id)));
        if (r.status === "Pending" && r.reporterId !== state.session.id) {
          const decision = actionButton("Karar", () => decideCase(r));
          decision.classList.add("decision-action");
          put(wrap, decision);
        }
        if (r.status === "Escalated" && r.targetType === "Report" && ability("canHideReports") && r.reporterId !== state.session.id) {
          put(wrap, actionButton("İlanı gizle", () =>
            changeVisibility({ id: r.targetId, title: "İncelenen ilan", isHidden: false }, true, r.id), true));
        }
        return wrap;
      } }
    ];
    const controls = () => [filterSelect("Şikâyet durumu", "status", [
      ["Pending", "Bekleyen"], ["Escalated", "Üst inceleme"], ["Dismissed", "Reddedilen"]
    ])];
    renderFilteredTable("Şikâyet incelemeleri",
      "Tarafı olduğunuz dosyalar üzerinde karar veremezsiniz.", cols, rows, controls);
  }
  async function showUsers() {
    const rows = await http("GET", "/api/v1/admin/users" + query({}));
    const cols = [
      { label: "KULLANICI", important: true, render: (r) => safeText(r.displayName) },
      { label: "KİMLİK", render: (r) => shortId(r.id) },
      { label: "KAYITLI ROL", render: (r) => badge(r.role) },
      { label: "HESAP TÜRÜ", render: (r) =>
        r.isStudent === true ? "Öğrenci" : "Normal kullanıcı" },
      { label: "İZİN KAPSAMI", render: (r) => r.id === state.session.id && state.session.bootstrapAdministrator ?
        "Başlangıç yöneticisi (etkin yetki)" : ({
        User: "Kullanıcı portalı",
        Staff: "İlan ve talep kayıtlarını görüntüleme",
        Moderator: "İlanlar, talepler, kullanıcılar ve moderasyon",
        Administrator: "Moderasyon, denetim ve ilan görünürlüğü"
      })[r.role] ?? "—" },
      { label: "KAYIT TARİHİ", render: (r) => date(r.createdAtUtc) },
      { label: "İŞLEM", render: (r) => ability("canManageRoles") && r.isStudent !== true ?
        actionButton("Rol değiştir", () => changeRole(r)) : "—" }
    ];
    clear($("view-content")).append(makeTable("Kullanıcı hesapları",
      "Kayıtlı roller gösterilir. Başlangıç yöneticisi yetkisi yapılandırmadan gelir; rol ataması yalnızca bu yetkiye aittir.", cols, rows,
      { paged: true, controls: state.session.bootstrapAdministrator === true
        ? [actionButton("Öğrenci başvuruları", () => setView("studentApplications"))]
        : [] }));
  }
  async function showAudit() {
    if (!ability("canViewAudit")) throw new Error("Denetim yetkisi bulunmuyor.");
    const [roles, visibility, studentDecisions] = await Promise.all([
      http("GET", "/api/v1/admin/audit" + query({})),
      http("GET", "/api/v1/admin/visibility-audit" + query({})),
      ability("bootstrapStudentApplications")
        ? http("GET", "/api/v1/admin/student-application-decisions" + query({}))
        : Promise.resolve([])
    ]);
    const roleTable = makeTable("Hesap ve rol işlemleri", "Yetkili hesap işlemlerinin denetim geçmişi",
      [
        { label: "HEDEF", render: (r) => safeText(r.targetUserId) },
        { label: "İŞLEM", render: (r) => r.action === "student_application_approved" ? "Öğrenci başvurusu onaylandı" : r.action === "student_account_created" ? "Öğrenci hesabı oluşturuldu" : r.action === "user_role_changed" ? "Rol değişikliği" : safeText(r.action) },
        { label: "ESKİ ROL", render: (r) => badge(r.oldRole) },
        { label: "YENİ ROL", render: (r) => badge(r.newRole) },
        { label: "İŞLEM YAPAN", render: (r) => safeText(r.actorId) },
        { label: "ZAMAN", render: (r) => date(r.occurredAtUtc) }
      ], roles);
    const visTable = makeTable("İlan görünürlük geçmişi", "Gizleme ve geri açma gerekçeleri",
      [
        { label: "İLAN", render: (r) => shortId(r.reportId) },
        { label: "İŞLEM", render: (r) => badge(r.isHidden ? "Gizli" : "Görünür") },
        { label: "GEREKÇE", render: (r) => safeText(r.reason) },
        { label: "İŞLEM YAPAN", render: (r) => safeText(r.actorId) },
        { label: "ZAMAN", render: (r) => date(r.occurredAtUtc) }
      ], visibility);
    const container = clear($("view-content"));
    put(container, roleTable, visTable);
    if (ability("bootstrapStudentApplications")) {
      container.append(makeTable("Öğrenci başvuru kararları",
        "Sonuçlandırılan öğrenci başvurularının karar geçmişi",
        [
          {label: "BAŞVURU", render: r => safeText(r.applicationId)},
          {label: "KARAR", render: r => badge(studentStatus(r.status))},
          {label: "GEREKÇE", render: r => studentReason(r.decisionReasonCode)},
          {label: "İNCELEYEN", render: r => safeText(r.reviewerDisplayName || r.reviewedByUserId)},
          {label: "KARAR TARİHİ", render: r => studentDate(r.reviewedAtUtc)}
        ], studentDecisions));
    }
    container.append(pageBar(Math.max(roles.length, visibility.length, studentDecisions.length)));
  }
  function dialogField(id, label, type, options) {
    const wrapper = make("div");
    const name = make("label", "", label);
    name.htmlFor = id;
    let field;
    if (type === "select") {
      field = make("select");
      options.forEach(([value, text]) => {
        const option = make("option", "", text);
        option.value = value;
        field.append(option);
      });
    } else if (id.startsWith("student-")) {
      field = make("input");
      field.type = type;
      field.required = true;
      field.autocomplete = type === "password"
        ? "new-password" : "off";

      if (id === "student-name") {
        field.minLength = 2;
        field.maxLength = 80;
      } else if (id === "student-number") {
        field.inputMode = "numeric";
        field.pattern = "[0-9]{1,32}";
        field.maxLength = 32;
      } else if (id === "student-email") {
        field.maxLength = 254;
      } else if (id === "student-password") {
        field.minLength = 8;
        field.maxLength = 128;
      }
    } else if (type === "textarea") {
      field = make("textarea");
      field.maxLength = 500;
      field.minLength = 10;
      field.required = true;
      field.placeholder = "Karar gerekçesi (10–500 karakter)";
    } else {
      field = make("input");
      field.type = "text";
      field.required = true;
      field.maxLength = 36;
      field.placeholder = "İlgili moderasyon dosyasının GUID değeri";
    }
    field.id = id;
    put(wrapper, name, field);
    return wrapper;
  }
  function presentDialog(title, description, action, trigger = document.activeElement) {
    const dialog = $("action-dialog");
    if (state.dialogPending || dialog.open) return false;
    abortDetail();
    state.dialogTrigger = trigger;
    state.dialogAction = action;
    $("dialog-title").textContent = title;
    $("dialog-description").textContent = description;
    $("dialog-progress").textContent = "";
    $("dialog-error").textContent = "";
    delete $("dialog-error").dataset.kind;
    $("dialog-submit").hidden = !action;
    $("dialog-cancel").textContent = action ? "Vazgeç" : "Kapat";
    return true;
  }
  function displayDialog() {
    $("action-dialog").showModal();
    settle($("action-dialog"));
  }
  function openDialog(title, description, fields, buttonText, callback) {
    if (!presentDialog(title, description, callback)) return;
    $("dialog-submit").textContent = buttonText;
    const formFields = clear($("dialog-fields"));
    fields.forEach((field) => formFields.append(dialogField(...field)));
    displayDialog();
  }
  function closeDialog(restoreFocus = true) {
    state.dialogAction = null;
    const trigger = state.dialogTrigger;
    state.dialogTrigger = null;
    const dialog = $("action-dialog");
    if (dialog.open) {
      for (const animation of dialog.getAnimations?.() ?? []) animation.cancel();
      dialog.close();
    }
    clear($("dialog-fields"));
    if (restoreFocus && trigger?.isConnected) trigger.focus();
  }
  async function doDialog(event) {
    event.preventDefault();
    if (!state.dialogAction || state.dialogPending) return;
    const action = state.dialogAction;
    const serial = state.viewLoadSerial;
    const token = state.token;
    const submit = $("dialog-submit");
    const cancel = $("dialog-cancel");
    const progress = $("dialog-progress");
    const errorBox = $("dialog-error");
    const inputs = [...$("dialog-fields").querySelectorAll("input,select,textarea")];
    const values = Object.fromEntries(inputs.map(input =>
      [input.id, input.type === "password"
        ? input.value : input.value.trim()]));

    inputs.filter(input => input.type === "password")
      .forEach(input => { input.value = ""; });
    const note = values["decision-note"] ?? values["visibility-reason"];
    if (note !== undefined && note.length < 10) {
      errorBox.textContent = "Gerekçe en az 10 karakter olmalı.";
      return;
    }
    state.dialogPending = true;
    errorBox.textContent = "";
    delete errorBox.dataset.kind;
    progress.textContent = "İşlem API yanıtı bekliyor…";
    progress.tabIndex = -1;
    progress.focus();
    submit.disabled = cancel.disabled = true;
    inputs.forEach(input => { input.disabled = true; });
    try {
      await action(values);
    } catch (error) {
      if (serial !== state.viewLoadSerial || token !== state.token || error.name === "AbortError") return;
      if (error.status === 401) {
        resetSession();
        $("login-error").textContent = error.message;
      } else {
        errorBox.dataset.kind = feedbackKind(error.status);
        errorBox.textContent = error.message || "İşlem başarısız.";
      }
      return;
    } finally {
      state.dialogPending = false;
      submit.disabled = cancel.disabled = false;
      inputs.forEach(input => { input.disabled = false; });
      if ($("action-dialog").open && errorBox.textContent) submit.focus();
      progress.textContent = "";
    }
    if (serial !== state.viewLoadSerial || token !== state.token) return;
    closeDialog(false);
    const reload = loadView({force:true});
    const reloadSerial = state.viewLoadSerial;
    (filteredResults()?.closest(".panel").querySelector("[data-filter]") || $("section-title")).focus();
    await reload;
    if (state.viewLoadSerial === reloadSerial && state.token === token &&
        !$("toast").classList.contains("error")) {
      toast("İşlem tamamlandı; kayıtlar yenilendi.");
      settle($("toast"));
    }
  }
  function showReadOnly(title, description, rows, notes = [], trigger) {
    if (!presentDialog(title, description, null, trigger)) return;
    const grid = make("div", "details-grid");
    for (const [label, value] of rows) {
      grid.append(put(make("div", "details-row"), make("small", "", label),
        make("span", "", safeText(value))));
    }
    put(clear($("dialog-fields")), grid, ...notes.filter(Boolean).map(note => make("p", "detail-note", note)));
    displayDialog();
  }
  const studentReasons = Object.freeze({
    verified: "Kimlik ve başvuru sahipliği doğrulandı",
    identity_not_verified: "Öğrenci kimliği doğrulanamadı",
    applicant_control_not_verified: "Başvuru sahipliği doğrulanamadı",
    not_eligible: "Başvuru koşulları karşılanmıyor",
    duplicate_account: "Mükerrer hesap",
    invalid_application: "Geçersiz başvuru"
  });
  function studentReason(value) {
    return Object.hasOwn(studentReasons, value) ? studentReasons[value] : "—";
  }
  function studentDate(value) {
    if (typeof value !== "string" || !value) return "—";
    // SQLite can materialize a UTC DateTime with an unspecified Kind.
    // Treat only unqualified ISO timestamps from the *AtUtc API fields as UTC.
    const utc = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?$/.test(value)
      ? value + "Z" : value;
    const parsed = new Date(utc);
    if (Number.isNaN(parsed.getTime())) return "—";
    return new Intl.DateTimeFormat("tr-TR", {
      timeZone: "Europe/Istanbul", year: "numeric", month: "short", day: "2-digit",
      hour: "2-digit", minute: "2-digit"
    }).format(parsed);
  }
  function studentStatus(value) {
    const statuses = {0: "Pending", 1: "Approved", 2: "Rejected",
      Pending: "Pending", Approved: "Approved", Rejected: "Rejected"};
    return Object.hasOwn(statuses, value) ? statuses[value] : "—";
  }
  async function showStudentApplications() {
    if (!ability("bootstrapStudentApplications")) throw new Error("Başvuru yönetimi yetkiniz yok.");
    const rows = await http("GET", "/api/v1/admin/student-applications" + query({status: state.filters.status}));
    const columns = [
      {label: "ÖĞRENCİ", important: true, render: r => safeText(r.displayName)},
      {label: "NUMARA", render: r => safeText(r.studentNumber)},
      {label: "E-POSTA", render: r => safeText(r.email)},
      {label: "DURUM", render: r => badge(studentStatus(r.status))},
      {label: "BAŞVURU TARİHİ", render: r => studentDate(r.createdAtUtc)},
      {label: "İŞLEM", render: r => actionButton("İncele", () => inspectStudentApplication(r))}
    ];
    const controls = () => [filterSelect("Başvuru durumu", "status", [
      ["pending", "Onay bekleyen"], ["approved", "Onaylanan"], ["rejected", "Reddedilen"], ["", "Tümü"]
    ])];
    renderFilteredTable("Öğrenci başvuruları",
      "Öğrencilik ve başvuru sahipliği bağımsız şekilde doğrulanmalıdır. OBS şifresi istemeyin.",
      columns, rows, controls);
  }
  function inspectStudentApplication(item) {
    if (!ability("bootstrapStudentApplications") || $("action-dialog").open || state.dialogPending) return;
    const rows = [
      ["Ad soyad", item.displayName], ["Öğrenci numarası", item.studentNumber],
      ["E-posta", item.email], ["Durum", adminLabel(studentStatus(item.status))],
      ["Başvuru tarihi", studentDate(item.createdAtUtc)],
      ["Aydınlatma sürümü", item.privacyNoticeVersion],
      ["Bilgilendirme teyidi", studentDate(item.privacyAcknowledgedAtUtc)],
      ["Üyelik koşulları sürümü", item.termsVersion],
      ["Üyelik kabulü", studentDate(item.termsAcceptedAtUtc)],
      ["Karar tarihi", studentDate(item.reviewedAtUtc)],
      ["İnceleyen", item.reviewerDisplayName || item.reviewedByUserId],
      ["Karar gerekçesi", studentReason(item.decisionReasonCode)]
    ];
    showReadOnly("Öğrenci başvurusu", "Başvuru ve belge teyidi bilgileri.", rows);
    if (!$("action-dialog").open || state.dialogAction || studentStatus(item.status) !== "Pending") return;
    const actions = make("div", "toolbar");
    const trigger = state.dialogTrigger;
    put(actions,
      actionButton("Onayla", () => { closeDialog(false); trigger?.focus(); reviewStudentApplication(item, true); }),
      actionButton("Reddet", () => { closeDialog(false); trigger?.focus(); reviewStudentApplication(item, false); }, true));
    $("dialog-fields").append(actions);
  }
  function reviewStudentApplication(item, approve) {
    if (!ability("bootstrapStudentApplications") || studentStatus(item.status) !== "Pending") return;
    const fields = approve ? [
      ["review-identity", "Öğrenci kimliğini bağımsız olarak doğruladım", "select", [["", "Seçiniz"], ["yes", "Doğruladım"]]],
      ["review-control", "Başvuru ve e-posta sahipliğini bağımsız olarak doğruladım", "select", [["", "Seçiniz"], ["yes", "Doğruladım"]]]
    ] : [["review-reason", "Ret gerekçesi", "select", [["", "Seçiniz"], ...Object.entries(studentReasons).filter(([key]) => key !== "verified")]]];
    openDialog(approve ? "Başvuruyu onayla" : "Başvuruyu reddet",
      safeText(item.displayName) + " · " + safeText(item.studentNumber) +
      (approve ? ". Bu işlem öğrenci hesabını açar. Gerçek doğrulama yapılmadan onay vermeyin." : ". Bu işlem öğrenci hesabı oluşturmaz."),
      fields, approve ? "Onayı kaydet" : "Ret kararını kaydet", async values => {
        if (!ability("bootstrapStudentApplications")) throw new Error("Başvuru yönetimi yetkiniz yok.");
        let payload;
        if (approve) {
          if (values["review-identity"] !== "yes" || values["review-control"] !== "yes")
            throw new Error("Her iki doğrulama da zorunludur.");
          payload = {decision: "approve", identityVerified: true, applicantControlVerified: true};
        } else {
          const reason = values["review-reason"];
          if (!Object.hasOwn(studentReasons, reason) || reason === "verified") throw new Error("Ret gerekçesini seçin.");
          payload = {decision: "reject", reasonCode: reason};
        }
        await http("PUT", "/api/v1/admin/student-applications/" + encodeURIComponent(item.id) + "/decision", payload);
      });
  }

  function changeRole(user) {
    openDialog("Kullanıcı rolünü değiştir", safeText(user.displayName) +
      " için yeni yetki seçin. Bu işlem denetim kayıtlarına yazılır.",
      [["role-select", "Yeni rol", "select", [
        ["User", adminLabel("User")], ["Staff", adminLabel("Staff")],
        ["Moderator", adminLabel("Moderator")], ["Administrator", adminLabel("Administrator")]
      ]]], "Rolü değiştir", async (values) => {
        if (values["role-select"] === user.role) throw new Error("Yeni rol mevcut rolle aynı.");
        await http("PUT", "/api/v1/admin/users/" + encodeURIComponent(user.id) + "/role", {
          role: values["role-select"]
        });
      });
    $("role-select").value = user.role;
  }
  function decideCase(item) {
    openDialog("Şikâyet kararı", "Dosya: " + shortId(item.id) +
      ". Karar kesinleştiğinde aynı dosya tekrar sonuçlandırılamaz.",
      [["decision-select", "Karar", "select", [
        ["Escalated", "Üst incelemeye aktar"], ["Dismissed", "Şikâyeti reddet"]
      ]], ["decision-note", "Gerekçe", "textarea"]], "Kararı kaydet",
      async (values) => {
        await http("PUT", "/api/v1/admin/moderation/" + encodeURIComponent(item.id) + "/decision", {
          status: values["decision-select"], note: values["decision-note"]
        });
      });
  }
  function changeVisibility(item, hidden, caseId = "") {
    const fields = [];
    if (hidden) fields.push(["case-id", "Üst incelemedeki moderasyon dosyası kimliği", "text"]);
    fields.push(["visibility-reason", "Gerekçe", "textarea"]);
    openDialog(hidden ? "İlanı gizle" : "İlanı geri aç",
      safeText(item.title) + ". Bu işlem yönetici görünürlük geçmişine kaydedilir.",
      fields, hidden ? "İlanı gizle" : "Geri aç", async (values) => {
        const payload = { hidden, reason: values["visibility-reason"] };
        if (hidden) payload.moderationCaseId = values["case-id"];
        await http("PUT", "/api/v1/admin/reports/" + encodeURIComponent(item.id) + "/visibility", payload);
      });
    if (hidden && caseId) $("case-id").value = caseId;
  }
  async function showCaseDetail(id) {
    abortDetail();
    const detail = new AbortController();
    state.detailAbort = detail;
    const trigger = document.activeElement;
    const serial = state.viewLoadSerial;
    toast("Dosya ayrıntıları yükleniyor…");
    try {
      const info = await http("GET", "/api/v1/admin/moderation/" + encodeURIComponent(id),
        undefined, true, detail.signal);
      if (serial !== state.viewLoadSerial || detail.signal.aborted) return;
      toast("");
      showReadOnly("Moderasyon dosyası", "Dosya ve inceleme gerekçeleri.", [
        ["Dosya kimliği", info.id], ["Hedef", adminLabel(info.targetType)], ["Hedef kimliği", info.targetId],
        ["Gerekçe kategorisi", adminLabel(info.reason)], ["Şikâyet eden", shortId(info.reporterId)],
        ["Durum", adminLabel(info.status, "moderation")], ["Oluşturuldu", date(info.createdAtUtc)],
        ["İnceleyen", shortId(info.reviewerId)], ["İnceleme tarihi", info.reviewedAtUtc ? date(info.reviewedAtUtc) : "Henüz incelenmedi"]
      ], [info.note, info.reviewNote], trigger);
    } catch (error) {
      if (serial === state.viewLoadSerial && !detail.signal.aborted && error.name !== "AbortError")
        toast(error.message, true, error.status);
    } finally {
      if (state.detailAbort === detail) state.detailAbort = null;
    }
  }
  $("login-form").addEventListener("submit", signIn);
  $("logout").addEventListener("click", resetSession);
  $("refresh").addEventListener("click", () => { if (!state.dialogPending) loadView(); });
  $("menu-toggle").addEventListener("click", () => {
    if (!mobile.matches) return;
    const toggle = $("menu-toggle");
    if (toggle.getAttribute("aria-expanded") === "true") { closeMenu(true); return; }
    document.querySelector(".sidebar").classList.add("open");
    toggle.setAttribute("aria-expanded", "true");
    const menu = $("menu");
    (menu.querySelector('[aria-current="page"]:not([hidden])') || menu.querySelector("button:not([hidden])"))?.focus();
    settle($("menu"));
  });
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && !$("action-dialog").open &&
        $("menu-toggle").getAttribute("aria-expanded") === "true") {
      event.preventDefault();
      closeMenu(true);
    }
  });
  mobile.addEventListener("change", () => {
    const inMenu = $("menu").contains(document.activeElement);
    const onToggle = document.activeElement === $("menu-toggle");
    closeMenu(mobile.matches && inMenu);
    if (!mobile.matches && onToggle) $("menu").querySelector('[aria-current="page"]')?.focus();
  });
  reduced.addEventListener("change", stopMotion);
  window.addEventListener("pagehide", stopMotion);
  document.querySelectorAll("[data-view]").forEach((button) => {
    button.addEventListener("click", () => setView(button.dataset.view));
  });
  $("action-form").addEventListener("submit", doDialog);
  $("dialog-cancel").addEventListener("click", () => closeDialog());
  $("action-dialog").addEventListener("cancel", event => {
    event.preventDefault();
    if (!state.dialogPending) closeDialog();
  });
  async function restoreLocalPreviewSession() {
    const savedToken = previewSession?.read("admin");
    if (!savedToken) return;
    try {
      state.base = normalizeBase($("api-url").value.trim());
      state.token = savedToken;
      // No dashboard/administrator permissions before a fresh backend check.
      await refreshIdentity();
      if (state.token !== savedToken) return;
      $("sign-in").hidden = true;
      $("app-shell").hidden = false;
      $("skip-link").hidden = false;
      setView("overview");
    } catch (error) {
      if (error.status === 401 || error.status === 403)
        previewSession?.clear("admin");
      if (state.token === savedToken) {
        state.token = null;
        state.session = null;
        if (error.name !== "AbortError")
          $("login-error").textContent = "Kaydedilen oturum doğrulanamadı. Gerekirse tekrar giriş yapın.";
      }
    }
  }
  if (portableDemo) {
    $("api-url").value = window.location.origin;
    $("api-url").readOnly = true;
    const portal = make("a", "", "Kullanıcı portalına git");
    portal.href = "/demo/portal/";
    put(document.querySelector(".login-footnote"), document.createElement("br"), portal);
  }
  restoreLocalPreviewSession().catch(()=>{});
})();
