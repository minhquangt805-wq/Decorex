'use strict';
/* The Atelier Editorial revision: intentional page roles, no generic banner. */
const editionWords={atelier:'Everyday atelier',thread:'Thread stories',gift:'Little joys',christmas:'Édition Noël',spring:'Bloom / Spring'};
const threadMark='<svg viewBox="0 0 64 64" aria-hidden="true"><ellipse cx="30" cy="29" rx="24" ry="21"/><path d="M9 20c11 14 30 18 43 19M11 13c10 14 24 22 40 25M17 10c9 16 23 25 35 24M6 31c16 2 25 8 37 15M27 49c11 1 19-3 21-8 3-8-5-11-11-7-6 5-2 19 12 20 5 0 9-1 13-5"/></svg>';
function brandRibbon(){return '<span class="brand-thread">'+threadMark+'</span>'}
function editorialHeader(){
 const el=stage.querySelector('.header');if(!el)return;
 const brand=el.querySelector('.brand'),navigation=el.querySelector('.nav');
 if(brand&&!brand.querySelector('.brand-thread'))brand.insertAdjacentHTML('afterbegin',brandRibbon());
 if(brand)brand.querySelector('span:last-child').textContent=editionWords[theme]||'handmade with heart';
 if(navigation){navigation.querySelectorAll('a').forEach(a=>{a.innerHTML='<span>'+esc(a.textContent)+'</span><svg viewBox="0 0 120 12" preserveAspectRatio="none" aria-hidden="true"><path d="M2 7C22 3 40 10 61 6S98 3 118 7"/></svg>'});}
 const oldLabel=el.querySelector('.tools .label');if(oldLabel&&role==='Guest')oldLabel.textContent='Đăng nhập';
 mountHeaderScene(el);
}
const occasionNotes={
 'ky-niem-hen-ho':{title:'Giữ lại điều đáng nhớ.',short:'Kỷ niệm & hẹn hò',body:'Gửi một món quà nhỏ để kể lại câu chuyện mà hai người cùng đi qua.',art:'winter-gift',tone:'red',preferred:'trai-tim-hoa-hong-3d-kem-hop-qua-47522840347'},
 'ngay-le-8-3-20-10':{title:'Một lời cảm ơn thật ấm.',short:'8/3 & 20/10',body:'Dành cho người phụ nữ bạn trân quý những bông hoa không phai và những lời thương.',art:'spring-sunflower',tone:'rose',preferred:'bo-hoa-len-pastel'},
 'sinh-nhat':{title:'Một ngày chỉ thuộc về bạn.',short:'Sinh nhật',body:'Một món quà nhỏ nhắc người ấy rằng họ luôn được nhớ đến.',art:'winter-bunny',tone:'warm',preferred:'cuu-len-nhung-hoa-tiet-cherry-45872850099'},
 'tot-nghiep':{title:'Một dấu mốc để nhớ.',short:'Tốt nghiệp',body:'Chúc mừng một chặng đường đã hoàn thành, và một hành trình vừa mở ra.',art:'winter-sunflower',tone:'green',preferred:'bup-be-cu-nhan-mac-dong-phuc'},
 'tu-thuong-decor-ban':{title:'Một góc nhỏ của riêng mình.',short:'Tự thưởng / Decor',body:'Dành chút dịu dàng cho chính mình, và một nét màu nhỏ để làm sáng không gian mỗi ngày.',art:'spring-studio',tone:'green',preferred:'chau-sen-da-len'},
 'giang-sinh':{title:'Giáng sinh trong vòng tay.',short:'Giáng sinh',body:'Ánh đèn vàng, tiếng chuông và những món quà len ấm áp dành cho người thương.',art:'winter-gifts',tone:'red',preferred:'hop-qua-noel-cay-thong-len-mini-42687217905'},
 'ngay-cua-me':{title:'Mẹ là người luôn ở đó.',short:'Ngày của Mẹ',body:'Dành cho mẹ những bông hoa không phai và lời cảm ơn thật dịu dàng.',art:'magnolia',tone:'rose',preferred:'chau-lan-ho-diep-moc-len'},
 'ngay-nha-giao':{title:'Gửi lời biết ơn.',short:'Ngày Nhà giáo',body:'Một món quà nhỏ để trân trọng người đã thắp sáng những hành trình học tập.',art:'scarf',tone:'warm',preferred:'bo-huong-duong-handmade-kem-tui-va-thiep-44822085673'},
 'cuoi-hoi':{title:'Cùng nhau, từ hôm nay.',short:'Cưới hỏi',body:'Một dấu mốc đáng nhớ, một lời chúc hạnh phúc được trao bằng tay.',art:'gift',tone:'rose',preferred:'bo-hoa-len-phoi-thu-bong'},
 graduation:{title:'Một dấu mốc để nhớ.',short:'Tốt nghiệp',body:'Chúc mừng một chặng đường đã hoàn thành, và một hành trình vừa mở ra.',art:'winter-sunflower',tone:'warm'},
 birthday:{title:'Một ngày chỉ thuộc về bạn.',short:'Sinh nhật',body:'Một món quà nhỏ nhắc người ấy rằng họ luôn được nhớ đến.',art:'winter-bunny',tone:'rose'},
 valentine:{title:'Điều chưa kịp nói.',short:'Valentine',body:'Gửi lời thương bằng một món đồ được làm bằng tay, không cần phải phô trương.',art:'tulips',tone:'red',preferred:'gio-hoa-len-cao-cap-valentine-28447207257'},
 tet:{title:'Một năm mới dịu dàng.',short:'Tết',body:'Gửi một món quà đến gia đình và những người bạn luôn mong được gặp lại.',art:'spring-gift',tone:'green',preferred:'gio-tre-dung-qua-tet'},
 christmas:{title:'Giáng sinh trong vòng tay.',short:'Giáng sinh',body:'Ánh đèn vàng, tiếng chuông và những món quà len ấm áp dành cho người thương.',art:'winter-gifts',tone:'red'},
 'mothers-day':{title:'Một lời cảm ơn thật ấm.',short:'Ngày của Mẹ',body:'Dành cho mẹ những bông hoa không phai và một chút thời gian dịu dàng.',art:'magnolia',tone:'rose'},
 anniversary:{title:'Giữ lại điều đáng nhớ.',short:'Kỷ niệm',body:'Gửi một món quà nhỏ để kể lại câu chuyện mà hai người đã cùng đi qua.',art:'gift',tone:'warm'}
};
const neutralOccasionArt=['winter-workshop','winter-village','spring-garden','winter-scarf','spring-scarf','yarn-photo','magnolia','spring-studio','winter-gifts','spring-gift','gift','sunflower','tulips','scarf'];
function occasionFallback(i){const all=fixture.occasions||[],o=all[i];if(occasionNotes[o?.slug])return occasionNotes[o.slug].art;const known=new Set(all.map(x=>occasionNotes[x.slug]?.art).filter(Boolean)),unused=neutralOccasionArt.filter(x=>!known.has(x)&&assetMap[x]),unknownRank=all.slice(0,i).filter(x=>!occasionNotes[x.slug]).length;return unused[unknownRank%Math.max(1,unused.length)]||neutralOccasionArt[unknownRank%neutralOccasionArt.length];}
function occasionNote(i){const o=fixture.occasions[i];return {...(occasionNotes[o?.slug]||{short:o?.nameVi||'Dịp đặc biệt',title:'Một món quà thật riêng.',body:'Chọn một món quà thủ công cho khoảnh khắc của bạn.',art:occasionFallback(i),tone:'warm'}),number:String(i+1).padStart(2,'0')};}

const editorialAsset=(n,fallback)=>assetMap[n]?asset(n):(['atelier-custom','atelier-proof','atelier-parcel','atelier-home'].includes(n)?editorialSpecialPlate(n):editorialPlate(n));
let pickedOccasion=0,atelierStep=0;
const actualOccasionArt=new Map();
// Read actual published catalog results for each occasion, never a guessed product/photo.
async function prepareOccasionArtwork(){
 const occasions=fixture.occasions||[], results=await Promise.all(occasions.map(async o=>{
  try {const page=await api('/catalog/products?showroomStock=all&pageSize=30&occasions='+encodeURIComponent(o.slug),'GET',null,false);return [o,Array.isArray(page.items)?page.items:[]]}
  catch {return [o,[]]}
 }));
 const used=new Set();actualOccasionArt.clear();
 for(const [o,items] of results){const preferred=occasionNotes[o.slug]?.preferred;
  const matched=items.filter(p=>p.isPublished===true&&p.kind!=='CustomTemplate'&&typeof p.primaryImageUrl==='string'&&/^\/api\/v1\/media\/[a-f0-9-]+$/i.test(p.primaryImageUrl)&&((p.occasionSlugs||[]).includes(o.slug)||p.occasionSlug===o.slug));
  const chosen=[...matched.filter(p=>p.slug===preferred),...matched].find(p=>!used.has(p.primaryImageUrl));
  if(chosen){used.add(chosen.primaryImageUrl);actualOccasionArt.set(o.slug,{url:chosen.primaryImageUrl,name:chosen.nameVi,slug:chosen.slug})}
 }
}
function occasionArtCaption(i){return actualOccasionArt.has(fixture.occasions[i]?.slug)?'GỢI Ý TỪ BỘ SƯU TẬP':'CẢM HỨNG CHỌN QUÀ';}
function occasionArtAlt(i){return actualOccasionArt.get(fixture.occasions[i]?.slug)?.name||'Hình ảnh cảm hứng cho '+(fixture.occasions[i]?.nameVi||'dịp tặng quà');}

