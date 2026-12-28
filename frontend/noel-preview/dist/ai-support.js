/* Local preview only. No live provider or automatic transcript transfer. */
let aiLocalAnswer=null;
const aiPreviousAccount=accountForm;
accountForm=function(type){
 const orig=aiPreviousAccount(type);
 if(type!=='support'||role!=='Customer')return orig;
 const orders=liveRows(liveCache.aiOrders).map(o=>'<option value="order:'+esc(o.id)+'">'+esc(o.orderNumber)+'</option>').join('');
 const products=liveRows(liveCache.aiProducts).map(p=>'<option value="product:'+esc(p.id)+'">'+esc(p.nameVi||p.nameEn)+'</option>').join('');
 const faqs=liveRows(liveCache.aiFaq).map(f=>'<option value="faq:'+esc(f.key)+'">'+esc(f.titleVi||f.titleEn||f.key)+'</option>').join('');
 const options=(orders?'<optgroup label="Đơn hàng của tôi">'+orders+'</optgroup>':'')+(products?'<optgroup label="Sản phẩm công khai">'+products+'</optgroup>':'')+(faqs?'<optgroup label="Câu hỏi thường gặp">'+faqs+'</optgroup>':'');
 const view='<section class="panel"><span class="eyebrow">TRỢ LÝ DECOREX · LOCAL SIMULATION</span><h3>Hỏi trợ lý</h3><p class="notice">Chọn đơn của bạn, sản phẩm hoặc FAQ để đọc dữ liệu đã xác minh ngay tại Decorex. Không thay đổi đơn hàng, giao dịch hay tự gửi tin. Chỉ câu hỏi công khai chưa có câu trả lời mới có thể dùng model ngoài nếu bạn đồng ý.</p><form id="localAiAsk"><div class="field"><label for="dx-ai-order">Ngữ cảnh</label><select id="dx-ai-order" name="context"><option value="">Hỏi thông tin công khai</option>'+options+'</select></div><div class="field"><label for="dx-ai-question">Câu hỏi</label><textarea name="question" required maxlength="600" id="dx-ai-question" placeholder="Ví dụ: Đơn hàng của tôi đang ở đâu?"></textarea></div><div id="dx-ai-external"><label class="radio-line"><input type="checkbox" name="externalConsent"> Tôi đồng ý gửi câu hỏi công khai này đến model AI nếu Decorex chưa có câu trả lời.</label><p class="notice">Mặc định tắt. Không nhập thông tin cá nhân, đơn hàng, số điện thoại, email hoặc nội dung riêng tư.</p></div><button type="submit" class="btn">Hỏi trợ lý</button></form><div id="localAiAnswer" aria-live="polite"></div><form id="localAiEscalate" hidden><div class="field"><label for="dx-ai-summary">Nội dung đã chọn để gửi cho Tiệm</label><textarea id="dx-ai-summary" name="summary" maxlength="3000" required></textarea></div><label class="radio-line"><input type="checkbox" name="consent" required> Tôi đồng ý gửi đúng nội dung này đến Seller.</label><button class="btn secondary">Gửi Tiệm hỗ trợ</button></form></section>';
 return orig.replace('<section class="panel"><h3>Hộp thư riêng từ backend',view+'<section class="panel"><h3>Hộp thư riêng từ backend');
};
document.addEventListener('change',e=>{if(e.target.id!=='dx-ai-order')return;const box=document.querySelector('#localAiAsk [name=externalConsent]');if(box){box.checked=false;box.disabled=!!e.target.value;}const pane=document.getElementById('dx-ai-external');if(pane)pane.hidden=!!e.target.value;},true);
document.addEventListener('submit',async e=>{
 const form=e.target;if(!['localAiAsk','localAiEscalate'].includes(form.id))return;
 e.preventDefault();e.stopImmediatePropagation();
 if(role!=='Customer'||!liveToken)return;
 const d=new FormData(form);
 try{
  if(form.id==='localAiAsk'){
   const question=String(d.get('question')||'').trim();const context=String(d.get('context')||'');const sep=context.indexOf(':');const type=sep<0?'':context.slice(0,sep);const key=sep<0?null:context.slice(sep+1);
   const orderId=type==='order'?key:null,productId=type==='product'?key:null,faqKey=type==='faq'?key:null;
   const result=await api('/ai/ask','POST',{question,language:document.documentElement.lang==='en'?'en':'vi',orderId,productId,faqKey,consentToExternalAi:!context&&d.has('externalConsent')});
   form.querySelector('[name=externalConsent]').checked=false;
   aiLocalAnswer={orderId,answer:result.answer};const output=document.getElementById('localAiAnswer');
   if(output){output.className='notification';output.textContent=(result.answer||'Không có câu trả lời.')+'\nNguồn: '+(result.providerName||'Decorex');}
   const escalation=document.getElementById('localAiEscalate');if(escalation){escalation.hidden=false;escalation.querySelector('textarea').value=result.answer||'';escalation.querySelector('input').checked=false;}
  } else {
   if(!aiLocalAnswer||!d.get('consent'))return;
   const msg=await api('/support/escalate-from-ai','POST',{consentToShareTranscript:true,selectedTranscriptSummary:String(d.get('summary')||'').trim(),relatedOrderId:aiLocalAnswer.orderId,clientMessageId:crypto.randomUUID()});
   aiLocalAnswer=null;toast('Đã gửi nội dung bạn chọn cho Tiệm.');await liveRefresh(true);
  }
 }catch(error){lerror(error);}
},true);
