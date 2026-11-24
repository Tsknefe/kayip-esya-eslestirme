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

  const api = {chronological, claimHistory, claimContext, createWriteGate};
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCampusTrust = api;
})(typeof window === "undefined" ? null : window);