function noelCardHanger(){return `<span class="noel-card-hanger" aria-hidden="true"><svg viewBox="0 0 74 51" fill="none"><path d="M34 2c-8 0-12 5-10 11 2 5 9 7 14 3l3-3c3-5-1-10-7-11Z" stroke="#d8b47b" stroke-width="2.2"/><path d="M31 15l-3 11m10-11 5 10" stroke="#d8b47b" stroke-width="2.1" stroke-linecap="round"/><rect x="22" y="22" width="31" height="9" rx="2" fill="#bf9b65" stroke="#684b29"/><path d="M47 11c3-4 8-2 8 3v4" stroke="#d6b98d" stroke-width="1.6"/><g transform="translate(47 16) rotate(13)"><path d="M0 1h14l-1 14c0 3 3 4 7 5 5 2 5 7 1 10-4 3-12 2-17-1-4-2-5-6-4-11Z" fill="#873842" stroke="#d4a67c" stroke-width="1"/><path d="M-1 0h16v7H-1z" fill="#f1dfbf"/><path d="M1 1v5m3-5v5m3-5v5m3-5v5m3-5v5M3 10l2 2 2-2 2 2 2-2m-8 5 2 2 2-2 2 2 2-2M4 22l3 2 3-1m3 2 3 1" stroke="#f1dfbf" stroke-width="1.05" stroke-linecap="round"/><path d="M15 27c2 1 5 0 6-1" stroke="#d6b98d" stroke-width="1.2" stroke-linecap="round"/></g><path d="M25 29h25" stroke="#f5d6a0" stroke-width="1" opacity=".8"/></svg></span>`}
function editorialOccasions(){
 if(!fixture.occasions.length)return "<main class=\"wrap page\"><h1>Chưa có dịp được công bố.</h1></main>";
 const i=Math.max(0,Math.min(fixture.occasions.length-1,pickedOccasion)),o=fixture.occasions[i],notes=occasionNote(i);pickedOccasion=i;
 return `<main id="main" class="page editorial-occasions"><div class="occasion-opening"><div><span class="eyebrow">DECOREX · THE GIFT FINDER</span><h1>Hôm nay, <em>gửi quà <br>cho ai?</em></h1></div><p>Không phải dịp nào cũng cần cùng một món quà. Hãy bắt đầu từ khoảnh khắc mà bạn muốn ghi nhớ.</p></div>
 <section class="occasion-book" aria-label="Chọn dịp tặng quà">
 <div class="noel-reel-intro"><span class="noel-kicker">CHỌN KHOẢNH KHẮC</span><span class="noel-reel-count" id="occasionReelCount">${String(i+1).padStart(2,'0')} / ${String(fixture.occasions.length).padStart(2,'0')}</span></div><div class="noel-reel-wrap"><svg class="noel-reel-ribbon" viewBox="0 0 1000 170" preserveAspectRatio="none" aria-hidden="true"><path d="M-20 8 Q500 68 1020 8" stroke="#4c2029" stroke-width="14" fill="none"/><path d="M-20 8 Q500 68 1020 8" stroke="#a34a55" stroke-width="8" fill="none"/><path d="M-20 8 Q500 68 1020 8" stroke="#d49a84" stroke-width="1.6" stroke-dasharray="2 5" fill="none"/></svg><div class="occasion-index noel-reel-index ${fixture.occasions.length>7?'noel-reel-many':''}" style="--reel-count:${fixture.occasions.length}" role="group" aria-label="Các dịp">${fixture.occasions.map((x,j)=>{const d=j-(fixture.occasions.length-1)/2;return `<button data-action="editorial-occasion" data-index="${j}" aria-haspopup="dialog" data-tone="${esc(occasionNote(j).tone)}" aria-pressed="${i===j}" style="--reel-lift:${Math.min(38,d*d*4)}px;--reel-angle:${Math.max(-5,Math.min(5,-d*1.6))}deg">${noelCardHanger()}<span class="noel-card-index" aria-hidden="true"><span><i>DX /</i> ${String(j+1).padStart(2,'0')}</span><small><svg class="noel-card-snowstitch" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2v20M3.34 7l17.32 10M3.34 17l17.32-10M12 6l-3-2m3 2 3-2m-3 14-3 2m3-2 3 2M6.8 9l-.3-3.6M6.8 9l-3.1 1.7m13.5 4.3 3.1-1.7m-3.1 1.7.3 3.6M6.8 15l-3.1-1.7m3.1 1.7-.3 3.6m10.7-9.6.3-3.6m-.3 3.6 3.1 1.7" fill="none" stroke="currentColor" stroke-width="1.15" stroke-linecap="round"/></svg>DECOREX<br>GIFT ARCHIVE / NOËL</small></span><div class="noel-reel-photo"><img src="${occasionPicture(j)}" alt="" loading="lazy">${actualOccasionArt.has(x.slug)?'':'<small class="noel-reel-inspiration">Cảm hứng</small>'}</div><strong>${esc(x.nameVi)}</strong></button>`}).join('')}</div></div><div class="noel-reel-controls"><button type="button" data-action="editorial-occasion" data-index="${(i-1+fixture.occasions.length)%fixture.occasions.length}" id="occasionPrev" aria-label="Dịp trước" ${fixture.occasions.length<2?'disabled':''}>←</button><span>Kéo ngang hoặc dùng hai nút để chọn dịp</span><button type="button" data-action="editorial-occasion" data-index="${(i+1)%fixture.occasions.length}" id="occasionNext" aria-label="Dịp sau" ${fixture.occasions.length<2?'disabled':''}>→</button></div>

 </section><section class="occasion-end"><span>Chưa tìm được món phù hợp?</span><h2>Để tiệm làm một món dành riêng cho bạn.</h2>${link('/custom-design','Gửi ý tưởng của bạn','btn')}</section></main>`;
}
/* Curve-carousel: one real, accessible button per occasion. A periodic coordinate
   system wraps positions without cloning product images or accessibility nodes. */
let occasionReelMotion=null,occasionInspector=null;const reelMotionMedia=matchMedia('(prefers-reduced-motion: reduce)');
function reelReduced(){return document.body.classList.contains('no-motion')||reelMotionMedia.matches;}
function reelWrap(v,cycle){return ((v+cycle/2)%cycle+cycle)%cycle-cycle/2;}
function reelIndex(n,count){return ((n%count)+count)%count;}
function reelMoveTo(m,to){m.target=to;m.moveFrom=m.offset;m.moveElapsed=0;m.moveDuration=Math.max(.48,Math.min(1.12,.64*Math.abs(to-m.offset)/m.step));m.velocity=0;m.pauseUntil=performance.now()+1800;}
function centerReelItem(i){const m=occasionReelMotion;if(!m||!m.rail.isConnected||!m.active)return false;const cycle=m.step*m.buttons.length;m.queue.length=0;reelMoveTo(m,m.offset+reelWrap(i*m.step-m.offset,cycle));return true;}
// Each arrow click is a circular physical one-step command, never a jump to a stale absolute index.
function reelAdvance(m,direction){const count=m.buttons.length;if(count<2)return;if(!m.active){selectEditorialOccasion(reelIndex(pickedOccasion+direction,count));return}
 if(m.target!==null){if(m.queue.length<count*3)m.queue.push(direction);return}
 const from=Math.round(m.offset/m.step),next=from+direction;selectEditorialOccasion(reelIndex(next,count),false);reelMoveTo(m,next*m.step);
}
function reelComplete(m){if(m.queue.length){const direction=m.queue.shift(),next=Math.round(m.offset/m.step)+direction;selectEditorialOccasion(reelIndex(next,m.buttons.length),false);reelMoveTo(m,next*m.step)}else{m.target=null;m.pauseUntil=performance.now()+1800;selectEditorialOccasion(reelIndex(Math.round(m.offset/m.step),m.buttons.length),false)}}

function mountOccasionReel(){
 const rail=$('.noel-reel-index');if(!rail||occasionReelMotion?.rail===rail)return;
 if(occasionReelMotion){occasionReelMotion.abort.abort();cancelAnimationFrame(occasionReelMotion.frame)}
 const buttons=[...rail.querySelectorAll('button[data-action="editorial-occasion"]')];if(!buttons.length)return;
 const m={rail,buttons,abort:new AbortController(),frame:0,active:false,offset:0,target:null,queue:[],moveFrom:0,moveElapsed:0,moveDuration:.64,velocity:0,step:190,last:0,width:0,hover:false,focus:false,drag:null,pauseUntil:0,suppressClickUntil:0};occasionReelMotion=m;
 const on=(el,type,fn,opts={})=>el.addEventListener(type,fn,{...opts,signal:m.abort.signal});
 function reelDimensions(w){const mobile=w<700,base=mobile?Math.min(228,Math.max(160,w*.65)):Math.min(296,Math.max(238,w*.215)),grow=mobile?24:38,max=base+grow,step=Math.max(max+(mobile?32:42),(w+max*2+50)/buttons.length);return {mobile,base,grow,max,step,aspect:mobile?1.10:1.06}}
 function setup(w){const dim=reelDimensions(w),newStep=dim.step;const active=!reelReduced()&&buttons.length>=3,changed=m.width!==w||m.active!==active;if(changed){m.offset=m.width&&m.active?m.offset/m.step*newStep:pickedOccasion*newStep;m.step=newStep;m.width=w;m.target=null;m.queue.length=0;rail.style.setProperty('--reel-rail-h',(Math.ceil(dim.max*dim.aspect+150))+'px');rail.style.setProperty('--reel-static-w',Math.round(dim.base)+'px')}m.active=active;if(changed)rail.classList.toggle('reel-motion',m.active);if(!m.active){if(!changed)return false;rail.classList.remove('reel-dragging');for(const b of buttons){b.style.removeProperty('--reel-x');b.style.removeProperty('--reel-y');b.style.removeProperty('--reel-card-w');b.style.removeProperty('--reel-card-h');b.style.removeProperty('--reel-tilt');b.style.removeProperty('--reel-perspective');b.style.removeProperty('--reel-depth');b.style.removeProperty('--reel-visibility');b.removeAttribute('tabindex')}return false}if(changed||m.selectedIndex!==pickedOccasion){m.selectedIndex=pickedOccasion;buttons.forEach((b,j)=>{b.tabIndex=j===pickedOccasion?0:-1})}return true;}
 function paint(){const w=rail.clientWidth;if(!w)return;const dim=reelDimensions(w),mobile=dim.mobile,half=w/2,cycle=m.step*buttons.length;for(let i=0;i<buttons.length;i++){const b=buttons[i],raw=reelWrap(i*m.step-m.offset,cycle),d=Math.min(1,Math.abs(raw)/Math.max(half,1)),x=raw*(1+.075*d*d),cw=dim.base+dim.grow*d*d,ch=cw*dim.aspect,y=(mobile?31:35)+(mobile?13:19)*(1-d*d);b.style.setProperty('--reel-x',x+'px');b.style.setProperty('--reel-y',y+'px');b.style.setProperty('--reel-card-w',cw+'px');b.style.setProperty('--reel-card-h',ch+'px');b.style.setProperty('--reel-tilt',(-Math.sign(raw)*d*1.1)+'deg');b.style.setProperty('--reel-perspective',(-Math.sign(raw)*d*12)+'deg');b.style.setProperty('--reel-depth',String(10-Math.round(d*8)));b.style.setProperty('--reel-visibility','visible');}}
 function frame(t){if(!rail.isConnected||occasionReelMotion!==m){m.abort.abort();return}const dt=m.last?Math.min(.05,Math.max(0,(t-m.last)/1000)):0;m.last=t;if(m.inspecting){m.frame=requestAnimationFrame(frame);return}const w=rail.clientWidth;if(!w){m.frame=requestAnimationFrame(frame);return}if(setup(w)){
  if(!m.drag&&!m.inspecting){if(m.target!==null){m.moveElapsed+=dt;const progress=Math.min(1,m.moveElapsed/m.moveDuration),ease=(1-Math.cos(Math.PI*progress))/2;m.offset=m.moveFrom+(m.target-m.moveFrom)*ease;if(progress>=1){m.offset=m.target;reelComplete(m)}}else if(Math.abs(m.velocity)>5){m.offset+=m.velocity*dt;m.velocity*=Math.exp(-4.6*dt);}else if(!m.hover&&!m.focus&&t>m.pauseUntil&&!document.hidden)m.offset+=(w<700?30:50)*dt;}
  if(m.target===null&&!m.inspecting){const index=reelIndex(Math.round(m.offset/m.step),buttons.length);if(index!==pickedOccasion)selectEditorialOccasion(index,false)}
  if(Math.abs(m.offset)>m.step*buttons.length*100){const n=Math.trunc(m.offset/(m.step*buttons.length))*m.step*buttons.length;m.offset-=n;if(m.target!==null){m.target-=n;m.moveFrom-=n}}paint();
 }m.frame=requestAnimationFrame(frame);}
 function stopDrag(e){if(!m.drag)return;const d=m.drag;m.drag=null;try{if(rail.hasPointerCapture(d.id))rail.releasePointerCapture(d.id)}catch{}if(d.moved){m.velocity=performance.now()-d.lastT>130?0:Math.max(-950,Math.min(950,d.velocity));m.suppressClickUntil=performance.now()+400;m.pauseUntil=performance.now()+1800;}else m.velocity=0;m.drag=null;rail.classList.remove('reel-dragging');}
 on(rail,'pointerenter',()=>m.hover=true);on(rail,'pointerleave',()=>m.hover=false);
 on(rail,'focusin',e=>{m.focus=true;const b=e.target.closest('button[data-index]');if(b&&m.active&&!m.drag&&!m.inspecting&&!m.restoringFocus)centerReelItem(+b.dataset.index)});on(rail,'focusout',()=>queueMicrotask(()=>m.focus=rail.contains(document.activeElement)));
 on(rail,'pointerdown',e=>{if(!m.active||e.button!==0||!e.isPrimary)return;m.target=null;m.queue.length=0;m.velocity=0;m.drag={id:e.pointerId,startX:e.clientX,startY:e.clientY,lastX:e.clientX,lastT:performance.now(),velocity:0,moved:false};});
 on(rail,'pointermove',e=>{const d=m.drag;if(!d||d.id!==e.pointerId)return;const dx=e.clientX-d.startX,dy=e.clientY-d.startY;if(!d.moved){if(Math.abs(dy)>8&&Math.abs(dy)>Math.abs(dx)){stopDrag(e);return}if(Math.abs(dx)<8)return;d.moved=true;try{rail.setPointerCapture(e.pointerId)}catch{}rail.classList.add('reel-dragging')}
  e.preventDefault();const now=performance.now(),delta=e.clientX-d.lastX,elapsed=Math.max(10,now-d.lastT);m.offset-=delta*.95;d.velocity=.65*d.velocity+.35*(-delta/elapsed*1000);d.lastX=e.clientX;d.lastT=now;paint();},{passive:false});
 on(rail,'pointerup',stopDrag);on(rail,'pointercancel',stopDrag);on(rail,'lostpointercapture',stopDrag);
 on(rail,'click',e=>{const b=e.target.closest('button[data-action="editorial-occasion"]');if(!b)return;e.preventDefault();e.stopImmediatePropagation();if(performance.now()<m.suppressClickUntil)return;openOccasionInspector(+b.dataset.index,b,m);},{capture:true});
 on(rail,'keydown',e=>{const b=e.target.closest('button[data-index]');if(!b||!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;e.preventDefault();const i=e.key==='Home'?0:e.key==='End'?buttons.length-1:reelIndex(+b.dataset.index+(e.key==='ArrowRight'?1:-1),buttons.length);selectEditorialOccasion(i);buttons[i].focus({preventScroll:true});});
 for(const [id,direction] of [['#occasionPrev',-1],['#occasionNext',1]]){const arrow=$(id);if(arrow)on(arrow,'click',e=>{e.preventDefault();e.stopPropagation();reelAdvance(m,direction)},{capture:true})}
 m.frame=requestAnimationFrame(frame);
}
function selectEditorialOccasion(i,center=true){
 const o=fixture.occasions[i];if(!o)return;
 pickedOccasion=i;$$(".occasion-index button").forEach((b,j)=>b.setAttribute("aria-pressed",String(i===j)));
 const count=$("#occasionReelCount"),prev=$("#occasionPrev"),next=$("#occasionNext");if(count)count.textContent=String(i+1).padStart(2,"0")+" / "+String(fixture.occasions.length).padStart(2,"0");if(prev){prev.dataset.index=String(reelIndex(i-1,fixture.occasions.length));prev.disabled=fixture.occasions.length<2}if(next){next.dataset.index=String(reelIndex(i+1,fixture.occasions.length));next.disabled=fixture.occasions.length<2}
 const rail=$(".noel-reel-index"),active=rail?.querySelector("[aria-pressed=true]");if(center&&!centerReelItem(i)&&rail&&active&&rail.scrollWidth>rail.clientWidth){const rr=rail.getBoundingClientRect(),ar=active.getBoundingClientRect();rail.scrollTo({left:rail.scrollLeft+ar.left-rr.left-(rr.width-ar.width)/2,behavior:reelReduced()?"instant":"smooth"})}
}
function inspectorDelta(source,target){const dx=source.left+source.width/2-target.left-target.width/2,dy=source.top+source.height/2-target.top-target.height/2,sx=Math.max(.15,source.width/Math.max(target.width,1)),sy=Math.max(.15,source.height/Math.max(target.height,1));return "translate("+dx+"px,"+dy+"px) scale("+sx+","+sy+")"}
function inspectorFlight(state,card,from,to,duration,easing,finished){
 // Independent fixed foreground layer, not clipped by the scrollable dialog. Only transform animates.
 const base=card.getBoundingClientRect();state.animation?.cancel();state.flight?.remove();
 const flight=card.cloneNode(true);flight.classList.add("noel-inspect-flight");flight.setAttribute("aria-hidden","true");flight.style.cssText="left:"+base.left+"px;top:"+base.top+"px;width:"+base.width+"px;height:"+base.height+"px;";overlay.append(flight);card.style.visibility="hidden";state.flight=flight;
 state.animation=flight.animate([{transform:inspectorDelta(from,base)},{transform:inspectorDelta(to,base)}],{duration,easing,fill:"both"});
 state.animation.finished.then(()=>{if(occasionInspector!==state||state.flight!==flight)return;finished(flight)}).catch(()=>{});
}
function openOccasionInspector(i,button,m){
 const o=fixture.occasions[i];if(!o||!button?.isConnected||occasionInspector)return;const n=occasionNote(i),source=button.getBoundingClientRect();closeDrawer();m.inspecting=true;m.target=null;m.queue.length=0;m.velocity=0;m.drag=null;selectEditorialOccasion(i,false);activeDrawer="occasion-inspector";occasionInspector={m,button,phase:m.offset,closing:false};
 overlay.innerHTML=`<div class="noel-inspector-backdrop" data-reel-close aria-hidden="true"></div><section class="noel-occasion-inspector" role="dialog" aria-modal="true" aria-labelledby="occasionName" aria-describedby="occasionBody"><button type="button" class="noel-inspector-close" data-reel-close aria-label="Đóng phần xem dịp">×</button><div class="noel-inspect-card" data-tone="${esc(n.tone)}">${noelCardHanger()}<span class="noel-card-index" aria-hidden="true"><span><i>DX /</i> ${String(i+1).padStart(2,"0")}</span><small><svg class="noel-card-snowstitch" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2v20M3.34 7l17.32 10M3.34 17l17.32-10M12 6l-3-2m3 2 3-2m-3 14-3 2m3-2 3 2M6.8 9l-.3-3.6M6.8 9l-3.1 1.7m13.5 4.3 3.1-1.7m-3.1 1.7.3 3.6M6.8 15l-3.1-1.7m3.1 1.7-.3 3.6m10.7-9.6.3-3.6m-.3 3.6 3.1 1.7" fill="none" stroke="currentColor" stroke-width="1.15" stroke-linecap="round"/></svg>DECOREX<br>GIFT ARCHIVE / NOËL</small></span><div class="noel-inspect-image"><img src="${occasionPicture(i)}" alt="${esc(o.nameVi)}">${actualOccasionArt.has(o.slug)?"":'<small class="noel-reel-inspiration">Cảm hứng</small>'}</div><strong>${esc(o.nameVi)}</strong></div><div class="noel-inspect-label"><span class="noel-kicker">DECOREX · THE GIFT FINDER / N° ${String(i+1).padStart(2,"0")}</span><h2 id="occasionName">${esc(o.nameVi)}</h2><p id="occasionTitle" class="noel-inspect-title">${esc(n.title)}</p><p id="occasionBody">${esc(n.body)}</p><a class="btn noel-inspect-cta" id="occasionLink" href="#/products?occasion=${encodeURIComponent(o.slug)}">Xem quà cho dịp này <span aria-hidden="true">→</span></a></div></section>`;
 document.body.style.overflow="hidden";document.body.classList.add("occasion-inspecting");stage.inert=true;const dialog=overlay.querySelector(".noel-occasion-inspector"),card=dialog.querySelector(".noel-inspect-card");dialog.querySelector(".noel-inspector-close").focus({preventScroll:true});
 if(!reelReduced()&&card.animate){const state=occasionInspector,target=card.getBoundingClientRect();inspectorFlight(state,card,source,target,465,"cubic-bezier(.2,.75,.2,1)",flight=>{if(state.closing)return;card.style.visibility="";flight.remove();state.flight=null;state.animation=null})}
}
const noelBeforeInspectorClose=closeDrawer;
closeDrawer=function(){const old=occasionInspector;occasionInspector=null;if(old){old.animation?.cancel();old.flight?.remove();document.body.classList.remove("occasion-inspecting");stage.inert=false;old.m.inspecting=false;old.m.pauseUntil=performance.now()+350;old.m.restoringFocus=true}noelBeforeInspectorClose();if(old){if(old.button.isConnected&&path()==="/occasions"){old.button.focus({preventScroll:true});old.m.focus=old.button.matches(":focus-visible")}old.m.restoringFocus=false}}
function closeOccasionInspector(){
 const old=occasionInspector;if(!old||old.closing)return;old.closing=true;const card=overlay.querySelector(".noel-occasion-inspector .noel-inspect-card"),dialog=overlay.querySelector(".noel-occasion-inspector"),backdrop=overlay.querySelector(".noel-inspector-backdrop");
 if(reelReduced()||!card?.animate||!old.button.isConnected){closeDrawer();return}
 // If X is clicked mid-lift, reverse from its *current* screen rectangle, with no cancel-to-end jump.
 const from=old.flight?old.flight.getBoundingClientRect():card.getBoundingClientRect(),to=old.button.getBoundingClientRect();
 inspectorFlight(old,card,from,to,410,"cubic-bezier(.4,0,.2,1)",flight=>{
  // The card has reached its original frozen rail coordinates before we dismiss the backdrop.
  const fades=[dialog,backdrop,flight].map(el=>el.animate([{opacity:1},{opacity:0}],{duration:135,easing:"ease-out",fill:"both"}).finished.catch(()=>{}));
  Promise.all(fades).then(()=>{if(occasionInspector===old)closeDrawer()})
 });
}
overlay.addEventListener("click",e=>{if(!occasionInspector)return;if(e.target.closest("[data-reel-close]")){e.preventDefault();e.stopPropagation();closeOccasionInspector()}});
document.addEventListener("keydown",e=>{if(!occasionInspector)return;if(e.key==="Escape"){e.preventDefault();e.stopImmediatePropagation();closeOccasionInspector();return}if(e.key==="Tab"){const nodes=[...overlay.querySelectorAll(".noel-occasion-inspector button,.noel-occasion-inspector a[href]")].filter(b=>!b.disabled);if(!nodes.length)return;const first=nodes[0],last=nodes[nodes.length-1];if(e.shiftKey&&document.activeElement===first){e.preventDefault();last.focus()}else if(!e.shiftKey&&document.activeElement===last){e.preventDefault();first.focus()}}},true);

