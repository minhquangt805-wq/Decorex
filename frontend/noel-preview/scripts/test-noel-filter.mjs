import {spawn} from 'node:child_process';import {mkdirSync,writeFileSync} from 'node:fs';
const proc=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--no-sandbox','--disable-gpu','--remote-debugging-port=9341','about:blank'],{stdio:'ignore'});const wait=ms=>new Promise(r=>setTimeout(r,ms));let ws,results=[],exceptions=[],http=[];
try{
 let targets;for(let i=0;i<60;i++){try{targets=await(await fetch('http://127.0.0.1:9341/json/list')).json();if(targets?.length)break}catch{}await wait(200)}
 if(!targets?.length)throw Error('Headless unavailable');ws=new WebSocket(targets[0].webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});let seq=0,pending=new Map();ws.onmessage=e=>{let x=JSON.parse(e.data);if(x.id){let f=pending.get(x.id);pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails);else if(x.method==='Network.responseReceived'&&x.params.response.url.includes('/api/v1/'))http.push({url:x.params.response.url,status:x.params.response.status})};
 let c=(method,params={})=>new Promise((r,j)=>{let id=++seq;pending.set(id,[r,j]);ws.send(JSON.stringify({id,method,params}))});
 let ev=async expression=>{let x=await c('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(x.exceptionDetails)throw Error(x.exceptionDetails.exception?.description||x.exceptionDetails.text);return x.result.value};
 let check=async(name,predicate)=>{try{let val;for(let i=0;i<80;i++){val=await ev(predicate);if(val)break;await wait(250)}results.push({name,pass:!!val,detail:val});return val}catch(e){results.push({name,pass:false,error:String(e)});}};
 let go=async(path)=>{await ev('nav('+JSON.stringify(path)+')');for(let i=0;i<80;i++){if(await ev('typeof liveBusy!=="undefined"&&!liveBusy&&window.location.hash.slice(1)==='+JSON.stringify(path)))break;await wait(250)}await wait(250)};
 let img=async(name,w=1440,h=900)=>{await c('Emulation.setDeviceMetricsOverride',{width:w,height:h,deviceScaleFactor:1,mobile:w<700});await wait(250);let x=await c('Page.captureScreenshot',{format:'png'});writeFileSync('filter-revision-test/'+name+'.png',Buffer.from(x.data,'base64'))};
 mkdirSync('filter-revision-test',{recursive:true});await c('Page.enable');await c('Runtime.enable');await c('Network.enable');await c('Page.navigate',{url:'http://127.0.0.1:3091/#/products'});

 await check('Actual catalogue loads','typeof liveCatalog!=="undefined"&&liveCatalog.items.length===3&&!!document.querySelector("#liveFilter")');
 await check('Single sort control inside panel','document.querySelectorAll("#liveSort").length===1&&!!document.querySelector(".core-filter #liveSort")&&!document.querySelector(".core-catalog-toolbar select")');
 await img('01-desktop',1440,1000);
 await check('Showroom only two visible stock facets and no custom template','Object.keys(coreFacets().availability).sort().join(",")==="InStock,Unavailable"&&liveCatalog.items.every(x=>x.kind!=="CustomTemplate")&&Array.from(document.querySelectorAll(".core-result-grid .badge")).every(x=>["Có sẵn","Hết hàng"].includes(x.textContent.trim()))');
 await ev('document.querySelector("#liveFilter input[name=availability][value=Unavailable]").checked=true;document.querySelector("#liveFilter").requestSubmit()');
 await check('Out of stock includes backorderable but not custom','path().includes("availability=Unavailable")&&!liveBusy&&liveCatalog.totalCount===1&&liveCatalog.items[0].availabilityStatus==="MadeToOrder"');
 await ev('document.querySelector("[data-live=clear-filter]").click()');await check('Two-status filter resets','path()==="/products"&&!liveBusy&&liveCatalog.totalCount===3');
 await ev('liveCatalog={...liveCatalog,page:1,pageSize:24,totalCount:61,totalPages:3};liveDraw()');await check('Multiple pages render pager','!!Array.from(document.querySelectorAll(".noel-catalog-pages button")).find(b=>b.dataset.page==="2")');
 await ev('Array.from(document.querySelectorAll(".noel-catalog-pages button")).find(b=>b.dataset.page==="2").click()');await check('Page change queries backend','path().includes("page=2")&&!liveBusy&&liveCatalog.page===2');
 await ev('document.querySelector("[data-live=clear-filter]").click()');await check('New filters reset to first page','path()==="/products"&&!liveBusy&&liveCatalog.totalCount===3');

 await ev('document.querySelector("#liveSort").value="price_desc";document.querySelector("#liveSort").dispatchEvent(new Event("change",{bubbles:true}))');
 await check('Backend sort selection persists','path().includes("sort=price_desc")&&!liveBusy&&document.querySelector("#liveSort")?.value==="price_desc"');
 await ev('document.querySelector("#liveFilter [name=max]").value="100";document.querySelector("#liveFilter").requestSubmit()');
 await check('Actual price filtering + sort retention','path().includes("max=100")&&!liveBusy&&liveCatalog.totalCount===0&&document.querySelector("#liveSort").value==="price_desc"');
 await ev('document.querySelector("[data-live=clear-filter]").click()');
 await check('Reset returns catalogue','path()==="/products"&&!liveBusy&&liveCatalog.items.length===3');
 await img('02-mobile',390,844);
 await check('Mobile filter initially closed','getComputedStyle(document.querySelector(".core-filter")).display==="none"&&document.documentElement.scrollWidth<=window.innerWidth+1');
 await ev('document.querySelector(".core-mobile-filter").click()');
 await check('Mobile drawer opens with visible sort','document.querySelector(".core-filter").classList.contains("mobile-open")&&getComputedStyle(document.querySelector(".core-filter")).position==="fixed"&&document.querySelector(".core-mobile-filter").getAttribute("aria-expanded")==="true"');
 await img('03-mobile-drawer',390,844);
 await check('Drawer covers viewport and top decoration is visible','document.querySelector(".core-filter").getBoundingClientRect().top===0&&document.querySelector(".noel-filter-garland").getBoundingClientRect().height>50');
 console.log('Drawer metrics',await ev('(()=>{let e=document.querySelector(".core-filter"),c=getComputedStyle(e);return {scrollHeight:e.scrollHeight,clientHeight:e.clientHeight,offsetHeight:e.offsetHeight,scrollTop:e.scrollTop,overflowY:c.overflowY,position:c.position,top:c.top,bottom:c.bottom,height:c.height,transform:c.transform,outer:window.innerHeight,client:document.documentElement.clientHeight,red:!!e.querySelector("input[name=color][value=red]")}})()'));
 await ev('document.querySelector(".core-filter").scrollTop=700');await wait(350);console.log('Drawer after scroll',await ev('document.querySelector(".core-filter").scrollTop'));
 await img('04-mobile-lower',390,844);
 await check('Lower controls and swatches still usable','document.querySelector(".core-filter").scrollTop>0&&!!document.querySelector("input[name=color][value=red]")&&!!document.querySelector(".noel-filter-submit")');
 await ev('document.querySelector(".core-filter").scrollTop=0');

 await ev('document.querySelector(".noel-filter-close").click()');
 await check('Mobile drawer closes','!document.querySelector(".core-filter").classList.contains("mobile-open")');
 results.push({name:'Real backend sort query observed',pass:http.some(x=>x.url.includes("sortBy=price_desc")&&x.status===200)});
 results.push({name:'No JS exceptions',pass:exceptions.length===0});
}finally{writeFileSync('filter-revision-test/results.json',JSON.stringify({results,http},null,2));console.log(JSON.stringify(results,null,2));ws?.close();proc.kill();if(results.some(x=>!x.pass))process.exitCode=1}
