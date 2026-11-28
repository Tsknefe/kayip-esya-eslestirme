"use strict";
// Native modal: browser-managed inert background and keyboard focus containment.
// Explicit decline is different from dismissing the optional AI question.
(function(root) {
  function createAsk(doc) {
    let active = false;
    return function ask({title, message, accept, decline, signal, eyebrow: sectionLabel = "FOTOĞRAF VE GİZLİLİK"} = {}) {
      if (active || signal?.aborted) return Promise.resolve(null);
      return new Promise(resolve => {
        const dialog = doc.createElement("dialog");
        if (typeof dialog.showModal !== "function") { resolve(null); return; }
        active = true;
        const previous = doc.activeElement;
        dialog.className = "cj-photo-confirm";
        dialog.setAttribute("aria-labelledby", "cj-photo-confirm-title");
        dialog.setAttribute("aria-describedby", "cj-photo-confirm-message");
        const node = (tag, cls, value) => {
          const el = doc.createElement(tag);
          el.className = cls;
          el.textContent = value;
          return el;
        };
        const eyebrow = node("p", "cj-photo-confirm-label", sectionLabel);
        const heading = node("h2", "", title);
        heading.id = "cj-photo-confirm-title";
        const body = node("p", "cj-photo-confirm-message", message);
        body.id = "cj-photo-confirm-message";
        const actions = node("div", "cj-photo-confirm-actions", "");
        const button = (label, cls, value) => {
          const b = node("button", cls, label);
          b.type = "button";
          b.addEventListener("click", () => finish(value));
          return b;
        };
        const cancel = button("Vazgeç", "cj-photo-confirm-secondary", null);
        cancel.autofocus = true;
        actions.append(cancel);
        if (decline) actions.append(button(decline, "cj-photo-confirm-secondary", false));
        actions.append(button(accept, "cj-photo-confirm-primary", true));
        dialog.append(eyebrow, heading, body, actions);
        let settled = false;
        const abort = () => finish(null);
        function finish(value) {
          if (settled) return;
          settled = true;
          signal?.removeEventListener("abort", abort);
          if (dialog.open) dialog.close();
          dialog.remove();
          active = false;
          if (!signal?.aborted && previous?.isConnected) previous.focus({preventScroll:true});
          resolve(value);
        }
        dialog.addEventListener("cancel", event => {
          event.preventDefault();
          finish(null);
        });
        dialog.addEventListener("close", () => finish(null));
        signal?.addEventListener("abort", abort, {once:true});
        try {
          doc.body.append(dialog);
          if (signal?.aborted) { finish(null); return; }
          dialog.showModal();
          cancel.focus();
        } catch { finish(null); }
      });
    };
  }
  if (typeof module !== "undefined" && module.exports) module.exports = {createAsk};
  if (root) root.KayipPhotoConfirm = {ask:createAsk(root.document)};
})(typeof window === "undefined" ? null : window);
