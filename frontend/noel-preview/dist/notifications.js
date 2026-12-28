
/* Actual notification inbox and wallet; no simulated badge or navigation. */
(() => {
const prevRoute=routeData,prevAccount=accountForm,prevSeller=seller,prevOwner=owner,prevHeader=header;
const prevSellerNav=sellerNav,prevOwnerNav=ownerNav,prevMembership=membership;
sellerNav=()=>[...prevSellerNav(),['/seller/notifications','Thông báo']];
ownerNav=()=>[...prevOwnerNav(),['/owner/notifications','Thông báo']];
const noticePath=()=>role==='Customer'?'/account/notifications':role==='Seller'?'/seller/notifications':'/owner/notifications';
const guid=id=>/^[0-9a-f-]{36}$/i.test(id);
const date=x=>new Date(x).toLocaleString('vi-VN');
async function refreshNotices(){liveCache.notifications=await api('/notifications');notificationsUnread=liveRows(liveCache.notifications).filter(x=>!x.isRead).length;}
routeData=async function(r){
 await prevRoute(r);
 if(liveToken&&role!=='Guest'&&(!liveRequire(r)||liveRequire(r)===role)){
  if(r.endsWith('/notifications')&&r===noticePath())await refreshNotices();
  else {try{await refreshNotices()}catch{notificationsUnread=0}}
  if(role==='Customer'&&['/account/membership','/account/vouchers'].includes(r))liveCache.wallet=await api('/vouchers/my-wallet');
 }else notificationsUnread=0;
};
header=function(){
 let html=prevHeader();
 if(role!=='Guest'&&notificationsUnread>0)html=html.replace(/(aria-label="Thông báo">[\s\S]*?<span class="count">)1(<\/span>)/,(m,a,b)=>a+(notificationsUnread>=50?'50+':notificationsUnread)+b);
 return html;
};
function resolveTarget(raw){
 if(typeof raw!=='string'||!raw.startsWith('/')||raw.startsWith('//')||raw.includes('\\'))return null;
 let parsed;try{parsed=new URL(raw,location.origin)}catch{return null}
 if(parsed.origin!==location.origin)return null;
 const path=parsed.pathname,parts=path.split('/'),id=parts[3],first=parts[1],second=parts[2];
 if(role==='Customer'&&first==='account'){
  if(second==='custom-requests'&&guid(id))return {route:'/account/custom',custom:id};
  if(second==='orders'&&guid(id))return {route:'/account/orders',order:id};
  if(second==='support')return {route:'/account/support'};
  if(second==='after-sales')return {route:'/account/orders',caseId:guid(id)?id:null};
  if(['membership','vouchers','profile','addresses','security','notifications','large-quantity','reviews'].includes(second))return {route:'/account/'+second};
 }
 if(role==='Seller'&&first==='seller'){
  if(second==='custom-requests'&&guid(id))return {route:'/seller/custom',custom:id};
  if(second==='orders'&&guid(id))return {route:'/seller/orders',order:id};
  if(second==='catalog')return {route:'/seller/products'};
  if(second==='after-sales')return {route:'/seller/after-sales'};
  if(second==='large-quantity')return {route:'/seller/large-quantity'};
  if(second==='reviews')return {route:'/seller/reviews'};
  if(second==='payments')return {route:'/seller/payments'};
  if(second==='settings')return {route:'/seller/settings'};
  if(second==='support'&&guid(id))return {route:'/seller/inbox',thread:id};
  if(second==='action-center')return {route:'/seller'};
 }
 if(role==='Owner'&&first==='owner'&&['dashboard','sellers','security','policies','audit'].includes(second))return {route:second==='dashboard'?'/owner':'/owner/'+second};
 if(['product','products'].includes(first)&&/^[a-z0-9-]{1,180}$/.test(second||'')){const v=parsed.searchParams.get('variant');return {route:'/product/'+second,watch:guid(v||'')?v:null}};
 return null;
}
function noticeView(){
 const rows=liveRows(liveCache.notifications);
 return liveAccount('Thông báo',`<section class="panel"><div class="panel-head"><h3>50 thông báo gần nhất</h3>${notificationsUnread?'<button class="btn small secondary" data-notice="read-all">Đánh dấu tất cả đã đọc</button>':''}</div>${rows.map(n=>'<article class="notification"><b>'+esc(n.titleVi||n.titleEn)+'</b> '+(!n.isRead?'<span class="badge">Mới</span>':'')+'<p>'+esc(n.bodyVi||n.bodyEn)+'</p><small>'+esc(date(n.createdAtUtc))+'</small> '+(!n.isRead?'<button class="textlink" data-notice="read" data-id="'+esc(n.id)+'">Đánh dấu đã đọc</button>':'')+' '+(resolveTarget(n.actionUrl)?'<button class="textlink" data-notice="open" data-id="'+esc(n.id)+'">Mở nội dung →</button>':'')+'</article>').join('')||'<p>Chưa có thông báo.</p>'}</section>`);
}
function walletCards(){const rows=liveRows(liveCache.wallet);return '<section class="panel"><h3>Ví ưu đãi</h3><p>Mã còn hiệu lực có thể có thêm điều kiện; giá và điều kiện cuối cùng được kiểm tra khi đặt hàng.</p>'+rows.map(v=>'<article class="notification"><b>'+esc(v.titleVi||v.code)+' · '+(v.discountType==='Percentage'?esc(String(v.discountValue))+'%':money(v.discountValue))+'</b><p>Mã <strong>'+esc(v.code)+'</strong> · Tối thiểu '+money(v.minOrderSubtotalVnd)+'</p><small>Đến '+esc(date(v.expiresAtUtc))+(v.requiredTierCode?' · Hạng '+esc(v.requiredTierCode):'')+(v.isPrivate?' · Riêng bạn':'')+'</small> <button class="textlink" data-notice="copy-voucher" data-id="'+esc(v.id)+'">Sao chép mã</button></article>').join('')+(rows.length?'':'<p>Chưa có ưu đãi.</p>')+'</section>'}
accountForm=function(type){if(type==='notifications')return noticeView();if(type==='vouchers')return liveAccount('Ví ưu đãi',walletCards());return prevAccount(type)};
seller=function(){return path()==='/seller/notifications'?noticeView():prevSeller()};
owner=function(){return path()==='/owner/notifications'?noticeView():prevOwner()};
membership=function(){return prevMembership().replace('</div></main>',walletCards()+'</div></main>')};
window.addEventListener('click',e=>{
 const bell=e.target.closest('[data-action=notifications]');if(bell&&liveToken&&role!=='Guest'){e.preventDefault();e.stopImmediatePropagation();nav(noticePath());return}
 const a=e.target.closest('[data-notice]');if(!a||!liveToken)return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
 const k=a.dataset.notice;
 if(k==='copy-voucher'){const v=liveRows(liveCache.wallet).find(x=>x.id===a.dataset.id);if(v)navigator.clipboard.writeText(v.code).then(()=>toast('Đã sao chép mã ưu đãi.')).catch(()=>toast('Hãy chọn và sao chép mã đang hiển thị.'));return}
 if(path()!==noticePath())return;
 if(k==='read-all'){liveMutate(()=>api('/notifications/read-all','POST'),async()=>{await refreshNotices();liveDraw()});return}
 const n=liveRows(liveCache.notifications).find(x=>x.id===a.dataset.id);if(!n)return;
 if(k==='read')liveMutate(()=>api('/notifications/'+n.id+'/read','POST'),async()=>{await refreshNotices();liveDraw()});
 if(k==='open'){
  const target=resolveTarget(n.actionUrl);if(!target)return;
  liveMutate(async()=>{if(!n.isRead)await api('/notifications/'+n.id+'/read','POST');if(target.caseId){const cases=await api('/after-sales/cases');target.order=liveRows(cases).find(c=>c.id===target.caseId)?.orderId||null}},()=>{
    if(target.custom){liveCustomId=target.custom;opCustom=null}
    if(target.order){opOrderId=target.order;opOrder=null}
    if(target.thread){opThread={type:'Support',id:target.thread};opThreadMessages=[]}
    if(target.watch)liveDetailResume={productSlug:target.route.split('/')[2],variantId:target.watch,quantity:1};
    nav(target.route);
  });
 }
},true);
})();
