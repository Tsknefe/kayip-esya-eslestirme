import gsap from "./vendor/gsap-core-3.13.0.js";

const $ = (id) => document.getElementById(id);
const motion = matchMedia("(prefers-reduced-motion: reduce)");
const formatScore = new Intl.NumberFormat("tr-TR", { style: "percent", maximumFractionDigits: 1 });
const scenes = ["entry", "portal", "match"];
const sample = [
  { id: "sample-lost", reportType: "Lost", title: "Mavi kampüs şemsiyesi", category: "Aksesuar", locationText: "Kütüphane girişi", color: "Mavi", occurredAt: "2026-01-03" },
  { id: "sample-notebook", reportType: "Found", title: "Çizgili not defteri", category: "Kırtasiye", locationText: "Tasarım atölyesi", occurredAt: "2026-01-02" },
  { id: "sample-bottle", reportType: "Lost", title: "Çelik matara", category: "Aksesuar", locationText: "Spor merkezi", occurredAt: "2026-01-01" }
];
const sampleMatches = {
  "sample-lost": { reportType: "Found", title: "Mavi katlanır şemsiye", category: "Aksesuar", locationText: "Kütüphane danışması" },
  "sample-notebook": { reportType: "Lost", title: "Çizgili tasarım defteri", category: "Kırtasiye", locationText: "Atölye girişi" },
  "sample-bottle": { reportType: "Found", title: "Gümüş çelik matara", category: "Aksesuar", locationText: "Spor merkezi danışması" }
};
let token = "";
let reports = null;
let active = "entry";
let pending;
let loginRequest;
let screenAnimation;
let flipAnimations = [];
let introAnimations = [];
let matchAnimations = [];
let routeAnimation;
let detailTransition;
let detailRow;
let revealMatch;
let matchActionTimer;
let heroPointer;
let heroFrame = 0;
let relationSource = null;
let claimRequest;

const node = (tag, text, className) => {
  const el = document.createElement(tag);
  if (text !== undefined) el.textContent = text;
  if (className) el.className = className;
  return el;
};
function button(text, action, className = "text-button") {
  const el = node("button", text, className);
  el.type = "button";
  el.addEventListener("click", action);
  return el;
}
function svg(tag, attrs) {
  const el = document.createElementNS("http://www.w3.org/2000/svg", tag);
  for (const [key, value] of Object.entries(attrs)) el.setAttribute(key, value);
  return el;
}
function typeFor(report) {
  return report.reportType === "Lost" ? "Kayıp ilanı" : "Bulunan ilan";
}
function stopMotion() {
  screenAnimation?.cancel();
  for (const animation of [...flipAnimations, ...introAnimations, ...matchAnimations]) animation.cancel();
  flipAnimations = [];
  introAnimations = [];
  matchAnimations = [];
  finishRoute();
  clearTimeout(matchActionTimer);
  revealMatch?.();
  revealMatch = null;
  detailTransition?.skipTransition();
  if (heroFrame) cancelAnimationFrame(heroFrame);
  heroFrame = 0;
  resetParallax();
}
motion.addEventListener("change", stopMotion);
window.addEventListener("pagehide", () => {
  stopMotion();
  pending?.abort();
  loginRequest?.abort();
  claimRequest?.abort();
});
function finishRoute() {
  routeAnimation?.cancel();
  routeAnimation = null;
}

function drawRoute(path, duration, delay = 0, onArrive) {
  finishRoute();
  const group = path.parentElement;
  const ring = group.querySelector(".journey-arrival");
  const endpoint = group.querySelector(".journey-end");
  const state = { offset: 1 };
  let arrival;
  function reset() {
    path.style.removeProperty("stroke-dasharray");
    path.style.removeProperty("stroke-dashoffset");
    endpoint?.style.removeProperty("opacity");
    ring?.style.removeProperty("opacity");
  }

  path.style.strokeDasharray = "1";
  path.style.strokeDashoffset = "1";
  if (endpoint) endpoint.style.opacity = "0";
  if (ring) ring.style.opacity = "0";
  const tween = gsap.to(state, {
    offset: 0, duration, delay, ease: "power2.inOut",
    onUpdate: () => { path.style.strokeDashoffset = String(state.offset); },
    onComplete() {
      reset();
      arrival = ring?.animate([
        { opacity: .95, transform: "scale(.62)" },
        { opacity: .29, transform: "scale(1.45)", offset: .64 },
        { opacity: 1, transform: "scale(1)" }
      ], { duration: 390, easing: "ease-out" });
      onArrive?.();
    }
  });

  routeAnimation = { cancel() { tween.kill(); arrival?.cancel(); reset(); } };
}