const ateliers=[
 {title:'Kể một câu chuyện.',label:'Gửi ý tưởng',body:'Mô tả người nhận, hình dáng, màu sắc và ngân sách mong muốn. Có thể gửi ảnh tham khảo qua tài khoản.',art:'atelier-letter',fallback:'magnolia'},
 {title:'Chọn điều thật riêng.',label:'Duyệt mẫu & báo giá',body:'Tiệm gửi đề xuất, báo giá và thời gian dự kiến. Bạn xác nhận trước khi người thợ bắt đầu.',art:'atelier-proof',fallback:'spring-studio'},
 {title:'Đón món quà thành hình.',label:'Theo dõi thành phẩm',body:'Xem tiến độ, trao đổi và kiểm tra ảnh thành phẩm ngay trong không gian riêng của bạn.',art:'atelier-parcel',fallback:'bunny'}
];
function editorialCustom(){
 const i=Math.max(0,Math.min(2,atelierStep)),a=ateliers[i];
 const primary=theme==='christmas'?'winter-gifts':'atelier-custom';
 const fallback=theme==='christmas'?'winter-workshop':theme==='spring'?'spring-studio':'magnolia';
 return `<main id="main" class="page editorial-custom">
 <section class="custom-letter-hero"><div class="custom-letter-copy"><span class="eyebrow">THE DECOREX COMMISSION</span><h1>Một món quà.<br>Một câu chuyện.</h1><p>Không phải lấy từ kệ có sẵn, mà được làm từ ý tưởng, kỷ niệm và những điều chỉ bạn biết.</p>${btn('Bắt đầu gửi yêu cầu','new-custom','primary')}<p class="letter-hand">Từ tiệm, với yêu thương.</p></div><div class="custom-letter-art"><img src="${editorialAsset(primary,fallback)}" alt="Cảm hứng quà len thủ công theo mùa"><div class="letter-stamp"><span>DECOREX</span><svg viewBox="0 0 64 64" aria-hidden="true"><path d="M32 52C18 38 4 27 10 16 17 4 29 12 32 18c3-6 15-14 22-2 6 11-8 22-22 36Z"/></svg><span>HANDMADE</span></div></div></section>
 <section class="atelier-process"><div class="atelier-process-head"><span class="eyebrow">TỪ Ý TƯỞNG ĐẾN THÀNH PHẨM</span><h2>Ba nhịp làm nên món quà.</h2></div>
 <div class="atelier-rail" role="group" aria-label="Các công đoạn">${yarnRail(i)}<div class="atelier-yarn-orbit" aria-hidden="true"><div class="real-yarn-ball"></div></div>${ateliers.map((x,j)=>`<button data-action="atelier-step" data-index="${j}" aria-pressed="${i===j}"><span class="atelier-knot">${j+1}</span><span>${x.label}</span></button>`).join('')}</div>
 <article class="atelier-process-detail" id="atelierDetail"><div class="atelier-stage-photo"><img id="atelierPhoto" src="${atelierPicture(i)}" alt="${esc(a.label)}"></div><div class="atelier-stage-copy"><span class="eyebrow" id="atelierLabel">${a.label}</span><h3 id="atelierTitle">${a.title}</h3><p id="atelierBody">${a.body}</p><div class="atelier-stage-controls"><button class="btn secondary" data-action="atelier-prev" aria-label="Công đoạn trước" ${i===0?'disabled':''}>‹ Trước</button><button class="btn secondary" data-action="atelier-next" ${i===2?'disabled':''}>Tiếp theo ›</button></div></div></article>
 </section><section class="atelier-finish"><p>Đã sẵn sàng kể câu chuyện của bạn?</p><h2>Tiệm sẽ lắng nghe.</h2>${btn('Gửi yêu cầu thiết kế','new-custom')}</section></main>`;
}
function selectAtelier(i){
 if(!ateliers[i]||!$('#atelierDetail'))return;atelierStep=i;const a=ateliers[i],photo=$('#atelierPhoto');photo.src=atelierPicture(i);photo.alt=a.label;$('#atelierLabel').textContent=a.label;$('#atelierTitle').textContent=a.title;$('#atelierBody').textContent=a.body;
 $$('.atelier-rail button').forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));requestAtelierMotion();
 $('[data-action=atelier-prev]').disabled=i===0;$('[data-action=atelier-next]').disabled=i===2;
 const el=$('#atelierDetail');$('.atelier-rail')?.style.setProperty('--selected-knot',String(i));el.classList.remove('atelier-reveal');void el.offsetWidth;el.classList.add('atelier-reveal');
}
function editorialAbout(){
 const src=theme==='christmas'?'winter-workshop':theme==='spring'?'spring-garden':'magnolia';
 return `<main id="main" class="page editorial-about"><section class="about-type"><span class="eyebrow">THE ART OF MAKING SLOWLY</span><h1>Được làm<br>chậm rãi.</h1><div class="about-note"><p>Decorex là một ý tưởng về món quà thủ công: dành thời gian để làm nên điều có ý nghĩa, thay vì những sản phẩm giống hệt nhau.</p><a href="#/custom-design" class="editorial-link">Cùng tạo một món quà</a></div></section><section class="about-photo"><img src="${asset(src)}" alt="Không gian làm len và gói quà thủ công"><span>THE LITTLE ATELIER</span></section><section class="about-manifesto"><span class="eyebrow">Mỗi sợi len có một hành trình</span><h2>Không vội.<br>Không đại trà.</h2><div><p>Ý tưởng, chất liệu, màu sắc và sự tỉ mỉ là những gì làm mỗi món đồ trở nên đặc biệt.</p><p>Mỗi món quà len là một cách gửi đi sự quan tâm.</p>${link('/products','Khám phá bộ sưu tập','btn')}</div></section></main>`;
}
function editorialPolicies(){const policies=liveCache?.publicPolicies||[];return `<main id="main" class="page editorial-policy wrap"><header><span class="eyebrow">DECOREX / TRỢ GIÚP</span><h1>Những điều cần biết.</h1><p>Thông tin chính sách được công bố bởi cửa hàng.</p></header><div class="policy-index">${policies.filter(p=>p.isPublished).map(p=>`<details><summary>${esc(p.titleVi)}</summary><div class="policy-content" style="white-space:pre-wrap">${esc(p.contentVi||'')}</div></details>`).join('')||'<p>Chưa có chính sách được công bố. Vui lòng liên hệ cửa hàng trước khi đặt mua.</p>'}</div></main>`}
function editorialDecorate(route,changed){
 editorialHeader();
 const main=stage.querySelector('main');if(!main)return;
 seasonalAtmosphere(main,route,changed);if(route==='/occasions'){mountOccasionReel();}
 if(route==='/custom-design') { $('.atelier-rail')?.style.setProperty('--selected-knot',String(atelierStep));atelierSmooth=atelierStep/2;requestAtelierMotion(); }
 if(route.startsWith('/products')){
   main.classList.add('catalog-editorial');
   const h=main.querySelector('.heading-space');if(h){h.classList.remove('experience-title');h.classList.add('catalog-chapter');h.querySelector('.experience-title-art')?.remove();h.querySelector('.experience-edition')?.remove();const n=typeof liveCatalog!=='undefined'?liveCatalog.totalCount:main.querySelectorAll('.product').length;h.insertAdjacentHTML('beforeend',`<div class="catalog-side"><span>${esc(editionWords[theme])}</span><strong>${String(n).padStart(2,'0')}</strong><small>MÓN QUÀ</small></div>`)}
 }
 if(route==='/checkout'&&main.querySelector('.checkout')){
   main.classList.add('receipt-checkout');const h=main.querySelector('.heading-space');if(h){h.classList.remove('experience-title');h.classList.add('checkout-chapter');h.querySelector('.experience-title-art')?.remove();h.querySelector('.experience-edition')?.remove()}
 }
 if(main.classList.contains('dashboard')){
   main.classList.add('workspace-editorial');if(theme==='christmas'&&assetMap['noel-box-base']&&main.querySelector('.welcome')&&!main.querySelector('[data-action=noel-replay]'))main.querySelector('.welcome').insertAdjacentHTML('beforeend','<button class="btn secondary" data-action="noel-replay">✦ Xem lại màn mở quà</button>');if(route.startsWith('/seller')||route.startsWith('/owner'))main.classList.add('workspace-ledger')
 }
}

