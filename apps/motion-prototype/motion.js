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
let routeTween;
let detailTransition;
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
  routeTween?.progress(1).kill();
  routeTween = null;
}

function drawRoute(path, duration, delay = 0) {
  const state = { offset: 1 };
  path.style.strokeDasharray = "1";
  path.style.strokeDashoffset = "1";
  routeTween = gsap.to(state, {
    offset: 0, duration, delay, ease: "power2.inOut",
    onUpdate: () => { path.style.strokeDashoffset = String(state.offset); },
    onComplete: () => { path.style.removeProperty("stroke-dasharray"); path.style.removeProperty("stroke-dashoffset"); }
  });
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
  if (!motion.matches) screenAnimation = $(scene).animate(
    [{ opacity: 0.15, transform: "translateY(12px)" }, { opacity: 1, transform: "none" }],
    { duration: 230, easing: "cubic-bezier(.2,.8,.2,1)" });
  if (scene === "portal") loadPortal(signal);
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
    row.dataset.flipId = report.id;
    row.append(node("span", typeFor(report), "item-type " + report.reportType.toLowerCase()),
      node("strong", report.title), node("small", report.locationText || report.category), node("span", "→", "arrow"));
    row.lastChild.setAttribute("aria-hidden", "true");
    list.append(row);
  }
}
async function loadPortal(signal) {
  $("detail").hidden = true;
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
  const detail = $("detail");
  const list = $("ledger");
  const entering = detail.hidden;
  if (!entering && list.hidden === false) return;
  const heading = node("h2", report.title);
  heading.tabIndex = -1;
  const old = entering ? row.querySelector("strong") : detail.querySelector("h2");
  const next = entering ? heading : row.querySelector("strong");
  const update = () => {
    old.style.viewTransitionName = "";
    if (active !== "portal") return;
    if (entering) {
      detail.replaceChildren(node("span", typeFor(report), "item-type"), heading,
        node("p", [report.category, report.locationText, report.color].filter(Boolean).join(" · ")));
      if (report.description) detail.append(node("p", report.description));
      const actions = node("div", undefined, "actions");
      if (!token || report.status === "Active" && !report.isHidden)
        actions.append(button("Eşleşmeyi aç →", () => show("match", report), "primary"));
      actions.append(button("← İlanlara dön", () => toggleDetail(report, row)));
      detail.append(actions);
    }
    detail.hidden = !entering;
    list.hidden = entering;
    $("sort").disabled = entering;
    if (!motion.matches && document.startViewTransition) next.style.viewTransitionName = "report-title";
    (entering ? heading : row).focus({ preventScroll: true });
  };
  detailTransition?.skipTransition();
  if (!motion.matches && document.startViewTransition) {
    old.style.viewTransitionName = "report-title";
    detailTransition = document.startViewTransition(update);
    detailTransition.finished.then(() => { next.style.viewTransitionName = ""; },
      () => { next.style.viewTransitionName = ""; });
  } else update();
}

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
    claimRequest?.abort();
    stage.replaceChildren();
    const target = result.candidate;
    const left = source.reportType === "Lost" ? source : target;
    const right = source.reportType === "Lost" ? target : source;
    const composition = node("div", undefined, "composition");
    const card = (report) => {
      const el = node("article", undefined, "match-card " + report.reportType.toLowerCase());
      el.append(node("span", typeFor(report), "item-type " + report.reportType.toLowerCase()),
        node("h2", report.title), node("p", [report.category, report.locationText].filter(Boolean).join(" · ")));
      return el;
    };
    const leftCard = card(left);
    const rightCard = card(right);
    const connector = node("div", undefined, "connector");
    const score = node("strong", Number.isFinite(result.score) ? formatScore.format(result.score) : "—", "score");
    const line = svg("svg", { viewBox: "0 0 140 60", "aria-hidden": "true" });
    const path = svg("path", { d: "M4 34C31 34 34 13 64 13S98 47 136 34", stroke: "currentColor", "stroke-width": "2", "stroke-linecap": "round", fill: "none", pathLength: "1" });
    line.append(path, svg("circle", { cx: "4", cy: "34", r: "3", fill: "currentColor" }),
      svg("circle", { cx: "136", cy: "34", r: "3", fill: "currentColor" }));
    connector.append(score, node("span", Number.isFinite(result.score) ? "API eşleşme puanı" : "Puan için oturum açın", "score-note"), line);
    composition.append(leftCard, connector, rightCard);
    const details = node("div", undefined, "match-details");
    if (Number.isFinite(result.textScore))
      details.append(node("p", "Metin: " + formatScore.format(result.textScore) +
        (Number.isFinite(result.imageScore) ? " · Görsel: " + formatScore.format(result.imageScore) : " · Görsel veri kullanılmadı.")));
    else details.append(node("p", "Eşleşme, tek başına sahipliği doğrulamaz."));
    const claim = token && source.reportType === "Lost" && target.reportType === "Found"
      ? claimButton(source.id, target.id, details) : null;
    stage.append(composition, details);
    if (!motion.matches) {
      const compact = matchMedia("(max-width: 620px)").matches;
      matchAnimations = [
        appear(leftCard, compact ? "translateY(-12px)" : "translateX(-30px)", 420),
        appear(rightCard, compact ? "translateY(12px)" : "translateX(30px)", 420, 70),
        appear(score, "translateY(7px)", 220, 460),
        ...[...details.querySelectorAll("p")].map((detail, i) => appear(detail, "translateY(8px)", 240, 540 + i * 50))
      ];
      drawRoute(path, .38, .24);
      if (claim) matchAnimations.push(appear(claim, "translateY(8px)", 250, 670));
    }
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
  dialog.addEventListener("close", () => claimRequest?.abort());
  host.append(open, dialog);
  return open;
}

if (!motion.matches) {
  introAnimations = [...document.querySelectorAll(".reveal > span")].map((line, i) =>
    appear(line, "translateY(112%)", 750, i * 115));
  drawRoute(document.querySelector(".campus-route"), .78, .24);
}
const campus = document.querySelector(".campus");
const plane = document.querySelector(".campus-plane");
const pins = document.querySelector(".campus-pins");
function resetParallax() {
  plane.style.removeProperty("transform");
  pins.style.removeProperty("transform");
}
campus.addEventListener("pointermove", (event) => {
  if (motion.matches || event.pointerType !== "mouse" || heroFrame) return;
  const { clientX, clientY } = event;
  heroFrame = requestAnimationFrame(() => {
    heroFrame = 0;
    const rect = campus.getBoundingClientRect();
    const x = (clientX - rect.left) / rect.width - .5;
    const y = (clientY - rect.top) / rect.height - .5;
    plane.style.transform = `translate(${9 * x}px,${7 * y}px)`;
    pins.style.transform = `translate(${18 * x}px,${14 * y}px)`;
  });
});
campus.addEventListener("pointerleave", () => {
  if (heroFrame) cancelAnimationFrame(heroFrame);
  heroFrame = 0;
  resetParallax();
});