function appear(target, transform, duration, delay = 0) {
  return target.animate([
    { opacity: 0, transform },
    { opacity: 1, transform: "none" }
  ], { duration, delay, easing: "cubic-bezier(.2,.75,.2,1)", fill: "backwards" });
}

async function request(path, { method = "GET", body, signal } = {}) {
  if (location.protocol === "file:")
    throw new Error("Bu dosya örnek önizlemedir. API girişi için yerel önizleme sunucusunu kullanın.");
  const headers = { Accept: "application/json" };
  if (token) headers.Authorization = "Bearer " + token;
  if (body) headers["Content-Type"] = "application/json";
  const response = await fetch(path, {
    method, headers, signal, body: body ? JSON.stringify(body) : undefined,
    cache: "no-store", redirect: "error", credentials: "omit", referrerPolicy: "no-referrer"
  });
  if (!response.ok) {
    const messages = {401:"E-posta veya parola doğrulanamadı.",409:"Bu ilan çifti için bir talep olabilir.",503:"Yerel API bağlı değil. Örnek akışı yine de kullanabilirsiniz."};
    throw new Error(messages[response.status] || "İstek tamamlanamadı.");
  }
  return response.json();
}

function show(scene, source) {
  stopMotion();
  pending?.abort();
  claimRequest?.abort();
  document.querySelector("dialog[open]")?.close();
  pending = new AbortController();
  const signal = pending.signal;
  active = scene;
  if (scene !== "entry") loginRequest?.abort();
  for (const id of scenes) $(id).hidden = id !== scene;
  for (const btn of document.querySelectorAll(".mast [data-go]")) {
    if (btn.dataset.go === scene) btn.setAttribute("aria-current", "page");
    else btn.removeAttribute("aria-current");
  }
  window.scrollTo(0, 0);
  $(scene).querySelector("h1").focus({ preventScroll: true });
  if (!motion.matches && scene !== "entry") screenAnimation = $(scene).animate(
    [{ opacity: 0.15, transform: "translateY(12px)" }, { opacity: 1, transform: "none" }],
    { duration: 230, easing: "cubic-bezier(.2,.8,.2,1)" });
  if (scene === "entry") enterCampus();
  if (scene === "portal") {
    loadPortal(signal);
    if (!motion.matches) drawRoute($("portal-route-line"), .72, .13);
  }
  if (scene === "match") loadMatch(source, signal);
}
for (const btn of document.querySelectorAll("[data-go]")) {
  btn.addEventListener("click", () => show(btn.dataset.go));
}

$("login").addEventListener("submit", async (event) => {
  event.preventDefault();
  loginRequest?.abort();
  loginRequest = new AbortController();
  const signal = loginRequest.signal;
  const form = event.currentTarget;
  const submit = form.querySelector("button:not([type=button])");
  const data = Object.fromEntries(new FormData(form));
  submit.disabled = true;
  $("login-status").textContent = "Oturum doğrulanıyor…";
  try {
    const result = await request("/api/v1/auth/token", { method: "POST", body: data, signal });
    if (signal.aborted || typeof result.accessToken !== "string") return;
    token = result.accessToken;
    reports = null;
    relationSource = null;
    $("logout").hidden = false;
    $("login-status").textContent = "";
    show("portal");
  } catch (error) {
    if (!signal.aborted) $("login-status").textContent = error.message;
  } finally {
    form.elements.password.value = "";
    submit.disabled = false;
  }
});
$("logout").addEventListener("click", () => {
  token = "";
  reports = null;
  relationSource = null;
  $("logout").hidden = true;
  $("ledger").replaceChildren();
  $("detail").replaceChildren();
  $("match-body").replaceChildren();
  show("entry");
});

