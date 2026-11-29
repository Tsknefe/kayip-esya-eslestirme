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
  function decorate(bubble,m,{own,open,base,claim,request,alive,acquire,release,onUpdated}) {
    if (deleted(m)) return;
    const doc = bubble.ownerDocument;
    const make = (tag, text, cls) => { const el=doc.createElement(tag); if(text != null) el.textContent=text; if(cls) el.className=cls; return el; };
    if(m.editedAtUtc) bubble.append(make("span","Düzenlendi","message-edited-label"));
    if(!canMutate(m,own,open)) return;
    const actions=make("div",null,"message-mutation-actions");
    const edit=make("button","Düzenle","btn"), remove=make("button","Sil","btn danger");
    edit.type=remove.type="button";
    const feedback=make("p",null,"message-mutation-feedback"); feedback.setAttribute("role","status");
    actions.append(edit,remove); bubble.append(actions,feedback);
    let form=null;
    function cancel() { form?.remove(); form=null; actions.hidden=false; edit.focus(); }
    async function submit(body,del) {
      if(!alive() || !bubble.isConnected || !acquire()) return;
      const controls=[edit,remove,...(form ? form.querySelectorAll("button,input,textarea") : [])];
      controls.forEach(el=>el.disabled=true);
      feedback.textContent=del?"Mesaj siliniyor…":"Mesaj kaydediliyor…";
      try {
        const [path,options]=mutationRequest(base,m,body,claim,del);
        const updated=await request(path,options);
        if(!alive() || !bubble.isConnected) return;
        if(!updated || updated.id!==m.id || updated.revision!==m.revision+1 || (del && (!deleted(updated) || updated.body!=="")) || (!del && (deleted(updated) || updated.body!==body))) throw new Error("İşlem sonucu doğrulanamadı. Mesajları yenileyin.");
        onUpdated(updated);
      } catch(err) {
        if(alive() && bubble.isConnected && err.name!=="AbortError") feedback.textContent=err.status===409 ? "Mesaj veya görüşme değişti. Mesajları yenileyin; değişiklik otomatik tekrar gönderilmez." : err.status===404 || err.status===403 ? "Bu mesaja artık erişilemiyor. Görüşmeyi yenileyin." : (err.message || "İşlem tamamlanamadı.");
      } finally { release(); controls.forEach(el=>el.disabled=false); }
    }
    edit.addEventListener("click",()=>{
      if(form || !alive()) return;
      feedback.textContent="";
      form=make("form",null,"message-mutation-form");
      const label=make("label","Mesajı düzenle (2–500 karakter)");
      const field=make("textarea"); field.rows=3; field.maxLength=500; field.required=true; field.value=m.body; label.append(field); form.append(label);
      let check;
      if(claim){ const privacy=make("label",null,"message-mutation-privacy"); check=make("input"); check.type="checkbox";check.required=true;privacy.append(check,make("span","Mesajı kontrol ettim; kişisel iletişim, kimlik, adres veya ödeme bilgisi paylaşmıyorum."));form.append(privacy); }
      const save=make("button","Kaydet","btn primary"), back=make("button","Vazgeç","btn");save.type="submit";back.type="button";back.addEventListener("click",cancel);form.append(save,back);
      form.addEventListener("submit",e=>{e.preventDefault();const body=field.value.trim();if(!validText(body)|| (claim && !check.checked)){feedback.textContent="Geçerli bir mesaj ve gerekli gizlilik teyidi girin.";return;}void submit(body,false);});
      actions.hidden=true; bubble.insertBefore(form,feedback);field.focus();
    });
    remove.addEventListener("click",()=>{if(alive() && root.confirm("Bu mesaj her iki taraf için silinecek. Bu işlem geri alınamaz. Silinsin mi?")) void submit(null,true);});
  }
  const api=Object.freeze({metadata,deleted,canMutate,validText,mutationRequest,decorate});
  if(typeof module!=="undefined" && module.exports) module.exports=api;
  if(root) root.KayipMessageMutation=api;
})(typeof window!=="undefined"?window:null);