/* Original illustrated stationery plates, inspired by analogue gift notes.
   Each is composed for one occasion; never repeat the hero photograph. */
function editorialPlate(kind){
 const palettes={ 'occasion-graduation':['#e6d5a8','#a06831','#6b743c','#cba256'],'occasion-birthday':['#f0d7cc','#a85157','#777b63','#d19b5d'],'occasion-valentine':['#e0b6ae','#8a393e','#536b4d','#ebd1a2'],'occasion-tet':['#ead8b5','#ad3c35','#48654c','#d5a34b'],'atelier-letter':['#ead8bd','#94464b','#45624d','#b78c53'],'atelier-spring':['#e8dfc8','#c38188','#829862','#d0a55b']};
 const q=palettes[kind]||palettes['atelier-letter'],[paper,red,green,gold]=q;
 const defs=`<defs><filter id="grain"><feTurbulence type="fractalNoise" baseFrequency=".64" numOctaves="3" seed="15"/><feColorMatrix type="saturate" values="0"/><feComponentTransfer><feFuncA type="linear" slope=".13"/></feComponentTransfer><feBlend in="SourceGraphic" mode="multiply"/></filter><filter id="shadow"><feDropShadow dx="4" dy="8" stdDeviation="7" flood-opacity=".18"/></filter><pattern id="weave" width="12" height="12" patternUnits="userSpaceOnUse"><path d="M0 2Q6 -1 12 2M0 8Q6 5 12 8" fill="none" stroke="#fff8dd" stroke-opacity=".32" stroke-width="1"/></pattern><linearGradient id="silk"><stop stop-color="${red}"/><stop offset=".5" stop-color="#c87c75"/><stop offset="1" stop-color="${red}"/></linearGradient></defs>`;
 const leaf=(x,y,rot=0)=>`<g transform="translate(${x} ${y}) rotate(${rot})"><path d="M0 0C-45-15-45-63 0-75C32-46 37-16 0 0Z" fill="${green}" stroke="#384737" stroke-width="1.2"/><path d="M0-2L0-62M-4-20L-20-39M4-32L15-49" fill="none" stroke="#e0d5a4" stroke-opacity=".6" stroke-width="1.4"/></g>`;
 const bloom=(x,y,scale=1,col=gold)=>`<g transform="translate(${x} ${y}) scale(${scale})">${Array.from({length:10},(_,i)=>`<g transform="rotate(${i*36})"><path d="M0 -6C-28-30-22-60 0-67C24-59 28-29 0-6Z" fill="${col}" stroke="${red}" stroke-opacity=".30" stroke-width="1"/><path d="M0-12Q-7-37 0-58M-6-24L-11-42M6-23L11-42" stroke="#fff9da" stroke-opacity=".65" fill="none" stroke-width="1.4"/></g>`).join('')}<circle r="18" fill="#78513a"/><circle r="13" fill="url(#weave)"/><circle r="9" fill="#9c673c"/></g>`;
 const parcel=(x,y,w,h,rot=0,fill='#bca27e')=>`<g transform="translate(${x} ${y}) rotate(${rot})" filter="url(#shadow)"><path d="M0 0h${w}v${h}H0Z" fill="${fill}" stroke="#947b59" stroke-width="1.3"/><path d="M0 0L${w/2} ${h/2} ${w} 0M0 ${h}L${w/2} ${h/2} ${w} ${h}" fill="none" stroke="#7c6957" stroke-opacity=".3"/><path d="M${w*.44} 0h${w*.12}v${h}h-${w*.12}Z M0 ${h*.44}h${w}v${h*.12}H0Z" fill="url(#silk)"/><path d="M${w/2} ${h*.5}c-50-50-90-12-56 6 27 12 49-7 56-6 30-38 67-38 64-10-3 23-45 25-64 10l-36 50m36-50 31 37" fill="none" stroke="${red}" stroke-width="11" stroke-linecap="round"/></g>`;
 const envelope=(x,y,w,h,rot=0,fill='#f6ebd3')=>`<g transform="translate(${x} ${y}) rotate(${rot})" filter="url(#shadow)"><rect width="${w}" height="${h}" rx="2" fill="${fill}" stroke="#b8a183"/><path d="M0 0L${w/2} ${h*.60} ${w} 0M0 ${h}L${w*.42} ${h*.49}M${w} ${h}L${w*.58} ${h*.49}" stroke="#c0a484" fill="none" stroke-width="1.5"/><circle cx="${w/2}" cy="${h*.6}" r="15" fill="${red}"/><path d="M${w/2-6} ${h*.6}q6-10 12 0l-6 7z" fill="#ecc7ae"/></g>`;
 const thread=(d,w=4)=>`<path d="${d}" fill="none" stroke="url(#silk)" stroke-width="${w}" stroke-linecap="round"/>`;
 let art='';
 if(kind==='occasion-graduation')art=`<g transform="rotate(-11 300 350)"><path d="M300 500Q278 270 230 190M300 500Q350 280 405 150M300 500Q310 300 320 160" fill="none" stroke="${green}" stroke-width="9"/>${leaf(275,330,-48)}${leaf(327,360,45)}${leaf(360,260,58)}${bloom(226,173,.79)}${bloom(340,129,.91)}${bloom(413,206,.72)}<path d="M151 330L300 535L440 345L341 460Z" fill="#f1e4c4" stroke="#b89e7a"/><path d="M180 355L300 535 404 359" fill="#e6cda7" opacity=".55"/>${thread('M286 455q-80-29-70 19t72-14q68-48 83-9t-79 14l-40 60m40-60 48 67',8)}</g><g transform="translate(412 426) rotate(14)" filter="url(#shadow)"><rect width="155" height="72" rx="26" fill="#faf0d9" stroke="#b7a078"/><ellipse cx="153" cy="36" rx="13" ry="31" fill="#d3bf93"/><path d="M75 1V71" stroke="${red}" stroke-width="11"/></g>`;
 else if(kind==='occasion-birthday')art=`${parcel(100,300,230,185,-10,'#dfc3a7')}${parcel(318,208,170,155,13,'#f4e9c8')}<g transform="rotate(-8 420 360)"><ellipse cx="433" cy="390" rx="66" ry="55" fill="#efdcbe" stroke="#977c63"/><ellipse cx="406" cy="404" rx="17" ry="28" fill="#a68566"/><ellipse cx="464" cy="403" rx="17" ry="28" fill="#a68566"/><rect x="387" y="291" rx="40" width="89" height="104" fill="#e6d1ae" stroke="#a88e72"/><ellipse cx="395" cy="290" rx="15" ry="32" fill="#a68566"/><ellipse cx="468" cy="290" rx="15" ry="32" fill="#a68566"/><circle cx="415" cy="329" r="4" fill="#30251e"/><circle cx="449" cy="329" r="4" fill="#30251e"/><ellipse cx="432" cy="348" rx="8" ry="5" fill="#9d6457"/><path d="M405 373Q430 390 456 373" fill="none" stroke="${green}" stroke-width="14"/><path d="M432 386l12 36" stroke="${green}" stroke-width="14"/><path d="M390 290h90v140h-90Z" fill="url(#weave)"/></g><path d="M110 300Q155 200 158 137M290 287Q252 161 284 92" stroke="${red}" stroke-width="1.5" fill="none"/><ellipse cx="155" cy="112" rx="37" ry="51" fill="#be7b81" opacity=".82"/><ellipse cx="284" cy="78" rx="34" ry="45" fill="#d8ad64" opacity=".85"/>`;
 else if(kind==='occasion-valentine')art=`${envelope(155,345,280,164,-12)}${envelope(330,296,154,112,12,'#eac0b2')}<path d="M280 390Q245 250 198 126M320 389Q343 240 401 118" stroke="${green}" fill="none" stroke-width="9"/>${leaf(267,284,-48)}${leaf(337,270,57)}<g transform="translate(197 126) rotate(-23)"><path d="M0 45C-40 25-62-44-34-66 2-43 23-70 39-71 64-16 40 33 0 45Z" fill="#aa4b57" stroke="#793b43"/><path fill="url(#weave)" d="M0 45C-40 25-62-44-34-66 2-43 23-70 39-71 64-16 40 33 0 45Z"/><path d="M0 27Q-8-12-9-48" stroke="#edb0ad" fill="none" stroke-width="3"/></g><g transform="translate(401 118) rotate(25)"><path d="M0 45C-40 25-62-44-34-66 2-43 23-70 39-71 64-16 40 33 0 45Z" fill="#cf7c82" stroke="#9c4f57"/><path fill="url(#weave)" d="M0 45C-40 25-62-44-34-66 2-43 23-70 39-71 64-16 40 33 0 45Z"/></g>${thread('M270 337q-90-65-76-15t82 21q102-70 102-20t-101 20l-42 72m42-72 54 65',7)}`;
 else if(kind==='occasion-tet')art=`${parcel(100,310,250,160,-7,'#e7cba0')}${envelope(370,320,145,110,13,'#b94f45')}${envelope(345,413,150,105,-11,'#b94f45')}<path d="M90 265Q220 210 353 70M185 220L168 103M235 188L356 145M290 130L427 64" fill="none" stroke="#86643c" stroke-width="7" stroke-linecap="round"/>${bloom(168,103,.54,'#e2b24c')}${bloom(241,188,.4,'#e7bd57')}${bloom(353,70,.49,'#e8bc47')}${bloom(356,145,.55,'#e6b64d')}${bloom(427,64,.38,'#efd477')}<path d="M490 250q35 0 30 59t-55 70" stroke="${green}" fill="none" stroke-width="2"/>`;
 else art=`<g transform="translate(84 60) rotate(-7)" filter="url(#shadow)"><rect width="282" height="370" rx="3" fill="#f5ead4" stroke="#c8b18e"/><path d="M30 48H250M30 81H250M30 114H250M30 147H250M30 180H250M30 213H250M30 246H250" stroke="#b7a485" stroke-width="1" opacity=".5"/><path d="M140 235Q138 130 181 112M137 201Q111 153 81 151" stroke="${green}" fill="none" stroke-width="2.6"/>${bloom(181,111,.34)}${bloom(80,151,.27,red)}${leaf(139,190,-35)}</g>${parcel(330,300,190,165,10,'#d6bb97')}<g transform="translate(418 118) rotate(9)"><ellipse rx="60" ry="48" fill="${red}" stroke="#76383f"/><path d="M-56-9Q0-64 56 0M-56 7Q0-27 56 17M-50 25Q0 1 50 31M-19-45L30 38M-35-38L15 45" stroke="#e0aba0" stroke-width="3" fill="none"/><path d="M37 46Q67 135 8 166T-20 247" fill="none" stroke="${red}" stroke-width="3"/></g><path d="M400 221L528 75Q540 64 549 79" fill="none" stroke="#bb9560" stroke-width="7" stroke-linecap="round"/>`;
 let svg=`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 570" width="600" height="570">${defs}<rect width="600" height="570" fill="${paper}"/><rect x="14" y="14" width="572" height="542" rx="1" fill="none" stroke="#80674b" stroke-opacity=".42"/><path d="M14 36H36V14M564 14V36H586M14 534H36V556M564 556V534H586" stroke="#93764e" stroke-width="1.2" fill="none"/><g filter="url(#grain)">${art}</g><path d="M36 28Q66 25 71 53T35 87M565 485Q542 495 550 525T567 541" stroke="${red}" stroke-opacity=".36" fill="none" stroke-width="1.2"/></svg>`;
 return 'data:image/svg+xml;charset=utf-8,'+encodeURIComponent(svg);
}
function editorialSpecialPlate(kind){
 let d='';
 const ribbon='<path d="M-40 480C100 380 350 590 650 420" stroke="#9e4149" fill="none" stroke-width="13" stroke-linecap="round"/>';
 const letter='<g transform="translate(95 81) rotate(-8)"><rect width="278" height="198" rx="3" fill="#faf0d8" stroke="#b9a182"/><path d="M0 0L139 122 278 0M0 198 112 96M278 198 167 96" stroke="#bea988" fill="none" stroke-width="1.7"/><circle cx="139" cy="122" r="18" fill="#9a4e4c"/><path d="M132 118q7-10 14 0l-7 10z" fill="#d9ae97"/></g>';
 const gift='<g transform="translate(165 165) rotate(-8 135 110)"><rect width="270" height="220" fill="#d2b48c" stroke="#a48a67"/><path d="M0 0L135 110 270 0M0 220L135 110 270 220" stroke="#ac916f" fill="none"/><path d="M120 0h30v220h-30zM0 95h270v30H0z" fill="#9e4149"/><path d="M135 110c-86-72-138-7-69 13s69-13 69-13c62-73 120-25 74 9s-74-9-74-9l-49 65m49-65 43 65" stroke="#a7454e" fill="none" stroke-width="13" stroke-linecap="round"/></g>';
 const branch='<path d="M80 390Q192 225 432 70M174 262L96 145M270 190L415 205M335 126L301 48" fill="none" stroke="#6c7652" stroke-width="6" stroke-linecap="round"/>';
 const flower=(x,y,c,sc)=>'<g transform="translate('+x+' '+y+') scale('+sc+')">'+Array.from({length:8},(_,j)=>'<path transform="rotate('+j*45+')" d="M0 0C-22-19-26-46 0-58 25-46 22-19 0 0Z" fill="'+c+'" stroke="#fff0ca" stroke-opacity=".68"/>').join('')+'<circle r="12" fill="#ae8346"/></g>';
 if(kind==='atelier-custom')d=letter+'<g transform="translate(110 115) scale(.88)">'+gift+'</g>'+branch+flower(432,70,'#c37c83',.52)+flower(96,145,'#b75b66',.37)+flower(301,48,'#d7a856',.41)+ribbon;
 else if(kind==='atelier-proof')d='<g transform="translate(55 52) rotate(3)"><rect width="490" height="454" fill="#f8edda" stroke="#b5a187"/><rect x="31" y="29" width="201" height="208" fill="#d9b78d" stroke="#b6a085"/><rect x="257" y="29" width="201" height="208" fill="#b9c5a8" stroke="#a3ac93"/><g transform="translate(35 36)">'+flower(98,97,'#cc9d49',1.04)+'</g><g transform="translate(260 35)">'+flower(99,99,'#be7881',1.04)+'</g><path d="M30 271H460M30 304H460M30 337H460" stroke="#c8b597"/><circle cx="82" cy="391" r="27" fill="#7d9768"/><circle cx="181" cy="391" r="27" fill="#ac6775"/><circle cx="280" cy="391" r="27" fill="#d7a450"/><circle cx="380" cy="391" r="27" fill="#e6d6b8"/></g>';
 else if(kind==='atelier-parcel')d='<g transform="translate(-54 -35) scale(1.2)">'+gift+'</g><g transform="translate(400 320) rotate(17)"><rect width="103" height="138" rx="3" fill="#f2e3bf" stroke="#ad9676"/><circle cx="51" cy="15" r="4" fill="#a88861"/><path d="M51 15Q35-25 17-21" stroke="#8f4549" fill="none"/><path d="M50 90C7 59 30 38 50 60 70 38 94 59 50 90Z" fill="#a14c50"/></g>';
 else d='<g transform="translate(19 -45) scale(1.03)">'+gift+'</g>'+branch+flower(432,70,'#b14c51',.43)+flower(96,145,'#d1a24e',.39)+flower(301,48,'#b14c51',.39)+'<path d="M30 520Q162 410 322 502T600 470" stroke="#9d4046" fill="none" stroke-width="5"/>';
 const svg='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 570"><defs><filter id="paper"><feTurbulence type="fractalNoise" baseFrequency=".72" numOctaves="2" seed="9"/><feColorMatrix type="saturate" values="0"/><feComponentTransfer><feFuncA type="linear" slope=".12"/></feComponentTransfer><feBlend in="SourceGraphic" mode="multiply"/></filter><filter id="soft"><feDropShadow dx="2" dy="5" stdDeviation="6" flood-opacity=".16"/></filter></defs><rect width="600" height="570" fill="#eee0c2"/><rect x="12" y="12" width="576" height="546" fill="none" stroke="#b49a73"/><g filter="url(#soft)">'+d+'</g><rect width="600" height="570" opacity=".05" fill="#a88f68" filter="url(#paper)"/></svg>';
 return 'data:image/svg+xml;charset=utf-8,'+encodeURIComponent(svg)
}

