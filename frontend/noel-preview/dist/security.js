
/* Account security, backed by authenticated API. No secrets persisted in browser storage. */
(() => {
const securityRoutes=new Set(['/account/security','/seller/security','/owner/security']);
const currentSecurityRoute=()=>securityRoutes.has(path());
let pendingEmail=null,pendingMfa=null,recoveryCodes=null;
const reset=()=>{pendingEmail=pendingMfa=recoveryCodes=null;};
const oldRoute=routeData,oldAccount=accountForm,oldSeller=seller,oldOwner=owner;
const sellerLinks=sellerNav,ownerLinks=ownerNav;
sellerNav=()=>[...sellerLinks(),['/seller/security','Bảo mật tài khoản']];
ownerNav=()=>[...ownerLinks(),['/owner/security','Bảo mật tài khoản']];
routeData=async function(r){
 if(!securityRoutes.has(r))reset();
 await oldRoute(r);
 if(securityRoutes.has(r)&&liveToken&&liveRequire(r)===role){
  [liveCache.security,liveProfile]=await Promise.all([api('/auth/sessions'),api('/auth/me')]);
  liveUser=liveProfile;
 }
};
function secInput(label,name,type='text',extra='required'){return noelAuthInput(label,name,type,extra);}
function codeInput(name='code'){return secInput('Mã xác thực 6 số',name,'text','required inputmode="numeric" pattern="[0-9]{6}" maxlength="6" autocomplete="one-time-code"');}
const password=(label,name='currentPassword')=>secInput(label,name,'password','required autocomplete="current-password"');
const endSession=(message)=>{reset();resetOperational();resetNoelAddress();liveToken=null;liveUser=null;liveProfile=null;noelCsrfToken=null;role='Guest';liveRoute='';loginTarget='';nav('/login');toast(message);};
const button=(label,action,id='')=>'<button type="button" class="textlink" data-security="'+esc(action)+'"'+(id?' data-id="'+esc(id)+'"':'')+'>'+esc(label)+'</button>';
const date=value=>{const d=new Date(value);return Number.isNaN(d.getTime())?'—':d.toLocaleString('vi-VN');};
function securityPanel(){
 const profile=liveProfile||liveUser||{},sessions=liveRows(liveCache.security),mfa=!!profile.mfaEnabled;
 if(recoveryCodes)return liveAccount('Bảo mật tài khoản',`<section class="panel"><h3>Mã khôi phục chỉ xuất hiện lần này</h3><p>Hãy lưu các mã ở nơi an toàn, không gửi cho người khác. Mỗi mã chỉ được dùng một lần. Tất cả phiên cũ đã bị thu hồi.</p><ol>${recoveryCodes.map(c=>'<li><code>'+esc(c)+'</code></li>').join('')}</ol><button class="btn" data-security="recovery-done">Đã lưu mã, đăng nhập lại</button></section>`);
 return liveAccount('Bảo mật tài khoản',`
 <section class="panel"><h3>Phiên đăng nhập</h3><p>Quản lý các thiết bị đã truy cập tài khoản của bạn.</p>
 ${sessions.length?sessions.map(s=>'<div class="notification"><b>'+esc(s.deviceLabel||'Trình duyệt')+(s.isCurrent?' · Phiên hiện tại':'')+'</b><p>'+esc(s.authMethod)+' · '+esc(date(s.createdAtUtc))+' · '+(s.isRevoked?'Đã thu hồi':new Date(s.expiresAtUtc)<=new Date()?'Hết hạn':'Đang hoạt động')+'</p>'+(!s.isRevoked&&new Date(s.expiresAtUtc)>new Date()?button(s.isCurrent?'Đăng xuất phiên này':'Thu hồi phiên','revoke',s.sessionId):'')+'</div>').join(''):'<p>Chưa có phiên.</p>'}
 <button class="btn secondary" type="button" data-security="revoke-all">Đăng xuất tất cả thiết bị</button></section>
 <section class="panel"><h3>Đổi mật khẩu</h3><p>Mật khẩu thay đổi sẽ đăng xuất mọi thiết bị.</p><form id="securityPassword">${password('Mật khẩu hiện tại')}${noelPasswordInputs('newPassword')}<button class="btn">Đổi mật khẩu</button></form></section>
 <section class="panel"><h3>Đổi email</h3><p>Email hiện tại: ${esc(profile.email||'')}</p>
 ${pendingEmail?`<form id="securityEmailConfirm"><p>Nhập mã gửi đến <strong>${esc(pendingEmail.pendingNewEmail)}</strong>.</p>${codeInput()}${noelLocalLab&&pendingEmail.devVerificationOtp?'<p class="notice">Mã mô phỏng local: '+esc(pendingEmail.devVerificationOtp)+'</p>':''}<button class="btn">Xác nhận email</button> ${button('Thay đổi địa chỉ mới','email-cancel')}</form>`:`<form id="securityEmailRequest">${secInput('Email mới','newEmail','email','required autocomplete="email"')}${password('Mật khẩu hiện tại')}${mfa?codeInput('totpCode'):''}<button class="btn">Gửi mã xác thực</button></form>`}</section>
 <section class="panel"><h3>Xác minh hai bước (Authenticator)</h3><p>Trạng thái: <b>${mfa?'Đã bật':'Chưa bật'}</b>. ${role!=='Customer'?'Nên bật cho tài khoản quản trị; một số thao tác nhạy cảm yêu cầu xác minh.':'Không bắt buộc đối với khách hàng.'}</p>
 ${pendingMfa?`<p>Trong ứng dụng Authenticator, tạo tài khoản dựa trên thời gian và nhập khóa sau. Không chia sẻ khóa.</p><p><code>${esc(pendingMfa.sharedSecret)}</code></p><form id="securityMfaConfirm">${codeInput()}<button class="btn">Xác nhận bật</button> ${button('Hủy','mfa-cancel')}</form>`:
 `<form id="securityMfaSetup">${password('Mật khẩu hiện tại')}${mfa?codeInput('currentTotpCode'):''}<button class="btn">${mfa?'Thiết lập lại Authenticator':'Bật xác minh hai bước'}</button></form>`}
 ${mfa&&!pendingMfa?`<details><summary>Tắt xác minh hai bước</summary><form id="securityMfaDisable">${password('Mật khẩu hiện tại','password')}${secInput('Mã Authenticator','code','text','inputmode="numeric" pattern="[0-9]{6}" maxlength="6"')}${secInput('Hoặc mã khôi phục','recoveryCode','text','autocomplete="off"')}<button class="btn secondary">Tắt xác minh hai bước</button></form></details>`:''}</section>
 ${role==='Customer'?`<section class="panel"><h3>Đóng tài khoản</h3><details><summary>Yêu cầu đóng tài khoản</summary><p>Không thể dùng tài khoản sau khi đóng; nếu còn nghĩa vụ hoặc đơn chưa xử lý, hệ thống sẽ từ chối. Hãy đọc chính sách bảo mật.</p><form id="securityClose">${password('Mật khẩu hiện tại')}${secInput('Lý do','reason','text','required maxlength="500"')}${mfa?codeInput('totpCode'):''}${secInput('Nhập ĐÓNG TÀI KHOẢN để xác nhận','confirmation','text','required autocomplete="off"')}<button class="btn secondary">Yêu cầu đóng tài khoản</button></form></details></section>`:''}
 `);
}
accountForm=function(type){return type==='security'?securityPanel():oldAccount(type)};
seller=function(){return path()==='/seller/security'?securityPanel():oldSeller()};
owner=function(){return path()==='/owner/security'?securityPanel():oldOwner()};
window.addEventListener('submit',e=>{
 const f=e.target;if(!f.id.startsWith('security')||!currentSecurityRoute())return;
 e.preventDefault();e.stopImmediatePropagation();if(!liveToken||liveBusy)return;
 const o=Object.fromEntries(new FormData(f));
 if(f.id==='securityPassword'){
  if(!noelCheckPasswords(o.newPassword,o.confirmPassword))return;
  if(o.currentPassword===o.newPassword)return lerror(Error('Mật khẩu mới phải khác mật khẩu hiện tại.'));
  liveMutate(()=>api('/auth/change-password','POST',{currentPassword:o.currentPassword,newPassword:o.newPassword}),()=>endSession('Mật khẩu đã đổi. Đăng nhập lại.'));
 }
 if(f.id==='securityEmailRequest')liveMutate(()=>api('/auth/change-email/request','POST',{currentPassword:o.currentPassword,newEmail:o.newEmail,totpCode:o.totpCode||null}),x=>{pendingEmail=x;liveDraw();toast('Yêu cầu đã được tiếp nhận. Kiểm tra email mới.')});
 if(f.id==='securityEmailConfirm'&&pendingEmail)liveMutate(()=>api('/auth/change-email/confirm','POST',{newEmail:pendingEmail.pendingNewEmail,code:o.code,issueCookie:noelCookieAuth}),async x=>{reset();noelApplySession(x.user);if(!noelCookieAuth)liveToken=x.accessToken;await liveRefresh(true);toast('Email đã được xác minh và cập nhật.')});
 if(f.id==='securityMfaSetup')liveMutate(()=>api('/auth/mfa/setup','POST',{currentPassword:o.currentPassword,currentTotpCode:o.currentTotpCode||null}),x=>{pendingMfa={sharedSecret:x.sharedSecret};liveDraw()});
 if(f.id==='securityMfaConfirm'&&pendingMfa)liveMutate(()=>api('/auth/mfa/confirm','POST',{code:o.code}),x=>{pendingMfa=null;recoveryCodes=x.recoveryCodes;liveDraw()});
 if(f.id==='securityMfaDisable'){if(!o.code&&!o.recoveryCode)return lerror(Error('Nhập mã Authenticator hoặc mã khôi phục.'));if(confirm('Tắt xác minh hai bước sẽ thu hồi mọi phiên. Tiếp tục?'))liveMutate(()=>api('/auth/mfa/disable','POST',{password:o.password,code:o.code||null,recoveryCode:o.recoveryCode||null}),()=>endSession('Đã tắt xác minh hai bước. Đăng nhập lại.'))}
 if(f.id==='securityClose'){if(o.confirmation!=='ĐÓNG TÀI KHOẢN')return lerror(Error('Nhập chính xác ĐÓNG TÀI KHOẢN.'));if(confirm('Bạn thực sự muốn đóng tài khoản?'))liveMutate(()=>api('/auth/close-account','POST',{currentPassword:o.currentPassword,reason:o.reason.trim(),totpCode:o.totpCode||null}),()=>endSession('Yêu cầu đóng tài khoản đã hoàn tất.'))}
},true);
window.addEventListener('click',e=>{
 const a=e.target.closest('[data-security]');if(!a||!currentSecurityRoute())return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
 const k=a.dataset.security;
 if(k==='email-cancel'){pendingEmail=null;liveDraw()}
 if(k==='mfa-cancel'){pendingMfa=null;liveDraw()}
 if(k==='recovery-done')endSession('Đăng nhập lại với Authenticator.');
 if(k==='revoke-all'&&confirm('Bạn sẽ bị đăng xuất khỏi tất cả thiết bị. Tiếp tục?'))liveMutate(()=>api('/auth/sessions/revoke-all','POST'),()=>endSession('Đã thu hồi mọi phiên đăng nhập.'));
 if(k==='revoke'){
  const s=liveRows(liveCache.security).find(x=>x.sessionId===a.dataset.id);
  if(s&&!s.isRevoked&&confirm('Thu hồi phiên đăng nhập này?'))liveMutate(()=>api('/auth/sessions/'+s.sessionId+'/revoke','POST'),()=>s.isCurrent?endSession('Đã thu hồi phiên hiện tại.'):liveRefresh(true));
 }
},true);
})();
