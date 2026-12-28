import {spawn} from 'node:child_process';
import {mkdtempSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';

const port = Number(process.env.DECOREX_UI_PORT || 3092);
if (![3091,3092,13092].includes(port)) throw Error('Use a documented loopback preview port.');
const url = 'http://127.0.0.1:'+port+'/';
const profile=mkdtempSync(join(tmpdir(),'decorex-ui-smoke-'));
const cdpPort=Number(process.env.DECOREX_CDP_PORT||19385);
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--no-sandbox','--remote-debugging-port='+cdpPort,'--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const results=[],writes=[],errors=[];
let ws,seq=0,pending=new Map();
async function check(name,predicate){
  for(let i=0;i<80;i++){let ok=false;try{ok=await ev(predicate)}catch{}if(ok){results.push({name,pass:true});return true}await sleep(100)}
  results.push({name,pass:false});return false;
}
function command(method,params={}){return new Promise((resolve,reject)=>{let id=++seq;pending.set(id,[resolve,reject]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.text);return r.result.value}
try{
 let target;
 for(let i=0;i<80;i++){try{target=(await(await fetch('http://127.0.0.1:'+cdpPort+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Chromium did not start. Set DECOREX_CHROMIUM_PATH to an executable on your machine.');
 ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')errors.push(x.params.exceptionDetails.text);else if(x.method==='Network.requestWillBeSent'&&x.params.request.url.includes('/api/v1/')&&!['GET','HEAD'].includes(x.params.request.method))writes.push(x.params.request.method+' '+x.params.request.url)};
 await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
 await command('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 if(!await check('actual published catalog loads','typeof liveCatalog!=="undefined"&&!liveBusy&&liveCatalog.totalCount>0&&!!document.querySelector("#liveFilter")'))throw Error('API data did not load.');
 const count=await ev('liveCatalog.totalCount');
 await ev("nav('/')");
 await check('homepage has bounded, labeled gift window and no empty picks','!liveBusy&&path()==="/"&&document.querySelectorAll(".winter-curated-item").length>0&&document.querySelectorAll(".winter-curated-item").length<=3&&[...document.querySelectorAll(".winter-curated-caption h3")].every(x=>x.textContent.trim())&&!document.querySelector(".winter-feature-picks")');
 const firstSlug=await ev('document.querySelector(".winter-curated-item").dataset.productSlug');
 await check('ranking is real or neutral, never fabricated','document.querySelector(".winter-showcase").dataset.ranking==="best-sellers"?winterBestSellers.length>0&&[...document.querySelectorAll(".winter-curated-item")].every((el,i)=>el.dataset.productSlug===winterBestSellers[i].product.slug):!document.querySelector(".winter-curated-number b")');
 // Exercise the ranked renderer in detached markup only. No catalog/order mutation.
 await check('three positive rankings render exact unaltered positions and product links',`(()=>{const old=winterBestSellers;try{const picks=fixture.productsPaged.items.filter(p=>p.isPublished===true&&p.kind!=="CustomTemplate").slice(0,3);if(picks.length<3)return false;winterBestSellers=picks.map((product,i)=>({product,rank:i+1,soldQuantity:3-i}));const tpl=document.createElement("template");tpl.innerHTML=winterCollection();return tpl.content.querySelector(".winter-showcase").dataset.ranking==="best-sellers"&&[...tpl.content.querySelectorAll(".winter-curated-number b")].map(x=>x.textContent).join(",")==="1,2,3"&&[...tpl.content.querySelectorAll(".winter-curated-item")].every((x,i)=>x.dataset.productSlug===picks[i].slug)}finally{winterBestSellers=old}})()`);
 await ev('document.querySelector(".winter-curated-item").click()');
 await check('homepage gift opens matching real product',`!liveBusy&&path()===${JSON.stringify('/product/'+firstSlug)}&&liveDetails[${JSON.stringify(firstSlug)}]?.slug===${JSON.stringify(firstSlug)}`);
 await ev("nav('/')");
 await check('homepage returns without excess blank rows','!liveBusy&&!!document.querySelector(".winter-curated-grid")&&document.querySelector(".winter-curated-grid").getBoundingClientRect().height<1200');
 await check('homepage product photos load fully without clipping or zoom','[...document.querySelectorAll(".winter-curated-image img")].every(x=>x.complete&&x.naturalWidth>0&&getComputedStyle(x).objectFit==="contain"&&getComputedStyle(x).transform==="none")');
 if(process.env.DECOREX_PRIVATE_QA_SCREENSHOT){
  await ev('document.querySelector(".winter-curated-grid").scrollIntoView({block:"center",behavior:"instant"})');await sleep(400);
  const x=await command('Page.captureScreenshot',{format:'png'});writeFileSync(process.env.DECOREX_PRIVATE_QA_SCREENSHOT,Buffer.from(x.data,'base64'),{mode:0o600});
 }


 await command('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true});
 await check('mobile curated grid stays inside viewport','[...document.querySelectorAll(".winter-curated-item")].every(x=>{let r=x.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1})');
 await command('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});

 const ready=await ev(`(async()=>{let page=1;while(page<100){const r=await api('/catalog/products?page='+page+'&pageSize=100','GET',null,false);const p=r.items.find(x=>x.availabilityStatus==='InStock');if(p)return p;if(page>=r.totalPages)return null;page++}return null})()`);
 if(!ready)throw Error('Synthetic seed needs at least one in-stock published product for cart tests.');
 await ev('nav('+JSON.stringify('/product/'+ready.slug)+')');
 await check('in-stock product opens valid SKU and exact guest intent CTA',`!liveBusy&&path()===${JSON.stringify('/product/'+ready.slug)}&&liveOfferPossible(variants(product(${JSON.stringify(ready.slug)}))[variantIndex],1)&&document.querySelector('[data-live=buy-now]').textContent.trim()==='Đăng nhập để mua hàng'`);
 const id=await ev(`variants(product(${JSON.stringify(ready.slug)}))[variantIndex].id`);
 await ev("document.querySelector('[data-live=add-cart]').click()");
 await check('anonymous cart adds real demo SKU without login',`role==='Guest'&&guestLines.some(x=>x.variantId===${JSON.stringify(id)}&&x.quantity===1)&&activeDrawer==='cart'&&!liveToken`);
 await command('Page.reload',{ignoreCache:true});
 await check('browser reload restores anonymous SKU',`typeof guestLines!=='undefined'&&!liveBusy&&role==='Guest'&&guestLines.some(x=>x.variantId===${JSON.stringify(id)}&&x.quantity===1)&&!!document.querySelector('#cartcount')`);
 await ev("document.querySelector('[data-action=cart]').click()");
 await check('restored guest cart checks stock and offers purchase login only',`activeDrawer==='cart'&&guestLines.some(x=>x.variantId===${JSON.stringify(id)}&&x.verified&&x.selected)&&document.querySelector('[data-live=checkout-selected]').textContent.includes('Đăng nhập để mua hàng')`);
 await ev("document.querySelector('[data-live=checkout-selected]').click()");
 await check('selected purchase goes to login, no account request sent',`path()==='/login'&&!liveBusy&&pendingGuestCheckout.some(x=>x.variantId===${JSON.stringify(id)}&&x.quantity===1)&&role==='Guest'&&!liveToken`);
 await ev("nav('/occasions')");
 await check('actual occasions and Noël hanging ornaments','!liveBusy&&path()==="/occasions"&&fixture.occasions.length>0&&document.querySelectorAll(".noel-card-hanger").length===fixture.occasions.length');
 const occasion=await ev('fixture.occasions[0].slug');
 await ev('document.querySelector(".noel-reel-index button[data-index=\\"0\\"]").click()');
 await check('reduced-motion card opens the exact museum inspector',`!!occasionInspector&&stage.inert&&document.querySelector('#occasionLink').hash==='#/products?occasion='+encodeURIComponent(${JSON.stringify(occasion)})&&!!document.querySelector('.noel-occasion-inspector .noel-card-hanger')`);
 await ev("document.querySelector('#occasionLink').click()");
 await check('exact occasion route uses actual catalog scope',`!liveBusy&&coreFilterState().occasion.includes(${JSON.stringify(occasion)})&&liveCatalog.items.every(x=>x.occasionSlug===${JSON.stringify(occasion)}||x.occasionSlugs?.includes(${JSON.stringify(occasion)}))&&!stage.inert`);
 results.push({name:'purchase stays paused and no real API writes',pass:writes.length===0&&errors.length===0&&await ev('noelCheckoutShippingReady===false')});
 console.log(JSON.stringify({publishedDemoProducts:count,results,networkWrites:writes,runtimeErrors:errors},null,2));
 if(results.some(x=>!x.pass))process.exitCode=1;
}finally{ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
