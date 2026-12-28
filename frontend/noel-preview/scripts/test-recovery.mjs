
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-recovery-')),cp=19395;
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
async function logout(){await check('logout control rendered','!liveBusy&&!!document.querySelector("[data-action=logout],[data-live=logout]")');await ev('document.querySelector("[data-action=logout],[data-live=logout]").click()');await check('logout','role==="Guest"&&!liveToken')}
async function skip(){await sleep(900);await ev('document.querySelector("[data-action=noel-skip]")?.click()');await sleep(900)}
function totp(secret){const alphabet='ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';let bits=0,v=0,out=[];for(const ch of secret.toUpperCase().replace(/=+$/,'')){const n=alphabet.indexOf(ch);if(n<0)throw Error('Invalid test secret');v=(v<<5)|n;bits+=5;if(bits>=8){bits-=8;out.push((v>>bits)&255)}}const counter=Buffer.alloc(8);counter.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));const mac=createHmac('sha1',Buffer.from(out)).update(counter).digest(),off=mac[mac.length-1]&15;return String((mac.readUInt32BE(off)&0x7fffffff)%1000000).padStart(6,'0')}
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text)};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount===256&&noelCookieAuth');

 const email='recovery-qa-'+Date.now()+'@example.invalid',password='SyntheticReset!123',newPassword='SyntheticReset!456';
 await navTo('/login');await ev('document.querySelector("[data-live=register-tab]").click();document.querySelectorAll("#liveRegister [name=policy]").forEach(x=>x.checked=true)');
 await fill('#liveRegister',{fullName:'Synthetic recovery QA',email,password,confirmPassword:password});
 await check('registration OTP issued','!!$("#liveVerify")&&!!liveOtpHint');await ev('$("#liveVerify [name=code]").value=liveOtpHint;$("#liveVerify").requestSubmit()');
 await check('registered unique test account','role==="Customer"&&liveToken==="cookie-session"');await skip();await logout();await navTo('/login');
 await ev('$("#liveLogin [name=email]").value='+JSON.stringify(email)+';document.querySelector("[data-live=forgot-password]").click()');
 await check('forgot password prefilled email','!!$("#livePasswordRequest")&&$("#livePasswordRequest [name=email]").value==='+JSON.stringify(email));
 await fill('#livePasswordRequest',{email});await check('reset OTP issued and resend cooldown enforced','!liveBusy&&!!$("#livePasswordVerify")&&!!noelRecovery.devOtp&&$("#noelPasswordResend").disabled');
 const otp=await ev('noelRecovery.devOtp'),wrong=otp==='000000'?'111111':'000000';await fill('#livePasswordVerify',{code:wrong});
 await check('wrong OTP rejected without reset token','!liveBusy&&noelRecovery.step==="verify"&&!noelRecovery.resetToken&&!!$("#liveError").textContent.trim()');
 await fill('#livePasswordVerify',{code:otp});await check('correct OTP unlocks new password form','!liveBusy&&!!$("#livePasswordComplete")&&!!noelRecovery.resetToken');
 await fill('#livePasswordComplete',{newPassword,confirmPassword:'SyntheticMismatch!123'});await check('reset confirmation mismatch rejected','!liveBusy&&!!$("#livePasswordComplete")&&$("#liveError").textContent.includes("không khớp")');
 await fill('#livePasswordComplete',{newPassword,confirmPassword:newPassword});await check('reset returns to login and clears challenge','!liveBusy&&!!$("#liveLogin")&&!noelRecovery.resetToken');
 await fill('#liveLogin',{email,password});await check('old password rejected','!liveBusy&&role==="Guest"&&!!$("#liveError").textContent.trim()');
 await fill('#liveLogin',{email,password:newPassword});await check('new password authenticates','!liveBusy&&role==="Customer"');await skip();await navTo('/account/security');
 await check('account closure requires explicit typed confirmation','!!$("#securityClose")');
 await ev('$("#securityClose").closest("details").open=true');
 await fill('#securityClose',{currentPassword:newPassword,reason:'Synthetic QA account closure',confirmation:'sai'});await check('wrong closure phrase cannot close account','!liveBusy&&role==="Customer"&&$("#liveError").textContent.includes("ĐÓNG TÀI KHOẢN")');
 await ev('(()=>{let f=$("#securityClose");f.elements.currentPassword.value='+JSON.stringify(newPassword)+';f.elements.reason.value="Synthetic QA account closure";f.elements.confirmation.value="ĐÓNG TÀI KHOẢN";setTimeout(()=>f.requestSubmit(),0)})()');await sleep(300);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('only synthetic empty account is closed and session revoked','!liveBusy&&role==="Guest"&&!liveToken');
 await navTo('/login');await fill('#liveLogin',{email,password:newPassword});await check('closed account cannot authenticate','!liveBusy&&role==="Guest"&&!liveToken&&!!$("#liveError").textContent.trim()');
 results.push({name:'No runtime exceptions',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
