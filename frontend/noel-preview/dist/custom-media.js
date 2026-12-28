/* Actual private media and custom-design workflow, independent of shipping. */
let liveAcceptedCustom=null;
function noelCustomReceipt(){
 if(!liveAcceptedCustom)return '';
 const x=liveAcceptedCustom;
 return '<div class="item-row core-cart-row"><div class="item-copy"><strong>'+esc(x.title)+'</strong><small>Thiết kế riêng · SL '+esc(String(x.quantity))+'</small><span class="noel-line-price">'+money(x.itemPriceVnd)+'</span></div><button type="button" class="textlink" data-case-action="remove-checkout-custom">Bỏ chọn</button></div>';
}
(() => {
 const prevCustomer=customWorkspace,prevSeller=seller,prevAccount=accountForm,prevRoute=routeData,prevReset=resetOperational;
 let earlier=[],olderCursor=null,caseId=null;
 function resetMessages(id=null){earlier=[];olderCursor=null;caseId=id}
 resetOperational=function(){resetMessages();liveAcceptedCustom=null;return prevReset()};
 const isGuid=id=>typeof id==='string'&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id);
 const filesHtml=(label,required=false)=>'<div class="field"><label>'+esc(label)+'</label><input type="file" name="attachments" accept="image/jpeg,image/png,image/webp" multiple '+(required?'required':'')+'><small>Tối đa 10 ảnh JPG, PNG hoặc WebP; mỗi ảnh dưới 10 MB.</small></div>';
 const button=(label,k,id='')=>'<button type="button" class="btn small secondary" data-case-action="'+esc(k)+'" data-id="'+esc(id)+'">'+esc(label)+'</button>';
 const form=(id,label,contents)=>'<form id="'+id+'" class="core-work-form">'+contents+'<button class="btn">'+esc(label)+'</button></form>';
 const field=(label,name,max,required=true)=>'<div class="field"><label>'+esc(label)+'</label><textarea name="'+name+'" maxlength="'+max+'" '+(required?'required':'')+'></textarea></div>';
 const status={Submitted:'Đã gửi',InDiscussion:'Đang trao đổi',DesignProposed:'Chờ duyệt mẫu',DesignApproved:'Đã duyệt mẫu',Quoted:'Chờ duyệt báo giá',QuoteAccepted:'Đã chấp nhận báo giá',InProduction:'Đang làm',ProofSubmitted:'Chờ duyệt thành phẩm',ProofApproved:'Đã duyệt thành phẩm',ConvertedToOrder:'Đã thành đơn',Cancelled:'Đã hủy'};
 const label=s=>status[s]||s;
 const latest=rows=>[...(rows||[])].sort((a,b)=>b.versionNumber-a.versionNumber)[0]||null;
 const uniqueIds=(ids,id)=>[...new Set([...(ids||[]),id].filter(isGuid))];
 const attachmentLinks=(ids,id)=>uniqueIds(ids,id).map((m,i)=>'<button type="button" class="textlink" data-case-action="media" data-id="'+esc(m)+'">Tải ảnh '+(i+1)+'</button>').join(' · ');
 function messageView(m){return '<div class="chat-bubble"><b>'+esc(m.senderRole==='Seller'?'Tiệm':'Khách')+'</b><p>'+esc(m.body)+'</p>'+attachmentLinks(m.attachmentMediaIds,m.attachmentMediaId)+'<small>'+esc(new Date(m.sentAtUtc).toLocaleString('vi-VN'))+'</small></div>'}
 async function mediaHeaders(method){return typeof noelRequestHeaders==='function'?noelRequestHeaders(method):{Authorization:'Bearer '+liveToken,Accept:'application/json'}}
 function mediaCredentials(){return typeof noelRequestCredentials==='function'?noelRequestCredentials():'omit'}
 async function uploadFiles(data,scope,related,required=false){
  let files=data.getAll('attachments').filter(x=>x instanceof File&&x.size>0);
  if(required&&!files.length)throw Error('Vui lòng chọn ít nhất một ảnh.');
  if(files.length>10||files.some(x=>!['image/jpeg','image/png','image/webp'].includes(x.type)||x.size>9_900_000))throw Error('Tối đa 10 ảnh JPG/PNG/WebP, mỗi ảnh dưới 10 MB.');
  const ids=[];
  for(const file of files){
   const body=new FormData();body.append('file',file);body.append('scope',scope);if(related)body.append('relatedEntityId',related);
   const response=await fetch('/api/v1/media',{method:'POST',headers:await mediaHeaders('POST'),body,credentials:mediaCredentials(),cache:'no-store'});
   const item=await response.json();if(!response.ok)throw Object.assign(Error('Không thể tải ảnh. Kiểm tra định dạng và kích thước.'),{status:response.status,code:item?.code});
   if(item.scope!==scope||!isGuid(item.id)||(related&&item.relatedEntityId!==related))throw Error('Ảnh trả về không đúng hồ sơ. Không gửi hồ sơ.');
   ids.push(item.id);
  }
  return ids;
 }
 async function downloadMedia(id){
  if(!isGuid(id)||!liveToken)return;
  const r=await fetch('/api/v1/media/'+encodeURIComponent(id),{headers:await mediaHeaders('GET'),credentials:mediaCredentials(),cache:'no-store'});
  if(!r.ok)throw Object.assign(Error('Không thể truy cập tệp riêng tư này.'),{status:r.status});
  const blob=await r.blob(),ext=({'image/jpeg':'jpg','image/png':'png','image/webp':'webp','application/pdf':'pdf'})[blob.type];
  if(!ext||blob.size>10*1024*1024)throw Error('Tệp không hợp lệ.');
  const url=URL.createObjectURL(blob),a=document.createElement('a');a.href=url;a.download='decorex-'+id.slice(0,8)+'.'+ext;document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),30000);
 }
 function caseList(rows){return rows.length?rows.map(r=>'<div class="notification"><b>'+esc(r.title)+'</b><p>'+esc(label(r.status))+' · '+esc(String(r.quantity||1))+' món</p>'+button('Mở hồ sơ','open',r.id)+'</div>').join(''):'<p>Chưa có yêu cầu thiết kế riêng.</p>'}
 function newCase(){return form('caseCreate','Gửi yêu cầu thiết kế','<h3>Tạo yêu cầu mới</h3>'+wsField('Tên yêu cầu','title','text','',true,'maxlength="160"')+field('Mô tả chi tiết','briefDescription',2000)+wsField('Số lượng','quantity','number','1',true,'min="1" max="500"')+wsField('Ngân sách dự kiến (tùy chọn)','targetBudgetVnd','number','',false,'min="10000" max="100000000"')+wsField('Ngày mong muốn (tùy chọn)','desiredDate','date','',false)+filesHtml('Ảnh tham khảo của bạn'))}
 function requestChange(kind,id){return form('caseChange'+kind,'Gửi yêu cầu sửa', '<input type="hidden" name="versionId" value="'+esc(id)+'"><input type="hidden" name="kind" value="'+esc(kind)+'">'+field('Bạn muốn điều chỉnh gì?', 'reason',1000))}
 function caseDetail(){
  const x=opCustom;if(!x)return '';
  const customer=role==='Customer',seller=role==='Seller',cancelled=x.status==='Cancelled',converted=!!x.convertedOrderId;
  const d=latest(x.revisions),q=latest(x.quotes),p=latest(x.proofs),page=liveCache.customMessages||{},allMessages=[...earlier,...liveRows(page)];
  const byId=new Map(allMessages.map(m=>[m.id,m])),messages=[...byId.values()].sort((a,b)=>new Date(a.sentAtUtc)-new Date(b.sentAtUtc));
  const canRevise=seller&&!converted&&['Submitted','InDiscussion','DesignProposed','DesignApproved','Quoted'].includes(x.status);
  const canQuote=seller&&!converted&&d?.isApprovedByCustomer&&!d.changesRequestedAtUtc&&['DesignApproved','Quoted'].includes(x.status);
  const currentReview=customer&&d&&x.status==='DesignProposed'&&!d.isApprovedByCustomer&&!d.changesRequestedAtUtc;
  const quoteReview=customer&&q&&x.status==='Quoted'&&!q.isAcceptedByCustomer&&!q.changesRequestedAtUtc&&new Date(q.expiresAtUtc)>new Date();
  const currentAccepted=customer&&q&&x.status==='QuoteAccepted'&&q.isAcceptedByCustomer&&!q.changesRequestedAtUtc&&!converted;
  const proofReview=customer&&p&&x.status==='ProofSubmitted'&&!p.isApprovedByCustomer&&!p.changesRequestedAtUtc;
  return '<section class="panel"><div class="panel-head"><h3>'+esc(x.title)+'</h3><span class="badge">'+esc(label(x.status))+'</span></div><p>'+esc(x.briefDescription)+'</p><p>Số lượng '+esc(String(x.quantity||1))+' · '+(x.targetBudgetVnd?money(x.targetBudgetVnd):'Ngân sách chưa đặt')+(x.desiredDate?' · Mong nhận '+esc(x.desiredDate):'')+'</p>'+attachmentLinks(x.referenceMediaIds)+
  '<h3>Trao đổi</h3><div class="core-chat-log">'+messages.map(messageView).join('')+'</div>'+
  ((earlier.length?!!olderCursor:page.hasMore)?button('Tải tin nhắn trước','older',x.id):'')+
  (!cancelled?form('caseMessage','Gửi tin nhắn',field('Tin nhắn','body',2000)+filesHtml('Đính kèm ảnh riêng tư')):'')+
  '<h3>Các phiên bản thiết kế</h3>'+((x.revisions||[]).map(r=>'<div class="notification"><b>v'+r.versionNumber+' · '+esc(r.summary)+'</b><p>'+(r.isApprovedByCustomer?'Đã duyệt':r.changesRequestedAtUtc?'Đã yêu cầu sửa':'Chờ duyệt')+'</p>'+attachmentLinks(r.previewMediaIds,r.previewMediaId)+'</div>').join('')||'<p>Chưa có phiên bản.</p>')+
  (currentReview?button('Duyệt phiên bản hiện tại','approve-revision',d.id)+requestChange('revision',d.id):'')+
  (canRevise?form('caseRevision','Gửi phiên bản thiết kế',field('Mô tả phiên bản','summary',1000)+filesHtml('Ảnh mẫu')):'')+
  '<h3>Báo giá</h3>'+((x.quotes||[]).map(r=>'<div class="notification"><b>v'+r.versionNumber+' · '+money(r.itemPriceVnd)+'</b><p>Cọc '+money(r.depositRequiredVnd)+' · Phí giao dự kiến '+money(r.estimatedShippingVnd)+' · '+esc(String(r.estimatedLeadTimeDays))+' ngày</p><small>Hiệu lực đến '+esc(new Date(r.expiresAtUtc).toLocaleString('vi-VN'))+'</small><p>'+(r.isAcceptedByCustomer?'Đã chấp nhận':r.changesRequestedAtUtc?'Đã yêu cầu sửa':'Chờ chấp nhận')+'</p></div>').join('')||'<p>Chưa có báo giá.</p>')+
  (quoteReview?button('Chấp nhận báo giá hiện tại','accept-quote',q.id)+requestChange('quote',q.id):'')+
  (canQuote?form('caseQuote','Gửi báo giá',wsField('Giá thiết kế (VND)','itemPriceVnd','number','',true,'min="10000" max="100000000"')+wsField('Phí giao dự kiến (VND, chưa thu)','estimatedShippingVnd','number','',true,'min="0"')+wsField('Tiền cọc (VND)','depositRequiredVnd','number','',true,'min="0"')+wsField('Thời gian làm (ngày)','estimatedLeadTimeDays','number','',true,'min="1" max="90"')+wsField('Hiệu lực (ngày)','validDays','number','7',true,'min="1" max="30"')):'')+
  (currentAccepted?'<p>Đã chấp nhận báo giá. Kiểm tra các khoản trước khi đặt mua.</p>'+button('Tiếp tục đặt mua thiết kế','checkout-custom',x.id):'')+
  (seller&&converted&&x.status==='ConvertedToOrder'?button('Bắt đầu làm sau khi đủ cọc','start',x.id):'')+
  '<h3>Ảnh thành phẩm</h3>'+((x.proofs||[]).map(r=>'<div class="notification"><b>v'+r.versionNumber+' · '+esc(r.notes)+'</b><p>'+(r.isApprovedByCustomer?'Đã duyệt':r.changesRequestedAtUtc?'Đã yêu cầu sửa':'Chờ duyệt')+'</p>'+attachmentLinks(r.proofMediaIds,r.proofMediaId)+'</div>').join('')||'<p>Chưa có ảnh thành phẩm.</p>')+
  (seller&&converted&&['InProduction','ProofSubmitted'].includes(x.status)?form('caseProof','Gửi ảnh thành phẩm',field('Ghi chú','notes',1000)+filesHtml('Ảnh kiểm tra thành phẩm',true)):'')+
  (proofReview?button('Duyệt thành phẩm hiện tại','approve-proof',p.id)+requestChange('proof',p.id):'')+
  (!cancelled?'<h3>Quyền sử dụng thiết kế</h3><p>Chỉ khi bạn đồng ý riêng thì tiệm mới được sử dụng thiết kế cho sản phẩm công khai; sự đồng ý này không thay đổi đơn hàng.</p>'+
   (seller&&!x.sellerRequestedCommercialization?button('Xin khách cho phép','request-consent',x.id):'')+
   (x.sellerRequestedCommercialization?'<p>'+(x.customerGrantedCommercialization===true?'Khách đã đồng ý':x.customerGrantedCommercialization===false?'Khách không đồng ý':'Chờ khách phản hồi')+'</p>':'')+
   (customer&&x.sellerRequestedCommercialization?form('caseConsent','Lưu lựa chọn','<label class="radio-line"><input type="radio" name="granted" value="yes" required> Đồng ý trong phạm vi nêu dưới đây</label><label class="radio-line"><input type="radio" name="granted" value="no" required> Không đồng ý</label>'+field('Phạm vi / ghi chú', 'scopeNotes',1000,false)):'')+
   (seller&&x.customerGrantedCommercialization===true?form('caseDraft','Tạo sản phẩm nháp',opSelect('Danh mục','categoryId',(fixture.categories||[]).map(c=>[c.id,c.nameVi]))):''):'')+
  (!converted&&!cancelled?button('Hủy yêu cầu','cancel',x.id):'')+'</section>';
 }
 customWorkspace=function(){return liveAccount('Thiết kế riêng','<section class="panel"><h3>Yêu cầu của bạn</h3>'+caseList(liveRows(liveCache.custom))+'</section>'+caseDetail()+newCase())};
 seller=function(){return path()==='/seller/custom'?liveAccount('Yêu cầu thiết kế riêng','<section class="panel">'+caseList(liveRows(liveCache.workspace))+'</section>'+caseDetail()):prevSeller()};
 accountForm=function(type){
  let html=prevAccount(type);if(type!=='support'||role!=='Customer')return html;
  const msgs=liveRows(liveCache.support).map(messageView).join('')||'<p>Chưa có tin nhắn.</p>';
  return html.replace(/<div class="core-chat-log">[\s\S]*?<\/div><form id="liveSupportMessage">[\s\S]*?<\/form>/,'<div class="core-chat-log">'+msgs+'</div>'+form('caseSupportMessage','Gửi tin nhắn',field('Tin nhắn','body',4000)+filesHtml('Ảnh đính kèm riêng tư')));
 };
 const prevInbox=opInbox;
 opInbox=function(){
  let html=prevInbox();if(!opThread)return html;
  const msgs=liveRows(opThreadMessages).map(messageView).join('')||'<p>Chưa có tin nhắn.</p>';
  // Keep original read/resolve/reopen controls; replace just the thread message form.
  html=html.replace(/<div class="core-chat-log">[\s\S]*?<\/div><form id="opThreadMessage"[\s\S]*?<\/form>/,'<div class="core-chat-log">'+msgs+'</div>'+form('caseInboxMessage','Gửi tin nhắn',field('Tin nhắn','body',opThread.type.toLowerCase().includes('custom')?2000:4000)+filesHtml('Ảnh đính kèm riêng tư')));
  return html;
 };
 routeData=async function(r){
  await prevRoute(r);
  if(r==='/checkout'&&liveAcceptedCustom&&role==='Customer'){
   const detail=await api('/custom-requests/'+liveAcceptedCustom.id),quote=latest(detail.quotes);
   if(detail.status!=='QuoteAccepted'||detail.convertedOrderId||!quote?.isAcceptedByCustomer||quote.changesRequestedAtUtc){liveAcceptedCustom=null;liveError='Báo giá thiết kế không còn khả dụng. Vui lòng mở hồ sơ để kiểm tra.'}
   else liveAcceptedCustom={id:detail.id,title:detail.title,quantity:detail.quantity||1,itemPriceVnd:quote.itemPriceVnd};
  }
 };
 async function reloadCase(){resetMessages(opCustom?.id);await liveRefresh(true)}
 const run=(work,done=reloadCase)=>liveMutate(work,done);
 window.addEventListener('submit',e=>{
  const f=e.target;if(!f.id.startsWith('case'))return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy||!liveToken)return;
  const d=new FormData(f),o=Object.fromEntries(d),x=opCustom,id=x?.id,base='/custom-requests/'+id;
  if(f.id==='caseCreate'&&role==='Customer')run(async()=>api('/custom-requests','POST',{title:o.title.trim(),briefDescription:o.briefDescription.trim(),quantity:Number(o.quantity),targetBudgetVnd:o.targetBudgetVnd?Number(o.targetBudgetVnd):null,desiredDate:o.desiredDate||null,referenceMediaIds:await uploadFiles(d,'PrivateCustomRequest',null)}),async r=>{await opLoadCustom(r.id);resetMessages(r.id);await liveRefresh(true);toast('Đã gửi yêu cầu thiết kế.')});
  if(f.id==='caseMessage'&&id)run(async()=>api(base+'/messages','POST',{body:o.body.trim(),attachmentMediaIds:await uploadFiles(d,'PrivateCustomRequest',id),clientMessageId:crypto.randomUUID()}));
  if(f.id==='caseRevision'&&id&&role==='Seller')run(async()=>api(base+'/revisions','POST',{summary:o.summary.trim(),previewMediaIds:await uploadFiles(d,'PrivateCustomRequest',id)}));
  if(f.id==='caseQuote'&&id&&role==='Seller'){
   const payload=Object.fromEntries(Object.entries(o).map(([key,v])=>[key,Number(v)]));if(payload.depositRequiredVnd>payload.itemPriceVnd)return lerror(Error('Tiền cọc không thể vượt giá thiết kế.'));
   run(()=>api(base+'/quotes','POST',payload));
  }
  if(f.id==='caseProof'&&id&&role==='Seller')run(async()=>api(base+'/proofs','POST',{notes:o.notes.trim(),proofMediaIds:await uploadFiles(d,'PrivateCustomRequest',id,true)}));
  if(f.id.startsWith('caseChange')&&id&&role==='Customer'){
   const kind=o.kind,versionId=o.versionId,next=({revision:'revisions',quote:'quotes',proof:'proofs'})[kind];if(next&&isGuid(versionId))run(()=>api(base+'/'+next+'/'+versionId+'/'+(kind==='proof'?'reject':'request-changes'),'POST',{reason:o.reason.trim()}));
  }
  if(f.id==='caseConsent'&&id&&role==='Customer')run(()=>api(base+'/commercialization-consent/respond','POST',{granted:o.granted==='yes',scopeNotes:o.scopeNotes.trim()}));
  if(f.id==='caseDraft'&&id&&role==='Seller'&&isGuid(o.categoryId))run(()=>api(base+'/draft-product?categoryId='+encodeURIComponent(o.categoryId),'POST'),async()=>{toast('Đã tạo sản phẩm nháp. Kiểm tra và bổ sung ảnh đã được cấp quyền.');nav('/seller/products')});
  if(f.id==='caseSupportMessage'&&role==='Customer'&&liveSupportId)run(async()=>api('/support/conversations/'+liveSupportId+'/messages','POST',{body:o.body.trim(),attachmentMediaIds:await uploadFiles(d,'PrivateSupportChat',liveSupportId),clientMessageId:crypto.randomUUID()}),()=>liveRefresh(true));
  if(f.id==='caseInboxMessage'&&role==='Seller'&&opThread){const c=opThread,custom=c.type.toLowerCase().includes('custom');run(async()=>api((custom?'/custom-requests/':'/support/conversations/')+c.id+'/messages','POST',{body:o.body.trim(),attachmentMediaIds:await uploadFiles(d,custom?'PrivateCustomRequest':'PrivateSupportChat',c.id),clientMessageId:crypto.randomUUID()}),async()=>{await opLoadThread(c.type,c.id);liveDraw()})}
 },true);
 window.addEventListener('click',e=>{
  const a=e.target.closest('[data-case-action]');if(!a)return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy||!liveToken)return;
  const k=a.dataset.caseAction,id=a.dataset.id,x=opCustom,base='/custom-requests/'+x?.id,d=latest(x?.revisions),q=latest(x?.quotes),p=latest(x?.proofs);
  if(k==='media'){downloadMedia(id).catch(lerror);return}
  if(k==='open'&&isGuid(id)){run(()=>opLoadCustom(id),()=>{resetMessages(id);liveDraw()});return}
  if(k==='remove-checkout-custom'){liveAcceptedCustom=null;livePreview=null;livePreviewPayload=null;liveOrderKey=null;liveDraw();return}
  if(!x)return;
  if(k==='older'&&id===x.id){const cursor=earlier.length?olderCursor:liveCache.customMessages?.nextBeforeUtc;if(!cursor)return;run(()=>api(base+'/messages?limit=50&beforeUtc='+encodeURIComponent(cursor)),page=>{earlier=[...liveRows(page),...earlier];olderCursor=page.hasMore?page.nextBeforeUtc:null;liveDraw()});return}
  if(k==='approve-revision'&&role==='Customer'&&id===d?.id&&confirm('Duyệt phiên bản mẫu hiện tại?'))run(()=>api(base+'/revisions/'+id+'/approve','POST'));
  if(k==='accept-quote'&&role==='Customer'&&id===q?.id&&confirm('Chấp nhận báo giá hiện tại? Chưa tạo đơn hoặc chuyển tiền.'))run(()=>api(base+'/quotes/'+id+'/accept','POST'));
  if(k==='checkout-custom'&&role==='Customer'&&id===x.id&&x.status==='QuoteAccepted'&&q?.isAcceptedByCustomer&&!q.changesRequestedAtUtc&&!x.convertedOrderId){
   liveBuy=null;
   if(liveSelect.size&&!confirm('Bạn muốn gộp các món đã chọn trong giỏ cùng thiết kế này? Chọn Hủy để chỉ tiếp tục với thiết kế.'))liveSelect.clear();
   liveAcceptedBulk=null;liveAcceptedCustom={id:x.id,title:x.title,quantity:x.quantity||1,itemPriceVnd:q.itemPriceVnd};livePreview=null;livePreviewPayload=null;liveOrderKey=null;nav('/checkout');return
  }
  if(k==='approve-proof'&&role==='Customer'&&id===p?.id&&confirm('Duyệt thành phẩm hiện tại?'))run(()=>api(base+'/proofs/'+id+'/approve','POST'));
  if(k==='start'&&role==='Seller'&&id===x.id&&confirm('Chỉ bắt đầu khi hệ thống xác nhận đủ cọc. Tiếp tục?'))run(()=>api(base+'/start-production','POST'));
  if(k==='request-consent'&&role==='Seller'&&id===x.id)run(()=>api(base+'/commercialization-consent/request','POST'));
  if(k==='cancel'&&id===x.id&&!x.convertedOrderId&&confirm('Hủy yêu cầu thiết kế này?'))run(()=>api(base+'/cancel','POST'));
 },true);
})();
