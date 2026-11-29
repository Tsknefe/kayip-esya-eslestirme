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

  // Show only the signed-in user's own report when describing a claim.
  // Claim IDs are for API routing and are never a substitute for an item title.
  // Do not retrieve or infer the other party's hidden report information.
  function claimContext(claim, isReceived, ownReports) {
    const reportId = isReceived ? claim?.foundReportId : claim?.lostReportId;
    const reports = Array.isArray(ownReports) ? ownReports : [];
    const own = reports.find(report => report && report.id === reportId);
    const title = typeof own?.title === "string" ? own.title.trim() : "";
    const category = typeof own?.category === "string" ? own.category.trim() : "";
    const location = typeof own?.locationText === "string" ? own.locationText.trim() : "";
    return {
      title: title || (isReceived ? "Bulduğum eşyaya başvuru" : "Kayıp eşyam için başvuru"),
      relationship: isReceived ?
        "Bulduğun eşya için gelen başvuru" : "Kayıp eşyan için gönderdiğin başvuru",
      meta: [category, location].filter(Boolean).join(" · "),
      hasOwnReport: Boolean(own)
    };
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

  // Reuse nodes and their state. Moving/inserting only where needed keeps
  // the interaction state of unchanged rows, including open native details.
  function reconcile(parent, rows, update) {
    const existing = new Map([...parent.children].map(el => [el.dataset.syncId, el]));
    let cursor = parent.firstElementChild;
    for (const row of rows) {
      const previous = existing.get(row.id);
      const current = update(row, previous);
      current.dataset.syncId = row.id;
      if (previous && previous !== current) {
        previous.replaceWith(current);
        if (cursor === previous) cursor = current;
      }
      if (current !== cursor) parent.insertBefore(current, cursor);
      cursor = current.nextElementSibling;
      existing.delete(row.id);
    }
    for (const element of existing.values()) element.remove();
  }

  function messageSnapshot(messages) {
    const byId = new Map();
    for (const item of messages) {
      const previous = byId.get(item.id);
      if (!previous || (item.revision ?? 0) >= (previous.revision ?? 0))
        byId.set(item.id, item);
    }
    return chronological([...byId.values()], item => item.createdAtUtc);
  }

  const api = {chronological, claimHistory, reconcile, messageSnapshot, claimContext, createWriteGate};
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCampusTrust = api;
})(typeof window === "undefined" ? null : window);
