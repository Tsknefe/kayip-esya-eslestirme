"use strict";

(() => {
  if (!document.documentElement.hasAttribute("data-campus-journey")) return;

  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  const narrow = matchMedia("(max-width: 820px)");
  const navigation = document.getElementById("section-nav");
  const toggle = document.getElementById("section-toggle");
  const active = new Set();
  const make = (tag, css, text) => {
    const element = document.createElement(tag);
    if (css) element.className = css;
    if (text !== undefined) element.textContent = text;
    return element;
  };
  const svg = (tag, attrs) => {
    const el = document.createElementNS("http://www.w3.org/2000/svg", tag);
    for (const [key, value] of Object.entries(attrs)) el.setAttribute(key, value);
    return el;
  };
  const routeShape = "M4 47C52 47 58 19 101 19S155 73 216 47";

  function play(el, frames, duration, delay = 0) {
    if (!el || reduced.matches || typeof el.animate !== "function") return;
    const animation = el.animate(frames, {
      duration, delay, easing: "cubic-bezier(.19,.68,.26,1)", fill: "backwards"
    });
    active.add(animation);
    const forget = () => active.delete(animation);
    animation.finished.then(forget, forget);
  }

  function stop(root) {
    for (const animation of active) {
      if (!root || root.contains(animation.effect.target)) {
        animation.cancel();
        active.delete(animation);
      }
    }
  }

  function appear(el, transform, duration, delay) {
    play(el, [{opacity: 0, transform}, {opacity: 1, transform: "none"}], duration, delay);
  }

  function closeNavigation(restoreFocus = false) {
    toggle.setAttribute("aria-expanded", "false");
    navigation.hidden = narrow.matches;
    if (restoreFocus) toggle.focus();
  }

  toggle.addEventListener("click", () => {
    if (!navigation.hidden) {
      closeNavigation();
      return;
    }
    toggle.setAttribute("aria-expanded", "true");
    navigation.hidden = false;
    appear(navigation, "translateY(-4px)", 160);
    navigation.querySelector('[aria-current="page"]')?.focus();
  });
  toggle.parentElement.addEventListener("keydown", event => {
    if (event.key !== "Escape" || !narrow.matches || navigation.hidden) return;
    event.preventDefault();
    closeNavigation(true);
  });
  document.addEventListener("pointerdown", event => {
    if (narrow.matches && !navigation.hidden && !toggle.parentElement.contains(event.target)) {
      closeNavigation(navigation.contains(document.activeElement));
    }
  });
  narrow.addEventListener("change", () => {
    const restoreFocus = narrow.matches && navigation.contains(document.activeElement);
    closeNavigation(restoreFocus);
    if (!narrow.matches && document.activeElement === toggle) {
      navigation.querySelector('[aria-current="page"]')?.focus();
    }
  });
  closeNavigation();

  function route(path, delay = 0, duration = 820) {
    play(path, [{strokeDasharray: "1", strokeDashoffset: "1"}, {strokeDasharray: "1", strokeDashoffset: "0"}],
      duration, delay);
    const ring = path?.parentElement.querySelector(".journey-arrival");
    play(ring, [
      {opacity: 0, transform: "scale(.7)"},
      {opacity: 1, transform: "scale(1.28)", offset: .55},
      {opacity: 1, transform: "scale(1)"}
    ], 340, delay + duration);
  }

  function routeFigure() {
    const line = svg("svg", {viewBox: "0 0 220 92", "aria-hidden": "true"});
    line.append(
      svg("path", {d: routeShape, class: "journey-guide"}),
      svg("path", {d: routeShape, class: "journey-stroke", pathLength: "1"}),
      svg("circle", {cx: "4", cy: "47", r: "4", class: "journey-origin"}),
      svg("circle", {cx: "211", cy: "47", r: "9", class: "journey-arrival"}),
      svg("circle", {cx: "211", cy: "47", r: "4", class: "journey-end"})
    );
    return line;
  }

  function strip(title = "Yerleşke rotası", description =
    "Bir ilanı açıp bilgilerini inceleyin. Aktif ilanlar için eşleşmeleri karşılaştırabilirsiniz.") {
    const aside = make("aside", "journey-field-note");
    aside.setAttribute("aria-label", title);
    aside.append(make("p", "eyebrow", title.toLocaleUpperCase("tr-TR")), routeFigure(),
      make("p", "", description));
    route(aside.querySelector(".journey-stroke"), 100);
    return aside;
  }

  function itemMark() {
    const mark = make("span", "journey-item-mark");
    mark.setAttribute("aria-hidden", "true");
    const icon = svg("svg", {viewBox: "0 0 48 48", fill: "none"});
    icon.append(svg("path", {d:"m8 17 16-8 16 8v17l-16 8-16-8V17Zm0 0 16 8 16-8m-16 8v17",
      stroke:"currentColor","stroke-width":"1.5","stroke-linecap":"round","stroke-linejoin":"round"}));
    mark.append(icon);
    return mark;
  }

  function reportRow(info, actions, groups, report, loadPrivateImage) {
    const row = make("details", "journey-report");
    const summary = make("summary", "journey-report-summary");
    const heading = make("span", "journey-report-name");
    heading.append(make("strong", "", report.title));
    const tags = make("span", "journey-report-tags");
    tags.append(...info.querySelectorAll(".badge"));
    heading.append(tags);
    const meta = make("span", "journey-report-meta");
    meta.append(make("span", "", report.category || "Kategori belirtilmedi"),
      make("span", "", report.locationText || "Konum belirtilmedi"));
    const arrow = make("span", "journey-arrow", "→");
    arrow.setAttribute("aria-hidden", "true");
    summary.append(itemMark(), heading, meta, arrow);

    const detail = make("div", "journey-report-detail");
    const text = make("div");
    text.append(make("h3", "", report.title));
    if (report.description) text.append(make("p", "", report.description));
    const time = info.querySelector("p");
    if (time) text.append(time);
    detail.append(text);
    if (actions.childElementCount) {
      actions.classList.add("journey-main-actions");
      detail.append(actions);
    }
    row.append(summary, detail);

    const photo = make("div", "journey-photo");
    const showPhoto = make("button", "btn secondary", "Küçük fotoğrafı göster");
    showPhoto.type = "button";
    const feedback = make("p", "");
    feedback.setAttribute("role", "status");
    photo.append(showPhoto, feedback);
    const tools = make("div", "journey-detail-tools");
    for (const [title, buttons] of groups) {
      const photoTools = title === "Fotoğraf analizi";
      if (buttons.length === 0 && !photoTools) continue;
      const disclosure = make("details", "journey-tool-group");
      const content = make("div", "journey-tool-content");
      content.append(...buttons);
      if (photoTools) content.append(photo);
      disclosure.append(make("summary", "", title), content);
      disclosure.addEventListener("keydown", event => {
        if (event.key !== "Escape" || !disclosure.open) return;
        event.preventDefault();
        event.stopPropagation();
        disclosure.open = false;
        disclosure.querySelector("summary").focus();
      });
      tools.append(disclosure);
    }
    detail.append(tools);
    let thumbnail;
    showPhoto.addEventListener("click", async () => {
      if (thumbnail) {
        thumbnail.remove();
        thumbnail = null;
        showPhoto.textContent = "Küçük fotoğrafı göster";
        return;
      }
      if (showPhoto.getAttribute("aria-busy") === "true") return;
      showPhoto.setAttribute("aria-busy", "true");
      feedback.textContent = "Fotoğraf yükleniyor…";
      try {
        const blob = await loadPrivateImage(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/thumbnail`);
        const drawable = await createImageBitmap(blob);
        try {
          if (!row.isConnected || !row.open) return;
          const canvas = make("canvas", "journey-thumbnail");
          canvas.width = drawable.width;
          canvas.height = drawable.height;
          canvas.setAttribute("role", "img");
          canvas.setAttribute("aria-label", report.title + " — ilan fotoğrafı");
          canvas.getContext("2d").drawImage(drawable, 0, 0);
          thumbnail = canvas;
          photo.append(canvas);
          showPhoto.textContent = "Küçük fotoğrafı gizle";
          feedback.textContent = "";
        } finally { drawable.close(); }
      } catch (error) {
        if (row.isConnected) feedback.textContent = error.message;
      } finally {
        if (showPhoto.isConnected) {
          showPhoto.removeAttribute("aria-busy");
          if (!row.open) feedback.textContent = "";
        }
      }
    });

    row.addEventListener("toggle", () => {
      if (row.open && row.isConnected) appear(detail, "translateY(5px)", 210);
      else stop(detail);
    });
    row.addEventListener("keydown", event => {
      if (event.key === "Escape" && row.open && !event.defaultPrevented) {
        event.preventDefault();
        row.open = false;
        summary.focus();
      }
    });
    return row;
  }

  function matchPair(container, report, candidate, info, actions, animateInitially) {
    const candidateTitle = info.querySelector("h3");
    const candidateMeta = info.querySelector("p");
    const card = (item, title, metadata) => {
      const el = make("article", "journey-match-card " + item.reportType.toLowerCase());
      el.append(itemMark(), make("p", "eyebrow", item.reportType === "Lost" ? "KAYIP İLANI" : "BULUNAN İLAN"),
        title || make("h3", "", item.title), metadata || make("p", "", [item.category, item.locationText].filter(Boolean).join(" · ")));
      return el;
    };
    const sourceCard = card(report);
    const candidateCard = card(candidate, candidateTitle, candidateMeta);
    const scene = make("div", "journey-pair");
    const line = routeFigure();
    const left = report.reportType === "Lost" ? sourceCard : candidateCard;
    const right = left === sourceCard ? candidateCard : sourceCard;
    scene.append(left, line, right);
    const result = make("div", "journey-match-evidence");
    const replay = make("button", "btn secondary", "Rotayı yeniden çiz");
    replay.type = "button";
    actions.append(replay);
    result.append(info, actions);
    container.classList.add("journey-result");
    container.append(scene, result);

    function playPair() {
      if (!container.isConnected) return;
      stop(container);
      const mobile = matchMedia("(max-width: 620px)").matches;
      appear(left, mobile ? "translateY(-9px)" : "translateX(-16px)", 320);
      appear(right, mobile ? "translateY(10px)" : "translateX(16px)", 360, 70);
      route(line.querySelector(".journey-stroke"), 165, 580);
    }

    replay.addEventListener("click", playPair);
    if (animateInitially) requestAnimationFrame(playPair);
  }

  function welcome() {
    stop();
    document.querySelectorAll(".journey-reveal > span").forEach((part, i) => appear(part, "translateY(104%)", 710, i * 112));
    appear(document.querySelector(".campus-art"), "translateY(13px) scale(.988)", 820, 60);
    route(document.querySelector(".campus-route"), 380, 900);
  }

  function settle(el) {
    play(el, [{transform: "translateY(5px)"}, {transform: "none"}], 220);
  }

  function transitionHeading(heading) {
    play(heading.querySelector("h1"), [{transform: "translateY(4px)"}, {transform: "none"}], 200);
  }

  reduced.addEventListener("change", () => stop());
  window.addEventListener("pagehide", () => stop());
  document.addEventListener("focusin", event => {
    const result = event.target.closest(".journey-result");
    if (result) stop(result);
  });
  window.KayipCampusJourney = {welcome, transitionHeading, settle, closeNavigation, stop, reportRow, matchPair, strip};
  welcome();
})();
