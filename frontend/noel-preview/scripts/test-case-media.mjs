
import {spawn} from 'node:child_process';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/',profile=mkdtempSync(join(tmpdir(),'decorex-cases-')),cp=19388;
if(![3092,13092].includes(port))throw Error('Mutating UI tests require a documented synthetic handoff port.');
const marker=await(await fetch('http://127.0.0.1:'+port+'/__decorex_local_config.json')).json();
if(marker.syntheticHandoff!==true||marker.checkoutDisabled!==true)throw Error('Refusing to mutate an environment without synthetic handoff marker and checkout hold.');
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--remote-debugging-port='+cp,'--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));let ws,seq=0,pending=new Map();const results=[],exceptions=[];
function command(method,params={}){return new Promise((res,rej)=>{let id=++seq;pending.set(id,[res,rej]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value}
async function check(name,predicate){for(let i=0;i<100;i++){try{if(await ev(predicate)){results.push({name,pass:true});return}}catch{}await sleep(150)}results.push({name,pass:false});throw Error(name)}
async function navTo(p){await ev('nav('+JSON.stringify(p)+')');await check('navigation '+p,'!liveBusy&&path()==='+JSON.stringify(p)+'&&!!$("#main")')}
async function fill(form,values,image=false){await ev('(async()=>{const f=document.querySelector('+JSON.stringify(form)+');for(const [k,v] of Object.entries('+JSON.stringify(values)+'))f.elements.namedItem(k).value=v;if('+image+'){const blob=await(await fetch(asset("winter-gift"))).blob();let dt=new DataTransfer();dt.items.add(new File([blob],"qa-synthetic-concept.webp",{type:"image/webp"}));f.elements.attachments.files=dt.files}f.requestSubmit()})()')}
async function login(email,password,expected){await navTo('/login');await fill('#liveLogin',{email,password});await check(expected+' logged in','role==='+JSON.stringify(expected)+'&&!!liveToken');await sleep(900);await ev('document.querySelector("[data-action=noel-skip]")?.click()');await sleep(900)}
async function logout(){const current=await ev('role');await navTo(current==='Customer'?'/account':current==='Seller'?'/seller':'/owner');await ev('document.querySelector("[data-action=logout],[data-live=logout]")?.click()');await check('logout','role==="Guest"&&!liveToken')}
async function clickConfirm(selector){await ev('setTimeout(()=>document.querySelector('+JSON.stringify(selector)+').click(),0)');await sleep(250);await command('Page.handleJavaScriptDialog',{accept:true})}
const customer='customer-demo@example.invalid',sellerEmail='seller-demo@example.invalid',ownerEmail='owner-demo@example.invalid';
const customerPass='NoelCustomerDemo!123',sellerPass='NoelSellerDemo!123',ownerPass='NoelOwnerDemo!123';
const title='QA private design '+Date.now();let caseId,referenceId,createdAddress=null;
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text)};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount===256&&noelCookieAuth');
 await login(customer,customerPass,'Customer');await navTo('/account/custom');
 await check('customer custom request includes actual file selector','!!$("#caseCreate input[type=file]")');
 await fill('#caseCreate',{title,briefDescription:'Synthetic concept test reference',quantity:'2',targetBudgetVnd:'500000',desiredDate:''},true);
 await check('request persisted with bound private media','!liveBusy&&opCustom?.title==='+JSON.stringify(title)+'&&opCustom.referenceMediaIds?.length===1&&!!$("#caseMessage")');
 caseId=await ev('opCustom.id');referenceId=await ev('opCustom.referenceMediaIds[0]');
 const authorized=await ev('fetch("/api/v1/media/'+referenceId+'",{credentials:"same-origin"}).then(r=>r.status)');if(authorized!==200)throw Error('Owner of design cannot access reference');
 const unauthorized=await ev('fetch("/api/v1/media/'+referenceId+'",{credentials:"omit"}).then(r=>r.status)');if(![401,403].includes(unauthorized))throw Error('Private reference publicly accessible');results.push({name:'Private reference authorized and anonymous denied',pass:true});
 await fill('#caseMessage',{body:'Synthetic QA message with photo'},true);await check('request chat media attached','!liveBusy&&liveRows(liveCache.customMessages).some(m=>m.body==="Synthetic QA message with photo"&&m.attachmentMediaIds?.length===1)');
 await navTo('/account/support');await check('support input accepts real image','!!$("#caseSupportMessage input[type=file]")');
 const supportMessage='Synthetic support photo '+Date.now();await fill('#caseSupportMessage',{body:supportMessage},true);
 await check('support chat stores attachment','!liveBusy&&liveRows(liveCache.support).some(m=>m.body==='+JSON.stringify(supportMessage)+'&&m.attachmentMediaIds.length===1)');
 const supportId=await ev('liveSupportId');
 await logout();await login(sellerEmail,sellerPass,'Seller');await navTo('/seller/custom');
 const sel='[data-case-action=open][data-id="'+caseId+'"]';await ev('document.querySelector('+JSON.stringify(sel)+').click()');
 await check('Seller opens matching private design','!liveBusy&&opCustom?.id==='+JSON.stringify(caseId)+'&&!!$("#caseRevision")');
 const sellerRead=await ev('fetch("/api/v1/media/'+referenceId+'",{credentials:"same-origin"}).then(r=>r.status)');if(sellerRead!==200)throw Error('Authorized Seller cannot access reference');
 await fill('#caseRevision',{summary:'QA revised photo'},true);await check('Seller design version has attachment','!liveBusy&&opCustom.revisions.some(r=>r.summary==="QA revised photo"&&r.previewMediaIds?.length===1)&&opCustom.status==="DesignProposed"');
 await navTo('/seller/inbox');
 const threadSelector='[data-op=thread-open][data-id="'+supportId+'"]';
 await ev('document.querySelector('+JSON.stringify(threadSelector)+').click()');await check('Seller support inbox includes uploaded image and reply form','!liveBusy&&!!$("#caseInboxMessage input[type=file]")&&liveRows(opThreadMessages).some(m=>m.body==='+JSON.stringify(supportMessage)+')');
 const reply='QA reply photo '+Date.now();await fill('#caseInboxMessage',{body:reply},true);await check('Seller reply attachment persisted','!liveBusy&&liveRows(opThreadMessages).some(m=>m.body==='+JSON.stringify(reply)+'&&m.attachmentMediaIds.length===1)');
 await logout();await login(customer,customerPass,'Customer');await navTo('/account/custom');await ev('document.querySelector('+JSON.stringify(sel)+').click()');
 await check('Customer sees current design approval','!liveBusy&&!!document.querySelector("[data-case-action=approve-revision]")');await clickConfirm('[data-case-action=approve-revision]');
 await check('Customer approves exact design','!liveBusy&&opCustom?.status==="DesignApproved"');
 await logout();await login(sellerEmail,sellerPass,'Seller');await navTo('/seller/custom');await ev('document.querySelector('+JSON.stringify(sel)+').click()');
 await check('quote form only after design approved','!liveBusy&&!!$("#caseQuote")');await fill('#caseQuote',{itemPriceVnd:'450000',estimatedShippingVnd:'30000',depositRequiredVnd:'200000',estimatedLeadTimeDays:'5',validDays:'5'});
 await check('quote saved with correct amounts','!liveBusy&&opCustom?.status==="Quoted"&&opCustom.quotes.at(-1).itemPriceVnd===450000');
 await logout();await login(customer,customerPass,'Customer');await navTo('/account/custom');await ev('document.querySelector('+JSON.stringify(sel)+').click()');
 await check('current quote visible','!liveBusy&&!!document.querySelector("[data-case-action=accept-quote]")');await clickConfirm('[data-case-action=accept-quote]');
 await check('accepted quote ready for checkout','!liveBusy&&opCustom?.status==="QuoteAccepted"&&!!document.querySelector("[data-case-action=checkout-custom]")');
 let a=await ev('api("/addresses").then(x=>x[0]?.id||null)');if(!a){createdAddress=await ev('api("/addresses","POST",{recipientName:"Synthetic QA",phoneNumber:"0900000000",provinceCode:"01",wardCode:"00004",streetLine:"Synthetic QA only",isDefault:true}).then(x=>x.id)')}
 await ev('document.querySelector("[data-case-action=checkout-custom]").click()');
 await check('custom checkout receipt and shipping gate','!liveBusy&&path()==="/checkout"&&liveAcceptedCustom?.id==='+JSON.stringify(caseId)+'&&$("#liveCheckout")&&$("#liveCheckout").textContent.includes('+JSON.stringify(title)+')&&noelCheckoutShippingReady===false');
 const payload=await ev('liveCheckoutPayload()');if(payload.acceptedCustomRequestId!==caseId||payload.selectedCartItemIds.length!==0||payload.buyNowItem)throw Error('Wrong explicit custom-only checkout payload');results.push({name:'Custom-only order intent does not include other cart lines',pass:true});
 if(createdAddress){await ev('api("/addresses/'+createdAddress+'","DELETE")');createdAddress=null}
 await logout();await login(ownerEmail,ownerPass,'Owner');
 const denied=await ev('fetch("/api/v1/media/'+referenceId+'",{credentials:"same-origin"}).then(r=>r.status)');if(![401,403].includes(denied))throw Error('Owner should not access private custom media');results.push({name:'Owner denied private commerce media',pass:true});
 await logout();results.push({name:'No runtime errors',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{if(createdAddress&&ws)try{await ev('api("/addresses/'+createdAddress+'","DELETE")')}catch{}console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
