"use strict";
/* Optional close-up brand inspection. Images stay in memory and are sent only
 * to the authenticated localhost API. Never changes the saved report. */
(function (root, factory) {
  const api = factory();
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  if (root) root.KayipBrandFocus = api;
})(typeof window !== "undefined" ? window : null, function () {
  const known = new Set(["Apple","Samsung","Sony","JBL","Xiaomi","Logitech",
    "Huawei","Lenovo","HP","Dell","Asus","Nike","Adidas","Bose","Beats","Anker"]);
  function validRegion(r) {return !!r && [r.x,r.y,r.width,r.height].every(Number.isFinite) &&
    r.x>=0 && r.y>=0 && r.width>=.015 && r.height>=.015 &&
    r.x<1 && r.y<1 && r.x+r.width<=1 && r.y+r.height<=1;}
  const regionFromPercent=(x,y,width,height)=>({x:x/100,y:y/100,width:width/100,height:height/100});
  function parseSuggestion(raw) {
    if (!raw || raw.requiresReview!==true || raw.method!=="ollama_brand_focus_v1" ||
        typeof raw.evidence!=="string" || !["visible_logo","readable_brand_text","unverified"].includes(raw.evidence))
      throw new Error("Marka incelemesinin güvenilir yanıtı alınamadı.");
    const brand=typeof raw.brand==="string" && known.has(raw.brand) ? raw.brand : null;
    if (raw.evidence==="unverified" && raw.brand) throw new Error("Modelin marka sonucu tutarsız.");
    if (raw.evidence!=="unverified" && !brand) throw new Error("Marka kanıtı belirsiz.");
    return {brand,evidence:raw.evidence,headline:brand ?
      `Model seçilen bölgede ${brand} markasına ait okunabilir bir işaret gördüğünü önerdi. Bu kesin doğrulama değildir; fotoğrafı fiziksel olarak kontrol etmeden ilana uygulama.` :
      "Seçilen bölgede güvenilir marka okunamadı. Logo daha net görünmüyorsa markayı elle kontrol et."};
  }
  const el=(tag,cl,text)=>{const e=document.createElement(tag);if(cl)e.className=cl;if(text!==undefined)e.textContent=String(text);return e;};
  function open({report,host,request,loadPhoto,onEdit}) {
    if (!report?.id || !host || !request || !loadPhoto) throw new Error("Marka inceleme oturumu eksik.");
    document.getElementById("brand-focus-panel")?.remove();
    const panel=el("section","panel brand-focus-panel");panel.id="brand-focus-panel";
    const heading=el("div","section-heading");heading.append(el("h2","","Fotoğraf üzerinde marka / logo yakın incelemesi"));
    const close=el("button","btn secondary","Kapat");close.type="button";close.addEventListener("click",()=>panel.remove());heading.append(close);
    const canvas=el("canvas","brand-focus-canvas");
    canvas.setAttribute("aria-label","Fotoğraf üzerinde marka logosu bölgesi seç. Klavye için koordinat alanlarını kullan.");
    const grid=el("div","brand-focus-fields");
    const coords=[];
    for(const [label,initial] of [["X %",15],["Y %",10],["Genişlik %",65],["Yükseklik %",60]]){
      const holder=el("label","",label);const input=el("input");input.type="number";input.min="0";input.max="100";input.step="1";input.value=String(initial);holder.append(input);grid.append(holder);coords.push(input);
    }
    const feedback=el("p","brand-focus-feedback","Fotoğrafta gerçek logo veya marka yazısının bulunduğu bölgeyi seç. Modelin tahmini kesin kanıt değildir.");
    feedback.setAttribute("role","status");feedback.setAttribute("aria-live","polite");
    const action=el("button","btn primary","Seçilen bölgede markayı incele");action.type="button";
    const edit=el("button","btn secondary","İlan başlığı / markasını düzelt");edit.type="button";
    edit.addEventListener("click",()=>{if(typeof onEdit==="function")onEdit();});
    let image=null;let dragging=null;let busy=false;
    const getRegion=()=>regionFromPercent(...coords.map(x=>Number(x.value)));
    function redraw(){
      if(!image || !panel.isConnected)return;
      canvas.width=image.width;canvas.height=image.height;
      const ctx=canvas.getContext("2d");ctx.drawImage(image,0,0);
      const r=getRegion();if(validRegion(r)){
        ctx.strokeStyle="#156fdb";ctx.lineWidth=Math.max(3,image.width/300);
        ctx.strokeRect(r.x*canvas.width,r.y*canvas.height,r.width*canvas.width,r.height*canvas.height);
      }
    }
    for(const input of coords)input.addEventListener("input",redraw);
    canvas.addEventListener("pointerdown",e=>{
      if(busy||!image)return;
      const b=canvas.getBoundingClientRect();
      dragging={x:(e.clientX-b.left)/b.width,y:(e.clientY-b.top)/b.height};
      canvas.setPointerCapture(e.pointerId);
    });
    canvas.addEventListener("pointerup",e=>{
      if(!dragging||!image)return;
      const b=canvas.getBoundingClientRect();
      const current={x:Math.max(0,Math.min(1,(e.clientX-b.left)/b.width)),y:Math.max(0,Math.min(1,(e.clientY-b.top)/b.height))};
      const r={x:Math.min(dragging.x,current.x),y:Math.min(dragging.y,current.y),
        width:Math.abs(dragging.x-current.x),height:Math.abs(dragging.y-current.y)};
      dragging=null;
      if(!validRegion(r)){feedback.textContent="Seçim çok küçük veya sınır dışında. Koordinatları kontrol et.";return;}
      for(const [input,v] of coords.map((input,i)=>[input,[r.x,r.y,r.width,r.height][i]]))input.value=String(Math.round(v*1000)/10);
      redraw();
    });
    canvas.addEventListener("pointercancel",()=>{dragging=null;});
    action.addEventListener("click",async()=>{
      if(busy || !image)return;
      const r=getRegion();if(!validRegion(r)){feedback.textContent="Seçilen alan geçersiz.";return;}
      if(!window.confirm("Seçtiğin bölge yalnızca yerel Ollama modeliyle incelensin mi? Tahmin ilanı değiştirmez."))return;
      busy=true;action.disabled=true;feedback.textContent="Marka / logo bölgesi inceleniyor...";
      try {
        const data=await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/brand-focus`,{method:"POST",body:r});
        feedback.textContent=parseSuggestion(data).headline;
      }catch(err){feedback.textContent="Marka analizi tamamlanamadı: "+(err instanceof Error?err.message:"Bilinmeyen hata");}
      finally{busy=false;action.disabled=false;}
    });
    const actions=el("div","share-actions");actions.append(action,edit);
    panel.append(heading,el("p","warning","Yalnızca fotoğrafta okunabilir logo / marka yazısı varsa sonuç bekleyin. Tek fotoğraf yeterli olmayabilir. Model hiçbir zaman ilanı otomatik düzeltmez."),canvas,grid,actions,feedback);
    host.prepend(panel);panel.scrollIntoView({block:"nearest",behavior:window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth"});
    (async()=>{
      try{
        const imageBlob=await loadPhoto(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/`);
        if(imageBlob.type!=="image/jpeg" || imageBlob.size>6*1024*1024)throw new Error("Görsel yanıtı geçersiz.");
        image=await createImageBitmap(imageBlob);
        if(panel.isConnected)redraw();else image.close();
      }catch(err){feedback.textContent="Özel fotoğraf açılamadı: "+err.message;}
    })();
  }
  return Object.freeze({validRegion,regionFromPercent,parseSuggestion,open});
});
