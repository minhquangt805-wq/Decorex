
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-seller-admin-')),cp=19389;
if(![3092,13092].includes(port))throw Error('Mutating UI tests require a documented synthetic handoff port.');
const marker=await(await fetch('http://127.0.0.1:'+port+'/__decorex_local_config.json')).json();
if(marker.syntheticHandoff!==true||marker.checkoutDisabled!==true)throw Error('Refusing to mutate an environment without synthetic handoff marker and checkout hold.');
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--remote-debugging-port='+cp,'--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));let ws,seq=0,pending=new Map(),results=[],exceptions=[];
function command(method,params={}){return new Promise((resolve,reject)=>{let id=++seq;pending.set(id,[resolve,reject]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value}
async function check(name,predicate){for(let i=0;i<100;i++){try{if(await ev(predicate)){results.push({name,pass:true});return}}catch{}await sleep(150)}results.push({name,pass:false});throw Error(name)}
async function navTo(p){await ev('nav('+JSON.stringify(p)+')');await check('navigation '+p,'!liveBusy&&path()==='+JSON.stringify(p)+'&&!!$("#main")')}
async function fill(form,values){await ev('(()=>{const f=document.querySelector('+JSON.stringify(form)+');for(const [k,v] of Object.entries('+JSON.stringify(values)+'))f.elements.namedItem(k).value=v;f.requestSubmit()})()')}
async function login(email,password){await navTo('/login');await fill('#liveLogin',{email,password})}
async function logout(){await ev('document.querySelector("[data-action=logout],[data-live=logout]")?.click()');await check('logout','role==="Guest"&&!liveToken')}
async function skip(){await sleep(900);await ev('document.querySelector("[data-action=noel-skip]")?.click()');await sleep(900)}
function totp(secret){const alphabet='ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';let bits=0,v=0,out=[];for(const ch of secret.toUpperCase().replace(/=+$/,'')){const n=alphabet.indexOf(ch);if(n<0)throw Error('Invalid test secret');v=(v<<5)|n;bits+=5;if(bits>=8){bits-=8;out.push((v>>bits)&255)}}const counter=Buffer.alloc(8);counter.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));const mac=createHmac('sha1',Buffer.from(out)).update(counter).digest(),off=mac[mac.length-1]&15;return String((mac.readUInt32BE(off)&0x7fffffff)%1000000).padStart(6,'0')}
let original=null;
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text)};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount===256&&noelCookieAuth');

 const stamp=Date.now();await login('seller-demo@example.invalid','NoelSellerDemo!123');await check('Seller authenticated','role==="Seller"&&liveToken==="cookie-session"');await skip();
 await navTo('/seller/settings');await check('real store settings and pickup forms','!!$("#storeSettingsForm")&&$("#pickupProvinceCode").options.length===35');
 original=await ev('api("/store/settings")');const originalVersion=original.settingsVersion;
 await ev('$("#storeSettingsForm [name=contactPhone]").value="0900000000";$("#storeSettingsForm [name=taglineVi]").value="QA storefront '+stamp+'";$("#storeSettingsForm").requestSubmit()');
 await check('Seller saves actual store settings','!liveBusy&&fixture.storeSettings?.taglineVi==="QA storefront '+stamp+'"&&fixture.storeSettings?.contactPhone==="0900000000"');
 const after=await ev('api("/store/settings")');if(after.settingsVersion!==originalVersion+1||after.isStorePaused!==true)throw Error('Store version/hold failed');
 await check('public settings exclude pickup address and locality','api("/store/settings","GET",null,false).then(x=>!x.pickupAddressLine&&!x.pickupProvinceCode&&!x.pickupWardCode)');
 await ev('api("/store/settings","PUT",'+JSON.stringify({...original,expectedSettingsVersion:after.settingsVersion,isStorePaused:true})+')');original=null;
 await navTo('/seller/products');await check('Seller catalog actual category and packing forms','!!$("#catalogCategory")&&!!$("#catalogPacking")');
 const cat='qa-cat-'+stamp;
 await fill('#catalogCategory',{nameVi:'Danh mục QA '+stamp,nameEn:'QA Category '+stamp,slug:cat});
 await check('category created via actual seller UI','!liveBusy&&fixture.categories.some(x=>x.slug==='+JSON.stringify(cat)+')');
 const catId=await ev('fixture.categories.find(x=>x.slug==='+JSON.stringify(cat)+').id');
 await ev('document.querySelector('+JSON.stringify('[data-catalog-admin=category-edit][data-id="'+catId+'"]')+').click()');
 await fill('#catalogCategory',{nameVi:'Danh mục QA sửa '+stamp,nameEn:'QA Category updated '+stamp});
 await check('category update reflected','!liveBusy&&fixture.categories.some(x=>x.id==='+JSON.stringify(catId)+'&&x.nameVi==="Danh mục QA sửa '+stamp+'")');
 const slug='qa-draft-'+stamp,sku='QA-DRAFT-'+stamp;
 const draft=await ev('api("/catalog/products","POST",'+JSON.stringify({slug,nameVi:'Synthetic test draft',nameEn:'Synthetic test draft',descriptionVi:'QA description',descriptionEn:'QA description',categoryId:catId,kind:'Stocked',isPublished:false,variants:[{sku,nameVi:'QA variant',nameEn:'QA variant',priceVnd:21000,onHandQty:5,allowBackorder:false,backorderCapacityLimit:0,estimatedLeadTimeDays:3}]})+')');
 await ev('opSellerQuery='+JSON.stringify(slug)+';liveRefresh(true)');
 await check('draft visible only in seller catalog','!liveBusy&&!!document.querySelector('+JSON.stringify('[data-op=product-open][data-id="'+slug+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-op=product-open][data-id="'+slug+'"]')+').click()');
 await check('variant management uses server details','!liveBusy&&opProduct?.id==='+JSON.stringify(draft.id)+'&&!!document.querySelector("[data-catalog-admin=variant-edit]")');
 const v=draft.variants[0].id;
 await ev('document.querySelector('+JSON.stringify('[data-catalog-admin=variant-edit][data-id="'+v+'"]')+').click()');
 await check('variant editor visible','!!$("#catalogVariant")');
 await fill('#catalogVariant',{nameVi:'QA variant updated',nameEn:'QA variant updated',priceVnd:'23000'});
 await check('Seller variant edit actual API persisted','!liveBusy&&api("/catalog/products/'+draft.id+'/variants/manage").then(rows=>rows.some(x=>x.variant.id==='+JSON.stringify(v)+'&&x.variant.nameVi==="QA variant updated"&&x.variant.priceVnd===23000&&x.onHandQty===5))');
 await check('draft not public','api("/catalog/products/'+slug+'","GET",null,false).then(()=>false,e=>e.status===404)');
 await check('actual gallery upload form shown','!!$("#opGalleryFile")');
 await ev(`(()=>{const f=$("#opGalleryFile"),bytes=Uint8Array.from(atob(asset('winter-gift').split(',')[1]),c=>c.charCodeAt(0)),dt=new DataTransfer();dt.items.add(new File([bytes],"synthetic-draft.webp",{type:"image/webp"}));f.elements.productImage.files=dt.files;f.elements.isCover.checked=true;f.requestSubmit()})()`);
 await check('draft image attached through actual Seller UI','!liveBusy&&opProduct?.images?.some(i=>i.mediaId&&i.isCover)');
 const media=await ev('opProduct.images.find(i=>i.mediaId&&i.isCover).imageUrl');
 await check('draft image directly accessible to Seller only','fetch('+JSON.stringify(media)+',{credentials:"same-origin"}).then(r=>r.status===200)');
 await check('anonymous direct draft image denied','fetch('+JSON.stringify(media)+',{credentials:"omit"}).then(r=>r.status===404)');

 await logout();results.push({name:'No runtime errors',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{if(original&&ws){try{const now=await ev('api("/store/settings")');await ev('api("/store/settings","PUT",'+JSON.stringify({...original,expectedSettingsVersion:now.settingsVersion,isStorePaused:true})+')')}catch{}}console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
