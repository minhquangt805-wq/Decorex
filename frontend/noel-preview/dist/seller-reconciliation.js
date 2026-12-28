/* Search by human-readable order number and require evidence before allocating an unmatched payment. */
(()=>{
 const priorRoute=routeData,priorReset=resetOperational,priorExchangeDetails=exchangeDetails;
 let orders=[],term='',transactionId=null,selected=null,searchResults=[],variantRows=[],exchangeId=null;
 const f=(label,n,t='text',v='',r=true,a='')=>wsField(label,n,t,v,r,a);
 const action=(text,k,id='')=>'<button type="button" class="btn small secondary" data-reconcile="'+esc(k)+'" data-id="'+esc(id)+'">'+esc(text)+'</button>';
 resetOperational=function(){orders=[];term='';transactionId=null;selected=null;searchResults=[];variantRows=[];exchangeId=null;return priorReset()};
 routeData=async function(r){await priorRoute(r);if(r==='/seller/payments'&&role==='Seller'&&!liveRows(opUnmatched).some(t=>t.id===transactionId)){transactionId=null;selected=null;orders=[];term=''};};
 opPaymentsView=function(){
  const t=liveRows(opUnmatched).find(x=>x.id===transactionId),pending=selected?.obligations?.filter(o=>!o.isEstimateOnly&&o.type!=='CodBalance'&&['Pending','PartiallyPaid'].includes(o.status))||[];
  return liveAccount('Đối soát thanh toán','<section class="panel"><h3>Giao dịch chưa khớp</h3><p>Chỉ phân bổ giao dịch đã nhận và được kiểm tra, không tạo khoản tiền hoặc chuyển tiền mới.</p>'+liveRows(opUnmatched).map(x=>'<article class="notification"><b>'+money(x.amountVnd)+' · '+esc(x.paymentReference||'Không có tham chiếu')+'</b><p>'+esc(x.providerName)+' · '+esc(x.providerTransactionId)+' · '+esc(new Date(x.receivedAtUtc).toLocaleString('vi-VN'))+'</p>'+(x.isSimulated?'<p>Mô phỏng, không phải tiền thật.</p>':'')+(x.isSimulated&&noelPublicProduction?'':action('Đối chiếu đơn hàng','choose-tx',x.id))+'</article>').join('')+(liveRows(opUnmatched).length?'':'<p>Không có giao dịch chưa khớp.</p>')+'</section>'+
  (t?'<section class="panel"><h3>Tìm đơn cần đối soát</h3><p>Giao dịch đã chọn: '+money(t.amountVnd)+' · '+esc(t.paymentReference||'')+'</p><form id="reconcileSearch">'+f('Mã đơn hàng','orderNumber','text',term,true,'maxlength="100"')+'<button class="btn">Tìm đơn</button></form>'+orders.map(o=>'<div class="notification"><b>'+esc(o.orderNumber)+'</b><p>Còn phải trả '+money(o.outstandingAmountVnd)+' · '+esc(o.status)+'</p>'+action('Xem đơn','choose-order',o.id)+'</div>').join('')+(term&&!orders.length?'<p>Không tìm thấy đơn.</p>':'')+
   (selected?'<article class="panel"><h3>'+esc(selected.orderNumber)+'</h3><p>Người nhận: '+esc(selected.recipientName||'')+' · '+esc(selected.status)+'</p>'+pending.map(o=>'<p>Tham chiếu '+esc(o.paymentReference)+' · Còn '+money(o.amountVnd-o.paidAmountVnd)+'</p>').join('')+(pending.length?'<form id="reconcileCommit">'+f('Bằng chứng đã kiểm tra người chuyển và tham chiếu','notes','text','',true,'maxlength="500"')+'<label class="radio-line"><input type="checkbox" name="verified" required>Đã đối chiếu đúng giao dịch và đơn hàng.</label><button class="btn">Phân bổ vào đơn</button></form>':'<p>Đơn chưa có nghĩa vụ online cần trả; không được phân bổ.</p>')+'</article>':'')+'</section>':''));
 };
 exchangeDetails=function(){
  let h=priorExchangeDetails();
  if(role!=='Seller'||!opExchange)return h;
  if(exchangeId!==opExchange.id){exchangeId=opExchange.id;searchResults=[];variantRows=[]}
  if(opExchange.customerAcceptedExchangeQuote!=null||!['Open','UnderReview'].includes(opExchange.status))h=h.replace(/<form id="opExchangePropose"[\s\S]*?<\/form>/,'');
  else if(h.includes('opExchangePropose')){
   const chooser='<form id="exchangeSearch">'+f('Tìm sản phẩm thay thế','query','text','',true,'maxlength="100"')+'<button class="btn small">Tìm</button></form>'+searchResults.map(p=>'<div class="notification">'+esc(p.nameVi)+' '+action('Xem biến thể','replacement',p.slug)+'</div>').join('');
   h=h.replace(/<form id="opExchangePropose"/,chooser+'<form id="opExchangePropose"');
   h=h.replace(/<div class="field"><label>UUID biến thể thay thế<\/label><input[^>]*><\/div>/,opSelect('Mẫu thay thế','replacementVariantId',[['','Chọn mẫu'],...variantRows.filter(v=>v.availableStock>=opExchange.affectedQty).map(v=>[v.id,v.sku+' · '+v.nameVi+' · '+money(v.priceVnd)+' · Còn '+v.availableStock])]));
   if(!variantRows.length)h=h.replace(/(<form id="opExchangePropose"[\s\S]*?<button class="btn")/,'$1 disabled');
  }
  if(!noelCheckoutShippingReady)h=h.replace(/<button[^>]*data-op="exchange-dispatch"[^>]*>[\s\S]*?<\/button>/,'<p class="notice">Gửi hàng thay thế chờ cấu hình đơn vị vận chuyển.</p>');
  return h;
 };
 window.addEventListener('click',e=>{
  const a=e.target.closest('[data-reconcile]');if(!a||role!=='Seller')return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
  const k=a.dataset.reconcile,id=a.dataset.id;
  if(k==='choose-tx'){transactionId=id;selected=null;orders=[];term='';liveDraw();return}
  if(k==='choose-order'&&orders.some(x=>x.id===id)){liveMutate(()=>api('/orders/'+id),x=>{selected=x;liveDraw()});return}
  if(k==='replacement'&&searchResults.some(x=>x.slug===id))liveMutate(()=>api('/catalog/products/'+encodeURIComponent(id),'GET',null,false),x=>{variantRows=x.variants||[];liveDraw()});
 },true);
 window.addEventListener('submit',e=>{
  const form=e.target;if(!['reconcileSearch','reconcileCommit','exchangeSearch'].includes(form.id))return;e.preventDefault();e.stopImmediatePropagation();if(role!=='Seller'||liveBusy)return;const d=new FormData(form),o=Object.fromEntries(d);
  if(form.id==='reconcileSearch'){term=o.orderNumber.trim();selected=null;liveMutate(()=>api('/orders?pageSize=20&orderNumber='+encodeURIComponent(term)),r=>{orders=liveRows(r);liveDraw()});}
  if(form.id==='reconcileCommit'&&selected&&transactionId&&d.has('verified')){const t=liveRows(opUnmatched).find(x=>x.id===transactionId);if(!t||!o.notes.trim()||(noelPublicProduction&&t.isSimulated))return;if(confirm('Phân bổ giao dịch '+money(t.amountVnd)+' vào '+selected.orderNumber+'? Chỉ thực hiện khi đã kiểm tra chứng từ.'))liveMutate(()=>api('/payments/transactions/'+t.id+'/reconcile','POST',{orderId:selected.id,notes:o.notes.trim()}),async()=>{transactionId=null;selected=null;orders=[];await liveRefresh(true);toast('Đã cập nhật đối soát.')});}
  if(form.id==='exchangeSearch'&&opExchange){variantRows=[];liveMutate(()=>api('/catalog/products?pageSize=15&search='+encodeURIComponent(o.query.trim()),'GET',null,false),r=>{searchResults=liveRows(r).filter(p=>p.kind!=='CustomTemplate');liveDraw()});}
 },true);
})();
