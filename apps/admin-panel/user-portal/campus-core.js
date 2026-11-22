"use strict";
((root) => {
  function partitionReports(reports) {
    return [
      {type:"Lost", title:"Kayıp ilanları", items:reports.filter(item => item.reportType === "Lost")},
      {type:"Found", title:"Bulunan ilanları", items:reports.filter(item => item.reportType === "Found")}
    ];
  }

  function overview(reports, sent, received, unread) {
    const activity = [
      ...reports.filter(report => !report.isHidden).map(report =>
        ({label:report.title, date:report.createdAt, page:"mine"})),
      ...sent.map(claim => ({label:"Sahiplik talebi gönderdin", date:claim.createdAtUtc, page:"claims"})),
      ...received.map(claim => ({label:"Sahiplik talebi aldın", date:claim.createdAtUtc, page:"claims"}))
    ].filter(item => item.date && Number.isFinite(Date.parse(item.date)))
      .sort((left, right) => Date.parse(right.date) - Date.parse(left.date))
      .slice(0, 4);
    return {
      active:reports.filter(report => report.status === "Active").length,
      sent:sent.length,
      received:received.length,
      unread:Number.isInteger(unread) && unread >= 0 ? unread : null,
      activity
    };
  }

  function firstInvalidStep(steps, valid) {
    return steps.findIndex(step => [...step.elements].some(field => !valid(field)));
  }

  const api = {partitionReports, overview, firstInvalidStep};
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipCampusCore = api;
})(typeof window === "undefined" ? null : window);
