"use strict";
((root) => {
  function chronological(items, dateOf) {
    const timestamp = item => Date.parse(dateOf(item)) || 0;
    return [...items].sort((a, b) => timestamp(a) - timestamp(b));
  }

  function claimHistory(claim) {
    const events = [
      {title:"Talep oluşturuldu", date:claim.createdAtUtc},
      {title:"Talep incelendi", date:claim.reviewedAtUtc},
      {title:"Teslim doğrulandı", date:claim.deliveredAtUtc}
    ];
    return chronological(events.filter(event => event.date && Number.isFinite(Date.parse(event.date))), event => event.date);
  }

  function createWriteGate() {
    const pending = new Set();
    return async (key, action) => {
      if (pending.has(key)) throw new Error("Bu işlem zaten devam ediyor.");
      pending.add(key);
      try { return await action(); }
      finally { pending.delete(key); }
    };
  }

  const api = {chronological, claimHistory, createWriteGate};
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCampusTrust = api;
})(typeof window === "undefined" ? null : window);