function sorted(items) {
  const order = $("sort").value;
  return [...items].sort((a, b) => {
    if (order === "title") return a.title.localeCompare(b.title, "tr");
    if (order === "type") return a.reportType.localeCompare(b.reportType);
    return new Date(b.occurredAt) - new Date(a.occurredAt);
  });
}
// The prototype API returns report metadata only. Use neutral icons for real
// reports and hand-drawn object illustrations for the explicitly synthetic samples.
const sampleArt = {
  "sample-lost": "M7 25C8 12 19 7 32 7s24 5 25 18c-4-5-8-5-12 0-5-5-9-5-13 0-5-5-9-5-13 0-4-5-8-5-12 0Zm25 0v24a6 6 0 0 0 12 0M32 4v3M19 25c1-9 6-15 13-18 7 3 12 9 13 18",
  "sample-notebook": "M17 8h33v44H17c-4 0-7-3-7-7V15c0-4 3-7 7-7Zm3 0v44m8-30h15m-15 8h12m-29 15h39",
  "sample-bottle": "M26 7h12v9l6 9v23c0 4-2 7-6 7H26c-4 0-6-3-6-7V25l6-9V7Zm0 9h12m-18 14h24m-24 14h24M26 7h12"
};
function objectMark(report, illustration) {
  const mark = node("span", undefined, "object-mark " + report.reportType.toLowerCase());
  mark.setAttribute("aria-hidden", "true");
  const drawing = svg("svg", { viewBox: "0 0 64 62", fill: "none" });
  drawing.append(svg("path", {
    d: sampleArt[report.id] || sampleArt[illustration] || "m12 21 20-11 20 11v24L32 56 12 45V21Zm0 0 20 11 20-11m-20 11v24",
    stroke: "currentColor", "stroke-width": "1.7", "stroke-linejoin": "round", "stroke-linecap": "round"
  }));
  mark.append(drawing);
  return mark;
}

function reportState(report) {
  if (report.isHidden) return "Gizli ilan";
  return { Active: "Aktif", Resolved: "Sonuçlandı", Cancelled: "İptal edildi" }[report.status] ||
    (report.id?.startsWith("sample-") ? "Örnek ilan" : "Durum bilgisi yok");
}

function setPortalRoute(report) {
  $("portal-route-step").textContent = report ? "İLAN DETAYI" : "İLANLAR";
  $("portal-route-title").textContent = report ? "İzleri karşılaştırın." : "Bir ilanı açın.";
  $("portal-route-copy").textContent = report ? "Bu ilanın bilgilerini inceleyin ve varsa eşleşmelerini açın." :
    "Kategori, konum ve durumu inceleyin. Ardından eşleşmeleri karşılaştırın.";
}

function renderList(items) {
  const list = $("ledger");
  list.replaceChildren();
  if (!items.length) {
    list.append(node("p", "Bu hesapta henüz ilan bulunmuyor.", "placeholder"));
    return;
  }
  for (const report of sorted(items)) {
    const row = button("", () => toggleDetail(report, row), "item-row");
    row.dataset.id = report.id;
    const identity = node("span", undefined, "item-identity");
    identity.append(node("span", typeFor(report), "item-type " + report.reportType.toLowerCase()), node("strong", report.title));
    const meta = node("span", undefined, "item-meta");
    meta.append(node("small", report.category || "Kategori belirtilmedi"),
      node("small", report.locationText || "Konum belirtilmedi"),
      node("small", reportState(report), "report-state"));
    row.append(objectMark(report), identity, meta, node("span", "→", "arrow"));
    row.lastChild.setAttribute("aria-hidden", "true");
    list.append(row);
  }
}
async function loadPortal(signal) {
  $("detail").hidden = true;
  detailRow = null;
  setPortalRoute(null);
  $("ledger").hidden = false;
  $("sort").disabled = true;
  $("ledger").setAttribute("aria-busy", "true");
  $("portal-status").textContent = token ? "İlanlar API’den yükleniyor…" : "Örnek ilanlar";
  $("ledger").replaceChildren();
  try {
    if (token) reports = await request("/api/v1/reports/mine", { signal });
    if (!signal.aborted) {
      renderList(token ? reports : sample);
      if (token) $("portal-status").textContent = "Hesabınıza ait ilanlar";
    }
  } catch (error) {
    if (!signal.aborted) $("portal-status").textContent = error.message;
  } finally {
    if (!signal.aborted) {
      $("ledger").setAttribute("aria-busy", "false");
      $("sort").disabled = false;
    }
  }
}
$("sort").addEventListener("change", () => {
  if (active !== "portal" || $("ledger").hidden) return;
  for (const animation of flipAnimations) animation.cancel();
  flipAnimations = [];
  const rows = [...$("ledger").querySelectorAll(".item-row")];
  const first = motion.matches ? null : rows.map((row) => row.getBoundingClientRect().top);
  const byId = new Map(rows.map((row) => [row.dataset.id, row]));
  for (const item of sorted(token ? reports || [] : sample)) {
    const row = byId.get(String(item.id));
    if (row) $("ledger").append(row);
  }
  if (first) {
    const last = rows.map((row) => row.getBoundingClientRect().top);
    flipAnimations = rows.flatMap((row, i) => first[i] === last[i] ? [] : [
      row.animate([{ transform: `translateY(${first[i] - last[i]}px)` }, { transform: "none" }],
        { duration: 360, easing: "cubic-bezier(.2,.75,.2,1)" })
    ]);
  }
});

