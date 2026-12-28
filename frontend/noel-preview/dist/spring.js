'use strict';
/* Original Decorex Bloom implementation. Canvas projects a flower canopy in 3D
   with independent depth, camera movement, pointer response and bloom dispersal.
   No copied reference assets, WebGL dependency or music. */
function springHome(){
 const products=fixture.productsPaged.items;
 return `<main id="main" class="page spring-page">
  <section class="spring-hero" aria-label="Bộ sưu tập mùa xuân">
   <div class="spring-hero-back">${image('spring-studio','Bó hoa len mùa xuân và hộp quà thủ công')}</div>
   <div class="spring-hero-veil"></div>
   <div class="spring-petals" aria-hidden="true">${Array.from({length:24},(_,i)=>`<i style="--x:${(i*39.7)%100}%;--d:${6+(i%7)}s;--delay:-${i*.83}s;--sz:${7+i%5*4}px;--h:${i%3}"></i>`).join('')}</div>
   <div class="spring-hero-copy">
    <span class="eyebrow">DECOREX · THE SPRING ATELIER</span>
    <h1>Mùa xuân<br>nở trong tay.</h1>
    <p>Những đóa hoa không bao giờ tàn. Từng mũi len kết thành một lời chúc dành cho người bạn thương.</p>
    <div class="button-row"><button class="btn" data-action="spring-shop">Khám phá bộ sưu tập</button>${link('/custom-design','Thiết kế riêng','btn secondary')}</div>
   </div>
   <div class="spring-caption">HANDMADE FOR A NEW BEGINNING</div>
   <a class="spring-welcome-link" href="#/login">Trải nghiệm welcome mùa xuân</a>
  </section>
  <section class="spring-collection wrap section scroll-reveal">
   <header class="spring-section-head"><div><span class="eyebrow">THE FLOWER EDIT</span><h2 class="section-title">Gửi một mùa hoa.</h2></div><p>Chọn món quà len từ bộ sưu tập mẫu của Decorex, hoặc đặt thiết kế riêng bằng màu sắc bạn yêu.</p></header>
   <div class="spring-feature" id="springFeature">
    <div class="spring-feature-art"><img id="springFeatureImage" src="${productImg(products[0])}" alt="${esc(pname(products[0]))}"><div class="spring-feature-ring"></div></div>
    <div class="spring-feature-text"><span id="springFeatureBadge">${badge(products[0].availabilityStatus)}</span><h3 id="springFeatureName">${esc(pname(products[0]))}</h3><p id="springFeaturePrice">${money(products[0].minPriceVnd)}</p><p>Được làm từ từng sợi len mềm, mang đến một dấu ấn riêng cho những ngày đầu mùa.</p><a class="btn" id="springFeatureLink" href="#/product/${products[0].slug}">Xem sản phẩm</a>
    <div class="spring-picks" aria-label="Chọn sản phẩm">${products.map((p,i)=>`<button data-action="spring-pick" data-index="${i}" aria-label="${esc(pname(p))}" aria-pressed="${i===0}"><img src="${productImg(p)}" alt=""></button>`).join('')}</div></div>
   </div>
   <div class="section-head" style="margin-top:42px"><h2 class="section-title">Quà của riêng bạn.</h2>${link('/products','Xem tất cả','textlink')}</div><div class="product-grid stagger">${products.map((p,i)=>tagged(productCard(p),i)).join('')}</div></section>
  <section class="spring-garden-strip scroll-reveal"><h2>Một khu vườn dành riêng cho bạn.</h2><p>Đăng nhập để bước vào khu vườn mùa xuân tương tác, rồi tiếp tục theo dõi đơn hàng và thiết kế riêng.</p>${link('/login','Bước vào khu vườn','btn')}</section>
 </main>`;
}
function selectSpringBouquet(i){
 const p=fixture.productsPaged.items[i],f=$('#springFeature');if(!p||!f)return;
 const art=$('#springFeatureImage');art.src=productImg(p);art.alt=pname(p);$('#springFeatureBadge').innerHTML=badge(p.availabilityStatus);$('#springFeatureName').textContent=pname(p);$('#springFeaturePrice').textContent=money(p.minPriceVnd);$('#springFeatureLink').href='#/product/'+p.slug;
 $$('.spring-picks button').forEach((b,j)=>b.setAttribute('aria-pressed',String(i===j)));
 f.classList.remove('spring-change');void f.offsetWidth;f.classList.add('spring-change');
}
function springDashboardWelcome(title,sub){
 return `<div class="welcome spring-dashboard-welcome enter"><div><span class="eyebrow">BLOOM · ${role==='Customer'?'YOUR SPRING GARDEN':role.toUpperCase()+' WORKSPACE'}</span><h1 class="section-title">${title}</h1><p>${sub}</p><button class="spring-replay" data-action="spring-replay">Xem lại lời chào mùa xuân</button></div><div class="spring-dash-flower" aria-hidden="true"><img src="${asset('spring-studio')}" alt=""><span></span></div></div>`;
}
let springScene=null;
function showSpringWelcome(target,replay=false){
 if(springScene)return;
 const reduced=document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches;
 if(reduced&&!replay){nav(target);toast('Đăng nhập mô phỏng thành công');return}
 const name=role==='Customer'?'Minh Anh':role;
 const el=document.createElement('section');el.className='spring-welcome-screen';el.setAttribute('role','dialog');el.setAttribute('aria-modal','true');el.setAttribute('aria-label','Lời chào mùa xuân');
 el.innerHTML=`<div class="spring-welcome-bg"></div><canvas class="spring-canopy" aria-hidden="true"></canvas><div class="spring-welcome-grain"></div><div class="spring-welcome-top"><span>DECOREX <small> / BLOOM</small></span><button data-action="spring-skip">Bỏ qua</button></div>
 <div class="spring-welcome-main"><span class="spring-welcome-kicker">THE GARDEN OPENS FOR YOU</span><h1>Chào ${esc(name)}.</h1><p>Một mùa mới. Một khu vườn nhỏ dành riêng cho bạn.</p><button class="spring-gate" data-action="spring-continue">Bước vào ${role==='Customer'?'khu vườn':'không gian làm việc'}</button></div>
 <div class="spring-welcome-bottom"><span>Di chuyển chuột để chạm vào hoa</span><span>Cuộn để khám phá khu vườn</span></div>`;
 document.body.append(el);document.body.style.overflow='hidden';
 const oldFocus=document.activeElement;stage.inert=true;$('.lab').inert=true;
 const canvas=el.querySelector('canvas'),ctx=canvas.getContext('2d',{alpha:true});
 springScene={el,canvas,ctx,target,replay,oldFocus,reduced,raf:0,prev:0,w:1,h:1,points:[],sprites:[],petals:[],mx:.5,my:.5,actualX:.5,actualY:.5,hover:false,burst:0,travel:0,scroll:0,closing:false,resize:null,zd:0};
 initSpringScene(springScene);
 el.querySelector('.spring-gate').focus({preventScroll:true});
 el.addEventListener('pointermove',e=>{if(!springScene)return;springScene.mx=e.clientX/springScene.w;springScene.my=e.clientY/springScene.h});
 el.addEventListener('pointerleave',()=>{if(springScene){springScene.mx=.5;springScene.my=.5}});
 const gate=el.querySelector('.spring-gate');
 gate.addEventListener('pointerenter',()=>{if(springScene)springScene.hover=true});
 gate.addEventListener('pointerleave',()=>{if(springScene)springScene.hover=false});
 el.addEventListener('wheel',e=>{e.preventDefault();if(springScene)springScene.scroll=Math.max(-40,Math.min(200,springScene.scroll+e.deltaY*.028))},{passive:false});
 let touchY=0;el.addEventListener('touchstart',e=>touchY=e.touches[0].clientY,{passive:true});el.addEventListener('touchmove',e=>{if(springScene){let y=e.touches[0].clientY;springScene.scroll+=Math.max(-8,Math.min(8,(touchY-y)*.07));touchY=y}},{passive:true});
 el.addEventListener('keydown',e=>{if(!springScene)return;if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();springScene.scroll+=e.key==='ArrowDown'?6:-6}if(e.key==='Tab'){const bs=[el.querySelector('[data-action=spring-skip]'),gate],i=bs.indexOf(document.activeElement);e.preventDefault();bs[(i+1)%2].focus()}});
}
function finishSpringWelcome(immediate=false){
 const s=springScene;if(!s||s.closing)return;s.closing=true;s.hover=true;
 function done(){
  cancelAnimationFrame(s.raf);window.removeEventListener('resize',s.resize);s.el.remove();springScene=null;document.body.style.overflow='';stage.inert=false;$('.lab').inert=false;
  if(!s.replay){nav(s.target);toast('Đăng nhập mô phỏng thành công')}else s.oldFocus?.focus({preventScroll:true});
 }
 if(immediate||s.reduced)done();else{s.el.classList.add('spring-opening');setTimeout(done,680)}
}
function initSpringScene(s){
 if(!s.ctx)return;
 let seed=739123;function rnd(){seed=(seed*1664525+1013904223)>>>0;return seed/4294967296}
 const palettes=[['#f3a3c7','#ffe7ee','#a23f75'],['#b4a0eb','#f0dcff','#644898'],['#f7b56f','#fff0bc','#b66e3e'],['#f7d9d9','#fff7e7','#b36c91'],['#b9be9c','#e4eace','#526b52']];
 const mk=(colors,k)=>{
  const c=document.createElement('canvas');c.width=c.height=128;let x=c.getContext('2d'),[mid,light,dark]=colors;
  x.translate(64,64);
  if(k===4){x.rotate(-.55);let g=x.createLinearGradient(-25,0,26,0);g.addColorStop(0,dark);g.addColorStop(.55,mid);g.addColorStop(1,light);x.fillStyle=g;x.beginPath();x.moveTo(0,-52);x.bezierCurveTo(46,-28,46,20,0,51);x.bezierCurveTo(-35,23,-35,-23,0,-52);x.fill();x.strokeStyle='#ecebd855';x.lineWidth=1.9;x.beginPath();x.moveTo(0,-42);x.lineTo(0,42);x.stroke();for(let a=-30;a<35;a+=12){x.beginPath();x.moveTo(0,a);x.lineTo(20,a-12);x.moveTo(0,a);x.lineTo(-20,a-10);x.stroke()}return c}
  const count=k===1?7:k===2?6:5;
  for(let j=0;j<count;j++){x.save();x.rotate(j*Math.PI*2/count);let g=x.createRadialGradient(-5,-28,2,0,-29,30);g.addColorStop(0,light);g.addColorStop(.6,mid);g.addColorStop(1,dark);x.fillStyle=g;x.beginPath();x.moveTo(0,5);x.bezierCurveTo(-32,-20,-26,-48,-12,-51);x.bezierCurveTo(-4,-60,3,-52,5,-48);x.bezierCurveTo(21,-59,38,-22,0,5);x.fill();x.strokeStyle=light+'80';x.lineWidth=1.3;for(let j2=-2;j2<3;j2++){x.beginPath();x.moveTo(0,-4);x.quadraticCurveTo(10*j2,-20,6*j2,-40);x.stroke()}x.restore()}
  let g=x.createRadialGradient(-2,-3,1,0,0,13);g.addColorStop(0,'#fff3bd');g.addColorStop(1,'#bd8d51');x.fillStyle=g;x.beginPath();x.arc(0,0,10,0,Math.PI*2);x.fill();for(let j=0;j<9;j++){x.fillStyle=j%2?'#efbf65':'#ffe3a2';x.beginPath();x.arc(Math.sin(j*2.4)*7,Math.cos(j*2.4)*7,1.8,0,Math.PI*2);x.fill()}
  return c;
 };
 s.sprites=palettes.map(mk);
 const n=window.innerWidth<700?550:1450;
 // Flower positions occupy an elliptical arch around the open centre;
 // actual z coordinates drive perspective, size, fog and traversal.
 for(let i=0;i<n;i++){
  const a=rnd()*Math.PI*2, lower=Math.sin(a)>.42;let angle=lower?(rnd()<.5?.25:Math.PI-.25)+(rnd()-.5)*.65:a;
  let radial=8.5+Math.pow(rnd(),1.3)*10.0;
  const depth=4+rnd()*92, y=Math.sin(angle)*radial*.73-1.6;
  s.points.push({x:Math.cos(angle)*radial,y,z:depth,scale:.4+rnd()*1.05,kind:rnd()<.22?4:Math.floor(rnd()*4),phase:rnd()*Math.PI*2,spin:(rnd()-.5)*.5,burstX:(rnd()-.5)*2.6,burstY:(rnd()-.5)*2.1});
 }
 s.petals=Array.from({length:window.innerWidth<700?28:52},()=>({x:rnd(),y:rnd(),z:rnd(),phase:rnd()*6.28,vel:.025+rnd()*.09,kind:Math.floor(rnd()*4)}));
 s.resize=()=>{s.w=s.el.clientWidth;s.h=s.el.clientHeight;let dpr=Math.min(devicePixelRatio||1,1.7);s.canvas.width=Math.round(s.w*dpr);s.canvas.height=Math.round(s.h*dpr);s.ctx.setTransform(dpr,0,0,dpr,0,0)};
 window.addEventListener('resize',s.resize);s.resize();
 drawSpringScene(s,performance.now());
}
function drawSpringScene(s,now){
 if(springScene!==s)return;
 const ctx=s.ctx,w=s.w,h=s.h,dt=Math.min(.045,Math.max(0,(now-(s.prev||now))/1000));s.prev=now;
 const frozen=s.reduced||document.body.classList.contains('no-motion')||matchMedia('(prefers-reduced-motion: reduce)').matches;
 if(!frozen){s.burst+=(Number(s.hover||s.closing)-s.burst)*Math.min(1,dt*3.8);s.actualX+=(s.mx-s.actualX)*Math.min(1,dt*5);s.actualY+=(s.my-s.actualY)*Math.min(1,dt*5);s.travel+=(s.scroll-s.travel)*Math.min(1,dt*2.3);s.zd+=(s.hover?0:dt*2.0)}
 const time=now/1000,burst=s.burst*s.burst*(3-2*s.burst),cam=s.travel+s.zd,cx=w*.5,cy=h*.48,focus=Math.min(w,h)*.78;
 ctx.clearRect(0,0,w,h);
 const slots=[];
 for(const p of s.points){
  const z=((p.z-cam)%92+92)%92+3.1;
  let x=cx+(p.x-(s.actualX-.5)*1.3)*focus/z, y=cy+(p.y-(s.actualY-.5)*.8+Math.sin(time*.35+p.phase)*.09)*focus/z;
  const size=Math.min(h*.28,focus*p.scale/z*1.75);
  if(x<-size||x>w+size||y<-size||y>h+size)continue;
  const dx=x-s.actualX*w,dy=y-s.actualY*h,d=Math.hypot(dx,dy),rep=Math.max(0,1-d/160);
  if(!frozen){x+=dx/(d||1)*rep*57;y+=dy/(d||1)*rep*57;}
  x+=(x-cx)*burst*1.35+p.burstX*w*.21*burst;y+=(y-cy)*burst*1.35+p.burstY*h*.23*burst;
  const a=Math.min(1,(z-3.1)/5,Math.max(0,(95-z)/25))*(p.kind===4?.46:.78);
  slots.push({p,z,x,y,size:size*(1-burst*.76),alpha:a,rep});
 }
 slots.sort((a,b)=>b.z-a.z);
 for(const j of slots){const {p,x,y,size,alpha,rep}=j;if(alpha<=0||size<=1)continue;ctx.save();ctx.translate(x,y);ctx.globalAlpha=alpha*(1-burst*.28);ctx.rotate(p.spin+(frozen?0:Math.sin(time*.5+p.phase)*.14));
  const glowMix=Math.max(0,Math.min(1,(burst-.18)/.65));
  if(glowMix<1){ctx.globalAlpha=alpha*(1-glowMix);if(rep>.4){ctx.shadowColor='#ffdfc2';ctx.shadowBlur=rep*12;}ctx.drawImage(s.sprites[p.kind],-size/2,-size/2,size,size)}
  if(glowMix>0){ctx.globalAlpha=alpha*glowMix;ctx.shadowBlur=9;ctx.shadowColor=p.kind===1?'#c9aaff':'#f6b68f';ctx.fillStyle=p.kind===1?'#dfd0ff':p.kind===2?'#fcdca5':'#ffbdd5';ctx.beginPath();ctx.arc(0,0,Math.max(1,size*.22),0,6.283);ctx.fill()}ctx.restore();
 }
 // Drifting foreground petals: distinct from the 3D canopy.
 for(const p of s.petals){if(!frozen){p.y+=dt*p.vel*(1+burst*3);if(p.y>1.13){p.y=-.12;p.x=(p.x+.371)%1}}
  let x=p.x*w+Math.sin(time*.75+p.phase)*30-(s.actualX-.5)*50*p.z+burst*(p.x-.5)*w*.5,y=p.y*h+(s.actualY-.5)*-25*p.z,sz=7+p.z*p.z*24;ctx.save();ctx.translate(x,y);ctx.rotate(p.phase+time*.4);ctx.scale(.55+Math.abs(Math.sin(time*1.7+p.phase))*.45,1);ctx.globalAlpha=.36+p.z*.45;let g=ctx.createLinearGradient(0,-sz/2,0,sz/2);g.addColorStop(0,'#ffe5f0');g.addColorStop(1,p.kind===1?'#a98ce7':'#d887a8');ctx.fillStyle=g;ctx.beginPath();ctx.moveTo(0,sz*.5);ctx.bezierCurveTo(-sz*.66,0,-sz*.41,-sz*.57,0,-sz*.4);ctx.bezierCurveTo(sz*.45,-sz*.63,sz*.58,0,0,sz*.5);ctx.fill();ctx.restore();
 }
 s.el.style.setProperty('--spring-drift',Math.sin(cam*.027)*6+'%');
 s.el.style.setProperty('--spring-glow-x',s.actualX*100+'%');s.el.style.setProperty('--spring-glow-y',s.actualY*100+'%');s.el.style.setProperty('--spring-burst',burst);
 if(!frozen)s.raf=requestAnimationFrame(t=>drawSpringScene(s,t));
}
document.addEventListener('pointermove',e=>{const h=$('.spring-hero');if(!h||document.body.classList.contains('no-motion'))return;const r=h.getBoundingClientRect();h.style.setProperty('--sx',((e.clientX-r.left)/r.width-.5)*10+'px');h.style.setProperty('--sy',((e.clientY-r.top)/r.height-.5)*7+'px')},{passive:true});
