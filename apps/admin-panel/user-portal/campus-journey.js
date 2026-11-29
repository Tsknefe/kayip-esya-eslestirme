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

  // An abstract campus journey illustration, not a geographic map.
  // The real opt-in campus map stays in its dedicated section.
  function overviewScene() {
    const scene = svg("svg", {viewBox:"0 0 420 190", class:"cj-overview-scene",
      "aria-hidden":"true", focusable:"false"});
    scene.append(
      svg("path", {d:"M0 171H420 M30 166H390 M44 60L94 35L144 60 M253 55L305 31L355 55",
        class:"cj-scene-lines"}),
      svg("rect", {x:"46",y:"61",width:"96",height:"105",rx:"9",class:"cj-scene-building"}),
      svg("rect", {x:"259",y:"56",width:"96",height:"110",rx:"9",class:"cj-scene-building"}),
      svg("rect", {x:"162",y:"91",width:"76",height:"75",rx:"8",class:"cj-scene-building cj-scene-mid"}),
      svg("path", {d:"M64 82h18v17H64z M94 82h18v17H94z M64 111h18v17H64z M94 111h18v17H94z M284 77h18v17h-18z M313 77h18v17h-18z M284 106h18v17h-18z M313 106h18v17h-18z M183 112h16v16h-16z M211 112h10v16h-10z",
        class:"cj-scene-windows"}),
      svg("path", {d:"M98 166v-23h22v23 M297 166v-23h22v23 M187 166v-22h22v22",
        class:"cj-scene-doors"}),
      svg("path", {d:"M97 156 C135 158 133 42 208 56 S282 137 314 126",
        class:"journey-guide cj-scene-path-guide"}),
      svg("path", {d:"M97 156 C135 158 133 42 208 56 S282 137 314 126",
        class:"journey-stroke cj-scene-path",pathLength:"1"}),
      svg("circle", {cx:"97",cy:"156",r:"8",class:"cj-scene-stop-ring"}),
      svg("circle", {cx:"97",cy:"156",r:"4",class:"journey-origin"}),
      svg("circle", {cx:"208",cy:"56",r:"6",class:"cj-scene-midpoint"}),
      svg("circle", {cx:"314",cy:"126",r:"11",class:"journey-arrival"}),
      svg("circle", {cx:"314",cy:"126",r:"5",class:"journey-end"})
    );
    return scene;
  }

  function strip(title = "Yerleşke rotası", description =
    "Bir ilanı açıp bilgilerini inceleyin. Aktif ilanlar için eşleşmeleri karşılaştırabilirsiniz.") {
    const aside = make("aside", "journey-field-note cj-route-card");
    aside.setAttribute("aria-label", title);
    const header = make("div", "cj-route-head");
    header.append(make("p", "eyebrow", title.toLocaleUpperCase("tr-TR")),
      make("span", "cj-route-chip", "EŞYA YOLCULUĞU"));
    const art = make("div", "cj-route-illustration");
    art.append(overviewScene());
    const steps = make("ol", "cj-route-steps");
    for (const [n, label] of [["01","İlan oluştur"],["02","Eşleşmeyi incele"],["03","Güvenle teslim et"]]) {
      const item = make("li");
      item.append(make("span", "cj-route-step-number", n),
        make("span", "", label));
      steps.append(item);
    }
    aside.append(header, art, steps, make("p", "cj-route-description", description));
    route(art.querySelector(".journey-stroke"), 170, 850);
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

  function reportRow(info, actions, groups, report, loadPrivateImage, photoControls = {}) {
    const row = make("details", "journey-report");
    row.dataset.reportType = report.reportType === "Lost" ? "lost" :
      report.reportType === "Found" ? "found" : "other";
    row.dataset.status = report.isHidden ? "hidden" :
      report.status === "Active" ? "active" : "inactive";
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
    if (photoControls.feedback) detail.append(photoControls.feedback);
    row.append(summary, detail);

    const photo = make("div", "journey-photo");
    const showPhoto = make("button", "btn secondary", "Küçük fotoğrafı göster");
    showPhoto.type = "button";
    const feedback = make("p", "");
    feedback.setAttribute("role", "status");
    const preview = make("div", "cj-owner-thumbnail-frame");
    const sharedPanel = make("div", "cj-shared-thumbnail-panel");
    const sharedFrame = make("div", "cj-shared-thumbnail-frame");
    sharedPanel.hidden = true;
    sharedPanel.append(make("p", "cj-shared-thumbnail-label", "Paylaşılan maskeli fotoğraf"),
      sharedFrame, make("p", "cj-shared-thumbnail-note", "Diğer giriş yapmış kullanıcıların gördüğü kopya."));
    const shareFeedback = make("p", "cj-shared-thumbnail-feedback");
    shareFeedback.setAttribute("role", "status");
    photo.append(make("p", "cj-owner-thumbnail-label", "Özel ilan fotoğrafı"),
      preview, sharedPanel, showPhoto, feedback, shareFeedback);
    detail.append(photo);
    const tools = make("div", "journey-detail-tools");
    for (const [title, buttons] of groups) {
      if (buttons.length === 0) continue;
      const disclosure = make("details", "journey-tool-group");
      const content = make("div", "journey-tool-content");
      content.append(...buttons);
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
    // Owner-only thumbnail. Read only when the report card is open.
    // A closed card or a newer attempt invalidates every pending result.
    let thumbnail, loading = false, revision = 0;
    let sharedThumbnail, shareRevision = 0, shareMutations = 0;
    let photoState = "unknown";
    function clearShared() {
      shareRevision++;
      sharedThumbnail?.remove();
      sharedThumbnail = null;
      sharedPanel.hidden = true;
      photo.dataset.sharedPreview = "hidden";
      shareFeedback.textContent = "";
    }
    async function refreshShared(expectPublished = false) {
      clearShared();
      if (!row.isConnected || !row.open || !thumbnail || shareMutations ||
          report.status !== "Active" || report.isHidden) return;
      const current = shareRevision;
      const valid = () => current === shareRevision && row.isConnected &&
        row.open && !!thumbnail && !shareMutations;
      if (expectPublished) shareFeedback.textContent = "Paylaşılan küçük fotoğraf yükleniyor…";
      try {
        // Never substitute the private original or an unpublished draft.
        const blob = await loadPrivateImage(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/shared`);
        if (!valid()) return;
        const drawable = await createImageBitmap(blob);
        try {
          if (!valid()) return;
          const canvas = make("canvas", "journey-thumbnail");
          const scale = Math.min(1, 320 / Math.max(drawable.width, drawable.height));
          canvas.width = Math.max(1, Math.round(drawable.width * scale));
          canvas.height = Math.max(1, Math.round(drawable.height * scale));
          canvas.setAttribute("role", "img");
          canvas.setAttribute("aria-label", report.title + " — paylaşılan maskeli fotoğraf");
          canvas.getContext("2d").drawImage(drawable, 0, 0, canvas.width, canvas.height);
          sharedFrame.append(canvas);
          sharedThumbnail = canvas;
          sharedPanel.hidden = false;
          photo.dataset.sharedPreview = "visible";
          shareFeedback.textContent = "";
        } finally { drawable.close(); }
      } catch (error) {
        if (valid()) {
          shareFeedback.textContent = error.name === "AbortError" ||
            (error.status === 404 && !expectPublished) ? "" :
            "Paylaşılan küçük fotoğraf doğrulanamadı. Kartı kapatıp açarak tekrar kontrol edebilirsin.";
        }
      }
    }
    // Prepare, publish and revoke can change what other users can see.
    // Invalidate the previous snapshot before the write, then read the actual
    // published copy after settlement, including failed or lost responses.
    photoControls.shareChanging = () => {
      shareMutations++;
      clearShared();
    };
    photoControls.shareSettled = (expectPublished = false) => {
      shareMutations = Math.max(0, shareMutations - 1);
      if (!shareMutations) return refreshShared(expectPublished);
    };
    function setUploadState(state) {
      photoState = state;
      const upload = photoControls.uploadButton;
      if (photoControls.deleteButton) photoControls.deleteButton.disabled = photoControls.busy || state !== "present";
      if (!upload) return;
      upload.disabled = photoControls.busy || state !== "missing";
      upload.textContent = state === "present" ? "Fotoğraf mevcut" :
        state === "checking" ? "Fotoğraf kontrol ediliyor…" :
        state === "missing" ? "Fotoğraf yükle" : "Fotoğraf durumu belirsiz";
    }
    photoControls.syncAvailability = () => setUploadState(photoState);
    setUploadState("unknown");
    photoControls.refresh = () => {
      if (!row.isConnected) return;
      resetThumbnail();
      setUploadState("present");
      if (row.open) void revealThumbnail();
    };
    function resetThumbnail() {
      clearShared();
      revision++;
      loading = false;
      if (photoState === "checking") setUploadState("unknown");
      thumbnail?.remove();
      thumbnail = null;
      showPhoto.removeAttribute("aria-busy");
      showPhoto.textContent = "Küçük fotoğrafı göster";
      feedback.textContent = "";
    }
    async function revealThumbnail() {
      if (!row.isConnected || !row.open || loading || thumbnail) return;
      const current = ++revision;
      const valid = () => current === revision && row.isConnected && row.open;
      loading = true;
      setUploadState("checking");
      showPhoto.setAttribute("aria-busy", "true");
      showPhoto.textContent = "Önizlemeyi gizle";
      feedback.textContent = "Fotoğraf yükleniyor…";
      try {
        const blob = await loadPrivateImage(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/thumbnail`);
        if (!valid()) return;
        setUploadState("present");
        const drawable = await createImageBitmap(blob);
        try {
          if (!valid()) return;
          const canvas = make("canvas", "journey-thumbnail");
          canvas.width = drawable.width;
          canvas.height = drawable.height;
          canvas.setAttribute("role", "img");
          canvas.setAttribute("aria-label", report.title + " — özel ilan fotoğrafı");
          canvas.getContext("2d").drawImage(drawable, 0, 0);
          preview.append(canvas);
          thumbnail = canvas;
          showPhoto.textContent = "Küçük fotoğrafı gizle";
          feedback.textContent = "";
          void refreshShared();
        } finally { drawable.close(); }
      } catch (error) {
        if (valid()) {
          showPhoto.textContent = "Küçük fotoğrafı tekrar dene";
          if (photoState !== "present") setUploadState(error.status === 404 ? "missing" : "unknown");
          feedback.textContent = error.name === "AbortError" ? "" :
            error.status === 404 ? "Küçük fotoğraf bulunamadı. Yeni fotoğraf yüklemeyi deneyebilir veya tekrar kontrol edebilirsin." :
            "Küçük fotoğraf görüntülenemiyor. Fotoğraf bulunmayabilir veya bağlantı kurulamadı.";
        }
      } finally {
        if (current === revision) {
          loading = false;
          showPhoto.removeAttribute("aria-busy");
        }
      }
    }
    showPhoto.addEventListener("click", () => {
      if (thumbnail || loading) resetThumbnail();
      else void revealThumbnail();
    });

    row.addEventListener("toggle", () => {
      if (row.open && row.isConnected) {
        appear(detail, "translateY(5px)", 210);
        void revealThumbnail();
      } else {
        resetThumbnail();
        stop(detail);
      }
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
