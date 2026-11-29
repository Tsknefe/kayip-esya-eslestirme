"use strict";
(function (root, factory) {
  const moduleApi = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = moduleApi;
  if (root) root.KayipCampusMap = moduleApi;
})(typeof window !== "undefined" ? window : null, function () {
  const root = typeof window !== "undefined" ? window : null;
  let map = null;
  let resizeObserver = null;
  let resizeTimer = null;
  let resizeFrame = null;
  const CAMPUS_CENTER = [38.0287, 32.5093]; // Approximate campus center, never the user's position.
  function synchronizeSize(host, instance) {
    const refresh = () => {
      if (map !== instance || !host.isConnected || host.hidden) return;
      instance.invalidateSize({pan:false});
    };
    if (root && typeof root.ResizeObserver === "function") {
      resizeObserver = new root.ResizeObserver(refresh);
      resizeObserver.observe(host);
    }
    resizeTimer = setTimeout(refresh, 90);
    if (root && typeof root.requestAnimationFrame === "function") {
      resizeFrame = root.requestAnimationFrame(refresh);
    }
  }
  const validCoordinate = (lat, lng) =>
    typeof lat === "number" && typeof lng === "number" &&
    Number.isFinite(lat) && Number.isFinite(lng) &&
    lat >= -90 && lat <= 90 && lng >= -180 && lng <= 180;

  function publicLocations(data) {
    if (!Array.isArray(data)) throw new Error("Teslim noktası yanıtı geçersiz.");
    return data.slice(0, 200).filter(x => x && typeof x === "object" &&
      (x.isVerified === undefined || x.isVerified === true) &&
      (x.isActive === undefined || x.isActive === true) &&
      typeof x.name === "string" && x.name.trim().length > 0 &&
      typeof x.buildingName === "string" &&
      validCoordinate(x.latitude, x.longitude))
      .map(x => ({
        id: String(x.id || ""),
        name: x.name.slice(0, 120), buildingName: x.buildingName.slice(0, 120),
        floorDescription: String(x.floorDescription || "").slice(0, 150),
        publicDirections: String(x.publicDirections || "").slice(0, 250),
        openingHours: String(x.openingHours || "").slice(0, 150),
        latitude: x.latitude, longitude: x.longitude
      }));
  }

  function publicReportPins(data) {
    if (!Array.isArray(data)) throw new Error("İlan haritası yanıtı geçersiz.");
    return data.slice(0, 200).filter(x => x && typeof x === "object" &&
      x.isHidden !== true && (x.status === undefined || x.status === "Active") &&
      (x.reportType === "Lost" || x.reportType === "Found") &&
      typeof x.title === "string" && x.title.trim().length > 0 &&
      validCoordinate(x.latitude, x.longitude))
      .map(x => ({
        id: String(x.id || ""), reportType: x.reportType,
        title: x.title.slice(0, 120),
        category: typeof x.category === "string" ? x.category.slice(0, 120) : "",
        locationText: String(x.locationText || "").slice(0, 140),
        latitude: x.latitude, longitude: x.longitude
      }));
  }

  function normalizeSelection(lat, lng) {
    if (!validCoordinate(lat, lng)) throw new Error("Harita koordinatları geçersiz.");
    return {latitude: Number(lat.toFixed(3)), longitude: Number(lng.toFixed(3))};
  }

  function filterPoints(locations, reports, kind = "all", category = "") {
    return {
      locations: ["all","pickup"].includes(kind) ? publicLocations(locations) : [],
      pins: ["all","Lost","Found"].includes(kind) ? publicReportPins(reports).filter(
        pin => (kind === "all" || pin.reportType === kind) &&
          (!category || pin.category === category)) : []
    };
  }

  function groupMarkers(items, project, distance = 44) {
    const points = items.map(project);
    const parent = items.map((_, index) => index);
    function rootOf(index) {
      while (parent[index] !== index) {
        parent[index] = parent[parent[index]];
        index = parent[index];
      }
      return index;
    }
    for (let i = 0; i < points.length; i++) {
      for (let j = 0; j < i; j++) {
        if (Math.hypot(points[i].x - points[j].x, points[i].y - points[j].y) <= distance)
          parent[rootOf(i)] = rootOf(j);
      }
    }
    const groups = new Map();
    items.forEach((item, index) => {
      const key = rootOf(index);
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key).push(item);
    });
    return [...groups.values()];
  }

  const typeLabels = {Lost:"Kayıp", Found:"Bulunan", pickup:"Teslim noktası"};
  const typeSymbols = {Lost:"K", Found:"B", pickup:"T"};
  function namedElement(tag, text) {
    const element = document.createElement(tag);
    element.textContent = text;
    return element;
  }
  function makePopup(group, onPickup) {
    const popup = document.createElement("div");
    popup.className = "cj-marker-popup";
    const heading = namedElement("strong", group.length + " konum kaydı");
    const list = document.createElement("ul");
    for (const item of group) {
      const row = document.createElement("li");
      row.dataset.kind = item.kind;
      const description = item.kind === "pickup"
        ? [item.buildingName, item.floorDescription, item.publicDirections, item.openingHours]
        : [item.category, item.locationText, "Yaklaşık konum, sahiplik kanıtı değildir."];
      const record = document.createElement("details");
      record.open = group.length === 1;
      record.append(namedElement("summary", typeLabels[item.kind] + ": " + (item.name || item.title)),
        namedElement("p", description.filter(Boolean).join(" · ")));
      row.append(record);
      if (item.kind === "pickup" && item.id && typeof onPickup === "function") {
        const action = namedElement("button", "Teslim noktasıyla mesajlaş");
        action.type = "button";
        action.className = "btn";
        action.addEventListener("click", () => onPickup(item.id));
        record.append(action);
      }
      list.append(row);
    }
    popup.append(heading, list);
    return popup;
  }

  function dispose() {
    if (resizeObserver) { resizeObserver.disconnect(); resizeObserver = null; }
    if (resizeTimer !== null) { clearTimeout(resizeTimer); resizeTimer = null; }
    if (resizeFrame !== null) { root.cancelAnimationFrame(resizeFrame); resizeFrame = null; }
    if (map) { map.remove(); map = null; }
  }

  function render(host, locations, reports = [], onTilesUnavailable, onPickup) {
    dispose();
    if (!host || !host.isConnected || !root || !root.L) {
      throw new Error("Harita bileşeni yüklenemedi.");
    }
    const L = root.L;
    const currentMap = map = L.map(host, {scrollWheelZoom:false});
    const tiles = L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution:"&copy; OpenStreetMap contributors",
      minZoom:3, maxZoom:18, noWrap:true
    });
    if (onTilesUnavailable) {
      let loaded = false;
      const fallback = () => queueMicrotask(() => {
        if (!loaded && map === currentMap) onTilesUnavailable();
      });
      const timeout = setTimeout(fallback, 8000);
      currentMap.once("unload", () => {
        clearTimeout(timeout);
        tiles.off("load", fallback);
      });
      tiles.once("tileload", () => { loaded = true; clearTimeout(timeout); });
      tiles.on("load", fallback);
    }
    tiles.addTo(map);
    const layer = L.layerGroup().addTo(map);
    let items, lastGroups = "";
    function setItems(points, pins) {
      const records = [...publicLocations(points).map(item => ({...item, kind:"pickup"})),
        ...publicReportPins(pins).map(pin => ({...pin, kind:pin.reportType}))];
      const seen = new Set();
      items = records.filter(item => {
        if (!item.id) return true;
        const key = item.kind + ":" + item.id;
        if (seen.has(key)) return false;
        seen.add(key);
        return true;
      });
    }
    function redraw() {
      if (map !== currentMap) return;
      const groups = groupMarkers(items, item => currentMap.project([item.latitude, item.longitude]));
      const maxWidth = Math.max(100, Math.min(280, host.clientWidth - 72));
      const maxHeight = Math.max(120, Math.min(280, host.clientHeight - 110));
      const signature = JSON.stringify([maxWidth, maxHeight, groups.map(group => group.map(item => items.indexOf(item)))]);
      if (signature === lastGroups) return;
      lastGroups = signature;
      const active = document.activeElement;
      const restoreFocus = host.contains(active) && !!active.closest(".cj-marker-icon, .leaflet-popup");
      layer.clearLayers();
      const popupOptions = {
        maxWidth, maxHeight,
        autoPanPaddingTopLeft: [12, 42],
        autoPanPaddingBottomRight: [12, 12]
      };
      for (const group of groups) {
        const anchor = group[0];
        const kinds = [...new Set(group.map(item => item.kind))];
        const counts = kinds.map(kind => typeLabels[kind] + " " + group.filter(item => item.kind === kind).length);
        const markerButton = namedElement("button",
          group.length > 1 ? String(group.length) : typeSymbols[anchor.kind]);
        markerButton.type = "button";
        markerButton.className = "cj-marker-button";
        markerButton.dataset.kind = kinds.length === 1 ? kinds[0] : "mixed";
        markerButton.setAttribute("aria-label", group.length > 1
          ? group.length + " konum kaydı. " + counts.join(", ")
          : typeLabels[anchor.kind] + ": " + (anchor.name || anchor.title));
        const marker = L.marker([anchor.latitude, anchor.longitude], {keyboard:false,
          icon:L.divIcon({html:markerButton, className:"cj-marker-icon", iconSize:[44,44]})})
          .bindPopup(() => makePopup(group, onPickup), popupOptions);
        markerButton.setAttribute("aria-expanded", "false");
        marker.once("popupopen", event => {
          const popup = event.popup.getElement();
          popup.tabIndex = -1;
          popup.setAttribute("role", "region");
          popup.setAttribute("aria-label", markerButton.getAttribute("aria-label"));
          popup.addEventListener("keydown", key => {
            if (key.key !== "Escape") return;
            key.stopPropagation();
            marker.closePopup();
            markerButton.focus({preventScroll:true});
          });
        });
        marker.on("popupopen", event => {
          markerButton.setAttribute("aria-expanded", "true");
          if (document.activeElement === markerButton) event.popup.getElement().focus({preventScroll:true});
        });
        marker.on("popupclose", () => markerButton.setAttribute("aria-expanded", "false"));
        marker.addTo(layer);
      }
      if (restoreFocus) host.querySelector(".cj-marker-button")?.focus({preventScroll:true});
    }
    setItems(locations, reports);
    const bounds = items.map(item => [item.latitude, item.longitude]);
    if (bounds.length) map.fitBounds(bounds, {padding:[35,35],maxZoom:16});
    else map.setView(CAMPUS_CENTER, 15);
    currentMap.on("zoomend resize", redraw);
    currentMap.once("unload", () => currentMap.off("zoomend resize", redraw));
    redraw();
    synchronizeSize(host, map);
    return {
      update(points, pins) {
        if (map !== currentMap) return;
        setItems(points, pins);
        lastGroups = "";
        redraw();
      },
      focus(point) {
        if (map !== currentMap || !validCoordinate(point?.latitude, point?.longitude)) return;
        currentMap.setView([point.latitude, point.longitude], 16, {animate:false});
      }
    };
  }

  function pick(host, onChoose, initial = null) {
    dispose();
    if (!host || !host.isConnected || !root || !root.L || typeof onChoose !== "function") {
      throw new Error("Konum seçici başlatılamadı.");
    }
    const L = root.L;
    map = L.map(host, {scrollWheelZoom:false});
    L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution:"&copy; OpenStreetMap contributors", minZoom:3, maxZoom:18, noWrap:true
    }).addTo(map);
    const start = initial && validCoordinate(initial.latitude, initial.longitude)
      ? [initial.latitude, initial.longitude] : [38.0287, 32.5093];
    map.setView(start, 16);
    let marker = null, sharedArea = null;
    // The exact click is only a transient visual marker, never returned or persisted.
    // The 80 m radius covers the maximum displacement from three-decimal rounding.
    function showSharedArea(point) {
      if (sharedArea) sharedArea.setLatLng(point);
      else sharedArea = L.circle(point, {radius:80, color:"#39775e", fillColor:"#539e7c",
        fillOpacity:0.14, weight:2, dashArray:"5 5", interactive:false}).addTo(map);
    }
    if (initial && validCoordinate(initial.latitude, initial.longitude)) {
      const saved = normalizeSelection(initial.latitude, initial.longitude);
      showSharedArea([saved.latitude, saved.longitude]);
    }
    map.on("click", event => {
      const selection = normalizeSelection(event.latlng.lat, event.latlng.lng);
      showSharedArea([selection.latitude, selection.longitude]);
      const point = [event.latlng.lat, event.latlng.lng];
      if (marker) marker.setLatLng(point);
      else marker = L.circleMarker(point, {radius:8, color:"#324f83",fillColor:"#5395dc",
        fillOpacity:0.9, interactive:false}).addTo(map);
      if (typeof marker.bringToFront === "function") marker.bringToFront();
      onChoose(selection);
    });
    synchronizeSize(host, map);
  }

  return Object.freeze({publicLocations, publicReportPins, normalizeSelection, filterPoints, groupMarkers, render, pick, dispose});
});
