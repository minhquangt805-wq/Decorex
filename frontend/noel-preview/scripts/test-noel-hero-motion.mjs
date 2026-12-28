import {spawn} from 'node:child_process';
import {mkdtempSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';

const port=Number(process.env.DECOREX_UI_PORT||3092);
if(![3091,3092,13092].includes(port))throw Error('Use a documented loopback preview port.');
const profile=mkdtempSync(join(tmpdir(),'decorex-noel-motion-'));
const cdpPort=Number(process.env.DECOREX_CDP_PORT||19387);
const chrome=spawn(process.env.DECOREX_CHROMIUM_PATH||'chromium',['--headless','--disable-gpu','--no-first-run','--no-default-browser-check','--no-sandbox','--remote-debugging-port='+cdpPort,'--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
const sleep=ms=>new Promise(r=>setTimeout(r,ms));const results=[],errors=[],writes=[];
let ws,seq=0,pending=new Map();
function command(method,params={}){return new Promise((resolve,reject)=>{let id=++seq;pending.set(id,[resolve,reject]);ws.send(JSON.stringify({id,method,params}))})}
async function ev(expression){const x=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(x.exceptionDetails)throw Error(x.exceptionDetails.exception?.description||x.exceptionDetails.text);return x.result.value}
function report(name,pass,detail){results.push({name,pass:!!pass,detail})}
async function ready(p){for(let i=0;i<100;i++){try{if(await ev(p))return true}catch{}await sleep(100)}return false}
try{
 let target;for(let i=0;i<80;i++){try{target=(await(await fetch('http://127.0.0.1:'+cdpPort+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Chromium did not start.');
 ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')errors.push(x.params.exceptionDetails.text);else if(x.method==='Network.requestWillBeSent'&&x.params.request.url.includes('/api/v1/')&&!['GET','HEAD'].includes(x.params.request.method))writes.push(x.params.request.method+' '+x.params.request.url)};
 await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
 await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
 await command('Page.navigate',{url:'http://127.0.0.1:'+port+'/'});
 if(!await ready('typeof liveBusy!=="undefined"&&!liveBusy&&!!document.querySelector(".connected-sleigh")&&!!document.querySelector(".winter-yarn img")'))throw Error('New motion build did not load.');
 const header=await ev('(()=>{const s=document.querySelector(".connected-sleigh"),img=s.querySelector("img");return {oneArt:s.querySelectorAll("img").length===1,sameAsset:img.src===asset("santa-sleigh"),loaded:img.complete&&img.naturalWidth>0,moving:getComputedStyle(s).animationName==="sleighOnSnow",noSeparateSprites:!s.querySelector(".galloping-deer,.sleigh-reins")}})()');
 report('Santa and reindeer are one connected artwork with group motion',Object.values(header).every(Boolean),header);
 report('Hero yarn is exact existing custom-design artwork asset',await ev('document.querySelector(".winter-yarn img").src===asset("wool-ball")'));
 for(const [width,height] of [[1440,900],[1024,768],[390,844]]){
  await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<700});await sleep(100);
  const measurements=await ev(`(async()=>{const f=document.querySelector(".winter-film"),st=document.querySelector(".winter-sticky");const top=parseFloat(getComputedStyle(st).top)||0;window.scrollTo(0,0);await new Promise(requestAnimationFrame);const start=f.getBoundingClientRect().top-top,range=Math.max(1,f.offsetHeight-st.offsetHeight);const values=[];for(const p of [0,.08,.17,.3,.46,.6,.78,.95,1,.75,.4,.12,0]){window.scrollTo({top:Math.max(0,start+p*range),behavior:"instant"});await new Promise(requestAnimationFrame);winterMotion();const ink=document.querySelector(".ribbon-ink"),ball=document.querySelector(".winter-yarn"),r=ball.getBoundingClientRect(),point=ink.getPointAtLength(ink.getTotalLength()),screen=new DOMPoint(point.x,point.y).matrixTransform(ink.getScreenCTM());values.push({p,progress:Number(st.style.getPropertyValue("--winter-progress")),length:ink.getTotalLength(),dist:Math.hypot(screen.x-(r.left+r.width/2),screen.y-(r.top+r.height/2)),ballVisible:r.width>0,source:document.querySelector(".winter-yarn img").complete,visibleHeadings:[...document.querySelectorAll(".winter-copy")].filter(el=>Number(el.style.opacity)>.001).length});}return values})()`);
  report(width+'px strand endpoint follows yarn through all scroll positions and reverse',measurements.every(x=>x.dist<1.5&&x.ballVisible&&x.source),{maxDistancePx:Math.max(...measurements.map(x=>x.dist)),checks:measurements.length});
  report(width+'px path grows and retracts monotonically',measurements.every((x,i)=>i===0||((x.progress-measurements[i-1].progress)*(x.length-measurements[i-1].length)>=-1e-6)),{lengthStart:measurements[0].length,lengthEnd:measurements[8].length});
  report(width+'px chapter headings never overlap in the crossfade',measurements.every(x=>x.visibleHeadings<=1));
 }
 await command('Emulation.setDeviceMetricsOverride',{width:1440,height:900,deviceScaleFactor:1,mobile:false});
 await ev('window.scrollTo({top:0,behavior:"instant"});document.querySelector(".connected-sleigh").getAnimations().forEach(a=>{a.currentTime=11000;a.pause()});');await sleep(150);
 if(process.env.DECOREX_PRIVATE_QA_SCREENSHOT){const shot=await command('Page.captureScreenshot',{format:'png'});writeFileSync(process.env.DECOREX_PRIVATE_QA_SCREENSHOT,Buffer.from(shot.data,'base64'),{mode:0o600});}
 await ev('nav("/custom-design")');
 if(await ready('!liveBusy&&!!document.querySelector(".atelier-rail .real-yarn-ball")'))report('Custom-design yarn image matches hero',await ev('getComputedStyle(document.querySelector(".atelier-rail .real-yarn-ball")).backgroundImage.includes(asset("wool-ball"))'));
 else report('Custom-design yarn image matches hero',false,'Atelier rail unavailable');
 await ev('nav("/")');await ready('!liveBusy&&!!document.querySelector(".winter-yarn")');
 await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});await sleep(100);
 report('Reduced motion hides strand and yarn',await ev('getComputedStyle(document.querySelector(".winter-yarn")).display==="none"&&getComputedStyle(document.querySelector(".winter-ribbon")).display==="none"'));
 report('No production mutation or runtime error',writes.length===0&&errors.length===0,{writes,errors});
 console.log(JSON.stringify({results},null,2));if(results.some(x=>!x.pass))process.exitCode=1;
}finally{ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