function toggleDetail(report, row) {
  if (active !== "portal") return;
  const detail = $("detail");
  const list = $("ledger");
  const entering = detail.hidden;
  const signal = pending.signal;
  if (detailTransition) {
    const current = detailTransition;
    current.skipTransition();
    current.finished.then(() => {
      if (!signal.aborted && detail.hidden === entering) toggleDetail(report, row);
    }, () => {});
    return;
  }
  const heading = node("h2", report.title);
  heading.tabIndex = -1;
  const old = entering ? row.querySelector("strong") : detail.querySelector("h2");
  const next = entering ? heading : row.querySelector("strong");
  const animated = !motion.matches && typeof document.startViewTransition === "function";

  const update = () => {
    old.style.removeProperty("view-transition-name");
    if (signal.aborted || active !== "portal") return;
    if (entering) {
      const content = node("div");
      content.append(node("span", typeFor(report), "item-type"), heading,
        node("p", [report.category, report.locationText, report.color, reportState(report)].filter(Boolean).join(" · ")));
      if (report.description) content.append(node("p", report.description));
      const actions = node("div", undefined, "actions");
      if (!token || report.status === "Active" && !report.isHidden)
        actions.append(button("Eşleşmeyi aç →", () => show("match", report), "primary"));
      actions.append(button("← İlanlara dön", () => toggleDetail(report, row)));
      content.append(actions);
      const layout = node("div", undefined, "detail-layout");
      layout.append(objectMark(report), content);
      detail.replaceChildren(layout);
    }
    detail.hidden = !entering;
    list.hidden = entering;
    $("sort").disabled = entering;
    detailRow = entering ? { report, row } : null;
    setPortalRoute(entering ? report : null);
    if (animated) next.style.viewTransitionName = "report-title";
    (entering ? heading : row).focus({ preventScroll: true });
  };

  if (!animated) {
    update();
    return;
  }
  old.style.viewTransitionName = "report-title";
  const transition = document.startViewTransition(update);
  detailTransition = transition;
  const cleanup = () => {
    old.style.removeProperty("view-transition-name");
    next.style.removeProperty("view-transition-name");
    if (detailTransition === transition) {
      detailTransition = null;
      if (!signal.aborted && !motion.matches) drawRoute($("portal-route-line"), .53);
    }
  };
  transition.finished.then(cleanup, cleanup);
}

$("portal").addEventListener("keydown", (event) => {
  if (event.key !== "Escape" || !detailRow) return;
  event.preventDefault();
  toggleDetail(detailRow.report, detailRow.row);
});

async function loadMatch(source, signal) {
  const host = $("match-body");
  host.replaceChildren();
  host.setAttribute("aria-busy", "true");
  $("match-status").textContent = token ? "Eşleşmeler API’den yükleniyor…" : "Örnek eşya çifti";
  try {
    if (!token) {
      const example = source && sampleMatches[source.id] ? source : sample[0];
      renderMatch(example, [{ candidate: sampleMatches[example.id] }]);
      return;
    }
    reports ??= await request("/api/v1/reports/mine", { signal });
    if (signal.aborted) return;
    const activeReports = reports.filter((report) => report.status === "Active" && !report.isHidden);
    const report = source || activeReports.find((item) => item.id === relationSource?.id) || activeReports[0];
    if (!report) {
      $("match-status").textContent = "Eşleşme için aktif bir ilan gerekiyor.";
      return;
    }
    relationSource = report;
    const results = await request("/api/v1/reports/" + encodeURIComponent(report.id) + "/hybrid-matches", { signal });
    if (signal.aborted) return;
    $("match-status").textContent = results.length ? "Aktif ilanınız için API eşleşmeleri" : "Bu ilan için eşleşme bulunamadı.";
    if (results.length) renderMatch(report, results);
  } catch (error) {
    if (!signal.aborted) $("match-status").textContent = error.message;
  } finally {
    if (!signal.aborted) host.setAttribute("aria-busy", "false");
  }
}

