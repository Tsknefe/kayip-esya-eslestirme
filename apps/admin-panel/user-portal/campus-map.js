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
      root.requestAnimationFrame(() => root.requestAnimationFrame(refresh));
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
        locationText: String(x.locationText || "").slice(0, 140),
        latitude: x.latitude, longitude: x.longitude
      }));
  }

  function normalizeSelection(lat, lng) {
    if (!validCoordinate(lat, lng)) throw new Error("Harita koordinatları geçersiz.");
    return {latitude: Number(lat.toFixed(3)), longitude: Number(lng.toFixed(3))};
  }

  function makePopup(titleText, descriptionText) {
    const popup = document.createElement("div");
    const title = document.createElement("strong");
    title.textContent = titleText;
    const description = document.createElement("p");
    description.textContent = descriptionText;
    popup.append(title, description);
    return popup;
  }

  function dispose() {
    if (resizeObserver) { resizeObserver.disconnect(); resizeObserver = null; }
    if (resizeTimer !== null) { clearTimeout(resizeTimer); resizeTimer = null; }
    if (map) { map.remove(); map = null; }
  }

  function render(host, locations, reports = [], onTilesUnavailable) {
    dispose();
    if (!host || !host.isConnected || !root || !root.L) {
      throw new Error("Harita bileşeni yüklenemedi.");
    }
    const items = publicLocations(locations);
    const pins = publicReportPins(reports);
    // Zero markers: display actual campus map without inventing any points.
    const L = root.L;
    map = L.map(host, {scrollWheelZoom:false});
    const tiles = L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
      attribution:"&copy; OpenStreetMap contributors",
      minZoom:3, maxZoom:18, noWrap:true
    });
    if (onTilesUnavailable) {
      const currentMap = map;
      let loaded = false;
      // Leaflet still uses the map while dispatching its tile events.
      const fallback = () => queueMicrotask(() => {
        if (!loaded && map === currentMap) onTilesUnavailable();
      });
      const timeout = setTimeout(fallback, 8000);
      currentMap.once("unload", () => clearTimeout(timeout));
      tiles.once("tileload", () => { loaded = true; clearTimeout(timeout); });
      tiles.on("load", fallback);
    }
    tiles.addTo(map);
    const bounds = [];
    for (const item of items) {
      const point = [item.latitude, item.longitude];
      bounds.push(point);
      L.circleMarker(point, {radius:9,color:"#174c87",fillColor:"#237ad0",fillOpacity:0.85})
        .bindPopup(makePopup(item.name,
          [item.buildingName, item.floorDescription, item.publicDirections,
           item.openingHours].filter(Boolean).join(" · "))).addTo(map);
    }
    for (const pin of pins) {
      const point = [pin.latitude, pin.longitude];
      bounds.push(point);
      const lost = pin.reportType === "Lost";
      L.circleMarker(point, {
        radius:8,color:lost?"#a32434":"#145f43",
        fillColor:lost?"#db4455":"#2bae79", fillOpacity:0.8
      }).bindPopup(makePopup(
        (lost?"Kayıp: ":"Bulunan: ")+pin.title,
        pin.locationText+" · Yaklaşık konum, sahiplik kanıtı değildir."
      )).addTo(map);
    }
    if (bounds.length) map.fitBounds(bounds, {padding:[35,35],maxZoom:16});
    else map.setView(CAMPUS_CENTER, 15);
    synchronizeSize(host, map);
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
    let marker = null;
    if (initial && validCoordinate(initial.latitude, initial.longitude)) {
      marker = L.circleMarker(start, {radius:10, color:"#324f83",fillColor:"#5395dc",fillOpacity:0.7}).addTo(map);
    }
    map.on("click", event => {
      const selection = normalizeSelection(event.latlng.lat, event.latlng.lng);
      const point = [selection.latitude, selection.longitude];
      if (marker) marker.setLatLng(point);
      else marker = L.circleMarker(point, {radius:10, color:"#324f83",fillColor:"#5395dc",fillOpacity:0.7}).addTo(map);
      onChoose(selection);
    });
    synchronizeSize(host, map);
  }

  return Object.freeze({publicLocations, publicReportPins, normalizeSelection, render, pick, dispose});
});