/* Full-bleed seasonal environments. Composition and light, not repeated hero cards.
   Photos are local concept assets, all actions remain in the original UI. */
const seasonalEnvironments={
 christmas:{catalog:['winter-gifts','76% 36%'],occasions:['winter-village','73% 39%'],custom:['winter-workshop','76% 42%'],about:['winter-scarf','78% 45%'],detail:['winter-village','72% 50%'],checkout:['winter-gift','82% 45%'],policy:['winter-gifts','76% 42%'],workspace:['winter-workshop','83% 45%']},
 spring:{catalog:['spring-garden','75% 40%'],occasions:['spring-studio','77% 42%'],custom:['magnolia','76% 48%'],about:['spring-studio','86% 40%'],detail:['spring-garden','75% 45%'],checkout:['spring-gift','82% 42%'],policy:['magnolia','70% 40%'],workspace:['spring-garden','80% 55%']},
 atelier:{catalog:['magnolia','80% 40%'],occasions:['tulips','76% 40%'],custom:['scarf','72% 40%'],about:['gift','80% 50%'],detail:['magnolia','80% 50%'],checkout:['gift','78% 50%'],policy:['tulips','75% 40%'],workspace:['magnolia','80% 50%']},
 thread:{catalog:['spring-studio','82% 45%'],occasions:['tulips','77% 50%'],custom:['winter-workshop','80% 45%'],about:['magnolia','80% 40%'],detail:['spring-garden','75% 45%'],checkout:['gift','80% 55%'],policy:['spring-studio','80% 42%'],workspace:['spring-garden','80% 40%']},
 gift:{catalog:['gift','78% 40%'],occasions:['bunny','78% 45%'],custom:['tulips','80% 40%'],about:['magnolia','80% 40%'],detail:['gift','80% 50%'],checkout:['spring-gift','80% 50%'],policy:['tulips','80% 50%'],workspace:['spring-studio','80% 50%']}
};
function seasonalAtmosphere(main,route,changed){
 if(route==='/' || main.classList.contains('auth-shell')) return;
 const kind=main.classList.contains('dashboard')?'workspace':route.startsWith('/products')?'catalog':route.startsWith('/product/')?'detail':route==='/occasions'?'occasions':route==='/custom-design'?'custom':route==='/about'?'about':route==='/checkout'?'checkout':'policy';
 const [picture,position]=(seasonalEnvironments[theme]||seasonalEnvironments.atelier)[kind];
 main.classList.add('seasonal-world','world-'+kind);main.dataset.world=kind;
 if(changed)main.classList.add('world-arrive');
 const layer=document.createElement('div'); layer.className='world-scene';layer.setAttribute('aria-hidden','true');
 layer.style.setProperty('--world-photo','url("'+asset(picture)+'")');layer.style.setProperty('--world-position',position);
 layer.innerHTML='<div class="world-portrait"></div><div class="world-veil"></div><div class="world-light"></div><div class="world-dust">'+Array.from({length:18},(_,i)=>'<i style="--x:'+((i*37+19)%98)+'%;--y:'+((i*23+7)%94)+'%;--d:'+((i*13)%10)+'s;--t:'+(8+(i*7)%11)+'s;--s:'+(2+i%4)+'px"></i>').join('')+'</div>';
 main.prepend(layer);
 // Different foreground elements move as they enter, rather than moving text while reading.
 if(changed){const targets=main.querySelectorAll('.occasion-book,.atelier-process,.about-photo,.about-manifesto,.atelier-finish,.policy-index,.catalog-editorial .product-grid');targets.forEach(el=>el.classList.add('scroll-reveal','world-reveal'));}
}

const footerEditions={
 christmas:{eyebrow:'ÉDITION NOËL · THE LAST LITTLE LIGHT',line:'Gửi một chút ấm áp.',sub:'Mỗi món quà là một ánh đèn nhỏ dành cho người ta thương.',photo:'winter-village',alternate:'winter-gifts',position:'center 48%',cta:'Tìm món quà mùa đông'},
 spring:{eyebrow:'BLOOM · A GARDEN OF LITTLE JOYS',line:'Hẹn gặp nơi hoa nở.',sub:'Mùa mới, những câu chuyện mới, từng mũi len dịu dàng.',photo:'tulips',alternate:'spring-sunflower',position:'center 49%',cta:'Dạo qua mùa xuân'},
 atelier:{eyebrow:'THE EVERYDAY ATELIER · EST. WITH LOVE',line:'Những điều nhỏ bé.',sub:'Được làm bằng tay. Giữ lại bằng cả trái tim.',photo:'scarf',alternate:'magnolia',position:'center 52%',cta:'Khám phá xưởng nhỏ'},
 thread:{eyebrow:'THREAD STORIES · THE NEXT CHAPTER',line:'Một sợi len, một câu chuyện.',sub:'Cùng dệt thêm những kỷ niệm riêng của bạn.',photo:'magnolia',alternate:'tulips',position:'center 52%',cta:'Tiếp tục câu chuyện'},
 gift:{eyebrow:'GIFT STUDIO · LITTLE THINGS, BIG FEELINGS',line:'Mở một niềm vui.',sub:'Luôn có một món quà để làm ngày hôm nay đặc biệt.',photo:'spring-bunny',alternate:'gift',position:'center 47%',cta:'Tìm một niềm vui'}
};
function seasonalFooter(){
 const f=footerEditions[theme]||footerEditions.atelier,r=path(),k=r.startsWith('/product')?'catalog':r==='/occasions'?'occasions':r==='/custom-design'?'custom':r==='/about'?'about':r==='/checkout'?'checkout':'policy';
 const integratedSanta=theme==='christmas'&&!!assetMap['noel-footer-scene'];
 const background=integratedSanta?'noel-footer-scene':seasonalEnvironments[theme]?.[k]?.[0]===f.photo?f.alternate:f.photo;
 const particles=Array.from({length:14},(_,i)=>'<i style="--x:'+((i*27+9)%98)+'%;--y:'+((i*17+3)%90)+'%;--d:'+((i*13)%9)+'s;--s:'+(3+i%4)+'px"></i>').join('');
 return `<footer class="footer seasonal-footer footer-${theme}${integratedSanta?' footer-integrated-santa':''}" style="--footer-photo:url('${asset(background)}');--footer-position:${f.position}">
 <div class="footer-scene" aria-hidden="true"><div class="footer-scene-image"></div><div class="footer-scene-wash"></div>${theme==='christmas'&&!integratedSanta&&assetMap['santa-plush']?'<img class="footer-santa" src="'+asset('santa-plush')+'" alt="">':''}<div class="footer-glimmer">${particles}</div></div>
 <div class="footer-edition"><div class="footer-invitation"><span class="footer-kicker">${f.eyebrow}</span><h2>${f.line}</h2><p>${f.sub}</p><a href="#/products" class="footer-discover">${f.cta} <span aria-hidden="true">↗</span></a></div><div class="footer-signature" aria-hidden="true"><svg viewBox="0 0 200 200"><defs><path id="footer-round" d="M100,100 m-76,0 a76,76 0 1,1 152,0 a76,76 0 1,1 -152,0"/></defs><text><textPath href="#footer-round">MADE SLOWLY · GIVEN WITH LOVE · </textPath></text><g transform="translate(65 65) scale(1.15)">${threadMark.replace(/<\/?svg[^>]*>/g,'')}</g></svg></div></div>
 <div class="footer-navigation"><div class="footer-identity"><a class="footer-wordmark" href="#/">DECOREX</a><p>Quà tặng len thủ công tại Việt Nam.</p><p class="footer-contact-pending">Thông tin liên hệ sẽ được cập nhật sau.</p></div><nav aria-label="Khám phá"><h3>Khám phá</h3>${link('/products','Bộ sưu tập')}${link('/occasions','Theo dịp')}${link('/custom-design','Thiết kế riêng')}</nav><nav aria-label="Trợ giúp"><h3>Trợ giúp</h3>${link('/about','Câu chuyện của tiệm')}${link('/policies','Chính sách')}${link('/login','Tài khoản')}</nav><a class="footer-top" href="#main" data-action="footer-top" aria-label="Cuộn lên đầu trang">↑</a></div>
 <div class="fine"><span>DECOREX · QUÀ TẶNG LEN THỦ CÔNG</span><span>MADE SLOWLY · GIVEN WITH LOVE</span></div></footer>`;
}
document.addEventListener('click',e=>{const b=e.target.closest('[data-action="footer-top"]');if(b){e.preventDefault();window.scrollTo({top:0,behavior:document.body.classList.contains('no-motion')?'instant':'smooth'});}},true);

