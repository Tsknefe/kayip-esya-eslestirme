"use strict";
(function(root){
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  function metadata(m) {
    const result = {};
    if (Number.isInteger(m.revision) && m.revision >= 0 && m.revision <= 2147483647) result.revision = m.revision;
    for (const key of ["editedAtUtc", "deletedAtUtc"]) {
      if (m[key] === null || typeof m[key] === "string") result[key] = m[key];
    }
    return result;
  }
  function deleted(m) { return m.deletedAtUtc != null; }
  function canMutate(m, own, open) {
    return own === true && open === true && GUID.test(String(m.id || "")) &&
      Number.isInteger(m.revision) && m.revision >= 0 && m.revision < 2147483647 &&
      m.deletedAtUtc === null;
  }
  function validText(body) {
    return typeof body === "string" && body === body.trim() && body.length >= 2 && body.length <= 500 && !/[\u0000-\u001F\u007F-\u009F]/.test(body);
  }
  function mutationRequest(base,m,body,claim,remove) {
    const path = base.replace(/\/$/, "") + "/" + encodeURIComponent(m.id);
    return remove ? [path+"?revision="+m.revision,{method:"DELETE"}] :
      [path,{method:"PATCH",body:{body,revision:m.revision,...(claim ? {privacyReviewed:true} : {})}}];
  }
  function decorate(bubble, m, {own, open, base, claim, request, alive, acquire, release,
    onUpdated, onUnavailable}) {
    if (deleted(m)) return;
    const doc = bubble.ownerDocument;
    const make = (tag, text, cls) => {
      const element = doc.createElement(tag);
      if (text != null) element.textContent = text;
      if (cls) element.className = cls;
      return element;
    };
    if (m.editedAtUtc) bubble.append(make("span", "Düzenlendi", "message-edited-label"));
    if (!canMutate(m, own, open)) return;
    const actions = make("div", null, "message-mutation-actions");
    const edit = make("button", "Düzenle", "btn"), remove = make("button", "Sil", "btn danger");
    edit.type = remove.type = "button";
    const feedback = make("p", null, "message-mutation-feedback");
    feedback.setAttribute("role", "status");
    actions.append(edit, remove);
    bubble.append(actions, feedback);
    let editor, latest = m, expected = m, conflict = false, busy = false, unavailable = false;

    function updateControls() {
      edit.disabled = remove.disabled = busy || unavailable || conflict;
      if (!editor) return;
      const {field, check, save, back, review, serverText, adopt} = editor;
      field.disabled = busy;
      if (check) check.disabled = busy;
      back.disabled = busy;
      save.disabled = busy || unavailable || conflict;
      const newer = latest.revision > expected.revision;
      review.hidden = !conflict || !newer;
      if (!review.hidden) {
        const text = "Sunucudaki metin (sürüm " + latest.revision + "): " + latest.body;
        if (serverText.textContent !== text) serverText.textContent = text;
      }
      adopt.disabled = busy || unavailable || !conflict || !newer;
    }

    function observe(next, writable) {
      if (!editor || !canMutate(next, own, writable)) return false;
      if (next.revision > latest.revision) {
        latest = next;
        conflict = true;
        feedback.textContent = "Mesaj değişti. Taslağın korundu. Kaydetmeden önce son sürümü incele.";
      }
      updateControls();
      return true;
    }

    function cancel() {
      const mustRefresh = conflict || unavailable;
      editor.form.remove();
      editor = null;
      if (latest.revision !== m.revision) onUpdated(latest, false);
      else {
        actions.hidden = false;
        updateControls();
        if (!edit.disabled) edit.focus();
        if (mustRefresh) bubble.focus();
      }
    }

    async function submit(body, del) {
      if (!alive() || !bubble.isConnected || busy || unavailable || conflict || !acquire()) return;
      const submitted = expected;
      busy = true;
      feedback.textContent = del ? "Mesaj siliniyor…" : "Mesaj kaydediliyor…";
      updateControls();
      try {
        const [path, options] = mutationRequest(base, submitted, body, claim, del);
        const updated = await request(path, options);
        if (!alive() || !bubble.isConnected) return;
        if (!updated || updated.id !== submitted.id || updated.revision !== submitted.revision + 1 ||
            (del && (!deleted(updated) || updated.body !== "")) ||
            (!del && (deleted(updated) || updated.body !== body))) {
          throw new Error("İşlem sonucu doğrulanamadı. Mesajları yenileyin.");
        }
        onUpdated(updated);
      } catch (err) {
        if (!alive() || !bubble.isConnected || err.name === "AbortError") return;
        if (err.status === 409) {
          conflict = true;
          feedback.textContent = "Mesaj veya görüşme değişti. Son sürüm alınıyor; taslak otomatik gönderilmez.";
        } else if (err.status === 403 || err.status === 404) {
          unavailable = true;
          feedback.textContent = "Bu mesaja artık erişilemiyor. Görüşme izni kontrol ediliyor.";
          onUnavailable?.();
        } else feedback.textContent = err.message || "İşlem tamamlanamadı.";
      } finally {
        busy = false;
        updateControls();
        release();
      }
    }

    edit.addEventListener("click", () => {
      if (editor || edit.disabled || !alive()) return;
      feedback.textContent = "";
      const form = make("form", null, "message-mutation-form");
      const label = make("label", "Mesajı düzenle (2–500 karakter)");
      const field = make("textarea");
      field.rows = 3;
      field.maxLength = 500;
      field.required = true;
      field.value = expected.body;
      label.append(field);
      form.append(label);
      let check;
      if (claim) {
        const privacy = make("label", null, "message-mutation-privacy");
        check = make("input");
        check.type = "checkbox";
        check.required = true;
        privacy.append(check, make("span", "Mesajı kontrol ettim; kişisel iletişim, kimlik, adres veya ödeme bilgisi paylaşmıyorum."));
        form.append(privacy);
      }
      const review = make("div", null, "message-mutation-review");
      const serverText = make("p");
      const adopt = make("button", "Son sürümü gördüm, taslağımla devam et", "btn");
      adopt.type = "button";
      adopt.addEventListener("click", () => {
        if (!alive() || adopt.disabled || !adopt.isConnected) return;
        expected = latest;
        conflict = false;
        feedback.textContent = "Taslağın hazır. Göndermek için Kaydet'i seç.";
        field.focus({preventScroll:true});
        updateControls();
      });
      review.append(serverText, adopt);
      const save = make("button", "Kaydet", "btn primary"), back = make("button", "Vazgeç", "btn");
      save.type = "submit";
      back.type = "button";
      back.addEventListener("click", () => { if (editor?.form === form && form.isConnected) cancel(); });
      form.append(review, save, back);
      form.addEventListener("submit", event => {
        event.preventDefault();
        if (save.disabled || !form.isConnected || editor?.form !== form) return;
        const body = field.value.trim();
        if (!validText(body) || (claim && !check.checked)) {
          feedback.textContent = "Geçerli bir mesaj ve gerekli gizlilik teyidi girin.";
          return;
        }
        void submit(body, false);
      });
      editor = {form, field, check, save, back, review, serverText, adopt};
      actions.hidden = true;
      bubble.insertBefore(form, feedback);
      updateControls();
      field.focus();
    });
    remove.addEventListener("click", () => {
      if (alive() && !editor && !remove.disabled && root.confirm("Bu mesaj her iki taraf için silinecek. Bu işlem geri alınamaz. Silinsin mi?"))
        void submit(null, true);
    });
    return {observe, get blocked() { return conflict || unavailable; }};
  }
  const api=Object.freeze({metadata,deleted,canMutate,validText,mutationRequest,decorate});
  if(typeof module!=="undefined" && module.exports) module.exports=api;
  if(root) root.KayipMessageMutation=api;
})(typeof window!=="undefined"?window:null);
