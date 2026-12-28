'use strict';
/* Cross-route art direction and tactile commerce interaction.
   All role, stock, price, and checkout fixture logic remains in app.js. */
const motionAllowed=()=>!document.body.classList.contains('no-motion')&&!matchMedia('(prefers-reduced-motion: reduce)').matches;
const moods={
 atelier:{name:'THE HANDMADE ATELIER',description:'Từng mũi len, một dấu ấn của riêng bạn.'},
 thread:{name:'THE THREAD JOURNEY',description:'Một sợi len nối những điều dịu dàng.'},
 gift:{name:'LITTLE THINGS, BIG FEELINGS',description:'Những món quà nhỏ, thật riêng và thật vui.'},
 christmas:{name:'NOËL · THE WINTER WORKSHOP',description:'Mang hơi ấm của tiệm vào từng món quà.'},
 spring:{name:'BLOOM · THE SPRING ATELIER',description:'Gửi một mùa mới bằng những đóa hoa len.'}
};
/* A real sales ranking is never inferred from inventory, popularity or demo data. */
let winterBestSellers=[];
function winterCollection(){
 const catalog=fixture.productsPaged?.items||[],cats=fixture.categories||[];
 const eligible=p=>p&&p.isPublished===true&&p.kind!=='CustomTemplate'&&p.primaryImageUrl;
 const ranked=winterBestSellers.filter(x=>Number.isInteger(x.rank)&&x.rank>0&&x.soldQuantity>0&&x.product?.isPublished===true&&x.product.kind!=='CustomTemplate').slice(0,3);
 const groups=cats.map(category=>({category,items:catalog.filter(p=>p.categorySlug===category.slug&&eligible(p))}))
   .filter(g=>g.items.length).sort((a,b)=>b.items.length-a.items.length||a.category.nameVi.localeCompare(b.category.nameVi,'vi'));
 const picks=groups.slice(0,3).map(({items})=>items.find(p=>p.availabilityStatus==='InStock')||items[0]);
 const remainder=catalog.filter(p=>eligible(p)&&!picks.some(x=>x.id===p.id)).sort((a,b)=>Number(b.availabilityStatus==='InStock')-Number(a.availabilityStatus==='InStock'));
 while(picks.length<3&&remainder.length)picks.push(remainder.shift());
 const isRanked=ranked.length>0;
 const sets=isRanked?ranked:picks.map(product=>({product}));
 const entries=sets.map(({product,rank},i)=>{
   const name=pname(product),price=product.minPriceVnd>0?money(product.minPriceVnd):'';
   return `<a class="winter-curated-item" href="#/product/${encodeURIComponent(product.slug)}" aria-label="${esc(name)}" data-product-slug="${esc(product.slug)}">
    <div class="winter-curated-image"><div class="winter-showcase-window"><img src="${esc(productImg(product))}" alt="${esc(name)}" loading="lazy"></div><div class="winter-showcase-cord" aria-hidden="true"></div>
    <span class="winter-curated-number">${isRanked?`<small>TOP</small><b>${rank}</b>`:'<span aria-hidden="true">✳</span>'}</span></div>
    <div class="winter-curated-caption"><span class="winter-curated-kicker">${isRanked?'ĐƯỢC YÊU THÍCH':'GỢI Ý TỪ TIỆM'}</span><h3>${esc(name)}</h3><p>${price?esc(price):'Khám phá món quà'}</p><span class="winter-curated-arrow" aria-hidden="true">↗</span></div></a>`;
 }).join('');
 return `<section class="winter-selection winter-shop-world winter-curated winter-showcase" aria-label="${isRanked?'Quà bán chạy':'Quà nổi bật'}" data-ranking="${isRanked?'best-sellers':'editorial'}">
 <div class="winter-shop-glow" aria-hidden="true"></div><div class="winter-shop-inner">
 <div class="winter-shop-intro winter-showcase-heading"><div><span class="eyebrow">DECOREX · NOËL / THE GIFT WINDOW</span><h2>${isRanked?'Quà bán chạy':'Những món quà'}<br><em>${isRanked?'nhất tiệm.':'của mùa đông.'}</em></h2></div><div><p>${isRanked?'Những món được khách chọn nhiều nhất, dựa trên số lượng đã bán và giao thành công.':'Một vài gợi ý từ bộ sưu tập quà len của tiệm. Mỗi món là một chút ấm áp mang về nhà.'}</p><a class="winter-quiet-link" href="#/products">Khám phá bộ sưu tập <span aria-hidden="true">↗</span></a></div></div>
 ${sets.length?`<div class="winter-showcase-rail" aria-hidden="true"><span></span><span>✦</span><span></span></div><div class="winter-curated-grid" data-count="${sets.length}">${entries}</div>`:`<div class="winter-curated-empty"><p>Bộ sưu tập đang được cập nhật.</p><a href="#/products" class="winter-quiet-link">Ghé bộ sưu tập →</a></div>`}
 </div></section>`;
}
// Compatibility for old event handlers. No indexed product buttons remain in the curated collection.
function selectWinterFeature(i){}
let sharedPhoto=null;
function decorateExperience(route,changed){
 const main=stage.querySelector('main');if(!main)return;
 const mood=moods[theme]||moods.atelier;
 const routeType=route.startsWith('/product/')?'detail':route.startsWith('/products')?'catalog':route.startsWith('/account')||route.startsWith('/seller')||route.startsWith('/owner')?'workspace':route==='/checkout'?'checkout':route==='/login'?'auth':route==='/'?'home':'content';
 main.dataset.screen=routeType;document.body.dataset.screen=routeType;
 const moodImage=theme==='christmas'?'winter-gifts':theme==='spring'?'spring-studio':themeInfo[theme].hero;
 document.body.style.setProperty('--mood-image',`url("${asset(moodImage)}")`);
 if(changed&&motionAllowed())main.classList.add('journey-enter');
 const title=main.querySelector(':scope > .heading-space');
 if(title&&routeType!=='detail'){
  title.classList.add('experience-title');
  title.insertAdjacentHTML('beforeend',`<div class="experience-title-art" aria-hidden="true"></div><span class="experience-edition">${esc(mood.name)}</span>`);
 }
 if(routeType==='checkout'&&main.querySelector('.checkout')){
  const row=document.createElement('div');row.className='commerce-steps';row.innerHTML='<span class="complete">✓ Giỏ hàng</span><span class="active">2 · Thông tin và thanh toán</span><span>3 · Xác nhận</span>';main.querySelector('.checkout').before(row);
 }
 if(routeType==='workspace'&&!main.querySelector('.auth-shell')){
  let side=main.querySelector('.sidebar');if(side){const foot=document.createElement('div');foot.className='sidebar-edition';foot.innerHTML=`<span>${esc(mood.name)}</span><small>Bản trải nghiệm mẫu</small>`;side.append(foot)}
 }
 // Mark actual product links for a seamless picture-to-picture transition.
 if(changed&&routeType==='detail'&&sharedPhoto){
  const made=main.querySelector('.detail-image img'),from=sharedPhoto;sharedPhoto=null;
  if(made&&motionAllowed()){
   requestAnimationFrame(()=>{const to=made.getBoundingClientRect();if(!to.width||Date.now()-from.time>1200)return;
    const ghost=document.createElement('img');ghost.src=made.src;ghost.className='shared-product-flight';Object.assign(ghost.style,{left:to.left+'px',top:to.top+'px',width:to.width+'px',height:to.height+'px'});document.body.append(ghost);
    const dx=from.rect.left-to.left,dy=from.rect.top-to.top,sx=from.rect.width/to.width,sy=from.rect.height/to.height;
    if(!ghost.animate){ghost.remove();return}made.style.opacity='0';
    const a=ghost.animate([{transform:`translate(${dx}px,${dy}px) scale(${sx},${sy})`,borderRadius:'12px'},{transform:'none',borderRadius:getComputedStyle(made).borderRadius}],{duration:560,easing:'cubic-bezier(.2,.8,.2,1)'});
    a.onfinish=a.oncancel=()=>{ghost.remove();made.style.opacity=''};setTimeout(()=>{ghost.remove();made.style.opacity=''},850)
   });
  }
 }else if(changed&&routeType!=='detail')sharedPhoto=null;
}
document.addEventListener('click',e=>{
 let a=e.target.closest('a[href^="#/product/"]'),img=a?.closest('.product')?.querySelector('.product-img img');
 if(img&&motionAllowed()){const r=img.getBoundingClientRect();sharedPhoto={rect:{left:r.left,top:r.top,width:r.width,height:r.height},time:Date.now()}}
},true);
document.addEventListener('pointermove',e=>{
 if(!motionAllowed())return;
 const card=e.target.closest('.product'),detail=e.target.closest('.detail-image');
 if(card){const r=card.getBoundingClientRect();card.style.setProperty('--card-x',((e.clientX-r.left)/r.width-.5)*6+'deg');card.style.setProperty('--card-y',((e.clientY-r.top)/r.height-.5)*-6+'deg');card.style.setProperty('--card-light-x',(e.clientX-r.left)+'px');card.style.setProperty('--card-light-y',(e.clientY-r.top)+'px')}
 if(detail){const r=detail.getBoundingClientRect();detail.style.setProperty('--zoom-x',Math.max(0,Math.min(100,(e.clientX-r.left)/r.width*100))+'%');detail.style.setProperty('--zoom-y',Math.max(0,Math.min(100,(e.clientY-r.top)/r.height*100))+'%')}
},{passive:true});
document.addEventListener('pointerout',e=>{let c=e.target.closest('.product');if(c&&!c.contains(e.relatedTarget)){c.style.setProperty('--card-x','0deg');c.style.setProperty('--card-y','0deg')}});
/* Native scroll, no scroll hijacking. The product feature background and soft
   ribbon lighting respond continuously while entering/leaving the viewport. */
let commerceFrame=0;
function commerceScroll(){commerceFrame=0;if(!motionAllowed())return;for(const f of document.querySelectorAll('.winter-feature,.spring-feature,.experience-title')){const r=f.getBoundingClientRect();if(r.bottom<0||r.top>innerHeight)continue;const center=(r.top+r.height*.5-innerHeight*.5)/Math.max(innerHeight,1);f.style.setProperty('--scene-travel',Math.max(-8,Math.min(8,-center*14))+'px')}}
window.addEventListener('scroll',()=>{if(!commerceFrame)commerceFrame=requestAnimationFrame(commerceScroll)},{passive:true});
