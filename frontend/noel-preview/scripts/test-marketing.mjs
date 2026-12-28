
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-marketing-')),cp=19392;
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


 const stamp=Date.now();await login('seller-demo@example.invalid','NoelSellerDemo!123');await check('marketing Seller authenticated','role==="Seller"');await skip();
 await navTo('/seller/marketing');await check('marketing actual forms without demo defaults','!!$("#marketingVoucher")&&!!$("#marketingCms")&&$("#marketingVoucher [name=code]").value===""&&$("#marketingCms [name=key]").value===""');
 const code='QA-'+stamp,asLocal=d=>new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,16),start=asLocal(new Date(Date.now()+3600000)),end=asLocal(new Date(Date.now()+86400000*2));
 await fill('#marketingVoucher',{code,titleVi:'QA voucher',titleEn:'QA voucher',discountType:'Percentage',discountValue:'10',starts:start,expires:end,minOrderSubtotalVnd:'0',usageLimit:'4',perCustomerLimit:'1'});
 await check('scheduled voucher actually saved in Seller management','!liveBusy&&api("/vouchers/manage").then(r=>r.some(x=>x.code==='+JSON.stringify(code)+'))');
 const v=await ev('api("/vouchers/manage").then(r=>r.find(x=>x.code==='+JSON.stringify(code)+'))');
 await check('scheduled voucher not offered publicly','api("/vouchers","GET",null,false).then(r=>!r.some(x=>x.code==='+JSON.stringify(code)+'))');
 await ev('document.querySelector('+JSON.stringify('[data-marketing=voucher-edit][data-id="'+v.id+'"]')+').click()');await ev('$("#marketingVoucher [name=isActive]").checked=false');await fill('#marketingVoucher',{titleVi:'QA disabled voucher',titleEn:'QA disabled voucher'});
 await check('voucher actual disable persisted','!liveBusy&&api("/vouchers/manage").then(r=>r.some(x=>x.id==='+JSON.stringify(v.id)+'&&!x.isActive))');
 const key='faq-qa-'+stamp;await fill('#marketingCms',{key,titleVi:'QA nội dung',titleEn:'QA content',bodyVi:'Nội dung QA riêng',bodyEn:'Synthetic draft',state:'draft'});
 await check('CMS actual draft saved but anonymous cannot see','!liveBusy&&Promise.all([api("/cms/blocks?includeDrafts=true"),api("/cms/blocks","GET",null,false)]).then(([a,b])=>a.some(x=>x.key==='+JSON.stringify(key)+')&&!b.some(x=>x.key==='+JSON.stringify(key)+'))');
 await ev('document.querySelector('+JSON.stringify('[data-marketing=cms-edit][data-id="'+key+'"]')+').click()');
 await ev('$("#marketingCms [name=state]").value="publish";setTimeout(()=>$("#marketingCms").requestSubmit(),0)');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('CMS publishes explicit synthetic content','!liveBusy&&api("/cms/blocks","GET",null,false).then(r=>r.some(x=>x.key==='+JSON.stringify(key)+'&&x.isPublished))');
 await navTo('/');await check('public FAQ actually visible on homepage','!liveBusy&&$("#main").textContent.includes("QA nội dung")');
 await navTo('/seller/marketing');await ev('document.querySelector('+JSON.stringify('[data-marketing=cms-edit][data-id="'+key+'"]')+').click()');await ev('$("#marketingCms [name=state]").value="unpublish";setTimeout(()=>$("#marketingCms").requestSubmit(),0)');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('CMS unpublish hides synthetic public FAQ','!liveBusy&&api("/cms/blocks","GET",null,false).then(r=>!r.some(x=>x.key==='+JSON.stringify(key)+'))');
 await check('monthly first-place reward configurable, weekly not offered','!!$("#loyaltyRewardRule")&&$("#main").textContent.includes("hạng nhất tháng")');
 await fill('#loyaltyRewardRule',{discountValue:'1000',validDays:'30',minOrderSubtotalVnd:'0'});
 await check('inactive monthly rule persisted without granting reward','!liveBusy&&api("/seller/leaderboard/reward-rules").then(r=>r&&r.periodType==="Monthly"&&r.rankPosition===1&&!r.isActive&&r.validDays===30)');
 await navTo('/seller/policies');await check('Seller can see policy authority','$("#main").textContent.includes("Chính sách và phiên bản")');
 await logout();await login('owner-demo@example.invalid','NoelOwnerDemo!123');await check('Owner authenticated','role==="Owner"');await skip();await navTo('/owner/policies');
 await check('Owner has versioned policy controls','$("#main").textContent.includes("Chính sách và phiên bản")&&!!document.querySelector("[data-marketing=policy-edit]")');
 await logout();await login('customer-demo@example.invalid','NoelCustomerDemo!123');await check('Customer for ranking','role==="Customer"');await skip();await navTo('/account/membership');
 await check('monthly standings loaded','!!document.querySelector("[data-loyalty=period]")&&$("#main").textContent.includes("Vị trí của bạn")');
 await ev('document.querySelector("[data-loyalty=period][data-period=Weekly]").click()');await check('weekly only informational','!liveBusy&&$("#main").textContent.includes("Bảng tuần chỉ để tham khảo.")');
 await logout();results.push({name:'No runtime exceptions',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