/* V7: visual gift finder, original seasonal line-art header and scroll-led yarn. */
const seasonalOccasionPhotos={
 christmas:['winter-sunflower','winter-bunny','tulips','winter-gift'],
 spring:['spring-sunflower','spring-bunny','tulips','spring-gift'],
 atelier:['sunflower','bunny','tulips','gift'],
 thread:['sunflower','bunny','tulips','spring-gift'],
 gift:['sunflower','spring-bunny','tulips','gift']
};
function occasionPicture(i){const o=fixture.occasions[i];return actualOccasionArt.get(o?.slug)?.url||asset(occasionNote(i).art||'winter-gift');}
function atelierPicture(i){const maps={christmas:['winter-sunflower','winter-scarf','winter-gift'],spring:['magnolia','spring-scarf','spring-gift'],atelier:['magnolia','scarf','gift'],thread:['tulips','scarf','gift'],gift:['tulips','bunny','spring-gift']};return asset((maps[theme]||maps.atelier)[i]);}
function yarnSphere(){
 const woven=Array.from({length:18},(_,i)=>{let y=18+i*5;return '<path d="M10 '+y+' Q48 '+(y-32)+' 99 '+(y+17)+'" stroke="'+(i%3===0?'var(--yarn-shine)':'var(--yarn-thread)')+'" stroke-width="'+(i%3===0?1.0:2.5)+'" opacity=".82"/>'}).join('');
 const over=Array.from({length:16},(_,i)=>{let x=9+i*6;return '<path d="M'+x+' 1 Q'+(x-52)+' 54 '+(x+38)+' 109" stroke="'+(i%3===0?'var(--yarn-shine)':'var(--yarn-thread)')+'" stroke-width="'+(i%3===0?1:3)+'" opacity=".87"/>'}).join('');
 return '<svg viewBox="0 0 114 114" class="yarn-sphere"><defs><radialGradient id="woolShade" cx="28%" cy="24%" r="82%"><stop stop-color="var(--yarn-shine)"/><stop offset=".45" stop-color="var(--yarn-base)"/><stop offset="1" stop-color="var(--yarn-shadow)"/></radialGradient><clipPath id="woolCircle"><circle cx="57" cy="57" r="51"/></clipPath><radialGradient id="woolLight"><stop stop-color="#ffffff" stop-opacity=".16"/><stop offset="1" stop-color="#000" stop-opacity=".24"/></radialGradient></defs><circle cx="57" cy="57" r="51" fill="url(#woolShade)"/><g clip-path="url(#woolCircle)" fill="none" stroke-linecap="round" transform="rotate(-24 57 57)">'+woven+'<g transform="rotate(17 57 57)">'+over+'</g></g><circle cx="57" cy="57" r="51" fill="url(#woolLight)"/><circle cx="57" cy="57" r="50.5" stroke="var(--yarn-thread)" fill="none" stroke-width=".7" opacity=".6"/></svg>';
}
let atelierMotionFrame=0,atelierSmooth=0;
function requestAtelierMotion(){if(atelierMotionFrame)return;atelierMotionFrame=requestAnimationFrame(animateAtelierYarn);}
function yarnRail(i){
 const d="M166 52 C292 0 374 95 500 49 S716 5 834 52";
 return `<svg class="wool-rail" viewBox="0 0 1000 100" preserveAspectRatio="none" aria-hidden="true"><defs><mask id="wool-reveal"><path class="wool-mask" pathLength="1" d="${d}" fill="none" stroke="white" stroke-width="20" stroke-linecap="round" style="stroke-dasharray:1;stroke-dashoffset:${1-i/2}"/></mask><linearGradient id="wool-shading" x1="0" y1="0" x2=".3" y2="1"><stop stop-color="var(--rope-light)"/><stop offset=".45" stop-color="var(--rope-middle)"/><stop offset="1" stop-color="var(--rope-dark)"/></linearGradient></defs><path class="rail-base" id="wool-path" d="${d}"/><g class="wool-tail" fill="none" stroke-linecap="round"><path d="M96 68 Q125 91 145 65 T166 52" stroke="var(--rope-dark)" stroke-width="8"/><path d="M96 68 Q125 91 145 65 T166 52" stroke="var(--rope-middle)" stroke-width="5"/><path d="M96 68 Q125 91 145 65 T166 52" stroke="var(--rope-light)" stroke-width="1.7" stroke-dasharray="1 4"/></g><g class="wool-revealed" mask="url(#wool-reveal)" fill="none" stroke-linecap="round"><path d="${d}" stroke="var(--rope-dark)" stroke-width="9"/><path d="${d}" stroke="url(#wool-shading)" stroke-width="6"/><path d="${d}" stroke="var(--rope-light)" stroke-width="2.2" stroke-dasharray="1 4" opacity=".88" transform="translate(0,-1.2)"/><path d="${d}" stroke="var(--rope-dark)" stroke-width="1.2" stroke-dasharray="2 3" opacity=".55" transform="translate(0,1.3)"/></g></svg>`;
}
function animateAtelierYarn(){
 atelierMotionFrame=0;const rail=$('.atelier-rail'),pathEl=$('#wool-path'),svg=rail?.querySelector('.wool-rail'),mask=$('.wool-mask');if(!rail||!pathEl||!svg||!mask)return;
 const target=atelierStep/2,reduced=document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches;
 if(reduced)atelierSmooth=target;else atelierSmooth+=(target-atelierSmooth)*.125;
 if(Math.abs(target-atelierSmooth)<.001)atelierSmooth=target;
 // Ball and textured thread share the identical measured SVG path.
 const length=pathEl.getTotalLength(),point=pathEl.getPointAtLength(length*atelierSmooth),sr=svg.getBoundingClientRect(),rr=rail.getBoundingClientRect();
 rail.style.setProperty('--wool-x',(sr.left-rr.left+point.x/1000*sr.width)+'px');
 rail.style.setProperty('--wool-y',(sr.top-rr.top+point.y/100*sr.height)+'px');
 rail.style.setProperty('--yarn-turn',(atelierSmooth*630).toFixed(2)+'deg');
 mask.style.strokeDashoffset=1-atelierSmooth;
 if(Math.abs(target-atelierSmooth)>.001)requestAtelierMotion();
}
window.addEventListener('resize',requestAtelierMotion,{passive:true});
function mountHeaderScene(header){
 if(header.querySelector('.header-scene'))return;
 const scene=document.createElement('div');scene.className='header-scene scene-'+theme;scene.setAttribute('aria-hidden','true');
 if(theme==='christmas'){
 const trees=Array.from({length:10},(_,i)=>'<g transform="translate('+((i*131+12)%1340)+' '+(24+i%3*4)+') scale('+(0.62+(i%4)*.12)+')"><path d="M0 16L9 2 18 16H13L21 27H-3L5 16Z" fill="#88a18d"/><path d="M0 16L9 2 18 16 9 11Z M-3 27L5 16 13 20 21 27 9 23Z" fill="#e7e3d4"/><rect x="8" y="26" width="4" height="5" fill="#b99673"/></g>').join('');
 const deer=(x,y)=>'<g transform="translate('+x+' '+y+')"><ellipse cx="14" cy="14" rx="12" ry="6" fill="#bfa17c"/><path d="M21 13l6-8 5 2-1 5-7 4M8 18l-3 8M14 18l5 8M22 18l6 7M29 5l-2-6-4-3m4 3 6-4M27 4l7-2" fill="none" stroke="#d7be9a" stroke-width="2" stroke-linecap="round"/><circle cx="32" cy="10" r="2" fill="#ea8f80"/><path d="M2 13l-4-4" stroke="#d7be9a" stroke-width="2"/></g>';
 scene.innerHTML='<svg class="header-winter-land" viewBox="0 0 1400 58" preserveAspectRatio="xMidYMax slice"><defs><linearGradient id="nightRibbon" x2="0" y2="1"><stop stop-color="#0c2831"/><stop offset="1" stop-color="#30554f"/></linearGradient></defs><rect width="1400" height="58" fill="url(#nightRibbon)"/><circle cx="1080" cy="10" r="13" fill="#f4da9b" opacity=".85"/><path d="M0 45Q180 14 312 45T630 42T950 43T1400 38V58H0Z" fill="#638076"/><path d="M0 50Q180 34 380 50T790 48T1100 45T1400 49V58H0Z" fill="#e6eee0"/>'+trees+'<g transform="translate(1169 23)"><path d="M0 19L24 0 49 19V35H0Z" fill="#a56a54"/><path d="M-3 19L24-3 52 19 43 18 24 4 5 18Z" fill="#f7e9ca"/><rect x="9" y="21" width="10" height="9" rx="1" fill="#f8ca70"/><rect x="30" y="21" width="10" height="9" rx="1" fill="#f8ca70"/><rect x="21" y="25" width="7" height="10" fill="#774b45"/></g></svg><div class="header-sleigh"><svg viewBox="0 0 180 42"><path d="M47 23q36-2 62-8t62-2" stroke="#f8d7ac" stroke-width="1" fill="none"/><g transform="translate(8 0)"><path d="M0 19h43c2 14-12 16-31 17L5 25Z" fill="#bc4b4e" stroke="#f5d391" stroke-width="1.5"/><path d="M0 37h45q8 0 10-5" fill="none" stroke="#f5d391" stroke-width="2.5" stroke-linecap="round"/><circle cx="21" cy="9" r="7" fill="#f6d4ae"/><path d="M13 7q4-12 15-4l5 5-13-1Z" fill="#c64f54"/><circle cx="32" cy="7" r="2.8" fill="#fff2d4"/><path d="M14 12q7 9 16 1l-3 10H14Z" fill="#f8f0de"/><path d="M35 15q12 1 9 8H31Z" fill="#9c684d"/></g>'+deer(71,6)+deer(111,2)+deer(149,0)+'</svg></div>';
 }else if(theme==='spring'){
 const bloom=(x,y,c)=>'<g transform="translate('+x+' '+y+')"><path d="M0 31Q-2 17 3 4M0 20Q-10 12-15 19M1 15q12-9 14-2" stroke="#738e60" stroke-width="2.1" fill="none"/><g fill="'+c+'"><ellipse cy="-8" rx="4" ry="8"/><ellipse cy="-8" rx="4" ry="8" transform="rotate(72)"/><ellipse cy="-8" rx="4" ry="8" transform="rotate(144)"/><ellipse cy="-8" rx="4" ry="8" transform="rotate(216)"/><ellipse cy="-8" rx="4" ry="8" transform="rotate(288)"/></g><circle r="3" fill="#f3c457"/></g>';
 scene.innerHTML='<svg class="header-spring-land" viewBox="0 0 1400 58" preserveAspectRatio="xMidYMax slice"><rect width="1400" height="58" fill="#fae6dc"/><path d="M0 49Q210 24 350 48T780 44T1400 47V58H0Z" fill="#c8d7ab"/>'+Array.from({length:31},(_,i)=>bloom((i*47+10)%1400,26+i%4*5,['#d3778f','#fff2e4','#dda667','#bd8fa8'][i%4])).join('')+'</svg><span class="header-butterfly"><svg viewBox="0 0 44 28"><path d="M22 15C8-6-5 2 3 15c5 7 12 5 19 1C35-6 49 2 41 15c-5 7-12 5-19 1Z" fill="#c68ea0" stroke="#97637b"/><path d="M22 6v15m0-14-4-4m4 4 4-4" stroke="#835a6f" stroke-width="1.5"/></svg></span>';
 }else{
 scene.innerHTML='<svg viewBox="0 0 1400 58" preserveAspectRatio="xMidYMax slice"><path d="M-10 33C110-9 170 54 310 26S520 4 650 31s220 29 350-1 260-17 414-5" fill="none" stroke="currentColor" stroke-width="3" opacity=".48"/><path d="M-10 37C110-5 170 58 310 30S520 8 650 35s220 29 350-1 260-17 414-5" fill="none" stroke="currentColor" stroke-width="1" opacity=".3"/></svg>';
 }
 scene.insertAdjacentHTML('beforeend','<div class="header-weather">'+Array.from({length:16},(_,i)=>'<i style="--x:'+((i*31+6)%99)+'%;--t:'+(4+i%5)+'s;--d:'+(-i*.9)+'s"></i>').join('')+'</div>');
 header.classList.add('header-living','header-integrated');header.prepend(scene);
 if(theme==='christmas'&&assetMap['santa-sleigh']){const sleigh=scene.querySelector('.header-sleigh');if(sleigh)sleigh.innerHTML='<img src="'+asset('santa-sleigh')+'" alt="">';}
 if(theme==='christmas'||theme==='spring')scene.style.setProperty('--header-image','url("'+asset(theme==='christmas'?'winter-village':'spring-garden')+'")');
 if(theme==='christmas'){scene.insertAdjacentHTML('afterbegin',headerSnowGround());upgradeSantaScene(scene);}
}

