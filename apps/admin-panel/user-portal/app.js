"use strict";
// The browser never stores credentials or JWT in localStorage, cookies, or the URL.
// The authenticated user's own reports are the ONLY source IDs passed to matches.
(() => {
  const API = "http://127.0.0.1:5080";
  const $ = (id) => document.getElementById(id);
  const journey = window.KayipCampusJourney;
  let view = new AbortController();
  let badgeRevision = 0;
  const state = { token: "", user: null, page: "home", reports: [], sent: [], received: [] };
  const create = (tag, attrs = {}, content = undefined) => {
    const el = document.createElement(tag);
    for (const [k,v] of Object.entries(attrs)) {
      if (k === "class") el.className = v;
      else if (k === "type") el.type = v;
      else el.setAttribute(k, String(v));
    }
    if (content !== undefined) el.textContent = String(content);
    return el;
  };
  const attach = (parent, ...children) => { for (const item of children) if (item != null) parent.append(item); return parent; };
  const node = (tag, cl, text) => create(tag, {class:cl}, text);
  const clear = el => el.replaceChildren();
  const val = (v, fallback = "—") => v == null || v === "" ? fallback : String(v);
  const dt = v => { const n = new Date(v); return Number.isNaN(n.getTime()) ? "—" : n.toLocaleString("tr-TR", {dateStyle:"medium",timeStyle:"short"}); };
  const pct = n => typeof n === "number" && Number.isFinite(n) ? "%"+(n*100).toFixed(1) : "—";
  const scrollMotion = () => matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth";
  const message = (s, error=false) => { const n=$("notice");n.textContent=s;n.className="show"+(error?" error":"");n.scrollIntoView({block:"nearest",behavior:scrollMotion()}); };
  const hideMessage=()=>{$("notice").className="";$("notice").textContent=""};
  const statusNames = {Active:"Aktif",Resolved:"Çözüldü",Cancelled:"İptal",Pending:"Beklemede",Approved:"Onaylandı",Rejected:"Reddedildi",Delivered:"Teslim edildi"};
  function button(label, fn, kind="secondary") {
    const b = create("button", {class:"btn " + kind, type:"button"}, label);
    b.addEventListener("click", async () => {
      try { await fn(); }
      catch (error) { if (b.isConnected && error.name !== "AbortError") message(error.message, true); }
    });
    return b;
  }
  const badge = (value) => node("span","badge "+String(value).toLowerCase(),statusNames[value] || (value==="Lost"?"Kayıp":value==="Found"?"Bulunan":String(value)));
  async function request(path, {method="GET",body,form,signal}={},
    scope = state.token && !path.startsWith("/api/v1/auth/") ? view.signal : null) {
    const token = state.token;
    const checkCurrent = () => {
      if (token !== state.token) throw new DOMException("Oturum değişti.", "AbortError");
      scope?.throwIfAborted();
      signal?.throwIfAborted();
    };
    checkCurrent();
    // Navigation cancels reads. A submitted write can still finish on the server.
    const readScope = method === "GET" && scope;
    const fetchSignal = readScope && signal ? AbortSignal.any([readScope, signal]) : (readScope || signal || undefined);
    const headers = {"Accept":"application/json"};
    if (state.token) headers.Authorization = "Bearer " + state.token;
    if (body !== undefined) headers["Content-Type"]="application/json; charset=utf-8";
    let response;
    try { response = await fetch(API+path,{method,headers,signal:fetchSignal,body:form ?? (body === undefined ? undefined : JSON.stringify(body)),credentials:"omit",cache:"no-store",referrerPolicy:"no-referrer"}); }
    catch {
      checkCurrent();
      throw new Error("API bağlantısı kurulamadı. Yerel API çalışıyor mu?");
    }
    checkCurrent();
    if (!response.ok) {
      if (response.status === 401 && token) {
        logout();
        message("Oturum süresi doldu; tekrar giriş yapın.", true);
        throw new DOMException("Oturum sona erdi.", "AbortError");
      }
      const data = await response.json().catch(()=>({}));
      checkCurrent();
      let reason = typeof data.message === "string" ? data.message : (typeof data.title==="string" ? data.title : "HTTP "+response.status);
      if (response.status===403) reason="Bu işlem için erişim izniniz yok.";
      if (response.status===409) reason=path.includes("/identity") ? (typeof data.message === "string" ? data.message : "İlanın son sürümü değişti.") : path.includes("/photo/share/") ? (typeof data.message==="string" ? data.message : "Paylaşım güvenlik kontrolü nedeniyle reddedildi.") : "İşlem çakışması: kayıt zaten var veya durumu değişti.";
      if (response.status===429) reason="Çok fazla istek yapıldı; daha sonra tekrar deneyin.";
      throw new Error(reason);
    }
    if (response.status===204)return null;
    const data = await response.json();
    checkCurrent();
    return data;
  }
  async function refreshNotificationBadge() {
    if (!state.token || !window.KayipNotifications) return;
    const tokenAtStart = state.token;
    const revision = ++badgeRevision;
    try {
      const payload = await request("/api/v1/notifications/unread-count", {}, null);
      if (tokenAtStart !== state.token || revision !== badgeRevision) return;
      window.KayipNotifications.setBell(
        $("notification-bell"), $("notification-count"),
        window.KayipNotifications.unreadCountOf(payload));
    } catch {
      if (tokenAtStart !== state.token || revision !== badgeRevision) return;
      $("notification-count").hidden = true;
      $("notification-bell").setAttribute("aria-label", "Bildirimler (sayı alınamadı)");
    }
  }
  function formValues(form) {return Object.fromEntries(new FormData(form).entries());}
  function setAuth(register){$("tab-register").classList.toggle("active",register);$("tab-login").classList.toggle("active",!register);$("tab-login").setAttribute("aria-pressed",String(!register));$("tab-register").setAttribute("aria-pressed",String(register));$("register-form").hidden=!register;$("login-form").hidden=register;hideMessage();}
  async function signin(email,password){const res=await request("/api/v1/auth/token",{method:"POST",body:{email,password}});state.token=res.accessToken;try{state.user=await request("/api/v1/auth/me");$("identity").textContent=state.user.displayName;$("logout").hidden=false;$("notification-bell").hidden=false;$("auth-view").hidden=true;$("workspace").hidden=false;await goto("home", {focus:true});}catch(e){logout();throw e;}}
  function logout(){clear($("content"));resetView();journey?.closeNavigation();state.page="home";state.token="";state.user=null;state.reports=[];state.sent=[];state.received=[];$("identity").textContent="Giriş yapılmadı";$("logout").hidden=true;$("notification-bell").hidden=true;$("notification-count").hidden=true;$("notification-count").textContent="0";$("workspace").hidden=true;$("auth-view").hidden=false;$("login-form").reset();journey?.welcome();}
  const section = title => attach(node("section","panel"),node("h2","",title));
  const empty = text => node("div","empty",text);
  function resetView() {
    view.abort();
    view = new AbortController();
    const previous = $("content");
    const content = previous.cloneNode(false);
    previous.replaceWith(content);
    journey?.stop();
    window.KayipCampusMap?.dispose();
    if (state.recognition) {
      const recognition = state.recognition;
      state.recognition = null;
      try { recognition.abort(); } catch { /* Recognition may already have ended. */ }
    }
    window.speechSynthesis?.cancel();
    return content;
  }

  async function goto(page, {focus = false, notice} = {}) {
    const content = resetView();
    const scope = view.signal;
    const scopedRequest = (path, options) => request(path, options, scope);
    const scopedMessage = (...args) => { if (!scope.aborted) message(...args); };
    const scopedGoto = (...args) => { if (!scope.aborted) return goto(...args); };
    hideMessage();
    state.page = page;
    for (const b of document.querySelectorAll("[data-page]")) {
      const current = b.dataset.page === page;
      b.classList.toggle("active", current);
      if (current) b.setAttribute("aria-current", "page");
      else b.removeAttribute("aria-current");
    }
    const heading = document.querySelector("#workspace .heading");
    const title = heading.querySelector("h1");
    heading.dataset.portalPage = page;
    title.textContent = page === "home" ? "İlan ve eşleştirme merkezi" :
      document.querySelector('#section-nav [aria-current="page"]').textContent;
    journey?.closeNavigation();
    if (focus) title.focus();
    journey?.transitionHeading(heading);
    const ui = {request:scopedRequest,create,attach,node,button,section,empty,message:scopedMessage,dt};
    try {
      if (page === "home") await home(content);
      else if (page === "mine") await mine(content);
      else if (page === "create") await newReport(content);
      else if (page === "search") await search(content);
      else if (page === "claims") await claims(content);
      else if (page === "notifications") await window.KayipNotifications.open(content,{...ui,goto:scopedGoto,refreshBadge:refreshNotificationBadge});
      else if (page === "map") await campusMap(content);
      else if (page === "pickup-chat") await window.KayipPickupChat.open(content,ui);
      else if (page === "privacy") await privacy(content);
    } catch (error) {
      if (error.name !== "AbortError") scopedMessage(error.message, true);
    }
    if (scope.aborted) return;
    if (notice) message(notice);
    if (state.token) refreshNotificationBadge().catch(()=>{});
  }
  async function home(el){const [mine,sent,received]=await Promise.all([request("/api/v1/reports/mine"),request("/api/v1/claims/mine"),request("/api/v1/claims/received")]);if (!el.isConnected) return;state.reports=mine;state.sent=sent;state.received=received;const cards=create("div",{class:"cards"});for(const [title,num,note] of [["İlanlarım",mine.length,"Sana ait kayıtlar"],["Gönderdiğim talepler",sent.length,"Sahiplik başvurularım"],["Gelen talepler",received.length,"Bulduğum eşyalar için"]]){const card=section(title);attach(card,node("strong","big",num),node("p","muted",note));card.classList.add("stat");cards.append(card);}attach(el,cards);const h=section("Nasıl ilerleyebilirim?");attach(h,node("p","muted","Kayıp ilanı oluşturduktan sonra İlanlarım sayfasından metinsel veya hibrit eşleştirme önerilerini görebilirsin. Benzer ilan bulunduğunda sahiplik talebi oluşturabilirsin."),node("p","warning","Eşleşme sonucu mülkiyet kanıtı değildir. Bulan kişi, özel ayırt edici özellikleri bağımsız olarak doğrulamalıdır."));attach(el,h);}
  async function campusMap(el) {
    if (!window.KayipCampusMap) throw new Error("Harita modülü bulunamadı.");
    const panel=section("Kampüs haritası: kayıp, bulunan ve teslim noktaları");
    attach(panel,node("p","muted","İşaretler yaklaşık olay konumlarını ve onaylı teslim noktalarını gösterir. Kimlik veya iletişim bilgisi paylaşılmaz. Cihazın konumu istenmez."));
    el.append(panel);
    const [pointsResponse,pinsResponse]=await Promise.all([
      request("/api/v1/pickup-locations/"),
      request("/api/v1/reports/map-pins")
    ]);
    if (!el.isConnected) return;
    const locations=window.KayipCampusMap.publicLocations(pointsResponse);
    const pins=window.KayipCampusMap.publicReportPins(pinsResponse);
    const legend=create("p",{class:"campus-map-legend"});
    attach(legend,
      node("span","map-key map-key-blue","● Kurumsal teslim noktası"),
      node("span","map-key map-key-red","● Kayıp eşya"),
      node("span","map-key map-key-green","● Bulunan eşya"));
    panel.append(legend);
    if (locations.length || pins.length) {
      const view=create("div",{class:"campus-map"});
      view.hidden=true;
      view.setAttribute("aria-label","Teslim, kayıp ve bulunan eşya konumları");
      const launch=button("Haritayı aç (OpenStreetMap)",()=>{
        if(!confirm("Harita altlığı için tarayıcın OpenStreetMap sunucusuna bağlanır. IP adresin ve baktığın harita bölgesi bu hizmet tarafından görülebilir. İşaretler yaklaşık olay konumlarıdır. Devam edilsin mi?"))return;
        view.hidden=false;
        window.KayipCampusMap.render(view,locations,pins);
        launch.disabled=true;
      },"primary");
      attach(panel,launch,view);
    } else {
      panel.append(empty("Haritada gösterilecek onaylı teslim noktası veya koordinatlı aktif ilan yok."));
    }
    const rows=create("div",{class:"campus-map-list"});
    for (const point of locations) {
      const card=create("article",{class:"campus-map-item"});
      attach(card,node("h3","",point.name),node("p","",point.buildingName),
        node("p","",[point.floorDescription,point.publicDirections,point.openingHours].filter(Boolean).join(" · ")));
      rows.append(card);
    }
    for (const pin of pins) {
      const card=create("article",{class:"campus-map-item"});
      attach(card,badge(pin.reportType),node("h3","",pin.title),
        node("p","",pin.locationText+" · yaklaşık konum"));
      rows.append(card);
    }
    attach(panel,rows,node("p","campus-map-caption","Altlık: © OpenStreetMap katkıda bulunanlar. Harita yalnızca isteğinle yüklenir. Yaklaşık işaretler eşyanın kesin konumunu veya sahipliğini kanıtlamaz."));
  }

  async function editMapLocation(report) {
    if (!window.KayipCampusMap) throw new Error("Harita modülü eksik.");
    const content=$("content");
    const existing=content.querySelector(".report-map-edit");
    if(existing) existing.remove();
    const panel=section("İlan konumunu haritada düzenle");
    panel.classList.add("report-map-edit");
    const explanation=node("p","warning","Bu konum diğer giriş yapmış kullanıcılara yaklaşık olarak gösterilecek. Ev, yurt odası veya kişisel adres işaretleme. Haritayı açmak dış OpenStreetMap sunucusuna bağlantı kurar.");
    const info=node("p","muted","Önce haritayı aç; nokta seçmek için haritaya dokun. Seçim ayrıca kaydedilmelidir.");
    const host=create("div",{class:"campus-map"});host.hidden=true;
    let selection = null;
    const save=button("Seçilen yaklaşık konumu kaydet",async()=>{
      if(!selection) throw new Error("Önce haritadan nokta seç.");
      if(!confirm("Yaklaşık konum diğer giriş yapmış kullanıcılara gösterilecek. Kaydedilsin mi?")) return;
      await request(`/api/v1/reports/${encodeURIComponent(report.id)}/map-location`,{method:"PATCH",body:selection});
      if (panel.isConnected) await goto("mine",{focus:true,notice:"Yaklaşık harita konumu kaydedildi."});
    },"primary");save.disabled=true;
    const start=button("Konumu haritada seç",()=>{
      if(!confirm("Tarayıcın OpenStreetMap harita sunucusuna bağlanacak. Bu harita cihaz konumunu okumaz. Devam edilsin mi?"))return;
      host.hidden=false;
      window.KayipCampusMap.pick(host,p=>{selection=p;info.textContent=`Seçildi (yaklaşık): ${p.latitude}, ${p.longitude}`;save.disabled=false;},
        typeof report.latitude==="number" && typeof report.longitude==="number" ? report : null);
      start.disabled=true;
    });
    const remove=button("İlan harita işaretini kaldır",async()=>{
      if(!confirm("Harita işareti kaldırılsın mı? Konum açıklaması silinmeyecek."))return;
      await request(`/api/v1/reports/${encodeURIComponent(report.id)}/map-location`,{method:"PATCH",body:{latitude:null,longitude:null}});
      if (panel.isConnected) await goto("mine",{focus:true,notice:"İlanın harita işareti kaldırıldı."});
    });
    const cancel=button("Vazgeç",()=>{window.KayipCampusMap.dispose();panel.remove();});
    attach(panel,node("p","muted",report.title),explanation,info,start,host,save,remove,cancel);
    content.prepend(panel);
    panel.scrollIntoView({block:"start"});
  }
  function reportRow(report) {
    const wrap = create("div", {class:"record"});
    const info = create("div");
    attach(info, node("h3", "", report.title), badge(report.reportType), badge(report.status),
      report.isHidden ? badge("hidden") : null,
      node("p", "", `${val(report.category)} • ${val(report.locationText)} • ${dt(report.occurredAt)}`));
    const actions = create("div", {class:"actions"});
    const map = [];
    const analysis = [];
    const identity = [];
    const privacy = [];
    const host = $("content");
    const scope = view.signal;
    const scopedRequest = (path, options) => request(path, options, scope);
    if (report.locationText) map.push(button("Haritada ara", () => openMap(report.locationText)));
    if(report.status==="Active"&&!report.isHidden) {
      const editIdentity = (confirmation) => window.KayipReportIdentity.open({
        report,host,request:scopedRequest,refresh:async () => {
          if (!host.isConnected) return;
          await goto("mine", {focus:true, notice:confirmation});
        }
      });
      attach(actions,
        button("Eşleşmeleri gör", () => matches(report,"matches"), "primary"),
        button("Hibrit eşleştirme", () => matches(report,"hybrid-matches")),
        button("Fotoğraf yükle", () => uploadPhoto(report)));
      map.push(button("Harita konumunu seç / düzenle", () => editMapLocation(report)));
      analysis.push(button("Fotoğrafı analiz et", () => analyzeExistingPhoto(report)));
      identity.push(
        button("Markayı yakından incele", () => window.KayipBrandFocus.open({
          report,host,request:scopedRequest,loadPhoto:loadPrivateImage,
          onEdit:() => editIdentity("İlan düzeltmesi kaydedildi.")
        })),
        button("İlan bilgilerini düzelt", () => editIdentity(
          "İlan başlığı ve marka alanı güncellendi. Fotoğraf markası AI tarafından doğrulanmış sayılmaz.")));
      privacy.push(
        button("Fotoğraf gizliliğini denetle", () => checkExistingPhotoPrivacy(report)),
        button("Fotoğraf paylaşımı / maskeleme", () => window.KayipPhotoShare.open({
          report,host,request:scopedRequest,loadPhoto:loadPrivateImage
        })));
    }
    const groups = [
      ["Harita ve konum", map], ["Fotoğraf analizi", analysis],
      ["Marka ve ilan bilgileri", identity], ["Gizlilik ve maskeleme", privacy]
    ];
    if (journey) return journey.reportRow(info, actions, groups, report, loadPrivateImage);
    for (const [, items] of groups) actions.append(...items);
    return attach(wrap, info, actions);
  }
  async function mine(el){
    const reports = await request("/api/v1/reports/mine");
    if (!el.isConnected) return;
    state.reports = reports;
    const hd=create("div",{class:"section-heading"});attach(hd,journey ? null : node("h2","","İlanlarım"),button("Yeni ilan oluştur",()=>goto("create",{focus:true}),"primary"));el.append(hd);if (journey) hd.classList.add("journey-ledger-heading");if(!state.reports.length){el.append(empty("Henüz kayıp veya bulunan eşya ilanın yok."));return;}const list=create("div",{class:"stack"});state.reports.forEach(r=>list.append(reportRow(r)));
    if (!journey) { el.append(list); return; }
    list.classList.add("journey-ledger");
    el.append(attach(node("div","journey-ledger-layout"), list, journey.strip()));
  }
  function openMap(place) {
    // Deliberately no geolocation API, no background location sharing.
    if(!confirm("Konum metnin OpenStreetMap adlı HARİCİ siteye arama amacıyla gönderilecek. Kişisel konumunu içermediğini kontrol et. Devam edilsin mi?"))return;
    const url="https://www.openstreetmap.org/search?query="+encodeURIComponent(place);
    window.open(url,"_blank","noopener,noreferrer");
  }
  async function loadPrivateImage(path) {
    if (!state.token) throw new Error("Giriş gerekli.");
    const scope = view.signal;
    const response = await fetch(API + path, {
      headers:{Authorization:"Bearer " + state.token,Accept:"image/jpeg"},signal:scope,
      credentials:"omit",cache:"no-store",referrerPolicy:"no-referrer"
    });
    if (!response.ok) throw new Error(response.status === 404 ? "Fotoğraf bulunamadı veya paylaşılmadı." : "Fotoğrafa erişilemiyor.");
    if (!(response.headers.get("Content-Type") || "").startsWith("image/jpeg")) throw new Error("Beklenmeyen fotoğraf türü.");
    const blob=await response.blob();
    scope.throwIfAborted();
    if (blob.size > 6*1024*1024) throw new Error("Fotoğraf beklenenden büyük.");
    return blob;
  }
  async function uploadPhoto(report){
    const scope = view.signal;
    const picker=create("input",{type:"file",accept:"image/jpeg,image/png,image/webp"});
    picker.hidden=true;document.body.append(picker);
    function discardPicker() {
      scope.removeEventListener("abort", discardPicker);
      picker.remove();
    }
    scope.addEventListener("abort", discardPicker, {once:true});
    picker.addEventListener("cancel", discardPicker, {once:true});
    picker.addEventListener("change",async()=>{
      const file=picker.files?.[0];
      discardPicker();
      if(!file || scope.aborted)return;
      if(!["image/jpeg","image/png","image/webp"].includes(file.type)){message("Yalnızca JPEG, PNG veya WebP kullanılabilir.",true);return;}
      if(file.size <= 0 || file.size > 5*1024*1024){message("Fotoğraf en fazla 5 MB olabilir.",true);return;}
      if(!confirm("FOTOĞRAF GÜVENLİĞİ: Bu sürümde fotoğraflardaki kimlik, öğrenci numarası, yüz, QR kod ve özel bilgiler otomatik maskelemiyor. Bunları fotoğraftan kendin kaldırdın mı? Onaylarsan fotoğraf saklanır."))return;
      const wantsAi = confirm("İSTEĞE BAĞLI YAPAY ZEKÂ: Fotoğrafın yalnızca yerel yapılandırılmış görsel modelle analiz edilmesini ister misin? Reddetmen fotoğraf yüklemeyi engellemez. AI henüz etkin olmayabilir.");
      if(!confirm(`${report.title} ilanına fotoğraf yüklensin mi? Gerçek depolamaya kaydedilir.`))return;
      const data=new FormData();data.append("file",file,file.name);
      try{
        const response=await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/?autoRecognize=${wantsAi ? "true" : "false"}`,{method:"POST",form:data});
        const info=response?.aiSuggestion;
        const suggestion=info ? ` AI önerisi (otomatik kaydedilmedi): ${val(info.category)}, ${val(info.color)}, ${val(info.brand)}. Bu değerleri kontrol et; mevcut ilan otomatik güncellenmez.` : "";
        message("Fotoğraf yüklendi."+suggestion+(wantsAi && !info ? " Yapay zekâ yanıtı alınamadı veya model devre dışı." : ""));
        if(info && response.aiConsistency) renderVisionComparison(report, {consistency:response.aiConsistency});
      }catch(e){if (!scope.aborted) message(e.message,true);}
    },{once:true});
    picker.click();
  }
  function renderVisionComparison(report, payload) {
    // All display strings go through textContent; never interpret model output as HTML.
    const safe = window.KayipVisionCheck.summarize(payload);
    document.getElementById("vision-review")?.remove();
    const panel = create("section", {class:"panel vision-review", id:"vision-review"});
    panel.setAttribute("aria-live", "polite");
    const header = create("div", {class:"section-heading"});
    attach(header, node("h2", "", "Fotoğraf–ilan tutarlılık kontrolü"), button("Kapat", () => panel.remove()));
    attach(panel, header, node("p", safe.hasPotentialConflict ? "vision-alert" : "muted", safe.headline),
      node("p", "hint", `İlan: ${report.title}. Model yalnızca öneri verir; kayıttaki bilgileri değiştirmedi.`));
    const list = create("div", {class:"vision-fields"});
    for (const field of safe.checks) {
      const item = create("div", {class:"vision-field"});
      attach(item,
        node("strong", "", field.name),
        node("p", field.status === "possible_conflict" ? "vision-alert" : "muted", field.statusText),
        node("p", "", `İlan: ${field.reportValue || "belirtilmedi"} · Model: ${field.suggestedValue || "belirleyemedi"}`));
      list.append(item);
    }
    attach(panel,list,node("p", "warning", "Marka tespit edilemediyse, ilandaki marka doğrulanmış sayılmaz. Gerekli düzeltmeler kullanıcı tarafından ve ayrıca yapılmalıdır."));
    $("content").prepend(panel);
    panel.scrollIntoView({block:"nearest",behavior:scrollMotion()});
  }
  async function analyzeExistingPhoto(report) {
    if(!confirm("Bu ilan için daha önce yüklediğin fotoğraf, yalnızca yerel Ollama modeliyle yeniden analiz edilsin mi? Sonuç otomatik kaydedilmeyecek.")) return;
    message("Mevcut fotoğraf yerel yapay zekâ ile inceleniyor...");
    const result = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/recognize`, {method:"POST"});
    if(state.page !== "mine") return;
    renderVisionComparison(report,result);
    message("Analiz tamamlandı. Aşağıdaki alanları kontrol et; ilan otomatik değişmedi.");
  }
  async function checkExistingPhotoPrivacy(report) {
    if(!confirm("Bu fotoğraf, yalnızca bilgisayarındaki Ollama görsel modeliyle olası gizlilik riskleri için incelenecek. Bu denetim kesin güvenlik garantisi vermez. Devam edilsin mi?")) return;
    const scope = view.signal;
    message("Fotoğrafın gizlilik riskleri yerel modelle inceleniyor...");
    let safe;
    try {
      const result = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/photo/privacy-check`, {method:"POST"});
      safe = window.KayipPhotoPrivacy.summarize(result);
    } catch(e) {
      if (scope.aborted) return;
      message("Gizlilik incelemesi tamamlanamadı. Fotoğraf güvenli sayılmıyor. " + (e.message.includes("503") || e.message.includes("unavailable") ? "Yerel model kullanılamıyor." : "Lütfen tekrar deneyin."),true);
      return;
    }
    if(state.page!=="mine") return;
    document.getElementById("photo-privacy-review")?.remove();
    const panel=create("section",{class:"panel photo-privacy-review",id:"photo-privacy-review"});
    panel.setAttribute("aria-live","polite");
    const header=create("div",{class:"section-heading"});
    attach(header,node("h2","","Fotoğraf gizlilik incelemesi"),button("Kapat",()=>panel.remove()));
    attach(panel,header,node("p",safe.potentialRiskDetected?"vision-alert":"warning",safe.headline));
    if(safe.warnings.length) {
      const list=create("ul",{class:"photo-privacy-flags"});
      for(const warning of safe.warnings) list.append(create("li",{},warning));
      panel.append(list);
    }
    attach(panel,node("p","warning","Bu otomatik tarama bütün hassas bilgileri tespit edemez. Fotoğrafta kimlik, iletişim bilgisi, QR/barkod veya yüz varsa, paylaşmadan önce bunları kendin maskele ya da farklı fotoğraf yükle."),
      node("p","muted","Fotoğraf zaten özel depoda tutuluyor ve mevcut API fotoğrafı yalnızca ilan sahibine gösteriyor. Bu işlem fotoğrafı otomatik maskelemez veya yayımlamaz."));
    $("content").prepend(panel);
    panel.scrollIntoView({block:"nearest",behavior:scrollMotion()});
    message(safe.potentialRiskDetected?"Fotoğrafta olası gizlilik riskleri bulundu. Aşağıdaki uyarıları incele.":"Belirgin risk saptanmadı; fotoğraf yine de manuel kontrol gerektiriyor.");
  }
  async function matches(report, route) {
    const trigger = document.activeElement;
    const hybrid = route === "hybrid-matches";
    const mode = hybrid ? "Hibrit eşleştirme" : "Metinsel eşleştirme";
    // Keep the current report list and replace only the previous results panel.
    if (state.page !== "mine") await goto("mine");
    if (state.page !== "mine" || !state.token) return;
    const previous = document.getElementById("match-results");
    previous?.dispatchEvent(new Event("close-results"));
    const pending = new AbortController();
    const group = create("section", {class:"panel", id:"match-results"});
    group.setAttribute("aria-live", "polite");
    group.setAttribute("aria-label", mode);
    const hd = create("div", {class:"section-heading"});
    attach(hd, node("h2", "", `${mode}: ${report.title}`),
      button("Kapat", () => closeResults(true)));
    function closeResults(restoreFocus) {
      pending.abort();
      journey?.stop(group);
      group.remove();
      if (restoreFocus && trigger?.isConnected) {
        const row = trigger.closest(".journey-report");
        (row && !row.open ? row.querySelector("summary") : trigger).focus();
      }
    }
    group.addEventListener("close-results", () => closeResults(false));
    group.addEventListener("keydown", event => {
      if (event.key === "Escape") closeResults(true);
    });
    attach(group, hd, node("p", "muted", hybrid
      ? "Yöntem: metinsel özellikler ve varsa karşılaştırılabilir fotoğraflar."
      : "Yöntem: metin ve ilan özelliklerinin karşılaştırılması."));
    const feedback = node("p", "muted", "Eşleşmeler yükleniyor...");
    group.append(feedback);
    $("content").prepend(group);
    group.scrollIntoView({block:"nearest", behavior:scrollMotion()});
    if (journey) {
      group.tabIndex = -1;
      group.focus({preventScroll:true});
    }
    try {
      const data = await request(`/api/v1/reports/${encodeURIComponent(report.id)}/${route}?minScore=0.45&limit=20`, {signal:pending.signal});
      if (!group.isConnected) return;
      feedback.remove();
      if (!data.length) {
        group.append(empty("Eşik üzerinde eşleşme bulunamadı."));
        if (hybrid) {
          const details = create("section", {class:"panel match-explanation", "aria-label":"Eşleştirme açıklaması"});
          details.append(node("h3", "", "Neden eşleşme bulunamadı?"));
          group.append(details);
          try {
            const payload = await request(
              `/api/v1/reports/${encodeURIComponent(report.id)}/hybrid-match-explanation?minScore=0.45`, {signal:pending.signal});
            if (!window.KayipMatchExplanation) throw new Error("Açıklama modülü yok.");
            const explanation = window.KayipMatchExplanation.summarize(payload);
            explanation.lines.forEach(line => details.append(node("p", "muted", line)));
          } catch {
            if (!details.isConnected) return;
            details.append(node("p", "warning", "Eşleşme nedeni şu an görüntülenemiyor; sonuçlar doğrulanamadı."));
          }
        }
      } else {
        for (const result of data) {
          const r = create("div", {class:"record result"});
          const info = create("div"), acts = create("div", {class:"actions"});
          attach(info,
            node("h3", "", result.candidate.title),
            node("div", "score", `Toplam eşleşme: ${pct(result.score)}`),
            node("p", "", `${val(result.candidate.category)} • ${val(result.candidate.color)} • ${val(result.candidate.locationText)}`));
          if (hybrid) {
            attach(info, node("p", "muted", `Metin: ${pct(result.textScore)} · Görsel: ${result.photoUsed ? pct(result.imageScore) : "kullanılmadı"}`));
            try {
              if (!window.KayipPhotoEvidence) throw new Error("Missing safe review helper.");
              const review = window.KayipPhotoEvidence.summarize(result);
              attach(info, node("p", review.warning ? "warning" : "hint", review.text));
            } catch {
              attach(info, node("p", "warning",
                "Görsel inceleme bilgisi doğrulanamadı. Eşleşme puanını sahiplik veya nesne kimliği kanıtı saymayın."));
            }
          }
          if (report.reportType === "Lost" && result.candidate.reportType === "Found") {
            acts.append(button("Sahiplik talebi oluştur", () => createClaim(report.id, result.candidate.id), "primary"));
          }
          group.append(r);
          if (journey) journey.matchPair(r, report, result.candidate, info, acts, result === data[0]);
          else attach(r, info, acts);
        }
      }
      if (hybrid && data.length) {
        group.append(node("p", "hint", data.some(item => item.photoUsed)
          ? "Görsel karşılaştırma en az bir sonuçta kullanıldı."
          : "Bu sonuçlarda görsel karşılaştırma kullanılmadı; fotoğraf bileşeni yoksa hibrit puan metinsel verilerle hesaplanır."));
      }
      group.append(node("p", "warning", "Eşleşme puanı sahiplik doğrulaması değildir."));
    } catch (error) {
      if (!group.isConnected || error.name === "AbortError") return;
      feedback.textContent = `${mode} hatası: ${error.message}`;
      feedback.className = "warning";
      if (!feedback.isConnected) group.append(feedback);
    }
  }
  async function createClaim(lost,found){if(!confirm("Bu bulunan eşya için sahiplik talebi oluşturulsun mu? Talep kayıt altına alınacaktır."))return;await request("/api/v1/claims/",{method:"POST",body:{lostReportId:lost,foundReportId:found}});message("Sahiplik talebi oluşturuldu. Karar verilmeden önce bağımsız doğrulama gerekir.");}
  async function newReport(el) {
    const pan=section("Yeni kayıp / bulunan eşya ilanı");
    const voice=create("section",{class:"voice-tools full"});
    attach(voice,node("h3","","Sesli / metinle akıllı taslak"),
      node("p","muted","Konuşmayı metne dönüştürme tarayıcıya bağlıdır ve bazı tarayıcılarda dış hizmet kullanılabilir. Mikrofon ancak düğmeye basılınca açılır; uygulama ses dosyası saklamaz."));
    const transcript=create("textarea",{id:"speech-transcript",maxlength:"500",rows:"2",placeholder:"Örnek: Teknoloji Fakültesi kütüphanesinde siyah Samsung kulaklığımı kaybettim."});
    transcript.setAttribute("aria-label","Sesli komut ya da elle yazılan eşya açıklaması");
    const toolbar=create("div",{class:"actions"});
    const mic=button("Mikrofonu aç",async()=>{
      const Recognition=window.SpeechRecognition||window.webkitSpeechRecognition;
      if(!Recognition){message("Tarayıcın ses tanımayı desteklemiyor. Metni elle yazıp analiz edebilirsin.",true);return;}
      if(!confirm("Mikrofon kullanımı için tarayıcı izni istenebilir. Bazı tarayıcılar sesi kendi hizmetlerinde işler. Sesli komutu başlatmak istiyor musun?"))return;
      const recognition=new Recognition();
      recognition.lang="tr-TR";recognition.continuous=false;recognition.interimResults=false;
      mic.disabled=true;
      recognition.onresult=(e)=>{transcript.value=String(e.results[0][0].transcript||"").slice(0,500);};
      recognition.onerror=()=>{if (el.isConnected) message("Ses tanınamadı. Lütfen metni elle gir.",true);};
      recognition.onend=()=>{mic.disabled=false;if (state.recognition === recognition) state.recognition=null;};
      state.recognition=recognition;
      try{recognition.start();}catch{mic.disabled=false;state.recognition=null;message("Mikrofon başlatılamadı.",true);}
    });
    const draft=button("Metinden alanları öner",async()=>{
      const text=transcript.value.trim();
      if(text.length<2||text.length>500)throw new Error("En az 2, en fazla 500 karakter gir.");
      const data=await request("/api/v1/assistant/draft",{method:"POST",body:{text}});
      const updates={reportType:data.reportType,category:window.KayipPrivacyGuard.categoryForType(data.category),title:data.suggestedTitle,color:data.color,brand:data.brand,locationText:data.locationText};
      for(const [name,value] of Object.entries(updates)){
        if(value&&f.elements[name])f.elements[name].value=value;
      }
      message("Taslak alanlar önerildi. Kategori, konum, tarih ve diğer bilgileri kontrol ederek tamamla; hiçbir kayıt otomatik oluşturulmadı.");
    },"primary");
    const read=button("Yönergeyi sesli oku",()=>{
      if(!window.speechSynthesis||!window.SpeechSynthesisUtterance){message("Bu tarayıcı sesli okumayı desteklemiyor.",true);return;}
      window.speechSynthesis.cancel();
      const speech=new SpeechSynthesisUtterance("Fotoğraf olmadan da ilan oluşturabilirsin. Eşyanı ve kaybettiğin yeri yaz veya mikrofonla söyle. Önerilen alanları kontrol et ve kaydet.");
      speech.lang="tr-TR";speech.rate=0.92;window.speechSynthesis.speak(speech);
    });
    attach(toolbar,mic,draft,read);attach(voice,transcript,toolbar);
    const f=create("form",{id:"new-report",class:"form-grid"});
    f.innerHTML=`<label>İlan türü<select name="reportType" required><option value="Lost">Kayıp eşya</option><option value="Found">Bulunan eşya</option></select></label><label>Kategori<input name="category" required minlength="2" maxlength="60" placeholder="Elektronik"></label><label>Başlık<input name="title" required minlength="3" maxlength="120" placeholder="Siyah kablosuz kulaklık"></label><label>Konum<input name="locationText" required minlength="3" maxlength="140" placeholder="Kütüphane giriş katı"></label><label>Renk<input name="color" maxlength="40" placeholder="Siyah"></label><label>Marka<input name="brand" maxlength="60" placeholder="Varsa"></label><label>Olay tarihi ve saati<input type="datetime-local" name="occurredAt" required></label><label class="full">Açıklama<textarea name="description" maxlength="2000" placeholder="Kimlik bilgisi, telefon, öğrenci numarası gibi özel bilgileri paylaşmayın."></textarea></label><div class="full"><button class="btn primary" type="submit">Gizlilik kontrolü ve ilanı kaydet</button></div>`;
    // Explicit preview only: never overwrite a category without a separate
    // user action, and never auto-store a server-generated suggestion.
    const categoryHint = create("div", {class:"full category-hint"});
    const categoryButton = button("Başlıktan kategori öner", async () => {
      const requestedTitle = f.elements.title.value.trim();
      if (requestedTitle.length < 3 || requestedTitle.length > 120) {
        throw new Error("Önce 3-120 karakterlik bir ilan başlığı gir.");
      }
      // Discard any previous apply button before requesting a new preview.
      categoryHint.querySelectorAll("button").forEach(b => {
        if (b !== categoryButton) b.remove();
      });
      categoryButton.disabled = true;
      categoryHintText.textContent = "Kategori önerisi kontrol ediliyor...";
      try {
        const payload = await request("/api/v1/reports/category-suggestion", {
          method:"POST",body:{title:requestedTitle}
        });
        if (f.elements.title.value.trim() !== requestedTitle) {
          categoryHintText.textContent = "Başlık değişti. Öneriyi yeniden iste.";
          return;
        }
        if (!window.KayipCategorySuggestion) throw new Error("Kategori öneri modülü yok.");
        const suggestion = window.KayipCategorySuggestion.summarize(payload);
        categoryHintText.textContent = suggestion.category
          ? `Önerilen kategori: ${suggestion.category}. ${suggestion.message}`
          : suggestion.message;
        if (suggestion.category) {
          const suggested = suggestion.category;
          const apply = button("Öneriyi kategoriye uygula", () => {
            if (f.elements.title.value.trim() !== requestedTitle) {
              categoryHintText.textContent = "Başlık değişti. Öneriyi yeniden iste.";
              apply.remove();
              return;
            }
            const existing = f.elements.category.value.trim();
            if (existing && existing !== suggested &&
                !confirm(`Mevcut kategori değiştirilsin mi? Yeni kategori: ${suggested}`)) return;
            f.elements.category.value = suggested;
            categoryHintText.textContent =
              `Kategori ${suggested} olarak forma yazıldı. İlan henüz kaydedilmedi; bilgileri kontrol et.`;
            apply.remove();
          });
          categoryHint.append(apply);
        }
      } finally { categoryButton.disabled = false; }
    });
    const categoryHintText = node("p", "muted",
      "Öneriler kural tabanlıdır; otomatik kaydedilmez ve fotoğraftaki eşyanın doğrulandığı anlamına gelmez.");
    categoryHint.append(categoryButton, categoryHintText);
    f.insertBefore(categoryHint, f.querySelector("div.full"));
    let pickedPoint=null;
    const pointBox=create("div",{class:"full report-location-choice"});
    const pointInfo=node("p","muted","İsteğe bağlı: olayın yaklaşık konumunu haritadan seç. Ev adresi, yurt odası veya kişisel bir konum seçme. Koordinatlar yaklaşık 100 metreye yuvarlanır ve giriş yapmış kullanıcıların haritasında görünür.");
    const pointView=create("div",{class:"campus-map"});pointView.hidden=true;
    const selectPoint=button("Haritadan yaklaşık konum seç",()=>{
      if(!confirm("Konumu seçmek için tarayıcın OpenStreetMap sunucusuna bağlanır. Harita cihaz konumunu okumaz. Devam edilsin mi?"))return;
      pointView.hidden=false;
      window.KayipCampusMap.pick(pointView,p=>{
        pickedPoint=p;
        pointInfo.textContent=`Seçilen yaklaşık konum: ${p.latitude}, ${p.longitude}. İlan kaydedilene kadar paylaşılmaz.`;
      });
      selectPoint.disabled=true;
    });
    const clearPoint=button("Konum seçimini temizle",()=>{
      pickedPoint=null;
      pointInfo.textContent="Haritada konum seçilmedi. İlan yalnızca konum açıklamasıyla oluşturulabilir.";
      if(!pointView.hidden){window.KayipCampusMap.dispose();pointView.hidden=true;selectPoint.disabled=false;}
    });
    attach(pointBox,pointInfo,selectPoint,clearPoint,pointView);
    f.insertBefore(pointBox,f.querySelector("button[type=submit]").parentNode);

    f.elements.title.addEventListener("input", () => {
      categoryHint.querySelectorAll("button").forEach(button => {
        if (button !== categoryButton) button.remove();
      });
      categoryHintText.textContent = "Başlık değişti. Güncel öneri için butona yeniden bas.";
    });
    f.elements.occurredAt.value=localDate(new Date());
    f.addEventListener("submit",async event=>{
      event.preventDefault();const b=f.querySelector("button[type=submit]");b.disabled=true;
      try{
        const v=formValues(f);const when=new Date(v.occurredAt);
        if(Number.isNaN(when.getTime())||when.getTime()>Date.now()+86400000)throw new Error("Olay tarihi geçersiz.");
        // Fail closed if the authenticated backend preflight endpoint is unavailable.
        const check=await request("/api/v1/assistant/privacy-check",{method:"POST",body:{title:v.title,description:v.description,locationText:v.locationText}});
        const result=window.KayipPrivacyGuard.summarize(check);
        if(result.blocked)throw new Error("Hassas bilgi olasılığı: "+result.reasons.join("; ")+". Lütfen alanları düzenle; ilan kaydedilmedi.");
        if(!confirm("Otomatik metin kontrolü tüm riskleri yakalayamaz. İlan başlığı, konum ve açıklamanda kişisel bilgi olmadığını kontrol ettin mi? Kaydedilsin mi?"))return;
        const payload={reportType:v.reportType,category:v.category,title:v.title,description:v.description,color:v.color||null,brand:v.brand||null,locationText:v.locationText,occurredAt:when.toISOString(),latitude:pickedPoint?.latitude??null,longitude:pickedPoint?.longitude??null};
        const created=await request("/api/v1/reports/",{method:"POST",body:payload});
        await goto("mine",{focus:true,notice:`İlan başarıyla kaydedildi: ${created.title}`});
      }catch(e){if (el.isConnected && e.name !== "AbortError") message(e.message,true);}finally{b.disabled=false;}
    });
    attach(pan,voice,f,node("p","warning","Kişisel veriler kontrol edilmeli; yapay zekâ önerileri kesin bilgi değildir. Gizlilik kontrolü isteği yalnızca sunucuya gönderilir, yeni bir kayıt oluşturmaz."));el.append(pan);
  }
  function localDate(d){const off=d.getTimezoneOffset();return new Date(d.getTime()-off*60000).toISOString().slice(0,16);}
  async function search(el) {
    const panel = section("Görünür ilanları ara");
    const form = create("form", {class:"inline"});
    form.innerHTML = `<label>Başlık, kategori veya konumdan ara<input type="search" name="q" required minlength="2" maxlength="120" placeholder="Örn. kulaklık veya kütüphane"></label><button class="btn primary" type="submit">Ara</button>`;
    const results = create("div", {class:"stack"});
    let pending;
    form.addEventListener("submit", async (event) => {
      event.preventDefault();
      pending?.abort();
      pending = new AbortController();
      const signal = pending.signal;
      clear(results);
      try {
        const q = formValues(form).q.trim();
        if (q.length < 2) throw new Error("En az iki karakter girin.");
        const data = await request("/api/v1/search/reports?q=" + encodeURIComponent(q) + "&limit=30", {signal});
        if (!results.isConnected) return;
        if (!data.length) results.append(empty("Aramana uygun başka bir kullanıcının görünür ilanı bulunamadı."));
        for (const item of data) {
          const row = create("div", {class:"record"});
          const info = create("div");
          attach(info, node("h3", "", item.title), badge(item.reportType),
            node("p", "", `${val(item.category)} • ${val(item.locationText)} • ${dt(item.occurredAt)}`));
          const photo = button("Paylaşılan fotoğrafı gör", () => window.KayipPhotoShare.viewShared({
            report:item, host:el, loadPhoto:loadPrivateImage
          }));
          results.append(attach(row, info, photo));
        }
      } catch (error) {
        if (form.isConnected && error.name !== "AbortError") message(error.message, true);
      }
    });
    attach(panel, form, node("p", "hint", "Arama kendi ilanlarını göstermez. Diğer kullanıcıların özel ayrıntıları paylaşılmaz."));
    attach(el, panel, results);
  }
  function claimInfoRow(title, value) {
    const row = create("div", {class:"details-item"});
    attach(row, node("strong", "", title), node("span", "", val(value)));
    return row;
  }
  async function claimDetail(item, isReceived) {
    if (state.page !== "claims") return;
    const host = $("claim-detail");
    clear(host);
    host.hidden = false;
    attach(host, node("h2", "", "Başvuru ayrıntıları"), node("p", "muted", "Bilgiler yalnızca bu başvurunun yetkili taraflarına gösterilir."));
    const loading = node("p", "muted", "Ayrıntılar yükleniyor...");
    host.append(loading);
    host.scrollIntoView({block:"nearest",behavior:scrollMotion()});
    try {
      const data = await request(`/api/v1/claims/${encodeURIComponent(item.id)}`);
      if (!loading.isConnected) return;
      const ownReports = await request("/api/v1/reports/mine");
      if (!loading.isConnected) return;
      const ownId = isReceived ? data.foundReportId : data.lostReportId;
      const ownReport = ownReports.find(x => x.id === ownId);
      clear(host);
      const details = create("div", {class:"details-grid"});
      attach(details,
        claimInfoRow("Talep numarası", data.id),
        claimInfoRow("Durum", statusNames[data.status] || data.status),
        claimInfoRow("Benim ilgili ilanım", ownReport?.title ?? (ownId || "—")),
        claimInfoRow("Kayıp ilan numarası", data.lostReportId),
        claimInfoRow("Bulunan ilan numarası", data.foundReportId),
        claimInfoRow("Oluşturulma", dt(data.createdAtUtc)),
        claimInfoRow("Karar tarihi", data.reviewedAtUtc ? dt(data.reviewedAtUtc) : "Henüz verilmedi"),
        claimInfoRow("Teslim tarihi", data.deliveredAtUtc ? dt(data.deliveredAtUtc) : "Henüz yapılmadı")
      );
      attach(host, node("h2", "", "Başvuru ayrıntıları"), badge(data.status), details,
        node("p", "warning", "Güvenlik nedeniyle karşı tarafın kişisel iletişim bilgileri bu ekranda açıklanmaz."),
        button("Kapat", () => {clear(host);host.hidden = true;}));
    } catch (error) {
      if (host.isConnected) loading.textContent = "Ayrıntılar yüklenemedi: " + error.message;
    }
  }
  // Step 33.18: claim participants only. Never cache chats in browser storage.
  // All messages are plain text DOM nodes, never innerHTML.
  async function claimConversation(item, isReceived) {
    if (state.page !== "claims") return;
    const host = $("claim-detail");
    clear(host);
    host.hidden = false;
    attach(host,
      node("h2", "", "Güvenli başvuru mesajları"),
      node("p", "muted", "Yalnızca bu sahiplik talebinin iki tarafı görebilir. Telefon, e-posta, kimlik, adres veya ödeme bilgisi paylaşmayın."),
      node("p", "warning", "Mesajlar sahiplik kanıtı değildir. Fiziksel teslim ve sahiplik onayı ayrı işlemlerdir."));
    const loading = node("p", "muted", "Mesajlar yükleniyor...");
    host.append(loading);
    host.scrollIntoView({block:"nearest",behavior:scrollMotion()});
    try {
      const data = await request(`/api/v1/claims/${encodeURIComponent(item.id)}/messages/`);
      if (!loading.isConnected) return;
      clear(host);
      const thread = create("div", {class:"conversation-thread",role:"log"});
      const ownRole = isReceived ? "finder" : "requester";
      for (const m of data.messages) {
        const own = m.senderRole === ownRole;
        const bubble = create("div", {class:"conversation-message" + (own ? " own" : "")});
        attach(bubble,
          node("strong", "", own ? "Ben" : "Karşı taraf"),
          node("p", "", m.body),
          node("small", "muted", dt(m.createdAtUtc)));
        thread.append(bubble);
      }
      if (!data.messages.length)
        thread.append(node("p", "muted", "Bu başvuruda henüz mesaj bulunmuyor."));
      attach(host, node("h2", "", "Güvenli başvuru mesajları"),
        node("p", "muted", "Sadece talebin iki tarafı. Kimlik veya iletişim bilgisi paylaşmayın."),
        thread);
      if (data.canSend) {
        const form = create("form", {class:"conversation-form"});
        const label = node("label", "", "Mesaj (2–500 karakter, tek satır)");
        const field = create("textarea", {
          rows:"2",maxlength:"500",required:"required",
          placeholder:"Örneğin: Kulaklığın ayırt edici özelliğini tarif edebilir misiniz?"
        });
        label.append(field);
        const confirmLabel = create("label", {class:"conversation-confirm"});
        const confirmInput = create("input", {type:"checkbox",required:"required"});
        confirmLabel.append(confirmInput, node("span", "",
          "Mesajı kontrol ettim; kişisel iletişim, kimlik, adres veya ödeme bilgisi paylaşmıyorum."));
        const send = create("button", {type:"submit",class:"btn primary"}, "Mesaj gönder");
        const refresh = button("Yenile", () => claimConversation(item, isReceived));
        form.append(label, confirmLabel, send, refresh);
        form.addEventListener("submit", async e => {
          e.preventDefault();
          if (!confirmInput.checked) return;
          const body = field.value.trim();
          if (body.length < 2 || body.length > 500 || /[\r\n]/.test(body)) {
            message("Mesaj 2-500 karakterlik tek satır olmalı.", true);
            return;
          }
          send.disabled = true;
          try {
            await request(`/api/v1/claims/${encodeURIComponent(item.id)}/messages/`, {
              method:"POST",body:{body,privacyReviewed:true}
            });
            if (form.isConnected) {
              message("Mesaj gönderildi.");
              await claimConversation(item, isReceived);
            }
          } catch(err) {
            if (form.isConnected && err.name !== "AbortError") message(err.message, true);
          } finally { send.disabled = false; }
        });
        host.append(form);
      } else {
        host.append(node("p", "warning",
          "Bu başvuru için mesaj gönderme kapalıdır. Önceki kayıtlar yalnızca yetkili taraflara açıktır."));
      }
      host.append(button("Kapat", () => {clear(host);host.hidden = true;}));
    } catch(err) {
      if (host.isConnected)
        loading.textContent = "Mesajlar gösterilemedi. Başvuru yetkisini ve durumunu kontrol edin.";
    }
  }

  function openHandover(item, receive) {
    if (!window.KayipHandover) throw new Error("Güvenli teslim arayüzü yüklenmedi.");
    const host = $("claim-detail");
    const scope = view.signal;
    const ui = {
      request:(path, options) => request(path, options, scope), create, attach, node, button, message, dt,
      goto:(...args) => { if (!scope.aborted) return goto(...args); },
      isActive: () => !scope.aborted && host.isConnected
    };
    if (receive) window.KayipHandover.openRedeem(host, item, ui);
    else window.KayipHandover.openIssue(host, item, ui);
  }
  async function claims(el) {
    const [sent, received] = await Promise.all([
      request("/api/v1/claims/mine"), request("/api/v1/claims/received")
    ]);
    if (!el.isConnected) return;
    state.sent = sent; state.received = received;
    const details = create("section", {class:"panel claim-details", id:"claim-detail"});
    details.hidden = true;
    el.append(details);
    for (const [heading, items, isReceived] of [
      ["Gönderdiğim başvurular", sent, false],
      ["Bulunan eşyalarım için gelen başvurular", received, true]
    ]) {
      const h=create("div", {class:"section-heading"});
      h.append(node("h2", "", heading)); el.append(h);
      if (!items.length) {el.append(empty("Bu bölümde henüz kayıt yok.")); continue;}
      const list=create("div", {class:"stack"});
      for (const c of items) {
        const row=create("div", {class:"record"}), info=create("div"), actions=create("div", {class:"actions"});
        attach(info,
          node("h3", "", `Sahiplik talebi • ${c.id.slice(0,8)}`),
          badge(c.status),
          node("p", "", `Başvuru: ${dt(c.createdAtUtc)}`),
          node("p", "muted", `Kayıp ilan: ${c.lostReportId.slice(0,8)} · Bulunan ilan: ${c.foundReportId.slice(0,8)}`)
        );
        actions.append(button("Detayları gör", () => claimDetail(c, isReceived)));
        actions.append(button("Güvenli mesajlar", () => claimConversation(c, isReceived)));
        if (!isReceived && c.status === "Pending") actions.append(button("Talebi iptal et", async () => {
          if (!confirm("Bekleyen sahiplik talebini iptal etmek istiyor musun?")) return;
          await request(`/api/v1/claims/${encodeURIComponent(c.id)}/cancel`, {method:"POST"});
          await goto("claims",{focus:true,notice:"Talep iptal edildi."});
        },"danger"));
        if (isReceived && c.status === "Pending") {
          actions.append(button("Reddet", async () => {
            if (!confirm("Sahiplik talebini reddetmek istiyor musun?")) return;
            await request(`/api/v1/claims/${encodeURIComponent(c.id)}/review`, {method:"POST",body:{decision:"Reject",ownershipVerified:false}});
            await goto("claims",{focus:true,notice:"Talep reddedildi."});
          },"danger"));
          actions.append(button("Doğrulamadan sonra onayla", async () => {
            if (!confirm("Sahiplik GERÇEKTEN bağımsız ayırt edici kanıtlarla doğrulandı mı? Eşleşme puanı kanıt değildir.")) return;
            await request(`/api/v1/claims/${encodeURIComponent(c.id)}/review`, {method:"POST",body:{decision:"Approve",ownershipVerified:true}});
            await goto("claims",{focus:true,notice:"Talep onaylandı. Teslim işlemi ayrı bir aşamadır."});
          },"primary"));
        }
        if (c.status === "Approved") {
          if (isReceived) {
            actions.append(button("QR / kod ile teslimi doğrula", () => openHandover(c, true), "primary"));
          } else {
            actions.append(button("Teslim kodu / QR oluştur", () => openHandover(c, false), "primary"));
          }
        }
        attach(row,info,actions);list.append(row);
      }
      el.append(list);
    }
    el.append(node("p", "warning", "Sahiplik yalnızca gerçek ve bağımsız doğrulama sonrası onaylanmalıdır. Teslim kaydı sadece fiziksel teslim gerçekleştikten sonra oluşturulmalıdır."));
  }
  async function privacy(el) {
    const sectionOne = section("Gizlilik ve izinler — hazırlık sürümü");
    const intro = node("p", "muted", "Bu ekran, kişisel veri işleme bilgilendirmesinin taslak arayüzüdür. Henüz hukuken tamamlanmış aydınlatma metni veya kayıtlı onam sistemi değildir.");
    const details = create("div", {class:"details-grid"});
    attach(details,
      claimInfoRow("Hesap verileri", "Ad, e-posta ve güvenli parola özeti"),
      claimInfoRow("İlan verileri", "Açıklama, kategori, konum metni, tarih"),
      claimInfoRow("Fotoğraflar", "Kullanıcı tarafından açıkça yüklenen dosyalar"),
      claimInfoRow("Başvuru mesajları", "Başvurunun iki tarafına açık kısa, kalıcı metin yazışmaları; fotoğraf ve iletişim bilgisi paylaşımı yok"),
      claimInfoRow("Ses / harita", "Özelliklere göre ayrı izin ve erişilebilirlik değerlendirmesi gerekir"),
      claimInfoRow("İsteğe bağlı AI", "Yerel fotoğraf tanıma; açıkça talep edildiğinde ve etkinleştirildiğinde")
    );
    const link=create("a", {href:"./gizlilik-taslagi.html",target:"_blank",rel:"noopener noreferrer",class:"btn secondary"},"Aydınlatma taslağını aç");
    attach(sectionOne,intro,details,link,
      node("p","warning","Onam tercihlerini kaydeden backend henüz eklenmedi. Bu ekranda rıza alınmaz; canlı kullanıcı verisi toplamadan önce gerçek veri sorumlusu, saklama süreleri ve hak başvurusu kanalları belirlenmelidir."));
    el.append(sectionOne);
  }
  $("tab-login").addEventListener("click",()=>setAuth(false));$("tab-register").addEventListener("click",()=>setAuth(true));
  $("login-form").addEventListener("submit",async e=>{e.preventDefault();const f=e.currentTarget;const b=f.querySelector("button[type=submit]");b.disabled=true;try{const v=formValues(f);await signin(v.email,v.password);}catch(err){message(err.message,true);}finally{b.disabled=false;}});
  $("register-form").addEventListener("submit",async e=>{e.preventDefault();const f=e.currentTarget;const b=f.querySelector("button[type=submit]");b.disabled=true;try{const v=formValues(f);if(!confirm("Yeni hesap oluşturulsun mu?"))return;await request("/api/v1/auth/register",{method:"POST",body:v});await signin(v.email,v.password);message("Hesap oluşturuldu; giriş başarılı.");}catch(err){message(err.message,true);}finally{b.disabled=false;}});
  $("notification-bell").addEventListener("click",()=>goto("notifications", {focus:true}));
  $("logout").addEventListener("click", () => {
    logout();
    hideMessage();
    setAuth(false);
    $("login-form").elements.email.focus();
  });
  document.querySelectorAll("[data-page]").forEach(b=>b.addEventListener("click",()=>goto(b.dataset.page, {focus:true})));
})();
