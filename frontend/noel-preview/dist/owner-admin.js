
/* Owner account administration and seller's email-token invitation acceptance. */
(() => {
 const oldOwner=owner,oldAuth=auth;
 let invitationMode=false,devInvitation=null;
 const labEmail=email=>/@(?:decorex\.local|example\.invalid)$/i.test(email);
 const ownerAction=(name,k,id)=>'<button type="button" class="textlink" data-owner-admin="'+esc(k)+'" data-id="'+esc(id)+'">'+esc(name)+'</button>';
 owner=function(){
  if(path()!=='/owner/sellers')return oldOwner();
  let sellers=liveRows(liveCache.workspace),invites=liveRows(opInvites);
  return liveAccount('Quản lý tài khoản người bán',`<section class="panel"><h3>Người bán của cửa hàng</h3>${sellers.map(s=>'<div class="notification"><b>'+esc(s.fullName)+'</b><p>'+esc(s.email)+'</p><p>'+(s.isActive?'Đang hoạt động':'Đã khóa')+' · '+(s.onboardingCompleted?'Đã thiết lập':'Cần hoàn tất thiết lập')+'</p>'+ownerAction(s.isActive?'Khóa tài khoản':'Mở khóa',s.isActive?'lock':'unlock',s.id)+' '+(s.canManageProviderIntegrations===true?ownerAction('Thu hồi quyền tích hợp','revoke-cap',s.id):ownerAction('Cấp quyền quản lý tích hợp','grant-cap',s.id))+'</div>').join('')||'<p>Chưa có tài khoản người bán.</p>'}</section>
  <section class="panel"><h3>Mời người bán bằng email</h3><p>Người bán nhận lời mời một lần, có hạn 24 giờ, rồi tự đặt mật khẩu. Không gửi mật khẩu qua email.</p><form id="ownerInviteForm">${noelAuthInput('Họ tên','fullName','text','required minlength="2" maxlength="120" autocomplete="name"')}${noelAuthInput('Email','email','email','required autocomplete="email"')}<button class="btn">Gửi lời mời</button></form>
  ${noelLocalLab&&devInvitation?'<p class="notice">Mã lời mời synthetic, chỉ hiện trong local: <code>'+esc(devInvitation.invitationToken)+'</code></p>':''}
  <h3>Lời mời đã tạo</h3>${wsTable(['Email','Trạng thái','Hết hạn','Thao tác'],invites.map(x=>[esc(x.email),esc(({Pending:'Đang chờ',Accepted:'Đã nhận',Revoked:'Đã thu hồi',Expired:'Hết hạn'})[x.status]||x.status),esc(new Date(x.expiresAtUtc).toLocaleString('vi-VN')),x.status==='Accepted'?'—':(x.status==='Pending'?ownerAction('Thu hồi','revoke-invite',x.invitationId)+' ':'')+ownerAction('Gửi lại','resend',x.invitationId)]))}</section>`);
 };
 auth=function(){
  if(invitationMode&&role==='Guest')return `<main id="main" class="auth-shell page noel-auth-shell">${authArt()}<div class="auth-panel"><div class="auth-card"><button type="button" class="textlink" data-owner-admin="back-login">← Quay lại đăng nhập</button><h1>Nhận lời mời người bán.</h1><p>Nhập email và mã mời từ thư Decorex. Sau đó đặt mật khẩu riêng.</p>${liveStatus()}<form id="sellerAcceptForm">${noelAuthInput('Email','email','email','required autocomplete="email"')}${noelAuthInput('Mã lời mời','token','text','required maxlength="96" autocomplete="off"')}${noelAuthInput('Mật khẩu','password','password','required minlength="8" autocomplete="new-password"')}${noelAuthInput('Nhập lại mật khẩu','confirmPassword','password','required minlength="8" autocomplete="new-password"')}<button class="btn full">Nhận lời mời →</button></form></div></div></main>`;
  const html=oldAuth();if(role==='Guest'&&!authRegister&&!noelRecovery.step&&!liveRegisterEmail)return html.replace('</form>','</form><button type="button" class="textlink" data-owner-admin="accept-mode">Đã được mời làm người bán?</button>');return html;
 };
 const oldRoute=routeData;routeData=async function(r){if(r!=='/login')invitationMode=false;if(r!=='/owner/sellers')devInvitation=null;return oldRoute(r)};
 window.addEventListener('submit',e=>{
  const f=e.target;if(!['ownerInviteForm','sellerAcceptForm'].includes(f.id))return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
  const o=Object.fromEntries(new FormData(f));
  if(f.id==='ownerInviteForm'&&role==='Owner'){
   if(!noelPublicProduction&&!labEmail(o.email))return lerror(Error('Bản thử chỉ nhận email synthetic. Lời mời thật sử dụng bản production đã cấu hình SMTP.'));
   liveMutate(()=>api('/owner/sellers/invite','POST',{email:o.email.trim(),fullName:o.fullName.trim()}),async x=>{devInvitation=noelLocalLab&&x.invitationToken?x:null;await liveRefresh(true);toast('Đã tạo lời mời. Hệ thống sẽ xử lý email.')});
  }
  if(f.id==='sellerAcceptForm'&&role==='Guest'){
   if(!noelCheckPasswords(o.password,o.confirmPassword))return;
   if(!noelPublicProduction&&!labEmail(o.email))return lerror(Error('Bản thử chỉ nhận lời mời synthetic.'));
   liveMutate(()=>api('/auth/accept-seller-invitation','POST',{email:o.email.trim(),token:o.token.trim(),password:o.password,issueCookie:noelCookieAuth}),async x=>{invitationMode=false;await authenticated(x)});
  }
 },true);
 window.addEventListener('click',e=>{
  const a=e.target.closest('[data-owner-admin]');if(!a)return;e.preventDefault();e.stopImmediatePropagation();
  const k=a.dataset.ownerAdmin,id=a.dataset.id;if(k==='accept-mode'&&role==='Guest'){invitationMode=true;liveError='';liveDraw();return}
  if(k==='back-login'){invitationMode=false;liveError='';liveDraw();return}
  if(role!=='Owner'||path()!=='/owner/sellers'||liveBusy)return;
  const account=liveRows(liveCache.workspace).find(s=>s.id===id),invite=liveRows(opInvites).find(s=>s.invitationId===id);
  if(account&&['lock','unlock'].includes(k)&&confirm(k==='lock'?'Khóa tài khoản và thu hồi phiên?':'Mở khóa tài khoản người bán?'))liveMutate(()=>api('/owner/sellers/'+encodeURIComponent(id)+'/'+k,'POST'));
  if(account&&['grant-cap','revoke-cap'].includes(k)&&confirm(k==='grant-cap'?'Cấp quyền quản lý cấu hình tích hợp cho tài khoản này? Họ vẫn phải xác minh MFA để chỉnh cấu hình.':'Thu hồi quyền quản lý tích hợp?'))liveMutate(()=>api('/owner/sellers/'+encodeURIComponent(id)+'/capabilities','PUT',{canManageProviderIntegrations:k==='grant-cap',reason:'Owner account administration'}));
  if(invite&&k==='revoke-invite'&&confirm('Thu hồi lời mời này?'))liveMutate(()=>api('/owner/sellers/invitations/'+id+'/revoke','POST'));
  if(invite&&k==='resend'&&confirm('Gửi mã mời mới và làm hết hiệu lực mã cũ?'))liveMutate(()=>api('/owner/sellers/invitations/'+id+'/resend','POST'),async x=>{devInvitation=noelLocalLab&&x.invitationToken?x:null;await liveRefresh(true);toast('Đã tạo lời mời mới.')});
 },true);
})();
