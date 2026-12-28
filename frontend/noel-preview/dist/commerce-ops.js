
/* Order history, payable balances, after-sales and evidence-backed manual refunds. */
(() => {
 const previousRoute=routeData,previousOrderPanel=opOrderPanel,previousLoadOrder=opLoadOrder,previousSeller=seller,previousAccount=accountForm;
 let orderPage=1,orderFilter='',paymentInfo=null,caseSelected=null,caseOrder=null,orderPageData=null;
 const labels={PendingPayment:'Chờ thanh toán',Confirmed:'Đã xác nhận',InProgress:'Đang chuẩn bị',PartiallyShipped:'Giao một phần',Shipped:'Đang giao',Delivered:'Đã giao',Completed:'Hoàn tất',Cancelled:'Đã hủy',Pending:'Chờ thanh toán',PartiallyPaid:'Đã trả một phần',Paid:'Đã thanh toán',Expired:'Hết hạn',AwaitingCustomerApproval:'Chờ khách duyệt',FixedDeposit:'Tiền cọc',MadeToOrderDeposit:'Cọc đặt làm',FixedBalance:'Thanh toán còn lại',PendingEstimateShipping:'Ước tính phí giao',ShippingAdjustment:'Điều chỉnh phí giao',CodBalance:'Thu hộ COD',Open:'Mới gửi',UnderReview:'Đang xem xét',InspectionPending:'Chờ kiểm tra hàng',Approved:'Đã phê duyệt',Rejected:'Đã từ chối',Resolved:'Đã giải quyết',PendingApproval:'Chờ duyệt hoàn tiền',Executed:'Đã hoàn tiền',Reconciled:'Đã đối soát',Failed:'Lỗi',Unknown:'Chưa rõ kết quả',Cancellation:'Hủy đơn',Return:'Trả hàng',Exchange:'Đổi hàng',Complaint:'Khiếu nại',DeliveryDispute:'Khiếu nại giao hàng',DeadlineDelay:'Đề xuất gia hạn'};
 const name=x=>labels[x]||x;
 const date=x=>x?new Date(x).toLocaleString('vi-VN'):'—';
 const form=(id,label,body)=>'<form id="'+id+'" class="core-work-form">'+body+'<button class="btn">'+esc(label)+'</button></form>';
 const field=(label,n,max=500)=>'<div class="field"><label>'+esc(label)+'</label><textarea name="'+n+'" required maxlength="'+max+'"></textarea></div>';
 const btn=(label,k,id='')=>'<button type="button" class="btn small secondary" data-commerce="'+esc(k)+'" data-id="'+esc(id)+'">'+esc(label)+'</button>';
 function orderPath(){return role==='Customer'?'/account/orders':'/seller/orders'}
 function afterPath(){return role==='Customer'?'/account/after-sales':'/seller/after-sales'}
 function currentOrder(){return role==='Customer'||role==='Seller'}
 function pathForList(){const q=new URLSearchParams({page:String(orderPage),pageSize:'20'});if(orderFilter)q.set('status',orderFilter);return '/orders?'+q}
 routeData=async function(r){
  await previousRoute(r);
  if(currentOrder()&&liveToken&&r===orderPath()){
   orderPageData=(orderPage!==1||orderFilter)?await api(pathForList()):(role==='Customer'?liveCache.orders:liveCache.workspace);
   if(role==='Customer'){[opCases,opRefunds]=await Promise.all([api('/after-sales/cases'),api('/refunds')]);if(opOrderId)liveAddresses=await api('/addresses');}
  }
  if(currentOrder()&&liveToken&&r===afterPath()){
   if(role==='Customer')opRefunds=await api('/refunds');
   if(role==='Seller'&&caseSelected){const c=liveRows(opCases).find(x=>x.id===caseSelected);caseOrder=c?await api('/orders/'+c.orderId):null}
  }
  if(r!==orderPath()){orderPage=1;orderFilter='';orderPageData=null;paymentInfo=null;}
  if(r!==afterPath()){caseSelected=null;caseOrder=null;}
 };
 opLoadOrder=async function(id){paymentInfo=null;opExchange=null;await previousLoadOrder(id);if(role==='Customer')[liveAddresses,opCases,opRefunds]=await Promise.all([api('/addresses'),api('/after-sales/cases'),api('/refunds')])};
 function orderTable(){
  const p=orderPageData||{},rows=liveRows(p),statuses=['PendingPayment','Confirmed','InProgress','PartiallyShipped','Shipped','Delivered','Completed','Cancelled'];
  return liveAccount(role==='Customer'?'Đơn hàng của bạn':'Đơn hàng & vận hành',`<section class="panel"><form id="commerceOrderFilter" class="core-work-form"><label for="commerceStatus">Trạng thái</label><select id="commerceStatus" name="status"><option value="">Tất cả</option>${statuses.map(s=>'<option value="'+s+'" '+(orderFilter===s?'selected':'')+'>'+esc(name(s))+'</option>').join('')}</select><button class="btn small">Lọc đơn</button></form>
  ${rows.length?wsTable(['Mã đơn','Thời gian','Trạng thái','Tổng tiền',''],rows.map(o=>[esc(o.orderNumber),esc(date(o.createdAtUtc)),esc(name(o.status)),money(o.totalAmountVnd),btn('Chi tiết','order-open',o.id)])):'<p>Không có đơn hàng phù hợp.</p>'}
  <div class="summary-row"><span>Trang ${p.page||orderPage} / ${Math.max(1,p.totalPages||1)} · ${p.totalCount||0} đơn</span><span>${orderPage>1?btn('Trang trước','order-page',String(orderPage-1)):''}${orderPage<(p.totalPages||1)?btn('Trang sau','order-page',String(orderPage+1)):''}</span></div></section>${opOrderPanel()}`);
 }
 opOrdersView=orderTable;orderList=orderTable;
 function safeQr(x){
  if(!x||x.isSimulated||!noelPublicProduction||x.amountDueVnd<=0||x.expiresAtUtc&&new Date(x.expiresAtUtc)<=new Date())return null;
  try{const u=new URL(x.qrCodePayload);if(u.protocol==='https:'&&['qr.sepay.vn','vietqr.app'].includes(u.hostname)&&u.pathname==='/img'&&!u.username&&!u.password&&!u.port&&u.searchParams.get('des')===x.paymentReference&&Number(u.searchParams.get('amount'))===x.amountDueVnd)return u.href;}catch{}
  return null;
 }
 function payable(o){return !o.isEstimateOnly&&!['CodBalance','PendingEstimateShipping'].includes(o.type)&&['Pending','PartiallyPaid'].includes(o.status)&&o.amountVnd>o.paidAmountVnd&&(!o.expiresAtUtc||new Date(o.expiresAtUtc)>new Date())}
 function paymentPanel(order){
  const eligible=role==='Customer'&&!['Cancelled','Completed'].includes(order.status);
  return '<section class="panel"><h3>Thanh toán & đối soát</h3><p>Chỉ các khoản do hệ thống xác nhận mới được ghi nhận đã thanh toán.</p>'+btn('Cập nhật trạng thái','refresh-order',order.id)+
  order.obligations.map(o=>'<article class="notification"><b>'+esc(name(o.type))+' · '+esc(name(o.status))+'</b><p>Tổng '+money(o.amountVnd)+' · Đã nhận '+money(o.paidAmountVnd)+' · Còn '+money(Math.max(0,o.amountVnd-o.paidAmountVnd))+'</p>'+(o.expiresAtUtc?'<small>Hạn: '+esc(date(o.expiresAtUtc))+'</small>':'')+(eligible&&payable(o)?btn('Xem hướng dẫn thanh toán','instructions',o.id):'')+'</article>').join('')+
  (paymentInfo?'<article class="notification"><h3>Thông tin khoản còn phải trả</h3><p>Số tiền '+money(paymentInfo.amountDueVnd)+'</p>'+(safeQr(paymentInfo)?'<img width="220" height="220" referrerpolicy="no-referrer" alt="VietQR đúng số tiền hiện còn phải trả" src="'+esc(safeQr(paymentInfo))+'"><p>Nội dung chuyển khoản: <strong>'+esc(paymentInfo.paymentReference)+'</strong></p>'+btn('Sao chép nội dung','copy-reference')+'<p>Kiểm tra ngân hàng và người nhận trong ứng dụng ngân hàng trước khi chuyển. Nếu trạng thái chưa cập nhật, bấm cập nhật, không chuyển lại mù quáng.</p>':'<p>Hiện không có mã chuyển khoản thật được xác minh để hiển thị. Không thực hiện chuyển tiền.</p>')+'</article>':'')+'</section>'
 }
 opOrderPanel=function(){
  if(!opOrder)return '';
  let h=previousOrderPanel();
  h=h.replaceAll('<p class="notice">Thanh toán thật chưa được kích hoạt. Không chuyển tiền trong bản xem trước.</p>','');
  h=h.replace(/<form id="opAfterCase"[^>]*>[\s\S]*?<\/form>/,form('commerceAfterCase','Gửi yêu cầu hậu mãi','<h3>Yêu cầu hậu mãi</h3>'+opSelect('Loại yêu cầu','type',[['Cancellation','Hủy đơn'],['Return','Trả hàng'],['Complaint','Khiếu nại'],['DeliveryDispute','Vấn đề giao hàng']])+opSelect('Món hàng khi trả','orderItemId',(opOrder.items||[]).map(i=>[i.id,i.productNameSnapshot]))+wsField('Số lượng trả','affectedQty','number',1,true,'min="1" max="10000"')+field('Lý do','reason',1000)));
  h=h.replace(/<form id="opAddressAmend"[^>]*>[\s\S]*?<\/form>/,liveAddresses.length?form('commerceAddress','Gửi yêu cầu thay đổi địa chỉ','<h3>Đổi địa chỉ trước giao</h3>'+opSelect('Địa chỉ đã lưu','addressId',liveAddresses.map(a=>[a.id,a.recipientName+' · '+a.streetLine+' · '+a.wardNameVi+' · '+a.provinceNameVi]))+opSelect('Kiện chưa giao','targetShipmentId',(opOrder.shipments||[]).filter(s=>s.status==='PendingDispatch').map(s=>[s.id,s.shipmentGroupLabel]))+'<p>Đề xuất sẽ được xem xét trước khi thay đổi đơn hàng.</p>'):'<p>Thêm địa chỉ hợp lệ trong '+link('/account/addresses','sổ địa chỉ','textlink')+' trước khi gửi yêu cầu.</p>');
  let aftercare='';
  if(role==='Customer'){
   const cases=liveRows(opCases).filter(c=>c.orderId===opOrder.id),refunds=liveRows(opRefunds).filter(r=>r.orderId===opOrder.id);
   aftercare='<section class="panel"><h3>Yêu cầu hỗ trợ đơn hàng</h3><p>Đổi trả, khiếu nại và hoàn tiền được xử lý theo '+link('/policies','chính sách cửa hàng','textlink')+'.</p>'+cases.map(c=>'<article class="notification"><b>'+esc(name(c.type))+' · '+esc(name(c.status))+'</b><p>'+esc(c.reason)+'</p>'+(c.resolutionNotes?'<p>Kết quả: '+esc(c.resolutionNotes)+'</p>':'')+(c.type==='Exchange'&&opQueryPaths().exchange?ob('Xem đề xuất đổi','exchange-open',c.id):'')+(c.type==='DeadlineDelay'&&c.proposedNewDeadline?'<p>Thời hạn đề xuất: '+esc(c.proposedNewDeadline)+'</p>'+(c.customerAcceptedDelay==null&&['Open','UnderReview'].includes(c.status)?form('commerceDelayRespond'+c.id,'Gửi quyết định','<input type="hidden" name="caseId" value="'+esc(c.id)+'">'+opSelect('Quyết định','decision',[['accept','Chấp nhận thời hạn'],['reject','Không chấp nhận']])+wsField('Ghi chú (tùy chọn)','customerNotes','text','',false,'maxlength="600"')):'<p>'+ (c.customerAcceptedDelay===true?'Đã chấp nhận':c.customerAcceptedDelay===false?'Đã từ chối':'Đã xử lý')+'</p>'):'')+'</article>').join('')+(cases.length?'':'<p>Chưa có yêu cầu hỗ trợ cho đơn này.</p>')+(opExchange&&cases.some(c=>c.id===opExchange.id)?exchangeDetails():'')+'<h3>Khoản hoàn tiền của đơn này</h3>'+refundCards(refunds)+(refunds.length?'':'<p>Chưa có khoản hoàn tiền.</p>')+'</section>';
  }
  if(role==='Seller'&&!['PartiallyShipped','Shipped','Delivered','Completed','Cancelled'].includes(opOrder.status)&&opOrder.shipments.every(x=>x.status==='PendingDispatch'))aftercare+='<section class="panel">'+form('commerceDelayPropose','Gửi đề xuất thời hạn mới','<h3>Đề xuất thay đổi thời hạn</h3>'+wsField('Thời hạn mới','deadline','date','',true)+field('Lý do','reason',600)+'<p>Khách phải chấp thuận trước khi thay đổi cam kết.</p>')+'</section>';
  return h+paymentPanel(opOrder)+aftercare;
 };
 function refundCards(rows,seller=false){return rows.map(r=>'<article class="notification"><b>'+money(r.amountVnd)+' · '+esc(name(r.status))+'</b><p>Hồ sơ hoàn tiền '+esc(r.id.slice(0,8))+' · '+esc(date(r.createdAtUtc))+'</p>'+(r.externalReference?'<p>Mã đối soát: '+esc(r.externalReference)+'</p>':'')+(r.lastFailureReason?'<p>'+esc(r.lastFailureReason)+'</p>':'')+(seller&&r.status==='PendingApproval'?btn('Phê duyệt hoàn tiền','approve-refund',r.id):'')+(seller&&r.status==='Approved'&&r.executionMode==='Manual'?form('commercePayout'+r.id,'Xác nhận đã chuyển tiền','<input type="hidden" name="refundId" value="'+esc(r.id)+'">'+wsField('Mã giao dịch ngân hàng đã thực hiện','reference','text','',true,'maxlength="200"')+'<label class="radio-line"><input type="checkbox" name="verified" required>Tôi đã kiểm tra giao dịch hoàn tiền thực sự hoàn tất.</label>'):'')+(seller&&r.status==='Approved'?form('commerceRefundFailure'+r.id,'Báo lỗi thực thi','<input type="hidden" name="refundId" value="'+esc(r.id)+'">'+field('Bằng chứng / nguyên nhân','evidenceReason')+'<label class="radio-line"><input type="checkbox" name="outcomeUnknown">Chưa xác định được tiền có chuyển không</label>'):'')+(seller&&r.status==='Unknown'?form('commerceRefundUnknown'+r.id,'Xác nhận chưa thực thi','<input type="hidden" name="refundId" value="'+esc(r.id)+'">'+field('Bằng chứng đối soát ngân hàng','evidenceReason')+'<label class="radio-line"><input type="checkbox" name="verifiedNotExecuted" required>Tôi đã xác minh khoản hoàn chưa được chuyển.</label>'):'')+'</article>').join('')||'<p>Chưa có khoản hoàn tiền.</p>'}
 const transitions={Open:['UnderReview','InspectionPending','Approved','Rejected','Resolved'],UnderReview:['InspectionPending','Approved','Rejected','Resolved'],InspectionPending:['Approved','Rejected','Resolved'],Approved:['Resolved']};
 function casePanel(){
  const c=liveRows(opCases).find(x=>x.id===caseSelected);if(!c)return '';
  const options=(transitions[c.status]||[]).filter(x=>x!=='InspectionPending'||c.type==='Return');
  const order=caseOrder;
  return '<section class="panel"><h3>Xử lý yêu cầu '+esc(name(c.type))+'</h3><p>'+esc(name(c.status))+' · '+esc(c.reason)+'</p>'+(order?'<p>Đơn '+esc(order.orderNumber)+' · Đã nhận '+money(order.paidAmountVnd)+' · Đã hoàn '+money(order.refundedAmountVnd)+'</p>':'')+
  (options.length&&!['Exchange','DeadlineDelay'].includes(c.type)?form('commerceResolveCase','Lưu quyết định',opSelect('Trạng thái phù hợp','newStatus',options.map(x=>[x,name(x)]))+field('Ghi chú quyết định','resolutionNotes')+(c.type==='Return'?'<label class="radio-line"><input type="checkbox" name="inspectionPassed">Hàng hoàn đã kiểm tra và đạt</label><label class="radio-line"><input type="checkbox" name="restoreStockIfEligible">Khôi phục tồn khi đúng điều kiện</label>':'')):'')+
  (order&&['Approved','Resolved'].includes(c.status)&&order.paidAmountVnd>order.refundedAmountVnd?form('commerceCreateRefund','Ghi nhận yêu cầu hoàn tiền',wsField('Số tiền hoàn (VND)','amountVnd','number','',true,'min="1" max="'+Math.max(0,order.paidAmountVnd-order.refundedAmountVnd)+'"')+'<p>Không tự động chuyển tiền. Backend kiểm tra giới hạn thực tế và ghi khoản hoàn chờ chứng từ.</p>'):'')+'</section>'
 }
 seller=function(){let html=previousSeller();if(path()!=='/seller/after-sales')return html;html=html.replace('Chưa bật thực thi hoàn tiền hoặc xác nhận payout. Không tạo giao dịch.','Khoản hoàn tiền chỉ xác nhận sau khi có chứng từ chuyển khoản thật.');return html.replace('</div></main>','<section class="panel"><h3>Chọn hồ sơ cần xử lý</h3>'+liveRows(opCases).map(c=>btn(name(c.type)+' · '+name(c.status)+' · '+c.id.slice(0,8),'case-open',c.id)).join('')+'</section>'+casePanel()+'<section class="panel"><h3>Hoàn tiền và đối soát</h3>'+refundCards(liveRows(opRefunds),true)+'</section></div></main>')};
 accountForm=function(type){let html=previousAccount(type);if(type!=='after-sales')return html;return html.replace('</div></main>','<section class="panel"><h3>Khoản hoàn tiền của bạn</h3>'+refundCards(liveRows(opRefunds))+'</section></div></main>')};
 const run=(work,done)=>liveMutate(work,done||(()=>liveRefresh(true)));
 window.addEventListener('click',e=>{
  const a=e.target.closest('[data-commerce]');if(!a||!liveToken)return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
  const k=a.dataset.commerce,id=a.dataset.id;
  if(k==='order-open'&&currentOrder())run(()=>opLoadOrder(id),()=>liveDraw());
  if(k==='order-page'&&path()===orderPath()){const n=Number(id);if(n>=1&&n<=(orderPageData?.totalPages||1)){orderPage=n;opOrder=null;opOrderId=null;run(()=>api(pathForList()),x=>{orderPageData=x;liveDraw()})}}
  if(k==='refresh-order'&&opOrder?.id===id)run(()=>opLoadOrder(id),()=>liveDraw());
  if(k==='instructions'&&role==='Customer'&&opOrder?.obligations.some(o=>o.id===id&&payable(o)))run(()=>api('/orders/'+opOrder.id+'/obligations/'+id+'/payment-instructions'),x=>{paymentInfo=x;liveDraw()});
  if(k==='copy-reference'&&safeQr(paymentInfo))navigator.clipboard.writeText(paymentInfo.paymentReference).then(()=>toast('Đã sao chép nội dung chuyển khoản.')).catch(()=>toast('Chọn và sao chép nội dung đang hiển thị.'));
  if(k==='case-open'&&role==='Seller'&&path()===afterPath()){const c=liveRows(opCases).find(x=>x.id===id);if(c){caseSelected=id;run(()=>api('/orders/'+c.orderId),x=>{caseOrder=x;liveDraw()})}}
  if(k==='approve-refund'&&role==='Seller'&&liveRows(opRefunds).some(r=>r.id===id&&r.status==='PendingApproval')&&confirm('Phê duyệt khoản hoàn tiền này? Chưa xác nhận tiền được chuyển.'))run(()=>api('/refunds/'+id+'/approve','POST'));
 },true);
 window.addEventListener('submit',e=>{
  const f=e.target;if(!f.id.startsWith('commerce'))return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy||!liveToken)return;
  const d=new FormData(f),o=Object.fromEntries(d);
  if(f.id==='commerceOrderFilter'){orderFilter=o.status;orderPage=1;opOrder=null;opOrderId=null;run(()=>api(pathForList()),x=>{orderPageData=x;liveDraw()})}
  if(f.id==='commerceDelayPropose'&&role==='Seller'&&opOrder&&confirm('Gửi đề xuất thay đổi thời hạn cho khách?'))run(()=>api('/orders/'+opOrder.id+'/propose-delay','POST',{proposedNewDeadline:o.deadline,reason:o.reason.trim()}),async()=>{await opLoadOrder(opOrder.id);liveDraw();toast('Đã gửi đề xuất để khách phản hồi.')});
  if(f.id.startsWith('commerceDelayRespond')&&role==='Customer'&&opOrder&&liveRows(opCases).some(c=>c.id===o.caseId&&c.orderId===opOrder.id&&c.type==='DeadlineDelay'&&c.customerAcceptedDelay==null)&&confirm(o.decision==='reject'?'Từ chối thời hạn mới có thể dẫn tới hủy đơn theo chính sách. Xác nhận?':'Chấp nhận thời hạn mới?'))run(()=>api('/after-sales/cases/'+o.caseId+'/respond-delay','POST',{acceptDelay:o.decision==='accept',customerNotes:o.customerNotes.trim()||null}),async()=>{await opLoadOrder(opOrder.id);liveDraw()});
  if(f.id==='commerceAfterCase'&&role==='Customer'&&opOrder)run(()=>api('/after-sales/cases','POST',{orderId:opOrder.id,type:o.type,reason:o.reason.trim(),...(o.type==='Return'?{orderItemId:o.orderItemId,affectedQty:Number(o.affectedQty)}:{})}),async()=>{await opLoadOrder(opOrder.id);liveDraw();toast('Đã gửi yêu cầu hỗ trợ đơn hàng.')});
  if(f.id==='commerceAddress'&&role==='Customer'&&opOrder){const addr=liveAddresses.find(a=>a.id===o.addressId);if(addr)run(()=>api('/orders/'+opOrder.id+'/address-amendments','POST',{newRecipientName:addr.recipientName,newRecipientPhone:addr.phoneNumber,newProvinceCode:addr.provinceCode,newWardCode:addr.wardCode,newStreetLine:addr.streetLine,targetShipmentId:o.targetShipmentId||null}),()=>opLoadOrder(opOrder.id).then(()=>liveDraw()))}
  if(f.id==='commerceResolveCase'&&role==='Seller'&&caseSelected){const c=liveRows(opCases).find(x=>x.id===caseSelected);if(c&&(transitions[c.status]||[]).includes(o.newStatus)&&confirm('Lưu quyết định '+name(o.newStatus)+' cho hồ sơ này?'))run(()=>api('/after-sales/cases/'+caseSelected+'/resolve','PATCH',{newStatus:o.newStatus,inspectionPassed:d.has('inspectionPassed'),restoreStockIfEligible:d.has('restoreStockIfEligible'),resolutionNotes:o.resolutionNotes.trim()}))}
  if(f.id==='commerceCreateRefund'&&role==='Seller'&&caseSelected&&caseOrder){const amount=Number(o.amountVnd);if(amount>0&&confirm('Ghi nhận khoản hoàn '+money(amount)+'? Chưa có chuyển tiền.')){const key=f.dataset.refundIdempotency||(f.dataset.refundIdempotency=crypto.randomUUID());run(()=>api('/refunds','POST',{orderId:caseOrder.id,afterSalesCaseId:caseSelected,idempotencyKey:key,amountVnd:amount,executionMode:'Manual'}))}}
  if(f.id.startsWith('commercePayout')&&role==='Seller'&&d.has('verified')&&liveRows(opRefunds).some(r=>r.id===o.refundId&&r.status==='Approved'&&r.executionMode==='Manual')&&confirm('Xác nhận khoản hoàn tiền đã thực sự chuyển và có chứng từ? Không dùng để chuyển tiền.'))run(()=>api('/refunds/'+o.refundId+'/confirm-payout?externalReference='+encodeURIComponent(o.reference.trim()),'POST'));
  if(f.id.startsWith('commerceRefundFailure')&&role==='Seller'&&liveRows(opRefunds).some(r=>r.id===o.refundId&&r.status==='Approved'))run(()=>api('/refunds/'+o.refundId+'/execution-failure','POST',{outcomeUnknown:d.has('outcomeUnknown'),evidenceReason:o.evidenceReason.trim()}));
  if(f.id.startsWith('commerceRefundUnknown')&&role==='Seller'&&d.has('verifiedNotExecuted')&&liveRows(opRefunds).some(r=>r.id===o.refundId&&r.status==='Unknown')&&confirm('Xác nhận đã đối soát và khoản hoàn chưa thực thi?'))run(()=>api('/refunds/'+o.refundId+'/reconcile-not-executed','POST',{verifiedNotExecuted:true,evidenceReason:o.evidenceReason.trim()}));
 },true);
})();
