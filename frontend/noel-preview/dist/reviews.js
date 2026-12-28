/* Verified purchase reviews: data-driven public summary and authorized account moderation. */
(()=>{
 const priorRoute=routeData,priorDetail=detail,priorAccount=accountForm,priorSeller=seller,priorCustomerNav=customerNav,priorSellerNav=sellerNav,priorReset=resetOperational;
 let summary=null,publicRows=null,eligible=[],managed=null,reports=[],page=1,reviewPage=1,reportId=null;
 const button=(title,action,id='')=>'<button type="button" class="btn small secondary" data-review="'+esc(action)+'" data-id="'+esc(id)+'">'+esc(title)+'</button>';
 const form=(id,title,body)=>'<form id="'+id+'" class="core-work-form">'+body+'<button class="btn">'+esc(title)+'</button></form>';
 const field=(label,n,max)=>'<div class="field"><label>'+esc(label)+'</label><textarea name="'+esc(n)+'" required maxlength="'+max+'"></textarea></div>';
 const files=()=>'<div class="field"><label>Ảnh đánh giá (tùy chọn)</label><input type="file" name="images" accept="image/jpeg,image/png,image/webp" multiple><small>Ảnh được công khai sau khi gửi đánh giá. Tối đa 10 ảnh, 10 MB mỗi ảnh.</small></div>';
 const img=ids=>(ids||[]).filter(x=>/^[0-9a-f-]{36}$/i.test(x)).map(x=>'<a href="/api/v1/media/'+esc(x)+'" target="_blank" rel="noopener noreferrer"><img src="/api/v1/media/'+esc(x)+'" alt="Ảnh đánh giá" width="100" loading="lazy"></a>').join('');
 const stars=n=>'★'.repeat(Math.max(0,Math.min(5,Number(n))))+'☆'.repeat(Math.max(0,5-Math.min(5,Number(n))));
 customerNav=()=>[...priorCustomerNav(),['/account/reviews','Đánh giá của tôi']];
 sellerNav=()=>[...priorSellerNav(),['/seller/reviews','Đánh giá sản phẩm']];
 resetOperational=function(){summary=publicRows=managed=null;eligible=reports=[];page=reviewPage=1;reportId=null;return priorReset()};
 async function pub(p){
  [summary,publicRows]=await Promise.all([api('/reviews/product/'+p.id+'/summary','GET',null,false),api('/reviews/product/'+p.id+'?page='+page+'&pageSize=10','GET',null,false)]);
  eligible=role==='Customer'?await api('/reviews/product/'+p.id+'/eligible-orders'):[];
 }
 async function manage(){managed=await api('/reviews/manage?page='+reviewPage+'&pageSize=20');reports=role==='Seller'?await api('/reviews/reports'):[]}
 routeData=async function(r){
  await priorRoute(r);
  if(r.startsWith('/product/')){const p=liveDetails[r.split('/')[2]];page=1;reportId=null;if(p)await pub(p)}
  if((r==='/account/reviews'&&role==='Customer')||(r==='/seller/reviews'&&role==='Seller'))await manage();
 };
 async function uploadImages(d,reviewId=null){
  const fs=d.getAll('images').filter(x=>x instanceof File&&x.size);
  if(fs.length>10||fs.some(f=>!['image/jpeg','image/png','image/webp'].includes(f.type)||f.size>9900000))throw Error('Chọn tối đa 10 ảnh hợp lệ, dưới 10 MB mỗi ảnh.');
  const ids=[];for(const f of fs){const body=new FormData();body.append('file',f);body.append('scope','PublicReview');if(reviewId)body.append('relatedEntityId',reviewId);const r=await fetch('/api/v1/media',{method:'POST',headers:await noelRequestHeaders('POST'),body,credentials:noelRequestCredentials(),cache:'no-store'});let x=await r.json();if(!r.ok)throw Error(x.detail||'Không tải được ảnh.');if(x.scope!=='PublicReview'||!x.id)throw Error('Ảnh trả về sai phạm vi.');ids.push(x.id)}return ids;
 }
 function pageButtons(value,total,action){return total>1?'<div class="noel-catalog-pages">'+button('←',''+action,String(value-1)).replace('type="button"',value<=1?'disabled type="button"':'type="button"')+'<span>Trang '+value+' / '+total+'</span>'+button('→',action,String(value+1)).replace('type="button"',value>=total?'disabled type="button"':'type="button"')+'</div>':''}
 function publicCard(r){return '<article class="notification"><b>'+esc(r.authorDisplayName)+' · '+esc(stars(r.rating))+'</b><p>'+esc(r.comment)+'</p>'+img(r.mediaIds)+(r.supplementComment?'<p><strong>Bổ sung:</strong> '+esc(r.supplementComment)+'</p>'+img(r.supplementMediaIds):'')+(r.sellerReply?'<p><strong>Phản hồi của tiệm:</strong> '+esc(r.sellerReply)+'</p>':'')+(role==='Customer'?button('Báo cáo','report',r.id):'')+(reportId===r.id?form('reviewReport','Gửi báo cáo',field('Lý do','reason',500)):'')+'</article>'}
 detail=function(slug){
  const html=priorDetail(slug),p=liveDetails[slug];if(!p||summary?.productId!==p.id)return html;
  return html.replace('</main>','<section class="wrap section"><div class="panel"><h3>Đánh giá từ người đã mua</h3><p>'+ (summary.totalReviews?esc(summary.averageRating.toFixed(2))+' / 5 · '+summary.totalReviews+' đánh giá':'Chưa có đánh giá.')+'</p>'+liveRows(publicRows).map(publicCard).join('')+pageButtons(page,publicRows?.totalPages||1,'public-page')+
  (eligible.length?form('reviewCreate','Gửi đánh giá',opSelect('Đơn đã nhận','orderId',eligible.map(o=>[o.orderId,o.orderNumber]))+opSelect('Điểm đánh giá','rating',[[5,'5 — Rất hài lòng'],[4,'4'],[3,'3'],[2,'2'],[1,'1']])+field('Nhận xét thật','comment',1500)+'<label class="radio-line"><input type="checkbox" name="anonymous">Ẩn tên đầy đủ</label><label class="radio-line"><input type="checkbox" name="photoConsent">Đồng ý công khai ảnh sản phẩm thiết kế riêng nếu đơn có thiết kế riêng</label>'+files()):'<p>Chỉ tài khoản có đơn hàng chứa sản phẩm đã giao mới được đánh giá.</p>')+'</div></section></main>');
 };
 function managedCard(r){
  const own=role==='Customer',reportCount=reports.filter(x=>x.reviewId===r.id&&!x.resolved).length;
  return '<article class="panel"><h3>'+esc(r.productNameVi)+' · '+esc(stars(r.rating))+'</h3><p>'+esc(r.comment)+'</p>'+img(r.mediaIds)+(r.supplementComment?'<p>Bổ sung: '+esc(r.supplementComment)+'</p>'+img(r.supplementMediaIds):'')+(r.sellerReply?'<p>Phản hồi của tiệm: '+esc(r.sellerReply)+'</p>':'')+(r.isHidden||r.isMediaHidden?'<p class="notice">Đang '+(r.isHidden?'ẩn đánh giá':'ẩn ảnh')+' · '+esc(r.moderationReason||'')+'</p>':'')+(r.appealNotes?'<p>Khiếu nại kiểm duyệt: '+esc(r.appealNotes)+'</p>':'')+
  (own?(!r.supplementComment&&Date.now()-Date.parse(r.createdAtUtc)<=90*86400000?form('reviewSupplement-'+r.id,'Gửi bổ sung duy nhất',field('Nhận xét bổ sung','comment',2000)+files()):'')+((r.isHidden||r.isMediaHidden)?form('reviewAppeal-'+r.id,'Gửi khiếu nại',field('Lý do khiếu nại','comment',1000)):''):
  (reportCount?'<p>'+reportCount+' báo cáo chưa xử lý</p>':'')+reports.filter(x=>x.reviewId===r.id&&!x.resolved).map(x=>'<p>'+esc(x.reason)+'</p>').join('')+form('reviewReply-'+r.id,'Lưu phản hồi',field('Phản hồi của tiệm','comment',1000))+form('reviewModerate-'+r.id,'Lưu quyết định kiểm duyệt',opSelect('Quyết định','decision',[['show','Hiện đầy đủ'],['media','Ẩn ảnh vi phạm'],['hide','Ẩn đánh giá vi phạm']])+opSelect('Loại vi phạm','reasonCode',[['','Không vi phạm'],['PrivacyViolation','Thông tin riêng tư'],['Harassment','Quấy rối'],['Spam','Spam'],['UnlawfulContent','Nội dung trái luật'],['Fraud','Gian lận']])+field('Lý do cụ thể','comment',500)))+'</article>';
 }
 function workspace(){return liveAccount(role==='Customer'?'Đánh giá của tôi':'Đánh giá sản phẩm',liveRows(managed).map(managedCard).join('')+(!liveRows(managed).length?'<section class="panel"><p>Chưa có đánh giá.</p></section>':'')+pageButtons(reviewPage,managed?.totalPages||1,'manage-page'))}
 accountForm=function(t){return t==='reviews'?workspace():priorAccount(t)};
 seller=function(){return path()==='/seller/reviews'?workspace():priorSeller()};
 window.addEventListener('click',e=>{const a=e.target.closest('[data-review]');if(!a)return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;const k=a.dataset.review,id=a.dataset.id;if(k==='report'){reportId=id;liveDraw();return}if(k==='public-page'){let n=Number(id);if(n<1||n>(publicRows?.totalPages||1))return;page=n;liveMutate(()=>pub(liveDetails[path().split('/')[2]]),()=>liveDraw());return}if(k==='manage-page'){let n=Number(id);if(n<1||n>(managed?.totalPages||1))return;reviewPage=n;liveMutate(manage,()=>liveDraw())}},true);
 window.addEventListener('submit',e=>{
  const f=e.target,k=f.id;if(!k.startsWith('review'))return;
  if(!['reviewCreate','reviewReport'].includes(k)&&!/^review(Supplement|Appeal|Reply|Moderate)-[0-9a-f-]{36}$/i.test(k))return;
  e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;const d=new FormData(f),o=Object.fromEntries(d),id=k.split('-').slice(1).join('-');
  const p=liveDetails[path().split('/')[2]];
  if(k==='reviewCreate'&&role==='Customer'&&p){const order=eligible.find(x=>x.orderId===o.orderId);if(!order)return;if(order.hasCustomItems&&d.getAll('images').some(x=>x instanceof File&&x.size)&&!d.has('photoConsent'))return lerror(Error('Cần đồng ý trước khi công khai ảnh thiết kế riêng.'));liveMutate(async()=>api('/reviews','POST',{productId:p.id,orderId:o.orderId,rating:Number(o.rating),comment:o.comment.trim(),isAnonymous:d.has('anonymous'),allowPublicCustomPhoto:d.has('photoConsent'),mediaIds:await uploadImages(d)}),async()=>{await pub(p);liveDraw()});return}
  if(k==='reviewReport'&&role==='Customer'&&reportId&&p){liveMutate(()=>api('/reviews/'+reportId+'/report','POST',{reason:o.reason.trim()}),async()=>{reportId=null;await pub(p);liveDraw();toast('Đã gửi báo cáo.')});return}
  const r=liveRows(managed).find(x=>x.id===id);if(!r)return;
  let work;if(k.startsWith('reviewSupplement-')&&role==='Customer')work=async()=>api('/reviews/'+id+'/supplement','POST',{supplementComment:o.comment.trim(),supplementMediaIds:await uploadImages(d,id)});
  if(k.startsWith('reviewAppeal-')&&role==='Customer')work=()=>api('/reviews/'+id+'/appeal','POST',{appealNotes:o.comment.trim()});
  if(k.startsWith('reviewReply-')&&role==='Seller')work=()=>api('/reviews/'+id+'/reply','POST',{reply:o.comment.trim()});
  if(k.startsWith('reviewModerate-')&&role==='Seller'){if(o.decision==='hide'&&!o.reasonCode)return lerror(Error('Ẩn cả đánh giá cần lý do vi phạm cụ thể.'));work=()=>api('/reviews/'+id+'/moderate','POST',{hideEntireReview:o.decision==='hide',hideMediaOnly:o.decision==='media',reason:o.comment.trim(),reasonCode:o.reasonCode||null})}
  if(work)liveMutate(work,async()=>{await manage();liveDraw()});
 },true);
})();