function renderMatch(source, results) {
  const host = $("match-body");
  const choice = node("label", "Eşleşme ", "result-choice");
  if (results.length > 1) {
    const select = node("select");
    results.forEach(({ candidate }, i) => {
      const option = node("option", candidate.title);
      option.value = i;
      select.append(option);
    });
    select.addEventListener("change", () => display(results[Number(select.value)]));
    choice.append(select);
    host.append(choice);
  }
  const stage = node("div");
  host.append(stage);
  display(results[0]);

  function display(result) {
    for (const animation of matchAnimations) animation.cancel();
    matchAnimations = [];
    finishRoute();
    clearTimeout(matchActionTimer);
    revealMatch = null;
    claimRequest?.abort();
    stage.replaceChildren();
    const target = result.candidate;
    const left = source.reportType === "Lost" ? source : target;
    const right = source.reportType === "Lost" ? target : source;
    const composition = node("div", undefined, "composition");
    const illustration = token ? null : source.id;
    const card = (report) => {
      const el = node("article", undefined, "match-card " + report.reportType.toLowerCase());
      el.append(objectMark(report, illustration),
        node("span", typeFor(report), "item-type type-line"),
        node("h2", report.title), node("p", [report.category, report.locationText].filter(Boolean).join(" · ")));
      return el;
    };
    const leftCard = card(left);
    const rightCard = card(right);
    const connector = node("div", undefined, "connector");
    const line = svg("svg", { viewBox: "0 0 220 96", "aria-hidden": "true" });
    const route = "M2 54C45 54 57 26 97 27S151 70 184 63 202 54 218 54";
    const path = svg("path", { d: route, class: "journey-stroke", pathLength: "1" });
    line.append(svg("path", { d: route, class: "journey-guide" }), path,
      svg("circle", { cx: "3", cy: "54", r: "4", class: "journey-origin" }),
      svg("circle", { cx: "210", cy: "54", r: "11", class: "journey-arrival" }),
      svg("circle", { cx: "210", cy: "54", r: "5", class: "journey-end" }));
    connector.append(line);
    composition.append(leftCard, connector, rightCard);

    const summary = node("div", undefined, "match-summary");
    const resultDisplay = node("div", undefined, "match-result");
    const hasScore = Number.isFinite(result.score);
    resultDisplay.append(node("strong", hasScore ? formatScore.format(result.score) : "—", "score"),
      node("span", hasScore ? "API eşleşme puanı" : token ? "Puan yok" : "Örnek sahne · API puanı yok", "score-note"));
    const detail = node("div", undefined, "match-copy");
    const controls = node("div", undefined, "match-controls");
    const explanation = node("details", undefined, "match-notes");
    explanation.append(node("summary", "Karşılaştırma ayrıntıları"),
      node("p", [source.color && target.color ? `Renkler: ${source.color} / ${target.color}.` : "",
        Number.isFinite(result.textScore) ? "Metin: " + formatScore.format(result.textScore) : "",
        Number.isFinite(result.imageScore) ? "Görsel: " + formatScore.format(result.imageScore) : ""]
        .filter(Boolean).join(" · ") || "İlan türü, kategori ve konum kartlarda gösteriliyor."));
    detail.append(node("p", "Eşleşme puanı tek başına sahiplik kanıtı değildir."), explanation, controls);
    const replay = button("Rotayı yeniden çiz ↻", play);
    controls.append(replay);
    const claimArea = node("div", undefined, "match-details");
    const claim = token && source.reportType === "Lost" && target.reportType === "Found"
      ? claimButton(source.id, target.id, claimArea) : null;
    controls.append(claimArea);
    summary.append(resultDisplay, detail);
    stage.append(composition, summary);

    function revealAction() {
      claimArea.inert = false;
      claimArea.classList.remove("awaiting-route");
    }
    function reveal() {
      resultDisplay.classList.remove("awaiting-route");
      explanation.classList.remove("awaiting-route");
      explanation.inert = false;
      revealAction();
    }
    function play() {
      for (const animation of matchAnimations) animation.cancel();
      matchAnimations = [];
      finishRoute();
      clearTimeout(matchActionTimer);
      revealMatch = reveal;
      if (motion.matches) {
        reveal();
        return;
      }

      const compact = matchMedia("(max-width: 620px)").matches;
      if (!resultDisplay.contains(document.activeElement)) resultDisplay.classList.add("awaiting-route");
      if (!explanation.contains(document.activeElement)) {
        explanation.classList.add("awaiting-route");
        explanation.inert = true;
      }
      if (claim && !claimArea.contains(document.activeElement)) {
        claimArea.classList.add("awaiting-route");
        claimArea.inert = true;
      }
      matchAnimations = [
        appear(leftCard, compact ? "translateY(-20px)" : "translateX(-44px)", 510),
        rightCard.animate(
          [{ opacity: 0, transform: compact ? "translateY(22px) scale(.975)" : "translateX(31px) translateY(9px) scale(.975)" },
           { opacity: 1, transform: "none" }],
          { duration: 560, delay: 185, easing: "cubic-bezier(.16,.76,.25,1)", fill: "backwards" })
      ];
      drawRoute(path, .84, .62, () => {
        resultDisplay.classList.remove("awaiting-route");
        explanation.classList.remove("awaiting-route");
        explanation.inert = false;
        matchAnimations.push(appear(resultDisplay, "translateY(11px)", 330),
          appear(explanation, "translateY(6px)", 280, 120));
        if (claim) matchActionTimer = setTimeout(() => {
          revealAction();
          matchAnimations.push(appear(claimArea, "translateY(8px)", 310));
        }, 280);
      });
    }
    play();
  }
}

