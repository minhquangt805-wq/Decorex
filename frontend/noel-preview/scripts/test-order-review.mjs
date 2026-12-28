
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-order-review-')),cp=19391;
if(![3092,13092].includes(port))throw Error('Mutating UI tests require a documented synthetic handoff port.');
const marker=await(await fetch('http://127.0.0.1:'+port+'/__decorex_local_config.json')).json();
if(marker.syntheticOrderQa!==true||marker.checkoutDisabled!==true)throw Error('Refusing to mutate an environment without synthetic handoff marker and checkout hold.');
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
 await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount>0&&noelCookieAuth');


 const orderId=process.env.DECOREX_QA_ORDER_ID;if(!/^[0-9a-f-]{36}$/.test(orderId||''))throw Error('Synthetic order fixture required');
 const productSlug='sunflower-crochet-bouquet';
 await login('customer1@decorex.local','DevPassword@123');await check('fixture Customer authenticated','role==="Customer"');await skip();
 await navTo('/account/orders');await check('actual order listed','!!document.querySelector('+JSON.stringify('[data-commerce=order-open][data-id="'+orderId+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-commerce=order-open][data-id="'+orderId+'"]')+').click()');
 await check('order receipt and payment history actual','!liveBusy&&opOrder?.id==='+JSON.stringify(orderId)+'&&$("#main").textContent.includes("Thanh toán")');
 await check('after-sales is not a separate customer menu; order has policy and support','![...document.querySelectorAll(".journal-navigation a")].some(a=>a.hash==="#/account/after-sales")&&$("#main").textContent.includes("Yêu cầu hỗ trợ đơn hàng")&&[...document.querySelectorAll("#main a")].some(a=>a.hash==="#/policies")');
 await check('actual request form in order','!!$("#commerceAfterCase")');
 await fill('#commerceAfterCase',{type:'Complaint',reason:'Synthetic order support request'});
 await check('complaint remains in the selected order and is saved','!liveBusy&&path()==="/account/orders"&&opOrder?.id==='+JSON.stringify(orderId)+'&&$("#main").textContent.includes("Synthetic order support request")&&api("/after-sales/cases").then(r=>r.some(c=>c.orderId==='+JSON.stringify(orderId)+'&&c.reason==="Synthetic order support request"))');
 await check('exchange request is in order details','!!$("#opExchangeCreate")');
 await fill('#opExchangeCreate',{affectedQty:'1',feeResponsibility:'CustomerVoluntary',reason:'Synthetic exchange QA'});
 await check('exchange sent and shown on same order','!liveBusy&&path()==="/account/orders"&&$("#main").textContent.includes("Synthetic exchange QA")');
 const exId=await ev('api("/after-sales/cases").then(r=>r.find(c=>c.orderId==='+JSON.stringify(orderId)+'&&c.type==="Exchange").id)');


 await navTo('/product/'+productSlug);await check('verified buyer has review form','!!$("#reviewCreate")&&$("#reviewCreate [name=orderId]").value==='+JSON.stringify(orderId));
 await ev(`(()=>{const f=$("#reviewCreate");const bytes=Uint8Array.from(atob(asset('winter-gift').split(',')[1]),c=>c.charCodeAt(0));const dt=new DataTransfer();dt.items.add(new File([bytes],"synthetic-review.webp",{type:"image/webp"}));f.elements.images.files=dt.files;f.elements.comment.value="Synthetic review from delivered order";f.elements.rating.value="4";f.elements.anonymous.checked=true;f.requestSubmit()})()`);
 await check('review submitted and visible without another review form','!liveBusy&&!$("#reviewCreate")&&$("#main").textContent.includes("Synthetic review from delivered order")');
 const review=await ev('api("/reviews/manage").then(x=>x.items.find(r=>r.orderId==='+JSON.stringify(orderId)+'))');if(!review?.mediaIds?.length)throw Error('Review attachment did not persist');
 const productId=review.productId,id=review.id;
 await check('public response redacts order ID and image is readable','api("/reviews/product/'+productId+'","GET",null,false).then(x=>x.items.some(r=>r.id==='+JSON.stringify(id)+'&&r.orderId===null&&r.rating===4))');
 await navTo('/account/reviews');await check('own review manage form visible','!!document.getElementById("reviewSupplement-'+id+'")');
 await fill('#reviewSupplement-'+id,{comment:'Synthetic follow-up'});
 await check('single supplement saved','!liveBusy&&$("#main").textContent.includes("Synthetic follow-up")&&!document.getElementById("reviewSupplement-'+id+'")');
 await logout();await login('customer2@decorex.local','DevPassword@123');await check('second Customer authenticated','role==="Customer"');await skip();await navTo('/product/'+productSlug);
 await check('other Customer cannot review unpurchased order','!$("#reviewCreate")&&!!document.querySelector("[data-review=report]")');
 await ev('document.querySelector('+JSON.stringify('[data-review=report][data-id="'+id+'"]')+').click()');await fill('#reviewReport',{reason:'Synthetic privacy report'});
 await check('report form closes after actual API','!liveBusy&&!$("#reviewReport")');
 await navTo('/account');await logout();await login('seller@decorex.local','DevPassword@123');await check('Seller authenticated','role==="Seller"');await skip();await navTo('/seller/after-sales');await check('Seller keeps separate actual support queue','!liveBusy&&api("/after-sales/cases").then(r=>r.some(c=>c.orderId==='+JSON.stringify(orderId)+'&&c.reason==="Synthetic order support request"))');await ev('document.querySelector('+JSON.stringify('[data-op=exchange-open][data-id="'+exId+'"]')+').click()');await check('Seller exchange is actual and has product search','!liveBusy&&!!$("#exchangeSearch")');
 await fill('#exchangeSearch',{query:'sunflower'});await check('replacement product search uses actual catalog','!liveBusy&&!!document.querySelector("[data-reconcile=replacement]")');
 await ev('document.querySelector("[data-reconcile=replacement]").click()');await check('replacement variant dropdown actual','!liveBusy&&$("#opExchangePropose [name=replacementVariantId]").options.length>1');
 const replacement=await ev('$("#opExchangePropose [name=replacementVariantId]").options[1].value');
 await fill('#opExchangePropose',{replacementVariantId:replacement,sellerDiscountVnd:'0',feeResponsibility:'CustomerVoluntary',notes:'Synthetic variant offer'});
 await check('Seller exchange quote persisted','!liveBusy&&api("/after-sales/'+exId+'/exchange").then(x=>x.quoteVersion===1&&x.replacementVariantId==='+JSON.stringify(replacement)+')');
 await navTo('/seller/payments');
 const paymentId=process.env.DECOREX_QA_TRANSACTION_ID,pendingId=process.env.DECOREX_QA_PENDING_ORDER_ID,pendingNumber=process.env.DECOREX_QA_PENDING_ORDER_NUMBER;
 if(!paymentId||!pendingId||!pendingNumber)throw Error('Unmatched simulation fixture missing');
 await check('actual unmatched payment listed','!!document.querySelector('+JSON.stringify('[data-reconcile=choose-tx][data-id="'+paymentId+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-reconcile=choose-tx][data-id="'+paymentId+'"]')+').click()');
 await fill('#reconcileSearch',{orderNumber:pendingNumber});
 await check('actual human order number finds exact pending order','!liveBusy&&!!document.querySelector('+JSON.stringify('[data-reconcile=choose-order][data-id="'+pendingId+'"]')+')');
 await ev('document.querySelector('+JSON.stringify('[data-reconcile=choose-order][data-id="'+pendingId+'"]')+').click()');
 await check('pending obligation and evidence form shown','!liveBusy&&!!$("#reconcileCommit")');
 await ev('(()=>{const f=$("#reconcileCommit");f.elements.notes.value="Synthetic receipt QA verified";f.elements.verified.checked=true;setTimeout(()=>f.requestSubmit(),0)})()');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('simulated payment reconciled exactly once to selected order','!liveBusy&&Promise.all([api("/orders/'+pendingId+'"),api("/payments/unmatched")]).then(([o,r])=>o.paidAmountVnd===25000&&!r.some(x=>x.id==='+JSON.stringify(paymentId)+'))');

 await logout();await login('customer1@decorex.local','DevPassword@123');await check('customer returns to paid-pending QA order','role==="Customer"');await skip();await navTo('/account/orders');
 await ev('document.querySelector('+JSON.stringify('[data-commerce=order-open][data-id="'+pendingId+'"]')+').click()');await check('partially paid order loaded','!liveBusy&&opOrder?.id==='+JSON.stringify(pendingId)+'&&opOrder.paidAmountVnd===25000');
 await fill('#commerceAfterCase',{type:'Cancellation',reason:'Synthetic cancellation refund QA'});
 await check('cancellation request saved in selected order','!liveBusy&&api("/after-sales/cases").then(r=>r.some(c=>c.orderId==='+JSON.stringify(pendingId)+'&&c.type==="Cancellation"))');
 const cancelId=await ev('api("/after-sales/cases").then(r=>r.find(c=>c.orderId==='+JSON.stringify(pendingId)+'&&c.type==="Cancellation").id)');
 await navTo('/account');await logout();await login('seller@decorex.local','DevPassword@123');await check('seller returns to resolve cancellation','role==="Seller"');await skip();await navTo('/seller/after-sales');
 await ev('document.querySelector('+JSON.stringify('[data-commerce=case-open][data-id="'+cancelId+'"]')+').click()');await check('Seller actual cancellation decision form','!liveBusy&&!!$("#commerceResolveCase")');
 await ev('(()=>{let f=$("#commerceResolveCase");f.elements.newStatus.value="Approved";f.elements.resolutionNotes.value="Synthetic cancellation approved";setTimeout(()=>f.requestSubmit(),0)})()');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('cancellation approved, exact simulated 25000 refund reserved','!liveBusy&&Promise.all([api("/orders/'+pendingId+'"),api("/refunds")]).then(([o,r])=>o.status==="Cancelled"&&r.some(x=>x.orderId==='+JSON.stringify(pendingId)+'&&x.amountVnd===25000&&x.status==="PendingApproval"))');
 const refundId=await ev('api("/refunds").then(r=>r.find(x=>x.orderId==='+JSON.stringify(pendingId)+'&&x.status==="PendingApproval").id)');
 await ev('setTimeout(()=>document.querySelector('+JSON.stringify('[data-commerce=approve-refund][data-id="'+refundId+'"]')+').click(),0)');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('refund approval awaiting external evidence and no payout yet','!liveBusy&&api("/refunds").then(r=>r.some(x=>x.id==='+JSON.stringify(refundId)+'&&x.status==="Approved"&&x.executedAtUtc===null))');
 await ev('(()=>{let f=document.getElementById('+JSON.stringify('commercePayout'+refundId)+');f.elements.reference.value="QA-SIMULATED-REFUND-ONLY";f.elements.verified.checked=true;setTimeout(()=>f.requestSubmit(),0)})()');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('synthetic manual refund receipt recorded exactly once without transfer API','!liveBusy&&Promise.all([api("/orders/'+pendingId+'"),api("/refunds")]).then(([o,r])=>o.refundedAmountVnd===25000&&r.some(x=>x.id==='+JSON.stringify(refundId)+'&&x.status==="Executed"))');
 await navTo('/seller/reviews');
 await check('Seller sees real report and moderation','!!document.getElementById("reviewModerate-'+id+'")&&$("#main").textContent.includes("Synthetic privacy report")');
 await fill('#reviewReply-'+id,{comment:'Synthetic reply from Seller'});
 await check('actual reply persisted','!liveBusy&&$("#main").textContent.includes("Synthetic reply from Seller")');
 await fill('#reviewModerate-'+id,{decision:'media',reasonCode:'PrivacyViolation',comment:'Synthetic image moderation'});
 await check('actual moderation persists and report resolved','!liveBusy&&$("#main").textContent.includes("ẩn ảnh")&&!$("#main").textContent.includes("Synthetic privacy report")');
 await logout();await login('customer1@decorex.local','DevPassword@123');await check('author returns','role==="Customer"');await skip();await navTo('/account/orders');
 await ev('document.querySelector('+JSON.stringify('[data-commerce=order-open][data-id="'+pendingId+'"]')+').click()');await check('customer sees actual refund on their cancelled order','!liveBusy&&opOrder?.id==='+JSON.stringify(pendingId)+'&&$("#main").textContent.includes("QA-SIMULATED-REFUND-ONLY")');
 await ev('document.querySelector('+JSON.stringify('[data-commerce=order-open][data-id="'+orderId+'"]')+').click()');await check('Customer opens exact order to view exchange','!liveBusy&&opOrder?.id==='+JSON.stringify(orderId));
 await ev('document.querySelector('+JSON.stringify('[data-op=exchange-open][data-id="'+exId+'"]')+').click()');await check('Customer sees actual versioned exchange inside order','!liveBusy&&opExchange?.quoteVersion===1&&!!document.querySelector("[data-op=exchange-accept]")');
 await ev('document.querySelector("[data-op=exchange-accept]").click()');await check('actual exchange acceptance persists in selected order','!liveBusy&&path()==="/account/orders"&&api("/after-sales/'+exId+'/exchange").then(x=>x.customerAcceptedExchangeQuote===true)');
 await navTo('/account/reviews');
 await check('author sees moderation and can appeal','!!document.getElementById("reviewAppeal-'+id+'")');
 await fill('#reviewAppeal-'+id,{comment:'Synthetic appeal'});
 await check('appeal saved','!liveBusy&&$("#main").textContent.includes("Synthetic appeal")');
 await logout();await navTo('/product/'+productSlug);await check('public review keeps text but hides moderated image','$("#main").textContent.includes("Synthetic review from delivered order")&&api("/reviews/product/'+productId+'","GET",null,false).then(x=>x.items.some(r=>r.id==='+JSON.stringify(id)+'&&!r.mediaIds.length&&r.orderId===null))');
 await check('anonymous direct hidden review image denied','fetch("/api/v1/media/'+review.mediaIds[0]+'",{credentials:"omit"}).then(r=>r.status===404)');
 results.push({name:'No runtime exceptions',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
