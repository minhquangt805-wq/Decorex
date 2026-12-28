/* Negotiated large quantities: exact server proposal version, independent checkout. */
let liveAcceptedBulk=null;
function noelBulkReceipt(){
 const x=liveAcceptedBulk;if(!x)return '';
 return '<div class="item-row core-cart-row"><div class="item-copy"><strong>'+esc(x.variantSku)+'</strong><small>Báo giá số lượng lớn · v'+x.proposalVersion+' · SL '+x.requestedQty+'</small><span class="noel-line-price">'+money(x.requestedQty*x.proposedUnitPriceVnd)+'</span><p>Cọc đã thỏa thuận: '+money(x.proposedDepositVnd)+'</p></div><button type="button" class="textlink" data-bulk="remove">Bỏ chọn</button></div>';
}
(()=>{
const priorRoute=routeData,priorDetail=detail,priorAccount=accountForm,priorSeller=seller,priorCustomerNav=customerNav,priorSellerNav=sellerNav,priorReset=resetOperational;
let rows=[],selectedId=null,proposals=[],draft=null;
const button=(title,action,id='')=>'<button type="button" class="btn small secondary" data-bulk="'+esc(action)+'" data-id="'+esc(id)+'">'+esc(title)+'</button>';
const field=(label,n,max)=>'<div class="field"><label>'+esc(label)+'</label><textarea name="'+esc(n)+'" maxlength="'+max+'" required></textarea></div>';
const form=(id,title,content)=>'<form class="core-work-form" id="'+id+'">'+content+'<button class="btn">'+esc(title)+'</button></form>';
const status={Pending:'Chờ tiệm xem xét',Proposed:'Có báo giá mới',Accepted:'Đã chấp nhận',Rejected:'Đã từ chối',Cancelled:'Đã hủy',Superseded:'Đã thay thế'};
const text=s=>status[s]||s;
customerNav=()=>[...priorCustomerNav(),['/account/large-quantity','Đặt số lượng lớn']];
sellerNav=()=>[...priorSellerNav(),['/seller/large-quantity','Yêu cầu số lượng lớn']];
resetOperational=function(){rows=[];selectedId=null;proposals=[];draft=null;liveAcceptedBulk=null;return priorReset()};
async function load(){rows=liveRows(await api('/catalog/large-quantity-requests'));if(selectedId&&rows.some(x=>x.id===selectedId))proposals=liveRows(await api('/catalog/large-quantity-requests/'+selectedId+'/proposals'));else {selectedId=null;proposals=[]}}
routeData=async function(r){
 await priorRoute(r);
 if((r==='/account/large-quantity'&&role==='Customer')||(r==='/seller/large-quantity'&&role==='Seller'))await load();
 if(r==='/checkout'&&liveAcceptedBulk&&role==='Customer'){
  await load();const current=rows.find(x=>x.id===liveAcceptedBulk.id);
  if(!current||current.status!=='Accepted'||current.convertedOrderId||current.proposalVersion!==liveAcceptedBulk.proposalVersion){liveAcceptedBulk=null;liveError='Báo giá số lượng lớn không còn khả dụng.'}else liveAcceptedBulk=current;
 }
};
detail=function(slug){const html=priorDetail(slug),p=liveDetails[slug];if(!p||p.kind==='CustomTemplate'||!p.isPublished||!p.variants?.length)return html;return html.replace('</main>','<section class="wrap section"><div class="panel"><h3>Quà cho nhóm hoặc sự kiện</h3><p>Đặt số lượng lớn? Gửi yêu cầu để tiệm xác nhận giá, số lượng, tiến độ và cọc trước khi mua.</p>'+button('Yêu cầu báo giá số lượng lớn','start')+'</div></section></main>')};
function workspace(){
 const own=role==='Customer',x=rows.find(r=>r.id===selectedId);
 return liveAccount(own?'Đặt số lượng lớn':'Yêu cầu số lượng lớn',
 (own?(draft?form('bulkCreate','Gửi yêu cầu','<h3>'+esc(draft.name)+'</h3><p>Mẫu '+esc(draft.sku)+'</p>'+wsField('Số lượng','qty','number',draft.qty||1,true,'min="1" max="10000"')+wsField('Ngày mong muốn','desired','date','',false)+field('Yêu cầu và ghi chú','notes',1000)):'<p>Chọn một mẫu trong '+link('/products','bộ sưu tập','textlink')+' để yêu cầu báo giá.</p>'):'')+
 '<section class="panel"><h3>Hồ sơ yêu cầu</h3>'+rows.map(r=>'<article class="notification"><b>'+esc(r.variantSku)+' × '+r.requestedQty+'</b><p>'+esc(text(r.status))+'</p>'+button('Chi tiết','open',r.id)+'</article>').join('')+(rows.length?'':'<p>Chưa có yêu cầu.</p>')+'</section>'+
 (x?'<section class="panel"><h3>'+esc(x.variantSku)+' · '+x.requestedQty+' món</h3><p>'+esc(x.customerNotes)+'</p><p>Ngày mong muốn: '+esc(x.desiredDate||'Chưa xác định')+'</p><h3>Lịch sử báo giá</h3>'+proposals.map(p=>'<article class="notification"><b>v'+p.version+' · '+esc(text(p.status))+'</b><p>'+money(p.unitPriceVnd)+' / món · Tổng '+money(p.unitPriceVnd*p.quantity)+' · Cọc '+money(p.depositVnd)+' · '+p.leadTimeDays+' ngày</p><p>'+esc(p.notes||'')+'</p></article>').join('')+
 (!own&&!['Accepted','Cancelled'].includes(x.status)?form('bulkPropose','Gửi bản báo giá mới',wsField('Giá mỗi món','price','number','',true,'min="1000" max="100000000"')+wsField('Tổng cọc','deposit','number','',true,'min="0" max="100000000"')+wsField('Thời gian thực hiện (ngày)','days','number','',true,'min="1" max="180"')+wsField('Ghi chú','notes','text','',false,'maxlength="1000"')):'')+
 (own&&x.status==='Proposed'?button('Chấp nhận báo giá v'+x.proposalVersion,'accept',x.id)+button('Từ chối báo giá','reject',x.id):'')+
 (own&&x.status==='Accepted'&&!x.convertedOrderId?button('Xem đơn hàng theo báo giá','checkout',x.id):'')+'</section>':''));
}
accountForm=function(t){return t==='large-quantity'?workspace():priorAccount(t)};
seller=function(){return path()==='/seller/large-quantity'?workspace():priorSeller()};
window.addEventListener('click',e=>{
 const a=e.target.closest('[data-bulk]');if(!a)return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
 const k=a.dataset.bulk,id=a.dataset.id,x=rows.find(r=>r.id===id);
 if(k==='start'){
  const p=liveDetails[path().split('/')[2]],v=p?.variants?.[variantIndex];if(!v)return;
  if(role==='Guest'){loginTarget=path();nav('/login');return}
  if(role!=='Customer')return lerror(Error('Đăng nhập tài khoản khách hàng để yêu cầu số lượng lớn.'));
  draft={id:v.id,sku:v.sku,name:p.nameVi,qty:quantity};nav('/account/large-quantity');return;
 }
 if(k==='remove'){liveAcceptedBulk=null;livePreview=null;liveDraw();return}
 if(k==='open'&&x){selectedId=x.id;liveMutate(()=>api('/catalog/large-quantity-requests/'+x.id+'/proposals'),r=>{proposals=liveRows(r);liveDraw()});return}
 if(['accept','reject'].includes(k)&&role==='Customer'&&x&&x.status==='Proposed'){
  if(k==='accept'&&!confirm('Chấp nhận đúng báo giá phiên bản '+x.proposalVersion+'? Chưa tạo đơn hoặc thanh toán.'))return;
  liveMutate(()=>api('/catalog/large-quantity-requests/'+x.id+'/respond','POST',{accept:k==='accept',expectedProposalVersion:x.proposalVersion}),async()=>{await load();liveDraw()});return;
 }
 if(k==='checkout'&&role==='Customer'&&x&&x.status==='Accepted'&&!x.convertedOrderId){
  liveBuy=null;liveAcceptedCustom=null;liveSelect.clear();liveAcceptedBulk=x;livePreview=livePreviewPayload=liveOrderKey=null;nav('/checkout');
 }
},true);
window.addEventListener('submit',e=>{
 const f=e.target;if(!['bulkCreate','bulkPropose'].includes(f.id))return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;const o=Object.fromEntries(new FormData(f));
 if(f.id==='bulkCreate'&&draft&&role==='Customer')liveMutate(()=>api('/catalog/large-quantity-requests','POST',{variantId:draft.id,requestedQty:Number(o.qty),desiredDate:o.desired||null,customerNotes:o.notes.trim()}),async r=>{draft=null;selectedId=r.id;await load();liveDraw()});
 if(f.id==='bulkPropose'&&selectedId&&role==='Seller')liveMutate(()=>api('/catalog/large-quantity-requests/'+selectedId+'/propose','POST',{proposedUnitPriceVnd:Number(o.price),proposedDepositVnd:Number(o.deposit),proposedLeadTimeDays:Number(o.days),sellerNotes:o.notes.trim()}),async()=>{await load();liveDraw()});
},true);
})();
