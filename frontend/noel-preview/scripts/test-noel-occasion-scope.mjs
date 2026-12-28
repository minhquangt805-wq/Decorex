import {spawn} from 'node:child_process';import {mkdirSync,writeFileSync} from 'node:fs';
const proc=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--no-sandbox','--disable-gpu','--remote-debugging-port=9343','about:blank'],{stdio:'ignore'});const wait=ms=>new Promise(r=>setTimeout(r,ms));let ws,results=[],exceptions=[],http=[];
try{
 let targets;for(let i=0;i<60;i++){try{targets=await(await fetch('http://127.0.0.1:9343/json/list')).json();if(targets?.length)break}catch{}await wait(200)}
 if(!targets?.length)throw Error('Headless unavailable');ws=new WebSocket(targets[0].webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});let seq=0,pending=new Map();ws.onmessage=e=>{let x=JSON.parse(e.data);if(x.id){let f=pending.get(x.id);pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails);else if(x.method==='Network.responseReceived'&&x.params.response.url.includes('/api/v1/'))http.push({url:x.params.response.url,status:x.params.response.status})};
 let c=(method,params={})=>new Promise((r,j)=>{let id=++seq;pending.set(id,[r,j]);ws.send(JSON.stringify({id,method,params}))});
 let ev=async expression=>{let x=await c('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(x.exceptionDetails)throw Error(x.exceptionDetails.exception?.description||x.exceptionDetails.text);return x.result.value};
 let check=async(name,predicate)=>{try{let val;for(let i=0;i<80;i++){val=await ev(predicate);if(val)break;await wait(250)}results.push({name,pass:!!val,detail:val});return val}catch(e){results.push({name,pass:false,error:String(e)});}};
 let go=async(path)=>{await ev('nav('+JSON.stringify(path)+')');for(let i=0;i<80;i++){if(await ev('typeof liveBusy!=="undefined"&&!liveBusy&&window.location.hash.slice(1)==='+JSON.stringify(path)))break;await wait(250)}await wait(250)};
 let img=async(name,w=1440,h=900)=>{await c('Emulation.setDeviceMetricsOverride',{width:w,height:h,deviceScaleFactor:1,mobile:w<700});await wait(250);let x=await c('Page.captureScreenshot',{format:'png'});writeFileSync('occasion-scope-test/'+name+'.png',Buffer.from(x.data,'base64'))};
 mkdirSync('occasion-scope-test',{recursive:true});await c('Page.enable');await c('Runtime.enable');await c('Network.enable');await c('Page.navigate',{url:'http://127.0.0.1:3091/#/products'});


 await check('Actual catalogue loads','typeof liveCatalog!=="undefined"&&liveCatalog.items.length===3&&!!document.querySelector("#liveFilter")');
 await check('No visible occasion facet and one sort inside filter','!document.querySelector("#liveFilter [name=occasion]")&&document.querySelectorAll("#liveSort").length===1&&!!document.querySelector(".core-filter #liveSort")');
 await img('01-desktop-catalog',1440,1000);
 await go('/occasions');
 await check('Seven published backend occasions','fixture.occasions.length===7&&document.querySelectorAll(".occasion-index button").length===7&&fixture.occasions.every(o=>["graduation","birthday","valentine","tet","christmas","mothers-day","anniversary"].includes(o.slug))');
 await img('02-occasions',1440,1000);
 await ev('document.querySelectorAll(".occasion-index button")[fixture.occasions.findIndex(o=>o.slug==="birthday")].click()');
 await check('Birthday routes to authentic slug','document.querySelector("#occasionLink").getAttribute("href")==="#/products?occasion=birthday"');
 await ev('document.querySelector("#occasionLink").click()');
 await check('Actual birthday result scope and tags','path().includes("occasion=birthday")&&!liveBusy&&liveCatalog.totalCount===2&&!!document.querySelector(".noel-occasion-scope")&&liveCatalog.items.every(x=>x.occasionSlugs.includes("birthday"))');
 await img('03-birthday-scope',1440,1000);
 await ev('document.querySelector("#liveSort").value="price_desc";document.querySelector("#liveSort").dispatchEvent(new Event("change",{bubbles:true}))');
 await check('Sort retains occasion scope','path().includes("occasion=birthday")&&path().includes("sort=price_desc")&&!liveBusy&&liveCatalog.totalCount===2');
 await ev('document.querySelector("#liveFilter [name=max]").value="100";document.querySelector("#liveFilter").requestSubmit()');
 await check('Price filter retains scope','path().includes("occasion=birthday")&&path().includes("max=100")&&!liveBusy&&liveCatalog.totalCount===0');
 await ev('document.querySelector("[data-live=clear-filter]").click()');
 await check('Reset keeps scope but restores price and sort','path()==="/products?occasion=birthday"&&!liveBusy&&liveCatalog.totalCount===2');
 await ev('document.querySelector("[data-live=clear-occasion]").click()');
 await check('Explicit clear occasion returns full collection','path()==="/products"&&!liveBusy&&liveCatalog.totalCount===3');
 await go('/occasions');
 await ev('document.querySelectorAll(".occasion-index button")[fixture.occasions.findIndex(o=>o.slug==="christmas")].click();document.querySelector("#occasionLink").click()');
 await check('New real occasion has honest empty catalogue','path().includes("occasion=christmas")&&!liveBusy&&liveCatalog.totalCount===0&&document.querySelector(".core-results .empty")?.innerText.includes("Không có sản phẩm")');
 await img('04-empty-christmas',1440,1000);
 await go('/products?occasion=birthday');
 await img('05-mobile-scope',390,844);
 await check('Mobile scope clean without horizontal overflow','!!document.querySelector(".noel-occasion-scope")&&document.documentElement.scrollWidth<=window.innerWidth+1&&getComputedStyle(document.querySelector(".core-filter")).display==="none"');
 await ev('document.querySelector(".core-mobile-filter").click()');
 await check('Mobile drawer retains sort no occasion filter','!!document.querySelector(".core-filter.mobile-open #liveSort")&&!document.querySelector("#liveFilter [name=occasion]")');
 await img('06-mobile-drawer',390,844);
 await ev('document.querySelector(".noel-filter-close").click()');
 await check('Mobile drawer closes','!document.querySelector(".core-filter").classList.contains("mobile-open")');
 results.push({name:'Real scoped API requests observed',pass:http.some(x=>x.url.includes("occasions=birthday")&&x.status===200)&&http.some(x=>x.url.includes("occasions=christmas")&&x.status===200)});
 results.push({name:'No JS exceptions',pass:exceptions.length===0,detail:exceptions.map(x=>x.text)});
}finally{writeFileSync('occasion-scope-test/results.json',JSON.stringify({results,http},null,2));console.log(JSON.stringify(results,null,2));ws?.close();proc.kill();if(results.some(x=>!x.pass))process.exitCode=1}
