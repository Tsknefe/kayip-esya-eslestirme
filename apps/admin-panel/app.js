"use strict";
/* No build tools, external packages, cookies or persisted JWTs.
 * This demo deliberately uses DOM textContent for ALL server-originated data.
 * The API always authorizes independently of these presentation flags. */
(() => {
  const $ = (id) => document.getElementById(id);
  const state = {
    token: null,
    session: null,
    base: "",
    view: "overview",
    offset: 0,
    limit: 20,
    filters: {},
    dialogAction: null,
    viewLoadSerial: 0,
    viewAbort: null
  };
  const titles = {
    overview: ["KONTROL MERKEZİ", "Genel bakış", "Kayıp eşya kayıtları ve teslim süreçlerinin özeti"],
    reports: ["KAYIT YÖNETİMİ", "Eşya ilanları", "İlan görünürlüğünü ve eşya durumlarını inceleyin"],
    claims: ["TESLİM SÜREÇLERİ", "Sahiplik talepleri", "Bekleyen ve tamamlanan sahiplik başvuruları"],
    moderation: ["GÜVENLİK", "Moderasyon", "Şikâyetleri bağımsız biçimde değerlendirin"],
    users: ["ERİŞİM YÖNETİMİ", "Kullanıcılar", "Görevli ve yönetici rollerini inceleyin"],
    audit: ["DENETİM", "İşlem kayıtları", "Rol ve ilan görünürlüğü değişiklikleri"]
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
  function ability(name) { return !!(state.session && state.session.capabilities[name]); }
  function toast(message, failed = false) {
    const target = $("toast");
    target.textContent = message;
    target.className = failed ? "error" : "";
  }
  function normalizeBase(urlText) {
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
  async function http(method, path, body, authorized = true) {
    if (authorized && !state.token) throw new Error("Oturum bulunamadı.");
    let response;
    try {
      response = await fetch(state.base + path, {
        method,
        headers: Object.assign(
          { Accept: "application/json" },
          authorized ? { Authorization: "Bearer " + state.token } : {},
          body === undefined ? {} : { "Content-Type": "application/json" }
        ),
        body: body === undefined ? undefined : JSON.stringify(body),
        credentials: "omit",
        cache: "no-store",
        referrerPolicy: "no-referrer",
        signal: authorized && method === "GET" ? state.viewAbort?.signal : undefined
      });
    } catch (error) {
      if (error?.name === "AbortError") throw error;
      throw new Error("API'ye bağlanılamadı. Backend adresini ve CORS ayarını kontrol edin.");
    }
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
    return response.json();
  }
  async function refreshIdentity() {
    state.session = await http("GET", "/api/v1/admin/me");
    $("account-name").textContent = state.session.displayName;
    $("account-role").textContent = state.session.bootstrapAdministrator ?
      "Başlangıç Yöneticisi" : state.session.role;
    for (const button of document.querySelectorAll("[data-cap]")) {
      button.hidden = !ability(button.dataset.cap);
    }
    const capabilitiesByView = {
      overview: "canViewDashboard", reports: "canViewReports",
      claims: "canViewClaims", moderation: "canReviewModeration",
      users: "canViewUsers", audit: "canViewAudit"
    };
    if (!ability(capabilitiesByView[state.view])) state.view = "overview";
  }
  function resetSession() {
    state.viewLoadSerial++;
    state.viewAbort?.abort();
    state.viewAbort = null;
    state.token = null;
    state.session = null;
    state.view = "overview";
    state.filters = {};
    state.offset = 0;
    $("password").value = "";
    $("app-shell").hidden = true;
    $("skip-link").hidden = true;
    $("sign-in").hidden = false;
    closeDialog();
    $("email").focus();
  }
  async function signIn(event) {
    event.preventDefault();
    const button = $("login-button");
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
      $("sign-in").hidden = true;
      $("app-shell").hidden = false;
      $("skip-link").hidden = false;
      $("password").value = "";
      await loadView();
    } catch (error) {
      state.token = null;
      $("login-error").textContent = error.message || "Giriş başarısız.";
    } finally {
      button.disabled = false;
    }
  }
  function setView(view) {
    if (!titles[view]) return;
    state.view = view;
    state.offset = 0;
    state.filters = {};
    $("menu").querySelectorAll("[data-view]").forEach((button) => {
      const active = button.dataset.view === view;
      button.classList.toggle("active", active);
      if (active) button.setAttribute("aria-current", "page");
      else button.removeAttribute("aria-current");
    });
    document.querySelector(".sidebar").classList.remove("open");
    $("menu-toggle").setAttribute("aria-expanded", "false");
    loadView();
  }
  async function loadView() {
    if (!state.session) return;
    const serial = ++state.viewLoadSerial;
    state.viewAbort?.abort();
    state.viewAbort = new AbortController();
    $("view-content").setAttribute("aria-busy", "true");
    const [eyebrow, title, desc] = titles[state.view];
    $("section-eyebrow").textContent = eyebrow;
    $("section-title").textContent = title;
    $("section-description").textContent = desc;
    toast("");
    clear($("view-content")).append(make("div", "loading", "Veriler yükleniyor…"));
    const currentView = state.view;
    try {
      // Permission changes take effect immediately in the API; UI also refreshes
      // its capabilities on navigation and manual refresh.
      try {
        await refreshIdentity();
      } catch (error) {
        if (error.status === 401 || error.status === 403) {
          resetSession();
          $("login-error").textContent = error.message;
          return;
        }
        throw error;
      }
      if (state.view !== currentView) { setView(state.view); return; }
      if (currentView === "overview") await showOverview();
      if (currentView === "reports") await showReports();
      if (currentView === "claims") await showClaims();
      if (currentView === "moderation") await showModeration();
      if (currentView === "users") await showUsers();
      if (currentView === "audit") await showAudit();
    } catch (error) {
      if (serial !== state.viewLoadSerial || error?.name === "AbortError") return;
      if (error.status === 401 || (error.status === 403 && currentView === "overview")) {
        resetSession();
        $("login-error").textContent = error.message;
        return;
      }
      clear($("view-content")).append(make("div", "empty", "Veriler yüklenemedi."));
      toast(error.message || "Bilinmeyen hata.", true);
    } finally {
      if (serial === state.viewLoadSerial)
        $("view-content").setAttribute("aria-busy", "false");
    }
  }
  function badge(text) {
    const content = safeText(text);
    let color = "";
    if (["Active", "Approved", "Delivered", "Dismissed", "Found"].includes(content)) color = "green";
    if (["Pending", "Escalated", "Staff", "Lost"].includes(content)) color = "amber";
    if (["Rejected", "Cancelled", "Gizli"].includes(content)) color = "red";
    if (["Moderator", "Administrator", "Görünür"].includes(content)) color = "blue";
    return make("span", "badge " + color, content);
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
    put(wrapper, make("span", "", start + "–" + (state.offset + count) + " kayıt görüntüleniyor"));
    const controls = make("div", "pager-actions");
    const prev = actionButton("← Önceki", () => {
      state.offset = Math.max(0, state.offset - state.limit);
      loadView();
    });
    prev.disabled = state.offset === 0;
    const next = actionButton("Sonraki →", () => {
      state.offset += state.limit;
      loadView();
    });
    next.disabled = count < state.limit;
    put(controls, prev, next);
    return put(wrapper, controls);
  }
  function filterSelect(label, key, options) {
    const select = make("select");
    select.setAttribute("aria-label", label);
    for (const [value, title] of options) {
      const option = document.createElement("option");
      option.value = value;
      option.textContent = title;
      option.selected = (state.filters[key] || "") === value;
      select.append(option);
    }
    select.addEventListener("change", () => {
      state.filters[key] = select.value;
      state.offset = 0;
      loadView();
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
    if (!rows.length) {
      const empty = make("div", "empty");
      put(empty, make("strong", "", "Kayıt bulunamadı"), make("span", "", "Bu filtreye uygun veri bulunmuyor."));
      panel.append(empty);
    } else {
      const wrap = make("div", "table-wrap");
      const table = make("table");
      table.setAttribute("aria-label", heading);
      const thead = make("thead");
      const heads = make("tr");
      for (const column of cols) {
        const th = make("th", "", column.label);
        th.scope = "col";
        put(heads, th);
      }
      thead.append(heads);
      const tbody = make("tbody");
      for (const row of rows) {
        const tr = make("tr");
        for (const column of cols) {
          const td = make("td", column.important ? "primary-cell" : "");
          let value = column.render(row);
          put(td, value === undefined || value === null ? "—" : value);
          tr.append(td);
        }
        tbody.append(tr);
      }
      put(table, thead, tbody);
      wrap.append(table);
      panel.append(wrap);
    }
    if (options.paged) panel.append(pageBar(rows.length));
    return panel;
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
  async function showOverview() {
    const summary = await http("GET", "/api/v1/admin/summary");
    const metrics = [
      ["Kayıp ilanlar", summary.activeLost, "Aktif ve görünür"],
      ["Bulunan ilanlar", summary.activeFound, "Aktif ve görünür"],
      ["Bekleyen talepler", summary.pendingClaims, "Sahiplik başvuruları"],
      ["Tamamlanan teslimler", summary.deliveredClaims, "Başarıyla teslim edilen"],
      ["Kayıtlı kullanıcı", summary.users, "Toplam kullanıcı"],
      ["Gizli ilanlar", summary.hiddenReports, "Moderasyonla gizlenen"],
      ["Çözümlenmiş ilanlar", summary.resolvedReports, "Çözüm durumundaki"],
      ["Onaylanan talepler", summary.approvedClaims, "Teslim öncesi onaylanan"]
    ];
    const grid = make("section", "metrics");
    for (const [name, value, detail] of metrics) {
      const card = make("article", "metric");
      put(card, make("div", "metric-title", name), make("div", "metric-value", safeText(value)),
        make("div", "metric-foot", detail));
      grid.append(card);
    }
    const box = make("div", "two-columns");
    const first = make("section", "panel info-panel");
    put(first, make("h3", "", "Yönetim akışı"),
      make("p", "", "İlanları ve eşleşme başvurularını izleyin. Şüpheli kayıtları ayrı moderasyon kuyruğunda inceleyin."),
      make("p", "", "Gizleme ve teslim onayı farklı süreçlerdir. Sahiplik, yalnızca eşleşme puanıyla doğrulanmaz."));
    const second = make("section", "panel info-panel");
    put(second, make("h3", "", "Hesap yetkileri"),
      make("p", "", "Veritabanı rolü: " + state.session.role),
      make("p", "", "Başlangıç yöneticisi: " + (state.session.bootstrapAdministrator ? "Evet" : "Hayır")),
      make("p", "", "Yetkilendirme her istekte sunucu tarafında tekrar kontrol edilir."));
    put(box, first, second);
    clear($("view-content")).append(grid, box);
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
        if (r.isHidden && ability("canRestoreReports")) return actionButton("Geri aç", () => changeVisibility(r, false));
        if (!r.isHidden && ability("canHideReports") && r.ownerId !== state.session.id)
          return actionButton("Gizle", () => changeVisibility(r, true), true);
        return "—";
      } }
    ];
    const controls = [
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
    clear($("view-content")).append(makeTable("İlan kayıtları", "Filtrelenmiş ve yetkili görünüm", columns, rows,
      { controls, paged: true }));
  }
  async function showClaims() {
    const rows = await http("GET", "/api/v1/admin/claims" + query({ status: state.filters.status || "" }));
    const columns = [
      { label: "TALEP", important: true, render: (r) => shortId(r.id) },
      { label: "KAYIP İLAN", render: (r) => shortId(r.lostReportId) },
      { label: "BULUNAN İLAN", render: (r) => shortId(r.foundReportId) },
      { label: "DURUM", render: (r) => badge(r.status) },
      { label: "OLUŞTURULDU", render: (r) => date(r.createdAtUtc) },
      { label: "TESLİM", render: (r) => date(r.deliveredAtUtc) }
    ];
    const controls = [filterSelect("Sahiplik talebi durumu", "status", [
      ["", "Tüm talepler"], ["Pending", "Bekleyen"], ["Approved", "Onaylanan"],
      ["Rejected", "Reddedilen"], ["Cancelled", "İptal"], ["Delivered", "Teslim"]
    ])];
    clear($("view-content")).append(makeTable("Sahiplik başvuruları",
      "Bu ekranda sahiplik doğrulama veya teslim onayı verilemez.", columns, rows,
      { controls, paged: true }));
  }
  async function showModeration() {
    const status = state.filters.status || "Pending";
    const rows = await http("GET", "/api/v1/admin/moderation" + query({ status }));
    const cols = [
      { label: "DOSYA", important: true, render: (r) => shortId(r.id) },
      { label: "HEDEF", render: (r) => badge(r.targetType) },
      { label: "GEREKÇE", render: (r) => safeText(r.reason) },
      { label: "DURUM", render: (r) => badge(r.status) },
      { label: "TARİH", render: (r) => date(r.createdAtUtc) },
      { label: "İŞLEMLER", render: (r) => {
        const wrap = make("div", "action-bar");
        put(wrap, actionButton("İncele", () => showCaseDetail(r.id)));
        if (r.status === "Pending" && r.reporterId !== state.session.id) {
          put(wrap, actionButton("Karar", () => decideCase(r)));
        }
        if (r.status === "Escalated" && r.targetType === "Report" && ability("canHideReports")) {
          put(wrap, actionButton("İlanı gizle", () =>
            changeVisibility({ id: r.targetId, title: "İncelenen ilan", isHidden: false }, true, r.id), true));
        }
        return wrap;
      } }
    ];
    const controls = [filterSelect("Şikâyet durumu", "status", [
      ["Pending", "Bekleyen"], ["Escalated", "Üst inceleme"], ["Dismissed", "Reddedilen"]
    ])];
    clear($("view-content")).append(makeTable("Şikâyet incelemeleri",
      "Tarafı olduğunuz dosyalar üzerinde karar veremezsiniz.", cols, rows,
      { controls, paged: true }));
  }
  async function showUsers() {
    const rows = await http("GET", "/api/v1/admin/users" + query({}));
    const cols = [
      { label: "KULLANICI", important: true, render: (r) => safeText(r.displayName) },
      { label: "KİMLİK", render: (r) => shortId(r.id) },
      { label: "ROL", render: (r) => badge(r.role) },
      { label: "KAYIT TARİHİ", render: (r) => date(r.createdAtUtc) },
      { label: "İŞLEM", render: (r) => ability("canManageRoles") ?
        actionButton("Rol değiştir", () => changeRole(r)) : "—" }
    ];
    clear($("view-content")).append(makeTable("Kullanıcı hesapları",
      "Kişisel e-posta ve parola verileri bu listede bulunmaz.", cols, rows,
      { paged: true }));
  }
  async function showAudit() {
    if (!ability("canViewAudit")) throw new Error("Denetim yetkisi bulunmuyor.");
    const [roles, visibility] = await Promise.all([
      http("GET", "/api/v1/admin/audit" + query({})),
      http("GET", "/api/v1/admin/visibility-audit" + query({}))
    ]);
    const roleTable = makeTable("Rol değişiklikleri", "Kim, hangi rolü ne zaman değiştirdi?",
      [
        { label: "HEDEF", render: (r) => shortId(r.targetUserId) },
        { label: "ESKİ ROL", render: (r) => badge(r.oldRole) },
        { label: "YENİ ROL", render: (r) => badge(r.newRole) },
        { label: "İŞLEM YAPAN", render: (r) => shortId(r.actorId) },
        { label: "ZAMAN", render: (r) => date(r.occurredAtUtc) }
      ], roles);
    const visTable = makeTable("İlan görünürlük geçmişi", "Gizleme ve geri açma gerekçeleri",
      [
        { label: "İLAN", render: (r) => shortId(r.reportId) },
        { label: "İŞLEM", render: (r) => badge(r.isHidden ? "Gizli" : "Görünür") },
        { label: "GEREKÇE", render: (r) => safeText(r.reason) },
        { label: "İŞLEM YAPAN", render: (r) => shortId(r.actorId) },
        { label: "ZAMAN", render: (r) => date(r.occurredAtUtc) }
      ], visibility);
    const container = clear($("view-content"));
    put(container, roleTable, visTable, pageBar(Math.max(roles.length, visibility.length)));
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
  function openDialog(title, description, fields, buttonText, callback) {
    $("dialog-title").textContent = title;
    $("dialog-description").textContent = description;
    $("dialog-submit").textContent = buttonText;
    $("dialog-error").textContent = "";
    const formFields = clear($("dialog-fields"));
    fields.forEach((field) => formFields.append(dialogField(...field)));
    state.dialogAction = callback;
    $("action-dialog").showModal();
  }
  function closeDialog() {
    state.dialogAction = null;
    if ($("action-dialog").open) $("action-dialog").close();
  }
  async function doDialog(event) {
    event.preventDefault();
    if (!state.dialogAction) return;
    const action = state.dialogAction;
    const button = $("dialog-submit");
    button.disabled = true;
    $("dialog-error").textContent = "";
    const values = {};
    for (const input of $("dialog-fields").querySelectorAll("input,select,textarea")) {
      values[input.id] = input.value.trim();
    }
    try {
      await action(values);
      closeDialog();
      await loadView();
      toast("İşlem tamamlandı; kayıtlar yenilendi.");
    } catch (error) {
      $("dialog-error").textContent = error.message || "İşlem başarısız.";
    } finally {
      button.disabled = false;
    }
  }
  function changeRole(user) {
    openDialog("Kullanıcı rolünü değiştir", safeText(user.displayName) +
      " için yeni yetki seçin. Bu işlem denetim kayıtlarına yazılır.",
      [["role-select", "Yeni rol", "select", [
        ["User", "User"], ["Staff", "Staff"], ["Moderator", "Moderator"], ["Administrator", "Administrator"]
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
    if (hidden) fields.push(["case-id", "Escalated moderasyon dosyası ID", "text"]);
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
    try {
      const info = await http("GET", "/api/v1/admin/moderation/" + encodeURIComponent(id));
      const rows = [
        ["Dosya kimliği", info.id], ["Hedef", info.targetType],
        ["Hedef kimliği", info.targetId], ["Gerekçe kategorisi", info.reason],
        ["Şikâyet eden", shortId(info.reporterId)], ["Durum", info.status],
        ["Oluşturuldu", date(info.createdAtUtc)], ["İnceleyen", shortId(info.reviewerId)],
        ["İnceleme tarihi", date(info.reviewedAtUtc)]
      ];
      const fields = clear($("dialog-fields"));
      const grid = make("div", "details-grid");
      rows.forEach(([title, value]) => {
        const row = make("div", "details-row");
        put(row, make("small", "", title), make("span", "", safeText(value)));
        grid.append(row);
      });
      put(fields, grid, make("div", "detail-note", safeText(info.note)));
      if (info.reviewNote) put(fields, make("div", "detail-note", info.reviewNote));
      $("dialog-title").textContent = "Moderasyon dosyası";
      $("dialog-description").textContent = "Yalnızca yetkili görüntüleme";
      $("dialog-submit").hidden = true;
      $("dialog-error").textContent = "";
      state.dialogAction = null;
      $("action-dialog").showModal();
    } catch (error) { toast(error.message, true); }
  }
  $("login-form").addEventListener("submit", signIn);
  $("logout").addEventListener("click", resetSession);
  $("refresh").addEventListener("click", loadView);
  $("menu-toggle").addEventListener("click", () => {
    const open = document.querySelector(".sidebar").classList.toggle("open");
    $("menu-toggle").setAttribute("aria-expanded", String(open));
  });
  document.addEventListener("keydown", (event) => {
    if (event.key === "Escape" && !($("action-dialog").open)) {
      document.querySelector(".sidebar").classList.remove("open");
      $("menu-toggle").setAttribute("aria-expanded", "false");
    }
  });
  document.querySelectorAll("[data-view]").forEach((button) => {
    button.addEventListener("click", () => setView(button.dataset.view));
  });
  $("action-form").addEventListener("submit", doDialog);
  $("dialog-cancel").addEventListener("click", closeDialog);
  $("action-dialog").addEventListener("close", () => {
    state.dialogAction = null;
    $("dialog-submit").hidden = false;
  });
})();
