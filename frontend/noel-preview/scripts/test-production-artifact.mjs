import {spawn} from 'node:child_process';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const host='qa-decorex.invalid',url='https://'+host+':15210/',pin=process.env.DECOREX_PROD_QA_PIN,password=process.env.DECOREX_PROD_QA_PASSWORD;
if(!pin||!/^[A-Za-z0-9+/=]{40,60}$/.test(pin)||!password?.startsWith('QaOnly'))throw Error('Only private synthetic production QA is supported.');
const profile=mkdtempSync(join(tmpdir(),'decorex-prod-qa-')),cp=19394;
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH,['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--no-proxy-server','--host-resolver-rules=MAP '+host+' 127.0.0.1','--ignore-certificate-errors-spki-list='+pin,'--remote-debugging-port='+cp,'--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));let ws,seq=0,pending=new Map(),results=[],errors=[];
function command(method,params={}){return new Promise((resolve,reject)=>{let id=++seq;pending.set(id,[resolve,reject]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.text);return r.result.value}
async function check(name,predicate){for(let i=0;i<100;i++){try{if(await ev(predicate)){results.push({name,pass:true});return}}catch{}await sleep(150)}results.push({name,pass:false});throw Error(name)}
try{
 let t;for(let i=0;i<100;i++){try{t=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(x=>x.type==='page');if(t)break}catch{}await sleep(150)}if(!t)throw Error('QA browser unavailable');ws=new WebSocket(t.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});ws.onmessage=e=>{let x=JSON.parse(e.data);if(x.id){let f=pending.get(x.id);if(f){pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}}else if(x.method==='Runtime.exceptionThrown')errors.push({text:x.params.exceptionDetails.text,description:x.params.exceptionDetails.exception?.description?.slice(0,700),line:x.params.exceptionDetails.lineNumber})};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 await check('stripped production UI reads verified loopback TLS marker','typeof noelPublicProduction!=="undefined"&&noelPublicProduction&&!noelLocalLab&&!liveBusy&&liveCatalog.totalCount===0&&!!$("#main")');
 await check('production has no fixture products or lab controls','JSON.parse($("#dx-fixtures").textContent).productsPaged.items.length===0&&!noelCheckoutShippingReady&&role==="Guest"');
 await ev('nav("/")');await check('empty catalog homepage is safe','!liveBusy&&path()==="/"&&!!document.querySelector(".winter-curated-empty")');
 await ev('nav("/login")');await check('production auth actual form','!liveBusy&&!!$("#liveLogin")&&!document.querySelector("[data-live=seed-role]")');
 await ev('$("#liveLogin [name=email]").value="qa-owner@example.invalid";$("#liveLogin [name=password]").value='+JSON.stringify(password)+';$("#liveLogin").requestSubmit()');
 await check('synthetic Owner logs in over real secure-cookie proxy','!liveBusy&&role==="Owner"&&liveToken==="cookie-session"');
 await sleep(800);await ev('document.querySelector("[data-action=noel-skip]")?.click()');await sleep(800);
 await ev('nav("/owner/policies")');await check('production policies empty without fabricated content','!liveBusy&&path()==="/owner/policies"&&$("#main").textContent.includes("Chính sách")');
 await command('Page.reload',{ignoreCache:true});await check('secure session restored on production artifact reload','!liveBusy&&role==="Owner"&&!!document.querySelector("[data-action=logout]")');
 await ev('document.querySelector("[data-action=logout]").click()');await check('production logout effective','!liveBusy&&role==="Guest"&&!liveToken');
 results.push({name:'No JavaScript runtime exceptions',pass:errors.length===0});if(results.some(r=>!r.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,errors},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
