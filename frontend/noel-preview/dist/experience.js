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
function winterCollection(){
 const ps=fixture.productsPaged.items,p=ps[0];
 return `<section class="winter-selection winter-shop-world" aria-label="Bộ sưu tập Giáng sinh">
 <div class="winter-shop-glow" aria-hidden="true"></div>
 <div class="winter-shop-inner">
 <div class="winter-shop-intro scroll-reveal"><div><span class="eyebrow">FROM THE WORKSHOP · NOËL COLLECTION</span><h2>Hơi ấm<br>được dệt nên.</h2></div><div><p>Chặng cuối của câu chuyện là chọn một món quà. Mỗi món len trong bộ sưu tập vẫn mang theo màu sắc, ánh sáng và chất liệu từ xưởng nhỏ ngày đông.</p><a class="winter-quiet-link" href="#/products">Xem toàn bộ bộ sưu tập</a></div></div>
 <div class="winter-feature scroll-reveal" id="winterFeature">
  <div class="winter-feature-art"><img id="winterFeatureImage" src="${productImg(p)}" alt="${esc(pname(p))}"><span class="winter-feature-medal">MADE<br>WITH<br>LOVE</span><div class="winter-feature-ribbon"></div></div>
  <div class="winter-feature-content">
    <span class="eyebrow">CHỌN MÓN QUÀ CỦA BẠN</span>
    <div id="winterFeatureBadge">${badge(p.availabilityStatus)}</div>
    <h3 id="winterFeatureName">${esc(pname(p))}</h3>
    <p id="winterFeatureCaption">${esc(productContext(p))}</p>
    <div id="winterFeaturePrice" class="winter-feature-price">${money(p.minPriceVnd)}</div>
    <a class="btn winter-shop-button" id="winterFeatureLink" href="#/product/${p.slug}">Xem món quà</a>
    <div class="winter-feature-picks" aria-label="Chọn món quà">${ps.map((x,i)=>`<button data-action="winter-feature" data-index="${i}" aria-label="${esc(pname(x))}" aria-pressed="${i===0}"><span>${esc(["Hoa len","Thỏ len","Khăn len","Thiết kế riêng"][i])}</span></button>`).join('')}</div>
   </div>
 </div>
 <div class="winter-gift-index scroll-reveal"><div><span class="eyebrow">THE GIFT CORRESPONDENCE</span><h2>Chọn theo câu chuyện.</h2></div><a href="#/occasions" class="gift-index-letter"><span>DECOREX · GIFT NOTES</span><strong>Món quà dành cho ai?</strong><small>Mở sổ quà theo từng dịp <span>→</span></small></a></div>
 </div></section>`;
}
function selectWinterFeature(i){
 const p=fixture.productsPaged.items[i],f=$('#winterFeature');if(!p||!f)return;
 const im=$('#winterFeatureImage');im.src=productImg(p);im.alt=pname(p);$('#winterFeatureBadge').innerHTML=badge(p.availabilityStatus);$('#winterFeatureName').textContent=pname(p);$('#winterFeatureCaption').textContent=productContext(p);$('#winterFeaturePrice').textContent=money(p.minPriceVnd);$('#winterFeatureLink').href='#/product/'+p.slug;
 $$('.winter-feature-picks button').forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
 f.classList.remove('gift-change');void f.offsetWidth;f.classList.add('gift-change');
}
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
