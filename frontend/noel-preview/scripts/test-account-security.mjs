
import {spawn} from 'node:child_process';
import {createHmac} from 'node:crypto';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
const port=Number(process.env.DECOREX_UI_PORT||13092),url='http://127.0.0.1:'+port+'/?lab=1',profile=mkdtempSync(join(tmpdir(),'decorex-security-')),cp=19387;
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
const stamp=Date.now(),email='security-qa-'+stamp+'@example.invalid',newEmail='security-new-'+stamp+'@example.invalid',password='SyntheticQa!123',newPassword='SyntheticQa!456';
try{
 let target;for(let i=0;i<100;i++){try{target=(await(await fetch('http://127.0.0.1:'+cp+'/json/list')).json()).find(t=>t.type==='page');if(target)break}catch{}await sleep(150)}
 if(!target)throw Error('Headless browser unavailable');ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((r,j)=>{ws.onopen=r;ws.onerror=j});
 ws.onmessage=e=>{const x=JSON.parse(e.data);if(x.id){const f=pending.get(x.id);if(!f)return;pending.delete(x.id);x.error?f[1](x.error):f[0](x.result)}else if(x.method==='Runtime.exceptionThrown')exceptions.push(x.params.exceptionDetails.text)};
 await command('Page.enable');await command('Runtime.enable');await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await command('Page.navigate',{url:url+'#/products'});
 await check('isolated catalog loaded','!liveBusy&&liveCatalog.totalCount===256&&noelCookieAuth');
 await navTo('/login');await ev('document.querySelector("[data-live=register-tab]").click()');await ev('document.querySelectorAll("#liveRegister [name=policy]").forEach(x=>x.checked=true)');
 await fill('#liveRegister',{fullName:'Synthetic security QA',email,password,confirmPassword:password});
 await check('registration reached simulated OTP','!!$("#liveVerify")&&!!liveOtpHint');await ev('$("#liveVerify [name=code]").value=liveOtpHint;$("#liveVerify").requestSubmit()');
 await check('synthetic customer registered and verified','role==="Customer"&&liveToken==="cookie-session"');await skip();
 const pick=await ev(`(async()=>{const list=await api('/catalog/products?pageSize=100','GET',null,false);for(const p of list.items.filter(x=>x.availabilityStatus==='InStock')){const d=await api('/catalog/products/'+p.slug,'GET',null,false),v=d.variants.find(v=>liveVariantMax(v)>=2);if(v)return {slug:p.slug,id:v.id};}return null})()`);if(!pick)throw Error('No synthetic variant with quantity >=2');
 await navTo('/product/'+pick.slug);await check('cart test product loads','!!$("[data-live=add-cart]")');
 await ev('variantIndex=variants(product('+JSON.stringify(pick.slug)+')).findIndex(v=>v.id==='+JSON.stringify(pick.id)+');quantity=1;liveDraw();$("[data-live=add-cart]").click()');
 await check('signed-in cart line saved to database','!liveBusy&&activeDrawer==="cart"&&liveCart.items.length===1&&liveCart.items[0].quantity===1');
 await ev("document.querySelector("+JSON.stringify('[data-live=customer-cart-qty][data-delta="1"]')+").click()");await check('signed-in cart quantity increment saved','!liveBusy&&liveCart.items[0]?.quantity===2');
 await ev("document.querySelector("+JSON.stringify('[data-live=customer-cart-qty][data-delta="-1"]')+").click()");await check('signed-in cart quantity decrement saved','!liveBusy&&liveCart.items[0]?.quantity===1');
 await ev('$("[data-live=checkout-selected]").click()');await check('checkout preserves selected line and is held','!liveBusy&&path()==="/checkout"&&liveSelect.size===1&&!noelCheckoutShippingReady');
 await ev('$("[data-live=checkout-address]").click()');await check('checkout opens address entry','!liveBusy&&path()==="/account/addresses"&&!!$("[data-live=checkout-address-return]")');
 const province=await ev('liveLocalProvinces[0].code');await ev('$("#liveProvince").value='+JSON.stringify(province)+';$("#liveProvince").dispatchEvent(new Event("change",{bubbles:true}))');
 await check('checkout address wards load','liveLocalWards.length>0&&!$("#liveWard").disabled');
 const ward=await ev('liveLocalWards[0].code');await ev('$("#liveWard").value='+JSON.stringify(ward)+';$("#liveWard").dispatchEvent(new Event("change",{bubbles:true}))');
 await fill('#liveAddress',{recipientName:'Synthetic checkout address',phoneNumber:'0900000000',streetLine:'QA address return only',provinceCode:province,wardCode:ward});
 await check('address save returns to existing checkout with new address selected','!liveBusy&&path()==="/checkout"&&liveSelect.size===1&&liveAddresses.some(a=>a.id===$("#noel-address").value&&a.streetLine==="QA address return only")&&!noelCheckoutShippingReady');
 await ev('$("[data-action=cart]").click()');await check('cart preserves account item','activeDrawer==="cart"&&liveCart.items[0]?.quantity===1');await ev('$("[data-live=cart-remove]").click()');await check('signed-in cart removal saved','!liveBusy&&liveCart.items.length===0');
 await ev('closeDrawer()');await navTo('/account/security');
 await check('customer security functions visible','!!$("#securityPassword")&&!!$("#securityEmailRequest")&&!!$("#securityMfaSetup")&&!!$("#securityClose")');
 await fill('#securityPassword',{currentPassword:password,newPassword,confirmPassword:newPassword});
 await check('change password revokes session','role==="Guest"&&!liveToken&&!!$("#liveLogin")');
 await login(email,newPassword);await check('new password login succeeds','role==="Customer"&&!!liveToken');await skip();await navTo('/account/security');
 await fill('#securityEmailRequest',{newEmail,currentPassword:newPassword});await check('email change requires OTP','!!$("#securityEmailConfirm")&&$("#securityEmailConfirm .notice")?.textContent.includes("Mã mô phỏng")');const otp=await ev('$("#securityEmailConfirm .notice").textContent.match(/[0-9]{6}/)?.[0]');
 await fill('#securityEmailConfirm',{code:otp});await check('email changed and new cookie session','!liveBusy&&liveUser?.email==='+JSON.stringify(newEmail)+'&&!!$("#securityMfaSetup")');
 await fill('#securityMfaSetup',{currentPassword:newPassword});await check('MFA pending setup','!!$("#securityMfaConfirm")&&!!$("#main code")');const secret=await ev('$("#main code").textContent');
 await fill('#securityMfaConfirm',{code:totp(secret)});await check('eight one-time recovery codes displayed','document.querySelectorAll("#main ol code").length===8&&!!document.querySelector("[data-security=recovery-done]")');
 await ev('document.querySelector("[data-security=recovery-done]").click()');await check('MFA confirms session must login again','role==="Guest"&&!!$("#liveLogin")');
 await login(newEmail,newPassword);await check('login requires authenticator','$("#noelMfaChallenge")&&!$("#noelMfaChallenge").hidden');await fill('#liveLogin',{email:newEmail,password:newPassword,totpCode:totp(secret)});
 await check('authenticator login succeeds','role==="Customer"&&!!liveToken');await skip();await navTo('/account/security');
 await check('MFA enabled appears','!!$("#securityMfaDisable")');
 await ev('(()=>{const f=$("#securityMfaDisable");f.elements.password.value='+JSON.stringify(newPassword)+';f.elements.code.value='+JSON.stringify(totp(secret))+';setTimeout(()=>f.requestSubmit(),0)})()');await sleep(200);await command('Page.handleJavaScriptDialog',{accept:true});
 await check('disable MFA revokes session','role==="Guest"&&!liveToken');
 await login(newEmail,newPassword);await check('ordinary login after MFA disabled','role==="Customer"&&!!liveToken');await skip();await navTo('/account/security');
 // API-created second synthetic session, no cookies and no real external integrations.
 let second=await ev('api("/auth/login","POST",{email:'+JSON.stringify(newEmail)+',password:'+JSON.stringify(newPassword)+',issueCookie:false},false).then(x=>!!x.accessToken)');if(!second)throw Error('second session not created');
 await ev('liveRefresh(true)');await check('two active sessions listed','!liveBusy&&liveRows(liveCache.security).filter(s=>!s.isRevoked&&new Date(s.expiresAtUtc)>new Date()).length===2');
 const sid=await ev('liveRows(liveCache.security).find(s=>!s.isRevoked&&!s.isCurrent&&new Date(s.expiresAtUtc)>new Date()).sessionId');
 const signOutSelector='[data-security=revoke][data-id="'+sid+'"]';
 await ev('setTimeout(()=>document.querySelector('+JSON.stringify(signOutSelector)+').click(),0)');await sleep(200);await command('Page.handleJavaScriptDialog',{accept:true});await check('one remote session revoked','!liveBusy&&liveRows(liveCache.security).find(s=>s.sessionId==='+JSON.stringify(sid)+')?.isRevoked&&role==="Customer"');
 await logout();await login('seller-demo@example.invalid','NoelSellerDemo!123');await check('Seller logs in','role==="Seller"');await skip();await navTo('/seller/security');await check('Seller security links','!!$("#securityPassword")&&!!$("#securityMfaSetup")&&!$("#securityClose")');
 await logout();await login('owner-demo@example.invalid','NoelOwnerDemo!123');await check('Owner logs in','role==="Owner"');await skip();await navTo('/owner/security');await check('Owner security links','!!$("#securityPassword")&&!!$("#securityMfaSetup")&&!$("#securityClose")');
 await navTo('/owner/sellers');await check('Owner invite and account state visible','!!$("#ownerInviteForm")&&document.querySelectorAll("[data-owner-admin]").length>0');
 const sellerEmail='invited-seller-'+stamp+'@example.invalid',sellerPassword='SyntheticSellerQa!123';
 await fill('#ownerInviteForm',{email:sellerEmail,fullName:'Synthetic invited seller'});
 await check('Owner creates actual synthetic invitation','!liveBusy&&liveRows(opInvites).some(x=>x.email==='+JSON.stringify(sellerEmail)+'&&x.status==="Pending")&&!!$("#main .notice code")');
 const inviteToken=await ev('$("#main .notice code").textContent');if(!inviteToken)throw Error('No synthetic invitation code');
 await logout();await navTo('/login');await ev('document.querySelector("[data-owner-admin=accept-mode]").click()');await check('Guest can accept invitation','!!$("#sellerAcceptForm")');
 await fill('#sellerAcceptForm',{email:sellerEmail,token:inviteToken,password:sellerPassword,confirmPassword:sellerPassword});
 await check('invited Seller accepted and authenticated','role==="Seller"&&liveToken==="cookie-session"');await skip();await command('Page.reload',{ignoreCache:true});await check('invited Seller cookie remains after reload','!liveBusy&&role==="Seller"&&liveUser?.email==='+JSON.stringify(sellerEmail));
 await logout();await login('owner-demo@example.invalid','NoelOwnerDemo!123');await check('Owner session established again','role==="Owner"');await skip();await navTo('/owner/sellers');
 await check('accepted seller listed and state active','!liveBusy&&liveRows(liveCache.workspace).some(x=>x.email==='+JSON.stringify(sellerEmail)+'&&x.isActive===true)&&liveRows(opInvites).some(x=>x.email==='+JSON.stringify(sellerEmail)+'&&x.status==="Accepted")');
 const newSellerId=await ev('liveRows(liveCache.workspace).find(x=>x.email==='+JSON.stringify(sellerEmail)+').id');
 async function ownerClick(action){const selector='[data-owner-admin='+action+'][data-id="'+newSellerId+'"]';await ev('setTimeout(()=>document.querySelector('+JSON.stringify(selector)+').click(),0)');await sleep(250);await command('Page.handleJavaScriptDialog',{accept:true})}
 await ownerClick('grant-cap');await check('Owner capability grant reflected in API','!liveBusy&&liveRows(liveCache.workspace).find(x=>x.id==='+JSON.stringify(newSellerId)+')?.canManageProviderIntegrations===true');
 await ownerClick('revoke-cap');await check('Owner capability revoke reflected in API','!liveBusy&&liveRows(liveCache.workspace).find(x=>x.id==='+JSON.stringify(newSellerId)+')?.canManageProviderIntegrations===false');
 await ownerClick('lock');await check('Owner locks invited Seller','!liveBusy&&liveRows(liveCache.workspace).find(x=>x.id==='+JSON.stringify(newSellerId)+')?.isActive===false');
 const denied=await ev('api("/auth/login","POST",{email:'+JSON.stringify(sellerEmail)+',password:'+JSON.stringify(sellerPassword)+',issueCookie:false},false).then(()=>false,e=>e.status===401||e.status===403)');if(!denied)throw Error('Locked seller logged in');
 await ownerClick('unlock');await check('Owner unlocks invited Seller','!liveBusy&&liveRows(liveCache.workspace).find(x=>x.id==='+JSON.stringify(newSellerId)+')?.isActive===true');
 // Leave this synthetic QA seller locked after verification; actual demo seller is untouched.
 await ownerClick('lock');await check('QA seller left locked','!liveBusy&&liveRows(liveCache.workspace).find(x=>x.id==='+JSON.stringify(newSellerId)+')?.isActive===false');
 await logout();
 results.push({name:'No runtime errors',pass:exceptions.length===0});if(results.some(x=>!x.pass))process.exitCode=1;
}finally{console.log(JSON.stringify({results,exceptions},null,2));ws?.close();chrome.kill();await sleep(250);try{rmSync(profile,{recursive:true,force:true})}catch{}}