function claimButton(lostReportId, foundReportId, host) {
  const dialog = node("dialog");
  dialog.setAttribute("aria-labelledby", "claim-dialog-title");
  const heading = node("h2", "Sahiplik talebi");
  heading.id = "claim-dialog-title";
  const status = node("p");
  status.setAttribute("role", "status");
  const open = button("Sahiplik talebi oluştur →", () => dialog.showModal(), "primary");
  const cancel = button("Vazgeç", () => dialog.close());
  const send = button("Talebi gönder", async () => {
    claimRequest?.abort();
    claimRequest = new AbortController();
    const signal = claimRequest.signal;
    send.disabled = true;
    status.textContent = "Talep gönderiliyor…";
    try {
      await request("/api/v1/claims/", { method: "POST", body: { lostReportId, foundReportId }, signal });
      dialog.close();
      open.disabled = true;
      open.textContent = "Talep gönderildi";
      $("match-status").textContent = "Sahiplik talebi gönderildi.";
    } catch (error) {
      if (!signal.aborted) status.textContent = error.message;
    } finally { send.disabled = false; }
  }, "primary");
  dialog.append(heading, node("p", "Bu iki ilan için talebiniz API’ye kaydedilecek."), status, cancel, send);
  dialog.addEventListener("close", () => {
    claimRequest?.abort();
    if (active === "match" && !open.disabled && open.isConnected) open.focus();
  });
  host.append(open, dialog);
  return open;
}

const campus = document.querySelector(".campus");
const context = document.querySelector(".campus-context");
const plane = document.querySelector(".campus-plane");
const pins = document.querySelector(".campus-pins");

function enterCampus() {
  if (motion.matches) return;
  introAnimations = [
    ...[...document.querySelectorAll(".reveal > span")].map((line, i) =>
      appear(line, "translateY(114%)", 810, 85 + i * 130)),
    appear(document.querySelector(".campus-art"), "translateY(19px) scale(.985)", 980, 70),
    appear(document.querySelector(".print-top"), "translateY(-4px)", 560, 120)
  ];
  drawRoute(document.querySelector(".campus-route"), 1.02, .48);
}
enterCampus();

function resetParallax() {
  for (const layer of [context, plane, pins]) layer.style.removeProperty("transform");
}
campus.addEventListener("pointermove", (event) => {
  if (motion.matches || event.pointerType !== "mouse") return;
  heroPointer = { x: event.clientX, y: event.clientY };
  if (heroFrame) return;
  heroFrame = requestAnimationFrame(() => {
    heroFrame = 0;
    const rect = campus.getBoundingClientRect();
    const x = (heroPointer.x - rect.left) / rect.width - .5;
    const y = (heroPointer.y - rect.top) / rect.height - .5;
    context.style.transform = `translate(${-8 * x}px,${-6 * y}px)`;
    plane.style.transform = `translate(${12 * x}px,${9 * y}px)`;
    pins.style.transform = `translate(${22 * x}px,${16 * y}px)`;
  });
});
campus.addEventListener("pointerleave", () => {
  if (heroFrame) cancelAnimationFrame(heroFrame);
  heroFrame = 0;
  resetParallax();
});
