
import {spawn} from 'node:child_process';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/',profile=mkdtempSync(join(tmpdir(),'decorex-address-'));
if(![3092,13092].includes(port))throw Error('Mutating UI tests require a documented synthetic handoff port.');
const marker=await(await fetch('http://127.0.0.1:'+port+'/__decorex_local_config.json')).json();
if(marker.syntheticHandoff!==true||marker.checkoutDisabled!==true)throw Error('Refusing to mutate an environment without synthetic handoff marker and checkout hold.');
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--remote-debugging-port=19386','--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const results=[],exceptions=[],calls=[];let ws,seq=0,pending=new Map();
function command(method,params={}){return new Promise((resolve,reject)=>{let id=++seq;pending.set(id,[resolve,reject]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value}
async function check(name,predicate){for(let i=0;i<100;i++){try{if(await ev(predicate)){results.push({name,pass:true});return}}catch{}await sleep(150)}results.push({name,pass:false});throw Error(name)}
async function navTo(path){await ev('nav('+JSON.stringify(path)+')');await check('navigation '+path,'!liveBusy&&path()==='+JSON.stringify(path)+'&&!!document.querySelector("#main")')}
let created=null;
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:19386/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text);else if(x.method==='Network.requestWillBeSent'&&x.params.request.url.includes('/api/v1/'))calls.push({method:x.params.request.method,path:new URL(x.params.request.url).pathname})};
 await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
 await command('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});await check('isolated demo starts','!liveBusy&&liveCatalog.totalCount===256&&!!document.querySelector("#liveFilter")');
 await navTo('/login');await ev('document.querySelector("[data-live=register-tab]").click()');
 await check('registration requires confirmation','!!document.querySelector("#liveRegister [name=confirmPassword][required]")');
 await ev('(()=>{let f=$("#liveRegister");f.querySelector("[name=fullName]").value="Synthetic Address QA";f.querySelector("[name=email]").value="address-qa@example.invalid";f.querySelector("[name=password]").value="ExamplePass123!";f.querySelector("[name=confirmPassword]").value="Mismatch123!";f.querySelectorAll("[name=policy]").forEach(x=>x.checked=true);f.requestSubmit()})()');
 await check('mismatched password rejected','$("#liveError").textContent.includes("không khớp")');
 if(calls.some(x=>x.path.endsWith('/auth/register')))throw Error('Mismatch sent to API');
 await ev('document.querySelector("[data-live=login-tab]").click();$("#liveLogin [name=email]").value="customer-demo@example.invalid";$("#liveLogin [name=password]").value="NoelCustomerDemo!123";$("#liveLogin").requestSubmit()');
 await check('actual synthetic customer logs in','role==="Customer"&&liveToken==="cookie-session"&&noelCookieAuth');
 await sleep(800);await ev('document.querySelector("[data-action=noel-skip]")?.click()');await sleep(800);await navTo('/account/addresses');
 await command('Page.reload',{ignoreCache:true});await check('session survives reload with HttpOnly cookie','!liveBusy&&path()==="/account/addresses"&&role==="Customer"&&liveToken==="cookie-session"&&!!$("#liveAddress")');
 const blocked=await ev('fetch("/api/v1/addresses",{method:"POST",credentials:"same-origin",headers:{"Content-Type":"application/json"},body:"{}"}).then(r=>r.status)');if(blocked!==403)throw Error('Cookie request without CSRF was not blocked');
 results.push({name:'CSRF blocked without request token',pass:true});
 await check('all provinces and no silently selected locality','liveLocalMeta.provinceCount===34&&$("#liveProvince").options.length===35&&$("#liveProvince").value===""&&$("#liveWard").disabled&&$("#liveAddressSave").disabled');
 const province=await ev('liveLocalProvinces.find(x=>x.nameVi.includes("Thái Nguyên"))?.code');if(!province)throw Error('Expected official Thái Nguyên province');
 await ev('$("#liveProvince").value='+JSON.stringify(province)+';$("#liveProvince").dispatchEvent(new Event("change",{bubbles:true}))');
 await check('dependent wards correct and explicit','liveLocalWards.length>0&&liveLocalWards.every(w=>w.provinceCode===$("#liveProvince").value)&&$("#liveWard").value===""&&$("#liveAddressSave").disabled');
 const w=await ev('liveLocalWards.at(-1)');if(!w)throw Error('No wards');
 await ev('$("#liveWardSearch").value="no-such-ward-9999";$("#liveWardSearch").dispatchEvent(new Event("input",{bubbles:true}))');await check('empty search leaves save disabled','$("#liveWardStatus").textContent.includes("Không tìm thấy")&&$("#liveAddressSave").disabled');
 await ev('$("#liveWardSearch").value='+JSON.stringify(w.nameVi)+';$("#liveWardSearch").dispatchEvent(new Event("input",{bubbles:true}))');await check('search finds known official ward','liveLocalWards.some(w=>w.code==='+JSON.stringify(w.code)+')&&!$("#liveWard").disabled');
 await ev('$("#liveWard").value='+JSON.stringify(w.code)+';$("#liveWard").dispatchEvent(new Event("change",{bubbles:true}));$("#liveAddress [name=recipientName]").value="Synthetic Address QA";$("#liveAddress [name=phoneNumber]").value="0900000000";$("#liveAddress [name=streetLine]").value="QA only synthetic 120";$("#liveAddress").requestSubmit()');
 await check('actual synthetic address saved','!liveBusy&&liveAddresses.some(a=>a.streetLine==="QA only synthetic 120")');
 created=await ev('liveAddresses.find(a=>a.streetLine==="QA only synthetic 120").id');
 await ev("document.querySelector("+JSON.stringify('[data-live=address-edit][data-id="'+created+'"]')+").click()");await check('edit loads saved province and ward','!$("#liveWard").disabled&&$("#liveWard").value==='+JSON.stringify(w.code)+'&&$("#liveAddress [name=streetLine]").value==="QA only synthetic 120"');
 await ev('$("#liveAddress [name=streetLine]").value="QA only synthetic updated";$("#liveAddress").requestSubmit()');
 await check('actual update saved','!liveBusy&&liveAddresses.some(a=>a.id==='+JSON.stringify(created)+'&&a.streetLine==="QA only synthetic updated")');
 const originalDefault=await ev('liveAddresses.find(a=>a.isDefault&&a.id!=='+JSON.stringify(created)+')?.id||null');
 if(originalDefault){await ev("document.querySelector("+JSON.stringify('[data-live=address-default][data-id="'+created+'"]')+").click()");await check("set default uses existing address",'!liveBusy&&liveAddresses.find(a=>a.id==='+JSON.stringify(created)+')?.isDefault&&liveAddresses.filter(a=>a.isDefault).length===1');await ev("document.querySelector("+JSON.stringify('[data-live=address-default][data-id="'+originalDefault+'"]')+").click()");await check("restore fixture default",'!liveBusy&&liveAddresses.find(a=>a.id==='+JSON.stringify(originalDefault)+')?.isDefault')}
 await ev('api("/addresses/'+created+'","DELETE")');await navTo('/account/addresses');await ev('liveRefresh(true)');await check('test address deleted','!liveBusy&&!liveAddresses.some(a=>a.id==='+JSON.stringify(created)+')');created=null;
 await ev('document.querySelector("[data-action=logout],[data-live=logout]")?.click()');await check('logout revokes cookie session','role==="Guest"&&!liveToken');await command('Page.reload',{ignoreCache:true});await check('logout stays logged out after reload','!liveBusy&&role==="Guest"&&!liveToken');
 results.push({name:'No bearer credentials persisted',pass:await ev('!Object.keys(localStorage).some(k=>/jwt|token|password|credential/i.test(k))')});
 results.push({name:'checkout remains disabled',pass:await ev('noelCheckoutShippingReady===false')});
 results.push({name:'no runtime exceptions',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{if(created&&ws)try{await ev('api("/addresses/'+created+'","DELETE")')}catch{}console.log(JSON.stringify({results,exceptions,callPaths:calls},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
