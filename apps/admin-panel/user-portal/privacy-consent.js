"use strict";
(function(root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.KayipPrivacyConsent = api;
})(typeof globalThis !== "undefined" ? globalThis : this, function() {
  const route = "/api/v1/privacy/consents";
  const purposes = Object.freeze([
    Object.freeze({id:1, key:"LocalPhotoAnalysis", label:"Yapay zekâ ile fotoğraf analizi"}),
    Object.freeze({id:2, key:"MaskedPhotoPublication", label:"Maskelenmiş fotoğraf paylaşımı"}),
    Object.freeze({id:3, key:"ApproximateLocationPublication", label:"Yaklaşık konum paylaşımı"})
  ]);
  const validEvidence = x => typeof x?.version === "string" && /^[A-Za-z0-9._-]{1,64}$/.test(x.version)
    && typeof x.sha256 === "string" && /^[a-f0-9]{64}$/.test(x.sha256);
  const validRevision = x => Number.isSafeInteger(x) && x >= 0 && x <= 2147483647;
  const validAction = x => x === "Grant" || x === "Withdraw";
  function parse(documents, states) {
    if (documents?.isDraft !== true || states?.isDraft !== true ||
        typeof documents.canRecord !== "boolean" || documents.canRecord !== states.canRecord ||
        !Array.isArray(documents.documents) || documents.documents.length !== 3 ||
        !Array.isArray(states.states) || states.states.length !== 3)
      throw new Error("Taslak izin bilgileri doğrulanamadı.");
    const rows = purposes.map(p => {
      const docs = documents.documents.filter(d => d?.purpose === p.key);
      const current = states.states.filter(s => s?.purpose === p.key);
      const d = docs[0], s = current[0];
      if (docs.length !== 1 || current.length !== 1 || d.isDraft !== true ||
          !validEvidence(d) || typeof d.text !== "string" || !d.text.trim() ||
          !validRevision(s.revision) ||
          (s.revision === 0 ? s.lastAction !== null || s.documentVersion !== null ||
             s.documentSha256 !== null || s.recordedAtUtc !== null :
             !validAction(s.lastAction) || !validEvidence({version:s.documentVersion,sha256:s.documentSha256}) ||
             !validTime(s.recordedAtUtc)))
        throw new Error("Taslak izin kaydı doğrulanamadı.");
      return Object.freeze({...p, document:Object.freeze({...d}), state:Object.freeze({...s})});
    });
    return Object.freeze({canRecord:documents.canRecord, rows:Object.freeze(rows)});
  }
  function validTime(value) {
    return typeof value === "string" && /(?:Z|\+00:00)$/.test(value) && Number.isFinite(Date.parse(value));
  }
  function grantBody(row, confirmed) {
    if (confirmed !== true || !validEvidence(row?.document) || !validRevision(row?.state?.revision))
      throw new Error("Önce ilgili belgeyi inceleyip tercihini açıkça doğrula.");
    return {expectedRevision:row.state.revision,documentVersion:row.document.version,
      documentSha256:row.document.sha256,confirmed:true};
  }
  function statusOf(row) {
    const s = row.state;
    if (s.revision === 0) return "Henüz tercih kaydı yok";
    if (s.lastAction === "Withdraw") return "Geri çekildi (test kaydı)";
    if (s.documentVersion !== row.document.version || s.documentSha256 !== row.document.sha256)
      return "Eski belgeye ait test kaydı";
    return "Verildi (test kaydı)";
  }
  function historyOf(data, before = null) {
    if (data?.isDraft !== true || !Array.isArray(data.items) || data.items.length > 50)
      throw new Error("Tercih geçmişi doğrulanamadı.");
    let previous = before ?? 2147483648;
    for (const item of data.items) {
      if (!validRevision(item?.revision) || item.revision < 1 || item.revision >= previous ||
          !validAction(item.action) || !validTime(item.recordedAtUtc) ||
          !validEvidence({version:item.documentVersion,sha256:item.documentSha256}))
        throw new Error("Tercih geçmişi doğrulanamadı.");
      previous = item.revision;
    }
    if (data.nextBeforeRevision !== null &&
        (data.items.length !== 50 || data.nextBeforeRevision !== previous))
      throw new Error("Geçmiş sayfası doğrulanamadı.");
    return data;
  }
  async function mount(parent, request, signal) {
    const make = (tag, text, cls) => {
      const el = document.createElement(tag);
      if (text !== undefined) el.textContent = text;
      if (cls) el.className = cls;
      return el;
    };
    const button = (label, action) => {
      const b = make("button",label,"btn secondary");
      b.type = "button";
      b.addEventListener("click",action);
      return b;
    };
    const panel = make("section",undefined,"cj-privacy-document");
    panel.setAttribute("aria-label","Taslak açık rıza tercihleri");
    const status = make("p","","hint");
    status.setAttribute("role","status");
    status.tabIndex = -1;
    const body = make("div");
    const refresh = button("Tercihleri yenile",()=>load(true));
    panel.append(make("h3","Açık rıza tercihleri (sentetik test)"),
      make("p","Yalnızca sentetik hesaplarla deneyin. Bu kayıtlar gerçek açık rıza veya özellik kullanım yetkisi sağlamaz. Geri çekme henüz ilgili veri işleme işlemlerini durdurmaz. Temel hizmetler bu tercihlere bağlı değildir.","warning"),
      status,refresh,body);
    parent.append(panel);
    const live = () => !signal.aborted && panel.isConnected;
    let busy = false;
    function lock(value) {
      busy = value;
      refresh.disabled = value;
      body.querySelectorAll("button,input").forEach(el=>el.disabled=value || el.dataset.locked==="true");
    }
    const formatTime = value => new Date(value).toLocaleString("tr-TR",{dateStyle:"medium",timeStyle:"short"});
    async function load(focus=false, after="") {
      if (!live() || busy) return;
      body.replaceChildren();
      lock(true);
      status.textContent = "Tercihler yükleniyor...";
      try {
        const docs = await request(route+"/documents");
        const states = await request(route+"/");
        const model = parse(docs,states);
        if (!live()) return;
        for (const row of model.rows) renderRow(row,model.canRecord);
        status.textContent = after || (model.canRecord ? "Sentetik tercih kaydı etkin." : "Salt okunur test modu.");
      } catch (err) {
        if (!live() || err.name === "AbortError") return;
        body.replaceChildren();
        status.textContent = err.status===404 ? "Taslak tercih API'si bu ortamda kapalı." :
          "Tercihler doğrulanamadı. Yeniden yükleyin.";
      } finally {
        if (live()) {lock(false); if(focus) status.focus({preventScroll:true});}
      }
    }
    function renderRow(row, canRecord) {
      const card = make("section",undefined,"panel");
      const heading = make("h4",row.label);
      const evidence = make("details");
      evidence.append(make("summary","Amaç ve taslak belgeyi incele"),
        make("p","Belge sürümü: "+row.document.version),
        make("p",row.document.text,"registration-document-text"));
      card.append(heading,make("p",statusOf(row)),evidence);
      if (row.state.revision > 0)
        card.append(make("p","Son kayıt: "+formatTime(row.state.recordedAtUtc)+" · Revizyon "+row.state.revision,"hint"));
      if (canRecord) {
        const current = row.state.lastAction==="Grant" && row.state.documentVersion===row.document.version &&
          row.state.documentSha256===row.document.sha256;
        if (!current) {
          const label = make("label",undefined,"registration-check");
          const confirm = make("input");
          confirm.type = "checkbox";
          confirm.checked = false;
          const grant = button("Test rızası ver",()=> {
            if (!confirm.checked || busy) return;
            return mutate(row,"grant",grantBody(row,confirm.checked));
          });
          grant.disabled = true;
          grant.dataset.locked = "true";
          confirm.addEventListener("change",()=>{
            grant.dataset.locked=String(!confirm.checked);
            grant.disabled=busy || !confirm.checked;
          });
          label.append(confirm,make("span","Bu amaç için taslak belgeyi inceledim ve sentetik test tercihi vermek istiyorum."));
          card.append(label,grant);
        }
        if (row.state.lastAction==="Grant")
          card.append(button("Test rızasını geri çek",()=>mutate(row,"withdraw",{expectedRevision:row.state.revision})));
      }
      const history = make("div");
      const historyButton = button("İşlem geçmişini göster",()=>readHistory(row,history,historyButton,null));
      card.append(historyButton,history);
      body.append(card);
    }
    async function mutate(row, action, data) {
      if (!live() || busy) return;
      lock(true);
      status.textContent = "Test tercihi kaydediliyor...";
      let resultText;
      try {
        const result = await request(route+"/"+row.id+"/"+action,{method:"POST",body:data});
        if (!live()) return;
        if (result?.isDraft!==true || typeof result.changed!=="boolean" || !validRevision(result.revision))
          throw new Error("Belirsiz yanıt");
        resultText = result.changed ? "Test tercihi kaydedildi." : "Tercih zaten aynı durumda.";
      } catch(err) {
        if (!live() || err.name==="AbortError") return;
        resultText = err.status===409 ? "Kayıt veya belge değişti. Güncel bilgileri yeniden inceleyin." :
          "İşlem sonucu doğrulanamadı. Güncel kayıtları kontrol edin; otomatik tekrar yapılmadı.";
      } finally { if(live()) lock(false); }
      if(live()) await load(true,resultText);
    }
    async function readHistory(row, target, trigger, before) {
      if (!live() || busy) return;
      lock(true);
      try {
        const suffix = before===null?"":"?beforeRevision="+before;
        const page = historyOf(await request(route+"/"+row.id+"/history"+suffix),before);
        if (!live()) return;
        if(before===null) target.replaceChildren();
        const list = make("ul");
        for (const item of page.items) {
          const li = make("li",(item.action==="Grant"?"Verildi":"Geri çekildi")+" · "+formatTime(item.recordedAtUtc)+
            " · "+item.documentVersion+" · Revizyon "+item.revision);
          const digest = make("details");
          digest.append(make("summary","Belge SHA-256 özeti"),make("p",item.documentSha256,"hint"));
          li.append(digest); list.append(li);
        }
        target.append(page.items.length?list:make("p","Henüz işlem geçmişi yok.","hint"));
        trigger.dataset.locked="true";
        if (page.nextBeforeRevision!==null)
          target.append(button("Daha eski kayıtları göster",event=>readHistory(row,target,event.currentTarget,page.nextBeforeRevision)));
        status.textContent="İşlem geçmişi yüklendi.";
        status.focus({preventScroll:true});
      } catch(err) {
        if(live() && err.name!=="AbortError") status.textContent="İşlem geçmişi yüklenemedi; tekrar deneyin.";
      } finally {if(live()) lock(false);}
    }
    await load();
  }
  return Object.freeze({parse,grantBody,statusOf,historyOf,mount});
});
