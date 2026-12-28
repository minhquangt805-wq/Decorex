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
 graduation:{title:'Một dấu mốc để nhớ.',short:'Tốt nghiệp',body:'Chúc mừng một chặng đường đã hoàn thành, và một hành trình vừa mở ra.',art:'winter-sunflower',tone:'warm'},
 birthday:{title:'Một ngày chỉ thuộc về bạn.',short:'Sinh nhật',body:'Một món quà nhỏ nhắc người ấy rằng họ luôn được nhớ đến.',art:'winter-bunny',tone:'rose'},
 valentine:{title:'Điều chưa kịp nói.',short:'Valentine',body:'Gửi lời thương bằng một món đồ được làm bằng tay, không cần phải phô trương.',art:'tulips',tone:'red'},
 tet:{title:'Một năm mới dịu dàng.',short:'Tết',body:'Gửi một món quà đến gia đình và những người bạn luôn mong được gặp lại.',art:'spring-gift',tone:'green'},
 christmas:{title:'Giáng sinh trong vòng tay.',short:'Giáng sinh',body:'Ánh đèn vàng, tiếng chuông và những món quà len ấm áp dành cho người thương.',art:'winter-gifts',tone:'red'},
 'mothers-day':{title:'Một lời cảm ơn thật ấm.',short:'Ngày của Mẹ',body:'Dành cho mẹ những bông hoa không phai và một chút thời gian dịu dàng.',art:'magnolia',tone:'rose'},
 anniversary:{title:'Giữ lại điều đáng nhớ.',short:'Kỷ niệm',body:'Gửi một món quà nhỏ để kể lại câu chuyện mà hai người đã cùng đi qua.',art:'gift',tone:'warm'}
};
function occasionNote(i){const o=fixture.occasions[i];return {...(occasionNotes[o?.slug]||{short:o?.nameVi||'Dịp đặc biệt',title:'Một món quà thật riêng.',body:'Chọn một món quà thủ công cho khoảnh khắc của bạn.',art:'winter-gift',tone:'warm'}),number:String(i+1).padStart(2,'0')};}
const editorialAsset=(n,fallback)=>assetMap[n]?asset(n):(['atelier-custom','atelier-proof','atelier-parcel','atelier-home'].includes(n)?editorialSpecialPlate(n):editorialPlate(n));
let pickedOccasion=0,atelierStep=0;
function editorialOccasions(){
 if(!fixture.occasions.length)return "<main class=\"wrap page\"><h1>Chưa có dịp được công bố.</h1></main>";
 const i=Math.max(0,Math.min(fixture.occasions.length-1,pickedOccasion)),o=fixture.occasions[i],notes=occasionNote(i);
 return `<main id="main" class="page editorial-occasions"><div class="occasion-opening"><div><span class="eyebrow">DECOREX · THE GIFT FINDER</span><h1>Hôm nay, <em>gửi quà <br>cho ai?</em></h1></div><p>Không phải dịp nào cũng cần cùng một món quà. Hãy bắt đầu từ khoảnh khắc mà bạn muốn ghi nhớ.</p></div>
 <section class="occasion-book" aria-label="Chọn dịp tặng quà">
 <div class="noel-reel-intro"><span class="noel-kicker">CHỌN KHOẢNH KHẮC</span><span class="noel-reel-count" id="occasionReelCount">${String(i+1).padStart(2,'0')} / ${String(fixture.occasions.length).padStart(2,'0')}</span></div><div class="noel-reel-wrap"><svg class="noel-reel-ribbon" viewBox="0 0 1000 170" preserveAspectRatio="none" aria-hidden="true"><path d="M-20 8 Q500 220 1020 8" stroke="#4c2029" stroke-width="14" fill="none"/><path d="M-20 8 Q500 220 1020 8" stroke="#a34a55" stroke-width="8" fill="none"/><path d="M-20 8 Q500 220 1020 8" stroke="#d49a84" stroke-width="1.6" stroke-dasharray="2 5" fill="none"/></svg><div class="occasion-index noel-reel-index" role="group" aria-label="Các dịp">${fixture.occasions.map((x,j)=>{const d=j-(fixture.occasions.length-1)/2;return `<button data-action="editorial-occasion" data-index="${j}" aria-pressed="${i===j}" style="--reel-lift:${Math.min(38,d*d*4)}px;--reel-angle:${Math.max(-5,Math.min(5,-d*1.6))}deg"><div class="noel-reel-photo"><img src="${occasionPicture(j)}" alt="" loading="lazy"><span>${String(j+1).padStart(2,'0')}</span><i aria-hidden="true">↗</i></div><strong>${esc(occasionNote(j).short)}</strong></button>`}).join('')}</div></div><div class="noel-reel-controls"><button type="button" data-action="editorial-occasion" data-index="${Math.max(0,i-1)}" id="occasionPrev" aria-label="Dịp trước" ${i===0?'disabled':''}>←</button><span>Chọn một khoảnh khắc để khám phá</span><button type="button" data-action="editorial-occasion" data-index="${Math.min(fixture.occasions.length-1,i+1)}" id="occasionNext" aria-label="Dịp sau" ${i===fixture.occasions.length-1?'disabled':''}>→</button></div>
 <div class="occasion-spread" id="occasionSpread" data-tone="${notes.tone}"><div class="occasion-sheet-photo"><img id="occasionPhoto" src="${occasionPicture(i)}" alt="${esc(o.nameVi)}"><div class="occasion-photo-caption">THE DECOREX GIFT EDIT</div></div><div class="occasion-note"><span class="occasion-note-number" id="occasionNumber">${notes.number}</span><span class="eyebrow" id="occasionName">${esc(o.nameVi)}</span><h2 id="occasionTitle">${notes.title}</h2><p id="occasionBody">${notes.body}</p><a class="editorial-link" id="occasionLink" href="#/products?occasion=${o.slug}">Xem quà cho dịp này <span>→</span></a><div class="occasion-mini" id="occasionMini">${occasionSuggestions(o)}</div></div></div>
 </section><section class="occasion-end"><span>Chưa tìm được món phù hợp?</span><h2>Để tiệm làm một món dành riêng cho bạn.</h2>${link('/custom-design','Gửi ý tưởng của bạn','btn')}</section></main>`;
}
function occasionSuggestions(o){
 const filtered=fixture.productsPaged.items.filter(x=>x.kind!=='CustomTemplate'&&(x.occasionSlug===o.slug||(x.occasionSlugs||[]).includes(o.slug)));
 return filtered.length?`<span class="eyebrow">GỢI Ý TỪ BỘ SƯU TẬP</span>`+filtered.map(x=>`<a class="occasion-suggestion" href="#/product/${x.slug}"><span>${esc(pname(x))}</span><b>${money(x.minPriceVnd)}</b></a>`).join(''):'<p>Chưa có sản phẩm mẫu cho dịp này. Bạn có thể gửi yêu cầu thiết kế riêng.</p>';
}
function selectEditorialOccasion(i){
 const o=fixture.occasions[i],n=occasionNote(i),spread=$('#occasionSpread');if(!o||!n||!spread)return;
 pickedOccasion=i;spread.dataset.tone=n.tone;const photo=$('#occasionPhoto');photo.src=occasionPicture(i);photo.alt=o.nameVi;
 $('#occasionNumber').textContent=n.number;$('#occasionName').textContent=o.nameVi;$('#occasionTitle').textContent=n.title;$('#occasionBody').textContent=n.body;$('#occasionLink').href='#/products?occasion='+o.slug;$('#occasionMini').innerHTML=occasionSuggestions(o);
 $$('.occasion-index button').forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
 const count=$('#occasionReelCount'),prev=$('#occasionPrev'),next=$('#occasionNext');if(count)count.textContent=String(i+1).padStart(2,'0')+' / '+String(fixture.occasions.length).padStart(2,'0');if(prev){prev.dataset.index=String(Math.max(0,i-1));prev.disabled=i===0}if(next){next.dataset.index=String(Math.min(fixture.occasions.length-1,i+1));next.disabled=i===fixture.occasions.length-1}const rail=$('.noel-reel-index'),active=rail?.querySelector('[aria-pressed=true]');if(rail&&active&&rail.scrollWidth>rail.clientWidth){const rr=rail.getBoundingClientRect(),ar=active.getBoundingClientRect();rail.scrollTo({left:rail.scrollLeft+ar.left-rr.left-(rr.width-ar.width)/2,behavior:document.body.classList.contains('no-motion')?'instant':'smooth'})}
 spread.classList.remove('page-turn');void spread.offsetWidth;spread.classList.add('page-turn');
}
const ateliers=[
 {title:'Kể một câu chuyện.',label:'Gửi ý tưởng',body:'Mô tả người nhận, hình dáng, màu sắc và ngân sách mong muốn. Có thể gửi ảnh tham khảo qua tài khoản.',art:'atelier-letter',fallback:'magnolia'},
 {title:'Chọn điều thật riêng.',label:'Duyệt mẫu & báo giá',body:'Tiệm gửi đề xuất, báo giá và thời gian dự kiến. Bạn xác nhận trước khi người thợ bắt đầu.',art:'atelier-proof',fallback:'spring-studio'},
 {title:'Đón món quà thành hình.',label:'Theo dõi thành phẩm',body:'Xem tiến độ, trao đổi và kiểm tra ảnh thành phẩm ngay trong không gian riêng của bạn.',art:'atelier-parcel',fallback:'bunny'}
];
function editorialCustom(){
 const i=Math.max(0,Math.min(2,atelierStep)),a=ateliers[i];
 const primary='atelier-custom';
 const fallback=theme==='christmas'?'winter-workshop':theme==='spring'?'spring-studio':'magnolia';
 return `<main id="main" class="page editorial-custom">
 <section class="custom-letter-hero"><div class="custom-letter-copy"><span class="eyebrow">THE DECOREX COMMISSION</span><h1>Một món quà.<br>Một câu chuyện.</h1><p>Không phải lấy từ kệ có sẵn, mà được làm từ ý tưởng, kỷ niệm và những điều chỉ bạn biết.</p>${btn('Bắt đầu gửi yêu cầu','new-custom','primary')}<p class="letter-hand">Từ tiệm, với yêu thương.</p></div><div class="custom-letter-art"><img src="${editorialAsset(primary,fallback)}" alt="Bàn làm việc tại xưởng thủ công"><div class="letter-stamp"><span>DECOREX</span><svg viewBox="0 0 64 64" aria-hidden="true"><path d="M32 52C18 38 4 27 10 16 17 4 29 12 32 18c3-6 15-14 22-2 6 11-8 22-22 36Z"/></svg><span>HANDMADE</span></div></div></section>
 <section class="atelier-process"><div class="atelier-process-head"><span class="eyebrow">TỪ Ý TƯỞNG ĐẾN THÀNH PHẨM</span><h2>Ba nhịp làm nên món quà.</h2></div>
 <div class="atelier-rail" role="group" aria-label="Các công đoạn">${yarnRail(i)}<div class="atelier-yarn-orbit" aria-hidden="true"><div class="real-yarn-ball"></div></div>${ateliers.map((x,j)=>`<button data-action="atelier-step" data-index="${j}" aria-pressed="${i===j}"><span class="atelier-knot">${j+1}</span><span>${x.label}</span></button>`).join('')}</div>
 <article class="atelier-process-detail" id="atelierDetail"><div class="atelier-stage-photo"><img id="atelierPhoto" src="${atelierPicture(i)}" alt="${esc(a.label)}"></div><div class="atelier-stage-copy"><span class="eyebrow" id="atelierLabel">${a.label}</span><h3 id="atelierTitle">${a.title}</h3><p id="atelierBody">${a.body}</p><div class="atelier-stage-controls"><button class="btn secondary" data-action="atelier-prev" aria-label="Công đoạn trước" ${i===0?'disabled':''}>‹ Trước</button><button class="btn secondary" data-action="atelier-next" ${i===2?'disabled':''}>Tiếp theo ›</button></div></div></article>
 </section><section class="atelier-finish"><p>Đã sẵn sàng kể câu chuyện của bạn?</p><h2>Tiệm sẽ lắng nghe.</h2>${btn('Gửi yêu cầu mẫu','new-custom')}</section></main>`;
}
function selectAtelier(i){
 if(!ateliers[i]||!$('#atelierDetail'))return;atelierStep=i;const a=ateliers[i],photo=$('#atelierPhoto');photo.src=atelierPicture(i);photo.alt=a.label;$('#atelierLabel').textContent=a.label;$('#atelierTitle').textContent=a.title;$('#atelierBody').textContent=a.body;
 $$('.atelier-rail button').forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));requestAtelierMotion();
 $('[data-action=atelier-prev]').disabled=i===0;$('[data-action=atelier-next]').disabled=i===2;
 const el=$('#atelierDetail');$('.atelier-rail')?.style.setProperty('--selected-knot',String(i));el.classList.remove('atelier-reveal');void el.offsetWidth;el.classList.add('atelier-reveal');
}
function editorialAbout(){
 const src=theme==='christmas'?'winter-workshop':theme==='spring'?'spring-garden':'magnolia';
 return `<main id="main" class="page editorial-about"><section class="about-type"><span class="eyebrow">THE ART OF MAKING SLOWLY</span><h1>Được làm<br>chậm rãi.</h1><div class="about-note"><p>Decorex là một ý tưởng về món quà thủ công: dành thời gian để làm nên điều có ý nghĩa, thay vì những sản phẩm giống hệt nhau.</p><a href="#/custom-design" class="editorial-link">Cùng tạo một món quà</a></div></section><section class="about-photo"><img src="${asset(src)}" alt="Không gian làm len và gói quà thủ công"><span>THE LITTLE ATELIER</span></section><section class="about-manifesto"><span class="eyebrow">Mỗi sợi len có một hành trình</span><h2>Không vội.<br>Không đại trà.</h2><div><p>Ý tưởng, chất liệu, màu sắc và sự tỉ mỉ là những gì làm mỗi món đồ trở nên đặc biệt.</p><p>Đây là concept mẫu; câu chuyện thương hiệu thật sẽ được Seller hoàn thiện.</p>${link('/products','Khám phá bộ sưu tập','btn')}</div></section></main>`;
}
function editorialPolicies(){return `<main id="main" class="page editorial-policy wrap"><header><span class="eyebrow">DECOREX / TRỢ GIÚP</span><h1>Những điều cần biết.</h1><p>Khung chính sách minh họa, chưa phải điều khoản mua bán thật.</p></header><div class="policy-index">${[['Đặt hàng & thanh toán','Chính sách thanh toán, tiền cọc và phương thức giao sẽ được áp dụng theo thông tin tại checkout của hệ thống.'],['Giao hàng','Phí và thời gian giao hàng thật phụ thuộc vào địa chỉ và khả năng chuẩn bị sản phẩm.'],['Đổi trả & hậu mãi','Yêu cầu hậu mãi được tiếp nhận trong tài khoản. Điều kiện và thời hạn chính thức chưa được thiết lập trong bản mẫu.'],['Quyền riêng tư','Bản mẫu không gửi dữ liệu cá nhân hoặc giao dịch đến backend.']].map(([h,b])=>`<details><summary>${h}</summary><p>${b}</p></details>`).join('')}</div></main>`}
function editorialDecorate(route,changed){
 editorialHeader();
 const main=stage.querySelector('main');if(!main)return;
 seasonalAtmosphere(main,route,changed);
 if(route==='/custom-design') { $('.atelier-rail')?.style.setProperty('--selected-knot',String(atelierStep));atelierSmooth=atelierStep/2;requestAtelierMotion(); }
 if(route.startsWith('/products')){
   main.classList.add('catalog-editorial');
   const h=main.querySelector('.heading-space');if(h){h.classList.remove('experience-title');h.classList.add('catalog-chapter');h.querySelector('.experience-title-art')?.remove();h.querySelector('.experience-edition')?.remove();const n=main.querySelectorAll('.product').length;h.insertAdjacentHTML('beforeend',`<div class="catalog-side"><span>${esc(editionWords[theme])}</span><strong>${String(n).padStart(2,'0')}</strong><small>SẢN PHẨM MẪU</small></div>`)}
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
 <div class="footer-navigation"><div class="footer-identity"><a class="footer-wordmark" href="#/">DECOREX</a><p>Quà tặng len thủ công tại Việt Nam.</p></div><nav aria-label="Khám phá"><h3>Khám phá</h3>${link('/products','Bộ sưu tập')}${link('/occasions','Theo dịp')}${link('/custom-design','Thiết kế riêng')}</nav><nav aria-label="Trợ giúp"><h3>Trợ giúp</h3>${link('/about','Câu chuyện của tiệm')}${link('/policies','Chính sách')}${link('/login','Tài khoản mẫu')}</nav><a class="footer-top" href="#main" data-action="footer-top" aria-label="Cuộn lên đầu trang">↑</a></div>
 <div class="fine"><span>DECOREX MOTION LAB · Bản thử nghiệm giao diện riêng tư</span><span>Ảnh và dữ liệu mô phỏng, không có thanh toán hay tài khoản thật.</span></div></footer>`;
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
function occasionPicture(i){return asset(occasionNote(i).art||"winter-gift");}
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
 if(document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches){if(!replay){nav(target);toast('Đăng nhập mô phỏng thành công')}return;}
 if(dxLoginScene)return;
 const edition={christmas:{outside:'winter-village',inside:'winter-workshop',eyebrow:'THE LITTLE WINTER WORKSHOP',title:'Cửa tiệm đã sáng đèn.',sub:'Chào mừng trở lại. Có một món quà nhỏ đang chờ bạn.',enter:'Mở cửa tiệm'},spring:{outside:'spring-garden',inside:'spring-studio',eyebrow:'BLOOM · A NEW BEGINNING',title:'Mùa xuân chờ bạn.',sub:'Bước qua khung hoa để trở về không gian nhỏ của mình.',enter:'Bước vào khu vườn'},atelier:{outside:'magnolia',inside:'scarf',eyebrow:'THE DECOREX ATELIER',title:'Một góc nhỏ của bạn.',sub:'Quà tặng được làm bằng tay và những điều đáng nhớ.',enter:'Bước vào tiệm'},thread:{outside:'spring-garden',inside:'spring-studio',eyebrow:'THREAD STORIES',title:'Câu chuyện tiếp tục.',sub:'Từng sợi len nối những điều bạn yêu.',enter:'Tiếp tục'},gift:{outside:'spring-gift',inside:'bunny',eyebrow:'GIFT STUDIO',title:'Một niềm vui mới.',sub:'Chào mừng quay trở lại Decorex.',enter:'Mở món quà'}}[theme]||{outside:'magnolia',inside:'gift',eyebrow:'DECOREX',title:'Chào mừng.',sub:'Không gian của riêng bạn.',enter:'Tiếp tục'};
 const el=document.createElement('div');el.className='cinematic-login cinema-'+theme;el.setAttribute('role','dialog');el.setAttribute('aria-modal','true');el.setAttribute('aria-label','Chào mừng vào Decorex');
 el.style.setProperty('--outside','url("'+asset(edition.outside)+'")');el.style.setProperty('--inside','url("'+asset(edition.inside)+'")');
 el.innerHTML=`<div class="cinema-outside"></div><div class="cinema-room"></div><div class="cinema-shade"></div><div class="cinema-grain"></div><div class="cinema-flakes" aria-hidden="true">${Array.from({length:25},(_,i)=>'<i style="--x:'+((i*37+7)%100)+'%;--d:'+(-i*.5)+'s;--t:'+(6+i%6)+'s;--s:'+(2+i%5)+'px"></i>').join('')}</div><header class="cinema-head"><span>DECOREX <small> / MOTION STUDIO</small></span><button class="cinema-skip">Bỏ qua ↗</button></header><div class="cinema-copy"><span>${edition.eyebrow}</span><h1>${edition.title}</h1><p>${edition.sub}</p><button class="cinema-enter">${edition.enter} <b aria-hidden="true">→</b></button></div><div class="cinema-chapter"><span>01</span><i></i><span>02</span></div>`;
 const previous=document.activeElement;document.body.append(el);stage.inert=true;$('.lab').inert=true;document.body.style.overflow='hidden';
 let opening=false,timer;function done(){if(!dxLoginScene)return;clearTimeout(timer);el.remove();stage.inert=false;$('.lab').inert=false;document.body.style.overflow='';dxLoginScene=null;if(!replay){nav(target);toast('Đăng nhập mô phỏng thành công')}else previous?.focus({preventScroll:true});}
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
 if(sleigh&&assetMap['deer-extended']&&assetMap['deer-folded']&&assetMap['santa-carriage']){
  sleigh.classList.add('has-gallop');
  sleigh.innerHTML='<div class="sleigh-carriage"><img src="'+asset('santa-carriage')+'" alt=""></div><svg class="sleigh-reins" viewBox="0 0 300 55" preserveAspectRatio="none"><path d="M91 21Q125 33 157 27T207 27T253 27T295 24" fill="none" stroke="#bf854f" stroke-width="2.6"/><path d="M91 22Q125 34 157 28T207 28T253 28T295 25" fill="none" stroke="#973d42" stroke-width="1.4"/></svg>'+[0,1,2].map((i)=>'<div class="galloping-deer deer-'+i+'" style="--run-phase:'+(-i*.15)+'s"><img class="run-extended" src="'+asset('deer-extended')+'" alt=""><img class="run-folded" src="'+asset('deer-folded')+'" alt=""></div>').join('');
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
function christmasGiftLogin(target,replay=false){
 const reduced=document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches;
 if(reduced){if(!replay){nav(target);toast('Đăng nhập mô phỏng thành công')}return;}
 if(dxLoginScene)return;
 const el=document.createElement('div');el.className='noel-gift-login';el.setAttribute('role','dialog');el.setAttribute('aria-modal','true');el.setAttribute('aria-label','Mở quà chào mừng Decorex');
 el.style.setProperty('--gift-room','url("'+asset('winter-workshop')+'")');
 el.innerHTML=`<div class="gift-login-backdrop"></div><div class="gift-login-light"></div>${noelGarlandFrame('gift-login-frame')}<header class="gift-login-head"><span>DECOREX <small> / ÉDITION NOËL</small></span><button class="gift-login-skip">Bỏ qua ↗</button></header><div class="gift-login-stage"><span class="gift-login-eyebrow">A LITTLE CHRISTMAS MAGIC</span><h1>Một món quà dành riêng cho bạn.</h1><div class="gift-volume" aria-hidden="true"><div class="gift-open-glow"></div><img class="gift-volume-base" src="${asset('noel-box-base')}" alt=""><img class="gift-volume-lid" src="${asset('noel-box-lid')}" alt=""><div class="gift-sparkles">${Array.from({length:16},(_,i)=>'<i style="--x:'+((i*29+12)%99)+'%;--y:'+((i*17+5)%90)+'%;--d:'+((i%5)*.08)+'s"></i>').join('')}</div></div><button class="gift-login-enter">Mở quà <b aria-hidden="true">✦</b></button><p>Từng mũi len, từng điều ấm áp.</p></div></div>`;
 const previous=document.activeElement;document.body.append(el);stage.inert=true;$('.lab').inert=true;document.body.style.overflow='hidden';
 let opening=false,timer,finishTimer;
 function finish(showFrame=true){if(!dxLoginScene)return;clearTimeout(timer);clearTimeout(finishTimer);el.remove();stage.inert=false;$('.lab').inert=false;document.body.style.overflow='';dxLoginScene=null;if(!replay){nav(target);toast('Đăng nhập mô phỏng thành công')}else previous?.focus({preventScroll:true});if(showFrame){document.body.insertAdjacentHTML('beforeend',noelGarlandFrame('noel-arrival-frame'));const frame=document.querySelector('.noel-arrival-frame');setTimeout(()=>frame?.remove(),3900)}}
 function openGift(){if(opening)return;opening=true;clearTimeout(timer);el.classList.add('gift-opening');finishTimer=setTimeout(()=>finish(true),2100);}
 dxLoginScene={el,done:finish};el.querySelector('.gift-login-enter').addEventListener('click',openGift);el.querySelector('.gift-login-skip').addEventListener('click',()=>finish(false));el.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();finish(false)}else if(e.key==='Tab'){let bs=[...el.querySelectorAll('button')],i=bs.indexOf(document.activeElement);e.preventDefault();bs[(i+(e.shiftKey?-1:1)+2)%2].focus()}});el.querySelector('.gift-login-enter').focus({preventScroll:true});timer=setTimeout(openGift,1300);
}
