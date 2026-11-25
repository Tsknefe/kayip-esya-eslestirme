"use strict";
// Browser-only editor for server-side redaction. No credentials or images are persisted.
// All approved shared photos are separate from the owner's private originals.
(function (root) {
  const validate = (r) => r && [r.x,r.y,r.width,r.height].every(Number.isFinite) &&
    r.x >= 0 && r.y >= 0 && r.width > 0 && r.height > 0 &&
    r.x < 1 && r.y < 1 && r.x + r.width <= 1 && r.y + r.height <= 1;
  const percentRect = (x, y, width, height) => ({x:x/100,y:y/100,width:width/100,height:height/100});
  const safeRegions = (list) => Array.isArray(list) && list.length <= 24 && list.every(validate);
  function maskSummary(count, phase) {
    const prefix = count + " gizleme bölgesi seçildi.";
    if (phase === "ready") return prefix + " Güncel sunucu önizlemesi hazır; yayımlamak için incele ve onayla.";
    if (phase === "published") return prefix + " Maskeli kopya yayımlandı.";
    if (phase === "revoked") return prefix + " Paylaşım kapalı; yeniden paylaşmak için önizlemeyi hazırla.";
    return prefix + " Yeni önizleme hazırlanana kadar paylaşım yapılamaz.";
  }

  // Revocation remains available when idle: another tab may have published.
  function controlState({hasPhoto, busy, ready, reviewed, count}) {
    return {
      add: !hasPhoto || busy || count >= 24,
      clear: !hasPhoto || busy || count === 0,
      prepare: !hasPhoto || busy,
      review: !hasPhoto || busy || !ready,
      publish: !hasPhoto || busy || !ready || !reviewed,
      revoke: !!busy,
      fields: !hasPhoto || busy || count >= 24
    };
  }

  const create = (tag, cls, text) => {
    const el = document.createElement(tag);
    if (cls) el.className = cls;
    if (text !== undefined) el.textContent = String(text);
    return el;
  };
  const btn = (text, action, cls="secondary") => {
    const b=create("button", "btn "+cls,text);
    b.type="button";
    b.addEventListener("click", () => Promise.resolve(action()).catch(err => {
      const status=b.closest(".share-editor")?.querySelector(".share-status");
      if (status) status.textContent=err instanceof Error ? err.message : "İşlem tamamlanamadı.";
    }));
    return b;
  };
  async function bitmapFromBlob(blob) {
    if (!blob || blob.size < 10 || blob.size > 6*1024*1024 || blob.type !== "image/jpeg")
      throw new Error("Beklenmeyen fotoğraf yanıtı.");
    return createImageBitmap(blob);
  }
  async function open({report, host, request, loadPhoto, signal, onSuccess}) {
    if (!root || !host || !report || !request || !loadPhoto) throw new Error("Eksik oturum bilgisi.");
    document.getElementById("share-editor")?.remove();
    const panel=create("section","panel share-editor");
    panel.id="share-editor";
    const heading=create("div","section-heading");
    heading.append(create("h2","","Fotoğraf paylaşımı ve kalıcı maskeleme"));
    const dismiss=btn("Kapat",()=>panel.remove());
    heading.append(dismiss);
    panel.append(heading,
      create("p","warning","Orijinal fotoğraf yalnızca sana özeldir. Maske, sunucuda ayrı JPEG dosyasının piksellerine kalıcı uygulanır; önizleme paylaşıldığı anlamına gelmez."),
      create("p","muted","Fotoğraf üzerinde fareyle dikdörtgen çizerek veya aşağıdaki yüzde alanlarını doldurarak hassas bölgeleri kapatabilirsin. En fazla 24 maske kullanılabilir."));
    const status=create("p","share-status","Bu düzenleyicide henüz önizleme hazırlanmadı. Paylaşım durumunu değiştirmek için aşağıdaki araçları kullan.");
    status.setAttribute("role","status");status.setAttribute("aria-live","polite");
    const canvas=create("canvas","share-canvas");
    canvas.setAttribute("aria-label","Fotoğraf ve üzerine çizilecek gizleme bölgeleri. Klavyeyle erişim için yüzde alanlarını kullan.");
    const tools=create("div","share-tools");
    const fields=[];
    for (const [label,value] of [["X %",10],["Y %",10],["Genişlik %",40],["Yükseklik %",25]]) {
      const holder=create("label","",label);
      const input=create("input");input.type="number";input.min="0";input.max="100";input.step="1";input.value=String(value);
      holder.append(input);tools.append(holder);fields.push(input);
    }
    const maskList=create("p","muted","Henüz gizleme bölgesi seçilmedi.");
    const buttons=create("div","share-actions");
    let masks=[];let base;let staged=null;let ready=false;let drawing=null;let busy=false;
    const path=`/api/v1/reports/${encodeURIComponent(report.id)}/photo`;
    function display(image=base) {
      if (!panel.isConnected || !image) return;
      canvas.width=image.width;canvas.height=image.height;
      const ctx=canvas.getContext("2d",{alpha:false});
      ctx.drawImage(image,0,0);
      if (!ready) {
        ctx.fillStyle="#000";
        for (const r of masks) ctx.fillRect(r.x*canvas.width,r.y*canvas.height,r.width*canvas.width,r.height*canvas.height);
      }
    }
    function syncControls() {
      const state=controlState({hasPhoto:!!base,busy,ready,reviewed:review.checked,count:masks.length});
      for (const [control,disabled] of [[add,state.add],[clear,state.clear],[prepare,state.prepare],[review,state.review],[publish,state.publish],[revoke,state.revoke]]) {
        control.disabled=disabled;
      }
      for (const field of fields) field.disabled=state.fields;
    }
    function changed() {
      ready=false;
      staged?.close();staged=null;
      maskList.textContent=maskSummary(masks.length, "draft");
      if(base)display();
      review.checked=false;
      status.textContent="Seçimleri değiştirdin. Önizlemeyi yeniden hazırla. Daha önce yayımlanmış bir fotoğraf varsa, önizlemeyi hazırladığında paylaşımı kaldırılacak.";
      syncControls();
    }
    function addRect(r) {
      if (busy || !base) return;
      if(masks.length>=24 || !validate(r)) throw new Error("Maske konumu geçersiz veya sınır aşıldı.");
      if(r.width < .01 || r.height < .01) throw new Error("Maske genişlik ve yüksekliği en az %1 olmalı.");
      masks.push(r); changed();
    }
    const add=btn("Gizleme alanı ekle",()=>{
      const ns=fields.map(f=>Number(f.value));
      if(ns.some(n=>!Number.isFinite(n)))throw new Error("Yüzde alanlarını kontrol et.");
      addRect(percentRect(...ns));
    });
    const clear=btn("Seçimleri temizle",()=>{if (busy) return;masks=[];changed();});
    const prepare=btn("Maskeli önizlemeyi hazırla",async()=>{
      if(busy || !base) return;
      if(!safeRegions(masks))throw new Error("Maskeler geçersiz.");
      busy=true;prepare.disabled=true;
      ready=false;review.checked=false;
      staged?.close();staged=null;
      syncControls();
      maskList.textContent=maskSummary(masks.length, "draft");
      display();
      status.textContent="Sunucu maskeli önizlemeyi hazırlıyor.";
      try {
        await request(path+"/share/prepare",{method:"POST",body:{rectangles:masks}});
        staged=await bitmapFromBlob(await loadPhoto(path+"/share/preview"));
        ready=true;display(staged);
        maskList.textContent=maskSummary(masks.length, "ready");
        status.textContent="Özel maskeleme önizlemesi hazır. Taslak paylaşılmadı. Görseldeki tüm hassas alanları gözle kontrol et.";
        if (panel.isConnected && !signal?.aborted) onSuccess?.();
      } finally {busy=false;syncControls();}
    },"primary");
    const reviewRow=create("label","share-review");
    const review=create("input");review.type="checkbox";
    reviewRow.append(review, document.createTextNode("Sunucunun hazırladığı maskelenmiş önizlemeyi inceledim; paylaşılacak görüntüde hassas bilgi olmadığını ayrıca kontrol ettim."));
    review.addEventListener("change",()=>{
      if (busy || !ready) return;
      status.textContent=review.checked
        ? "İnceleme onayı alındı. Paylaşımı başlatmak için Onaylayarak paylaş düğmesini kullan."
        : "Özel maskeleme önizlemesi hazır. Paylaşmak için görseli incele ve onay kutusunu işaretle.";
      syncControls();
    });
    const publish=btn("Onaylayarak paylaş",async()=>{
      if(busy || !ready || !review.checked) throw new Error("Önce güncel önizlemeyi hazırla, incele ve onay kutusunu işaretle.");
      const approved = await root.KayipPhotoConfirm.ask({title:"Maskelenmiş fotoğrafı paylaş",message:"Bu işlem maskelenmiş kopyayı diğer giriş yapmış kullanıcılara açar. Fotoğrafı dikkatle inceledin mi?",accept:"Onaylayarak paylaş",signal});
      if (approved !== true || signal?.aborted || !panel.isConnected || busy || !ready || !review.checked) return;
      busy=true;publish.disabled=true;
      syncControls();
      status.textContent="Sunucu maskelenmiş kopyayı yeniden gizlilik analizinden geçiriyor. Risk tespit edilirse paylaşım engellenecek.";
      try {
        await request(path+"/share/publish",{method:"POST",body:{confirmManualReview:true}});
        maskList.textContent=maskSummary(masks.length, "published");
        ready=false;review.checked=false;
        status.textContent="Paylaşım açıldı. Yalnızca maskelenmiş kopya gösterilebilir; ham fotoğraf özel kalır. İstediğin zaman paylaşımı durdurabilirsin.";
        if (panel.isConnected && !signal?.aborted) onSuccess?.();
      } catch(e) {
        ready=false;review.checked=false;
        maskList.textContent=maskSummary(masks.length, "draft");
        status.textContent="Paylaşım doğrulanamadı. "+(e instanceof Error ? e.message+" " : "")+"Hassas alanları kontrol et ve yeni önizleme hazırla. Gerekirse paylaşımı durdur.";
      } finally {busy=false;syncControls();}
    },"primary");
    const revoke=btn("Paylaşımı durdur",async()=>{
      if (busy) return;
      busy=true;revoke.disabled=true;
      syncControls();
      try {
        await request(path+"/share/revoke",{method:"POST"});
        ready=false;review.checked=false;
        maskList.textContent=maskSummary(masks.length, "revoked");
        status.textContent="Paylaşım kaldırıldı. Ham fotoğraf ve özel önizleme yalnızca sana açık kalır.";
        if (panel.isConnected && !signal?.aborted) onSuccess?.();
      } finally {busy=false;syncControls();}
    },"danger");
    buttons.append(add,clear,prepare,publish,revoke);
    panel.append(canvas,tools,maskList,buttons,reviewRow,status,
      create("p","warning","Yapay zekânın risk bulmaması güvenlik garantisi değildir. Kimlik, öğrenci numarası, QR/barkod, adres ve yüz gibi bilgileri kapat. Onay verilmez veya model çalışmazsa paylaşım başlamaz."));
    syncControls();
    host.prepend(panel);panel.scrollIntoView({block:"nearest",behavior:window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth"});

    const loc=(evt)=>{const rect=canvas.getBoundingClientRect();return {x:Math.max(0,Math.min(1,(evt.clientX-rect.left)/rect.width)),y:Math.max(0,Math.min(1,(evt.clientY-rect.top)/rect.height))};};
    canvas.addEventListener("pointerdown",evt=>{if(!base||busy)return;drawing=loc(evt);canvas.setPointerCapture(evt.pointerId);});
    canvas.addEventListener("pointerup",evt=>{
      if(!drawing || !base || busy) {drawing=null;return;}
      const end=loc(evt), start=drawing;drawing=null;
      const rect={x:Math.min(start.x,end.x),y:Math.min(start.y,end.y),width:Math.abs(end.x-start.x),height:Math.abs(end.y-start.y)};
      try{addRect(rect);}catch(e){status.textContent=e.message;}
    });
    canvas.addEventListener("pointercancel",()=>{drawing=null;});
    try {
      base=await bitmapFromBlob(await loadPhoto(path+"/"));
      if(panel.isConnected)display();else base.close();
    }catch(e){status.textContent="Özel fotoğraf yüklenemedi: "+e.message;}
    finally {syncControls();}
  }

  async function viewShared({report,host,loadPhoto,trigger}) {
    document.getElementById("share-viewer")?.remove();
    const panel=create("section","panel share-editor");panel.id="share-viewer";
    const head=create("div","section-heading");
    const heading = create("h3", "", `Paylaşılan fotoğraf • ${report.title}`);
    heading.tabIndex = -1;
    function close() {
      panel.remove();
      if (trigger?.isConnected) trigger.focus();
    }
    head.append(heading, btn("Kapat", close));
    panel.addEventListener("keydown", event => {
      if (event.key !== "Escape") return;
      event.stopPropagation();
      close();
    });
    const note=create("p","muted","Yalnızca ilan sahibinin yayımlamayı onayladığı maskelenmiş kopya gösterilir.");
    note.setAttribute("role", "status");
    const canvas=create("canvas","share-canvas");
    canvas.hidden = true;
    canvas.setAttribute("role", "img");
    canvas.setAttribute("aria-label", "Paylaşılmış maskeli ilan fotoğrafı");
    panel.append(head,note,canvas);host.prepend(panel);
    heading.focus({preventScroll:true});
    try {
      const image=await bitmapFromBlob(await loadPhoto(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/shared`));
      if(panel.isConnected){canvas.width=image.width;canvas.height=image.height;canvas.getContext("2d").drawImage(image,0,0);canvas.hidden=false;}
      image.close();
    }catch(err){note.textContent="Paylaşılmış fotoğraf yok veya görüntüye erişilemiyor.";}
    if (panel.isConnected) panel.scrollIntoView({block:"nearest",behavior:window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth"});
  }

  const exposed={validate,safeRegions,percentRect,maskSummary,controlState,open,viewShared};
  if(typeof module !== "undefined" && module.exports)module.exports=exposed;
  if(root)root.KayipPhotoShare=exposed;
})(typeof window === "undefined" ? null : window);