let dxLoginScene=null;
function cinematicLogin(target,replay=false){
 if(theme==='christmas'&&assetMap['noel-box-base']&&assetMap['noel-box-lid']&&assetMap['noel-garland']){return christmasGiftLogin(target,replay);}
 if(document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches){if(!replay){nav(target);toast('Đăng nhập thành công')}return;}
 if(dxLoginScene)return;
 const edition={christmas:{outside:'winter-village',inside:'winter-workshop',eyebrow:'THE LITTLE WINTER WORKSHOP',title:'Cửa tiệm đã sáng đèn.',sub:'Chào mừng trở lại. Có một món quà nhỏ đang chờ bạn.',enter:'Mở cửa tiệm'},spring:{outside:'spring-garden',inside:'spring-studio',eyebrow:'BLOOM · A NEW BEGINNING',title:'Mùa xuân chờ bạn.',sub:'Bước qua khung hoa để trở về không gian nhỏ của mình.',enter:'Bước vào khu vườn'},atelier:{outside:'magnolia',inside:'scarf',eyebrow:'THE DECOREX ATELIER',title:'Một góc nhỏ của bạn.',sub:'Quà tặng được làm bằng tay và những điều đáng nhớ.',enter:'Bước vào tiệm'},thread:{outside:'spring-garden',inside:'spring-studio',eyebrow:'THREAD STORIES',title:'Câu chuyện tiếp tục.',sub:'Từng sợi len nối những điều bạn yêu.',enter:'Tiếp tục'},gift:{outside:'spring-gift',inside:'bunny',eyebrow:'GIFT STUDIO',title:'Một niềm vui mới.',sub:'Chào mừng quay trở lại Decorex.',enter:'Mở món quà'}}[theme]||{outside:'magnolia',inside:'gift',eyebrow:'DECOREX',title:'Chào mừng.',sub:'Không gian của riêng bạn.',enter:'Tiếp tục'};
 const el=document.createElement('div');el.className='cinematic-login cinema-'+theme;el.setAttribute('role','dialog');el.setAttribute('aria-modal','true');el.setAttribute('aria-label','Chào mừng vào Decorex');
 el.style.setProperty('--outside','url("'+asset(edition.outside)+'")');el.style.setProperty('--inside','url("'+asset(edition.inside)+'")');
 el.innerHTML=`<div class="cinema-outside"></div><div class="cinema-room"></div><div class="cinema-shade"></div><div class="cinema-grain"></div><div class="cinema-flakes" aria-hidden="true">${Array.from({length:25},(_,i)=>'<i style="--x:'+((i*37+7)%100)+'%;--d:'+(-i*.5)+'s;--t:'+(6+i%6)+'s;--s:'+(2+i%5)+'px"></i>').join('')}</div><header class="cinema-head"><span>DECOREX <small> / MOTION STUDIO</small></span><button class="cinema-skip">Bỏ qua ↗</button></header><div class="cinema-copy"><span>${edition.eyebrow}</span><h1>${edition.title}</h1><p>${edition.sub}</p><button class="cinema-enter">${edition.enter} <b aria-hidden="true">→</b></button></div><div class="cinema-chapter"><span>01</span><i></i><span>02</span></div>`;
 const previous=document.activeElement;document.body.append(el);stage.inert=true;$('.lab').inert=true;document.body.style.overflow='hidden';
 let opening=false,timer;function done(){if(!dxLoginScene)return;clearTimeout(timer);el.remove();stage.inert=false;$('.lab').inert=false;document.body.style.overflow='';dxLoginScene=null;if(!replay){nav(target);toast('Đăng nhập thành công')}else previous?.focus({preventScroll:true});}
 function enter(){if(opening)return;opening=true;el.classList.add('cinema-opening');clearTimeout(timer);timer=setTimeout(done,1500);}
 dxLoginScene={el,done};el.querySelector('.cinema-enter').addEventListener('click',enter);el.querySelector('.cinema-skip').addEventListener('click',done);el.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();done();}else if(e.key==='Tab'){const buttons=[...el.querySelectorAll('button')],idx=buttons.indexOf(document.activeElement);e.preventDefault();buttons[(idx+(e.shiftKey?-1:1)+2)%2].focus()}});el.querySelector('.cinema-enter').focus({preventScroll:true});
}

function headerSnowGround(){
 const trees=[36,230,390,680,890,1105,1335].map((x,i)=>{
 const scale=.58+(i%3)*.24,lights=Array.from({length:8},(_,j)=>'<circle cx="'+(18+(j*13)%28)+'" cy="'+(24+(j*11)%37)+'" r="'+(1.4+j%2*.35)+'" fill="'+(['#ffd488','#ef9c8d','#fff0b8'][j%3])+'" class="tree-light" style="animation-delay:-'+(j*.6+i*.4)+'s"/>').join('');
 return '<g transform="translate('+x+' '+(103-scale*78)+') scale('+scale+')"><path d="M36 5 17 28H24L8 48H16L0 68H72L56 48H63L47 28H55Z" fill="url(#forestPine)" stroke="#283f37" stroke-width=".9"/><path d="M17 28Q28 30 36 23T55 28L36 5ZM8 48q19 6 28-5t27 5L47 28q-11 10-22 0Z M0 68q19 8 36-4t36 4L56 48q-18 10-40 0Z" fill="url(#forestSnow)" opacity=".92"/><rect x="33" y="66" width="7" height="10" fill="#6d4a38"/><path d="M36 0l2.7 5.8 6.3.5-4.6 4.5 1.4 6.1-5.8-3.1-5.8 3.1 1.4-6.1-4.6-4.5 6.3-.5Z" fill="#ffd286" class="tree-light"/>'+lights+'</g>'
 }).join('');
 return '<svg class="header-snow-ground" viewBox="0 0 1400 120" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="forestPine" x1="0" x2="1" y1="0" y2=".7"><stop stop-color="#213b35"/><stop offset=".5" stop-color="#587e59"/><stop offset="1" stop-color="#27483b"/></linearGradient><linearGradient id="forestSnow" x1="0" x2="0" y1="0" y2="1"><stop stop-color="#fff9e5"/><stop offset="1" stop-color="#adc6bc"/></linearGradient><linearGradient id="groundSnow" x1="0" x2="0" y1="0" y2="1"><stop stop-color="#e5efdf"/><stop offset="1" stop-color="#91b7b2"/></linearGradient></defs><path d="M0 101 Q120 82 260 102T540 100T850 94T1110 100T1400 93V120H0Z" fill="#9ab9ad" opacity=".77"/>'+trees+'<path d="M0 108Q176 98 350 110T700 107T1050 108T1400 104V120H0Z" fill="url(#groundSnow)"/><path d="M0 114q100-4 240 1t300-2 320 3 380-2 160 2" stroke="#f9f5de" fill="none" opacity=".6" stroke-width="2"/></svg>';
}

function upgradeSantaScene(scene){
 const sleigh=scene.querySelector('.header-sleigh');
 // The connected artwork keeps the real reins fixed between Santa and all three deer.
 if(sleigh&&assetMap['santa-sleigh']){
  sleigh.classList.add('connected-sleigh');
  sleigh.innerHTML='<img src="'+asset('santa-sleigh')+'" alt="" draggable="false">';
 }else if(sleigh&&assetMap['deer-extended']&&assetMap['deer-folded']&&assetMap['santa-carriage']){
  sleigh.classList.add('has-gallop');
  sleigh.innerHTML='<div class="sleigh-carriage"><img src="'+asset('santa-carriage')+'" alt=""></div><svg class="sleigh-reins" viewBox="0 0 300 55" preserveAspectRatio="none"><path d="M69 24 Q93 34 130 39 Q164 36 197 39 Q231 36 264 39" fill="none" stroke="#bf854f" stroke-linecap="round" stroke-width="1.7"/><path d="M69 25 Q93 35 130 40 Q164 37 197 40 Q231 37 264 40" fill="none" stroke="#973d42" stroke-width=".8" stroke-linecap="round"/></svg>'+[0,1,2].map((i)=>'<div class="galloping-deer deer-'+i+'" style="--run-phase:'+(-i*.15)+'s"><img class="run-extended" src="'+asset('deer-extended')+'" alt=""><img class="run-folded" src="'+asset('deer-folded')+'" alt=""></div>').join('');
 }
 if(assetMap['festive-tree']){
  scene.classList.add('has-real-trees');
  const trees=document.createElement('div');trees.className='real-tree-grove';trees.innerHTML=[[1.4,74],[15,45],[28,58],[49,36],[65,61],[82,48],[96,72]].map(([x,h],i)=>'<img src="'+asset('festive-tree')+'" style="--tree-x:'+x+'%;--tree-h:'+h+'px;--tree-delay:'+(-i*.7)+'s" alt="">').join('');
  scene.insertBefore(trees,scene.querySelector('.header-sleigh'));
 }
}

/* A gift opening, not a generic title card. The frame melts away after entry. */
function noelGarlandFrame(className){
 const a=asset('noel-garland');
 return '<div class="'+className+'" aria-hidden="true"><img class="garland-top-left" src="'+a+'" alt=""><img class="garland-top-right" src="'+a+'" alt=""><img class="garland-bottom-left" src="'+a+'" alt=""><img class="garland-bottom-right" src="'+a+'" alt=""><div class="noel-frame-glints">'+Array.from({length:18},(_,i)=>'<i style="--x:'+((i*31+7)%98)+'%;--y:'+((i*23+4)%92)+'%;--d:'+(-i*.17)+'s"></i>').join('')+'</div></div>';
}
/* An original Noël botanical flourish: cached stitch-textured petals, a ribbon
   split across rear/front layers, and loose petals drifting away from the gift.
   The original box, lid, garland and photo remain unchanged. No external assets. */
