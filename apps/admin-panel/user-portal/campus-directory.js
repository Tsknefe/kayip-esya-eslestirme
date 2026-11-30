"use strict";
(function (root) {
  // Name sources and coordinate provenance are documented in
  // docs/report-map-coordinates-34-7-3.md. Null means no verified building point.
  const places = [
    {
      name: "Selçuk Üniversitesi Alâeddin Keykubat Yerleşkesi",
      aliases: ["Alaeddin Keykubat Yerleşkesi", "Alaaddin Keykubat Yerleşkesi",
        "Alaeddin Keykubad Yerleşkesi", "Alaeddin Keykubat Kampüsü",
        "Alaaddin Keykubat Kampüsü", "Selçuk Üniversitesi Alaaddin Keykubat Kampüsü",
        "Selçuk Üniversitesi Alaeddin Keykubat Kampüsü", "Selçuk Üniversitesi Alaaddin Keykubat Yerleşkesi",
        "Selçuk Üniversitesi Alâeddin Keykubad Yerleşkesi"],
      historical: [],
      point: {latitude:38.024, longitude:32.505},
      note: "Yaklaşık yerleşke merkezi. Bina veya giriş konumu değildir."
    },
    {
      name: "Selçuk Üniversitesi Teknoloji Fakültesi",
      aliases: ["Teknoloji Fakültesi", "Selçuk Teknoloji Fakültesi"],
      historical: ["Teknik Eğitim Fakültesi", "Selçuk Üniversitesi Teknik Eğitim Fakültesi"],
      point: null,
      note: "Üniversite adresi yerleşkeyi doğruluyor. Fakülte binasının koordinatı doğrulanmadı."
    },
    {
      name: "Selçuk Üniversitesi Prof. Dr. Erol Güngör Kütüphanesi",
      aliases: ["Prof. Dr. Erol Güngör Kütüphanesi", "Erol Güngör Kütüphanesi",
        "Selçuk Üniversitesi Merkez Kütüphanesi"],
      historical: [],
      point: null,
      note: "Kütüphane adı doğrulandı. Bina koordinatı için manuel kontrol gerekiyor."
    }
  ];

  const normalize = value => String(value ?? "").trim().toLocaleLowerCase("tr")
    .replaceAll("ı", "i").normalize("NFD").replace(/\p{M}/gu, "")
    .replace(/[^a-z0-9]+/g, " ").trim();

  // Match whole aliases. Substring matches could substitute a different
  // faculty, university or campus from the user's report.
  function find(value) {
    const query = normalize(value);
    for (const place of places) {
      const historical = place.historical.some(alias => normalize(alias) === query);
      if (historical || [place.name, ...place.aliases].some(alias => normalize(alias) === query))
        return {name:place.name, point:place.point ? {...place.point} : null, note:place.note, historical};
    }
    return null;
  }

  const api = Object.freeze({find, names:places.map(place => place.name)});
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCampusDirectory = api;
})(typeof window !== "undefined" ? window : null);
