
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-bulk-')),cp=19390;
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
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text)};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount===256&&noelCookieAuth');


 await login('customer-demo@example.invalid','NoelCustomerDemo!123');await check('bulk Customer authenticated','role==="Customer"');await skip();
 const p=await ev('api("/catalog/products?pageSize=100","GET",null,false).then(r=>r.items.find(p=>p.kind!=="CustomTemplate"&&p.availabilityStatus==="InStock"))');
 await navTo('/product/'+p.slug);await check('bulk action on actual product','!!$("[data-bulk=start]")');
 await ev('$("[data-bulk=start]").click()');await check('request form preserves chosen SKU','!liveBusy&&path()==="/account/large-quantity"&&!!$("#bulkCreate")');
 const stamp=Date.now(),notes='Synthetic bulk quote '+stamp;
 await fill('#bulkCreate',{qty:'12',notes});
 await check('bulk request created in backend','!liveBusy&&api("/catalog/large-quantity-requests").then(r=>r.some(x=>x.customerNotes==='+JSON.stringify(notes)+'&&x.status==="Pending"))');
 const id=await ev('api("/catalog/large-quantity-requests").then(r=>r.find(x=>x.customerNotes==='+JSON.stringify(notes)+').id)');
 await logout();await login('seller-demo@example.invalid','NoelSellerDemo!123');await check('bulk Seller authenticated','role==="Seller"');await skip();
 await navTo('/seller/large-quantity');await check('Seller sees actual request','!!document.querySelector('+JSON.stringify('[data-bulk=open][data-id="'+id+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-bulk=open][data-id="'+id+'"]')+').click()');await check('Seller proposal form opens','!liveBusy&&!!$("#bulkPropose")');
 await fill('#bulkPropose',{price:'10000',deposit:'30000',days:'7',notes:'QA offer'});
 await check('actual versioned quote created','!liveBusy&&api("/catalog/large-quantity-requests").then(r=>r.some(x=>x.id==='+JSON.stringify(id)+'&&x.status==="Proposed"&&x.proposalVersion===1))');
 await logout();await login('customer-demo@example.invalid','NoelCustomerDemo!123');await check('Customer returns','role==="Customer"');await skip();
 await navTo('/account/large-quantity');await ev('document.querySelector('+JSON.stringify('[data-bulk=open][data-id="'+id+'"]')+').click()');await check('exact proposal shown','!!document.querySelector('+JSON.stringify('[data-bulk=accept][data-id="'+id+'"]')+')');
 await ev('setTimeout(()=>document.querySelector('+JSON.stringify('[data-bulk=accept][data-id="'+id+'"]')+').click(),0)');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('customer accepts exact proposal','!liveBusy&&!!document.querySelector('+JSON.stringify('[data-bulk=checkout][data-id="'+id+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-bulk=checkout][data-id="'+id+'"]')+').click()');
 await check('bulk checkout is isolated and remains held','!liveBusy&&path()==="/checkout"&&liveAcceptedBulk?.id==='+JSON.stringify(id)+'&&liveSelect.size===0&&!liveBuy&&!liveAcceptedCustom&&!noelCheckoutShippingReady&&$("#main").textContent.includes("Báo giá số lượng lớn")');
 const receipt=await ev('(()=>{try{return JSON.stringify(liveCheckoutPayload())}catch(e){return String(e)}})()');if(receipt.startsWith("{")){const x=JSON.parse(receipt);if(x.acceptedLargeQuantityRequestId!==id||x.expectedLargeQuantityProposalVersion!==1||x.selectedCartItemIds.length!==0)throw Error("Bulk payload was not isolated")}
 await navTo('/account');await logout();await check('bulk selection cleared after logout','liveAcceptedBulk===null');results.push({name:'No runtime exceptions',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