function noelFlourishSprite(palette,pine=false){
 const c=document.createElement('canvas');c.width=144;c.height=192;const x=c.getContext('2d');if(!x)return c;
 const [dark,base,light,edge]=palette;const shape=new Path2D();
 shape.moveTo(72,188);shape.bezierCurveTo(17,159,3,68,72,5);shape.bezierCurveTo(141,68,127,159,72,188);shape.closePath();
 const g=x.createLinearGradient(15,110,132,85);g.addColorStop(0,dark);g.addColorStop(.33,base);g.addColorStop(.57,light);g.addColorStop(.8,base);g.addColorStop(1,dark);
 x.shadowColor='#091d1880';x.shadowBlur=8;x.shadowOffsetY=4;x.fillStyle=g;x.fill(shape);x.shadowBlur=0;x.shadowOffsetY=0;x.save();x.clip(shape);
 // Three-dimensional stitch ridges, rather than flat-colored petals.
 for(let row=0;row<16;row++){const yy=11+row*11;for(let col=-1;col<10;col++){const xx=col*15+(row%2)*7;x.beginPath();x.moveTo(xx,yy);x.bezierCurveTo(xx+3,yy+2,xx+6,yy+9,xx+8,yy+6);x.bezierCurveTo(xx+12,yy+8,xx+14,yy+2,xx+15,yy);x.strokeStyle=dark;x.globalAlpha=.36;x.lineWidth=2.4;x.stroke();x.beginPath();x.moveTo(xx+1,yy-1);x.quadraticCurveTo(xx+7,yy+6,xx+14,yy-1);x.strokeStyle=light;x.globalAlpha=.48;x.lineWidth=1.1;x.stroke();}}
 x.globalAlpha=.7;x.lineCap='round';x.beginPath();x.moveTo(72,182);x.quadraticCurveTo(61,93,72,12);x.strokeStyle=edge;x.lineWidth=2;x.stroke();
 if(pine){for(let j=0;j<9;j++){const y=159-j*15,len=18+j%3*6;for(const side of [-1,1]){x.beginPath();x.moveTo(72,y+6);x.quadraticCurveTo(72+side*len*.6,y-3,72+side*len,y-15);x.strokeStyle=light;x.globalAlpha=.65;x.lineWidth=2;x.stroke()}}}
 x.restore();x.globalAlpha=1;x.strokeStyle=edge;x.lineWidth=1.7;x.stroke(shape);return c;
}
function noelBotanicalFlourish(el){
 const back=document.createElement('canvas'),front=document.createElement('canvas');back.className='gift-flourish-canvas gift-flourish-back';front.className='gift-flourish-canvas gift-flourish-front';back.setAttribute('aria-hidden','true');front.setAttribute('aria-hidden','true');el.append(back,front);
 const bctx=back.getContext('2d'),fctx=front.getContext('2d');if(!bctx||!fctx){back.remove();front.remove();return ()=>{};}
 const sprites=[noelFlourishSprite(['#133b32','#38654d','#86a778','#c3c99c'],true),noelFlourishSprite(['#63252f','#ad454b','#e28d75','#f1bb85']),noelFlourishSprite(['#8b572e','#c79550','#f1d18a','#f8e3af'])];
 const vol=el.querySelector('.gift-volume').getBoundingClientRect(),anchor={x:(vol.left+vol.width/2)/Math.max(1,innerWidth),y:(vol.top+vol.height*.52)/Math.max(1,innerHeight)};
 const clamp=v=>Math.max(0,Math.min(1,v)),smooth=v=>{v=clamp(v);return v*v*(3-2*v)},ease=v=>1-Math.pow(1-clamp(v),3),tau=Math.PI*2,spiral=Math.PI*(3-Math.sqrt(5));let raf=0,start=0,stopped=false,w=0,h=0,dpr=1;
 function resize(){const nw=el.clientWidth,nh=el.clientHeight,nd=Math.min(1.6,devicePixelRatio||1);if(nw===w&&nh===h&&nd===dpr)return;w=nw;h=nh;dpr=nd;for(const c of [back,front]){c.width=Math.round(w*dpr);c.height=Math.round(h*dpr)}for(const ctx of [bctx,fctx])ctx.setTransform(dpr,0,0,dpr,0,0)}
 function petal(ctx,sprite,x,y,angle,width,length,alpha){if(alpha<=.004||length<1)return;ctx.save();ctx.globalAlpha=alpha;ctx.translate(x,y);ctx.rotate(angle);ctx.drawImage(sprite,-width/2,-length,width,length);ctx.restore()}
 function ribbon(ctx,cx,cy,rx,ry,fraction,frontHalf,alpha){if(fraction<=0||alpha<=0)return;const a=frontHalf?0:Math.PI,end=a+Math.PI*clamp(fraction),n=42;ctx.save();ctx.globalAlpha=alpha;ctx.beginPath();for(let j=0;j<=n;j++){const t=a+(end-a)*j/n,xx=cx+Math.cos(t)*rx,yy=cy+Math.sin(t)*ry+Math.sin(t*2)*ry*.12;j?ctx.lineTo(xx,yy):ctx.moveTo(xx,yy)}const thick=Math.max(6,Math.min(14,Math.min(w,h)*.015));const g=ctx.createLinearGradient(cx-rx,cy,cx+rx,cy);g.addColorStop(0,'#783039');g.addColorStop(.42,'#d66354');g.addColorStop(.66,'#ad3f46');g.addColorStop(1,'#74313c');ctx.lineCap='round';ctx.lineJoin='round';ctx.strokeStyle='#3c252af0';ctx.lineWidth=thick+3;ctx.stroke();ctx.strokeStyle=g;ctx.lineWidth=thick;ctx.stroke();ctx.strokeStyle='#f2c889';ctx.lineWidth=1.25;ctx.setLineDash([2.3,4]);ctx.stroke();ctx.restore()}
 function render(now){if(stopped||!el.isConnected)return;if(!start)start=now;resize();if(!w||!h)return;const t=(now-start)/1000,cx=w*anchor.x,cy=h*anchor.y,unit=Math.min(w,h),diag=Math.hypot(w,h),fade=1-smooth((t-1.68)/.71);bctx.clearRect(0,0,w,h);fctx.clearRect(0,0,w,h);
  // Behind the box: an evergreen-to-red spiral unfolds in layered rings.
  const glow=smooth((t-.25)/.55)*fade;const halo=bctx.createRadialGradient(cx,cy,0,cx,cy,unit*.66);halo.addColorStop(0,'rgba(247,196,111,.19)');halo.addColorStop(.5,'rgba(167,57,51,.18)');halo.addColorStop(1,'rgba(12,39,34,0)');bctx.globalAlpha=glow;bctx.fillStyle=halo;bctx.fillRect(0,0,w,h);bctx.globalAlpha=1;
  const rings=[{n:13,s:0,r:.21,l:.37,ww:.49,delay:.22},{n:15,s:1,r:.115,l:.31,ww:.58,delay:.32},{n:9,s:2,r:.055,l:.20,ww:.52,delay:.43}];
  for(let r=0;r<rings.length;r++){const k=rings[r];for(let j=0;j<k.n;j++){const p=ease((t-k.delay-j*.023)/.9),bloom=smooth((t-k.delay-j*.018)/.66),a=j*spiral+r*.62+.55*(1-p)+.08*t,radial=unit*k.r*p*(1+.34*smooth((t-1.05)/.55)),length=unit*k.l*p*(1+.24*smooth((t-1.12)/.6));petal(bctx,sprites[k.s],cx+Math.sin(a)*radial,cy-Math.cos(a)*radial,a,length*k.ww,length,.80*bloom*fade)}}
  const wrap=smooth((t-.34)/1.0),sweep=ease((t-.25)/.9),rx=Math.min(w*.49,unit*.61)*(.24+.95*sweep),ry=Math.min(h*.26,unit*.24)*(.35+.65*sweep);ribbon(bctx,cx,cy,rx,ry,wrap,false,.9*fade);ribbon(fctx,cx,cy,rx,ry,smooth((t-.58)/.96),true,.84*fade);
  // Front layer: loose stitched petals spiral outward, like small scraps of knitted fabric.
  for(let j=0;j<15;j++){const p=ease((t-.65-j*.024)/1.33),a=j*spiral+.29,rad=diag*(.028+(.42+(j%4)*.035)*p),len=Math.max(22,unit*(.052+(j%3)*.015))*(.75+.42*Math.sin(Math.PI*p));const alpha=smooth((t-.65-j*.024)/.26)*(1-smooth((t-1.52-j*.013)/.55));petal(fctx,sprites[j%3],cx+Math.sin(a+p*.48)*rad,cy-Math.cos(a+p*.48)*rad,a+p*3.8,len*.55,len,alpha*.92)}
  // Tiny gold glints: restrained, soft and dispersing, never rapid flashes.
  for(let j=0;j<13;j++){const p=ease((t-.65-j*.035)/1.4),a=j*spiral+.12,r=unit*(.05+.65*p),size=(2+j%3)*(.6+.4*Math.sin(p*Math.PI)),alpha=.75*smooth((t-.65-j*.035)/.3)*fade;if(alpha<=0)continue;fctx.save();fctx.globalAlpha=alpha;fctx.fillStyle='#f4ce87';fctx.translate(cx+Math.sin(a)*r,cy-Math.cos(a)*r);fctx.rotate(a+p);fctx.beginPath();fctx.moveTo(0,-size*1.7);fctx.lineTo(size*.5,-size*.5);fctx.lineTo(size*1.5,0);fctx.lineTo(size*.5,size*.5);fctx.lineTo(0,size*1.7);fctx.lineTo(-size*.5,size*.5);fctx.lineTo(-size*1.5,0);fctx.lineTo(-size*.5,-size*.5);fctx.closePath();fctx.fill();fctx.restore()}
  if(t<2.45)raf=requestAnimationFrame(render);else{bctx.clearRect(0,0,w,h);fctx.clearRect(0,0,w,h)}
 }
 raf=requestAnimationFrame(render);return ()=>{stopped=true;cancelAnimationFrame(raf);back.remove();front.remove()};
}
function christmasGiftLogin(target,replay=false){
 const reduced=document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches;
 if(reduced){if(!replay){nav(target);toast('Chào mừng trở lại Decorex.')}return;}
 if(dxLoginScene)return;
 const el=document.createElement('div');el.className='noel-gift-login';el.setAttribute('role','dialog');el.setAttribute('aria-modal','true');el.setAttribute('aria-label','Mở quà chào mừng Decorex');
 el.style.setProperty('--gift-room','url("'+asset('winter-workshop')+'")');
 el.innerHTML=`<div class="gift-login-backdrop"></div><div class="gift-login-light"></div>${noelGarlandFrame('gift-login-frame')}<header class="gift-login-head"><span>DECOREX <small> / ÉDITION NOËL</small></span><button class="gift-login-skip">Bỏ qua ↗</button></header><div class="gift-login-stage"><span class="gift-login-eyebrow">A LITTLE CHRISTMAS MAGIC</span><h1>Một món quà dành riêng cho bạn.</h1><div class="gift-volume" aria-hidden="true"><div class="gift-open-glow"></div><img class="gift-volume-base" src="${asset('noel-box-base')}" alt=""><img class="gift-volume-lid" src="${asset('noel-box-lid')}" alt=""><div class="gift-sparkles">${Array.from({length:16},(_,i)=>'<i style="--x:'+((i*29+12)%99)+'%;--y:'+((i*17+5)%90)+'%;--d:'+((i%5)*.08)+'s"></i>').join('')}</div></div><button class="gift-login-enter">Mở quà <b aria-hidden="true">✦</b></button><p>Từng mũi len, từng điều ấm áp.</p></div><div class="gift-flourish-message" aria-hidden="true"><span>DECOREX · ÉDITION NOËL</span><strong>Chào mừng về<br>tiệm mùa đông.</strong></div>`;
 const previous=document.activeElement,lab=$('.lab'),oldOverflow=document.body.style.overflow,oldStageInert=stage.inert,oldLabInert=lab?.inert,media=matchMedia('(prefers-reduced-motion: reduce)');document.body.append(el);stage.inert=true;if(lab)lab.inert=true;document.body.style.overflow='hidden';
 let opening=false,timer,finishTimer,stopFlourish=()=>{};const onMotion=e=>{if(e.matches)finish(false)};media.addEventListener('change',onMotion);
 function finish(showFrame=true){if(dxLoginScene?.el!==el)return;clearTimeout(timer);clearTimeout(finishTimer);stopFlourish();media.removeEventListener('change',onMotion);el.remove();stage.inert=oldStageInert;if(lab)lab.inert=oldLabInert;document.body.style.overflow=oldOverflow;dxLoginScene=null;if(!replay){nav(target);toast('Chào mừng trở lại Decorex.')}else previous?.focus({preventScroll:true});if(showFrame&&!media.matches){document.querySelector('.noel-arrival-frame')?.remove();document.body.insertAdjacentHTML('beforeend',noelGarlandFrame('noel-arrival-frame'));const frame=document.querySelector('.noel-arrival-frame');setTimeout(()=>frame?.remove(),2800)}}
 function openGift(){if(opening||dxLoginScene?.el!==el)return;opening=true;clearTimeout(timer);stopFlourish=noelBotanicalFlourish(el);el.classList.add('gift-opening');el.querySelector('.gift-login-enter').disabled=true;el.querySelector('.gift-login-skip').focus({preventScroll:true});finishTimer=setTimeout(()=>finish(true),2450);}
 dxLoginScene={el,done:finish};el.querySelector('.gift-login-enter').addEventListener('click',openGift);el.querySelector('.gift-login-skip').addEventListener('click',()=>finish(false));el.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();finish(false)}else if(e.key==='Tab'){let bs=[...el.querySelectorAll('button:not(:disabled)')],i=bs.indexOf(document.activeElement);e.preventDefault();bs[(i+(e.shiftKey?-1:1)+bs.length)%bs.length]?.focus()}});el.querySelector('.gift-login-enter').focus({preventScroll:true});timer=setTimeout(openGift,950);
}
