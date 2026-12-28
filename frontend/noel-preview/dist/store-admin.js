
/* Store management uses actual configuration, no pre-filled sample contact details. */
(() => {
const oldRoute=routeData,oldSeller=seller,oldOwner=owner,oldCustomer=customerHome;
let settingsProvinces=[],settingsWards=[],settingsLoad=0,settingsData=null,checklist=null;
const safeLink=(value)=>{try{const u=new URL(value);return u.protocol==='https:'?u.href:null}catch{return null}};
const pick=(name,items,selected='',placeholder='Chọn...')=>'<select name="'+name+'" id="'+name+'"><option value="">'+esc(placeholder)+'</option>'+items.map(x=>'<option value="'+esc(x.code)+'" '+(x.code===selected?'selected':'')+'>'+esc(x.nameVi)+'</option>').join('')+'</select>';
const cb=(label,key,checked,disabled=false)=>'<label class="radio-line"><input type="checkbox" name="'+key+'" '+(checked?'checked ':'')+(disabled?'disabled':'')+'> '+esc(label)+'</label>';
const sfield=(label,n,type='text',value='',required=false,extra='')=>wsField(label,n,type,value??'',required,extra);
const choose=(label,n,sel)=>'<div class="field"><label>'+esc(label)+'</label><select name="'+n+'"><option value="Percentage" '+(sel!=='FixedVnd'?'selected':'')+'>Phần trăm</option><option value="FixedVnd" '+(sel==='FixedVnd'?'selected':'')+'>Số tiền cố định</option></select></div>';
const priorFooter=footer;
footer=function(){let html=priorFooter(),s=fixture?.storeSettings||{},phone=String(s.contactPhone||'').trim(),email=String(s.contactEmail||'').trim(),links=[];
 if(/^[+\d][\d\s().-]{7,19}$/.test(phone))links.push('<a href="tel:'+esc(phone.replace(/[^+\d]/g,''))+'">'+esc(phone)+'</a>');
 if(/^[^\s@<>]+@[^\s@<>]+\.[^\s@<>]+$/.test(email)&&!email.endsWith('.local')&&!email.endsWith('.invalid'))links.push('<a href="mailto:'+esc(email)+'">'+esc(email)+'</a>');
 for(const [k,label] of [['zaloUrl','Zalo'],['facebookUrl','Facebook'],['instagramUrl','Instagram'],['tiktokUrl','TikTok']]){const u=safeLink(s[k]);if(u)links.push('<a href="'+esc(u)+'" rel="noopener noreferrer" target="_blank">'+esc(label)+'</a>')}
 if(links.length)html=html.replace('<p class="footer-contact-pending">Thông tin liên hệ sẽ được cập nhật sau.</p>','<div class="footer-contact">'+links.join('<br>')+'</div>');
 return html;
};
const remediation=r=>{
 if(r==='/seller/settings/integrations')return '/seller/settings';
 if(r==='/seller/catalog/new')return '/seller/products';
 if(r.startsWith('/account/addresses'))return '/account/addresses';
 if(r.startsWith('/account/profile'))return '/account/profile';
 if(r.startsWith('/owner/sellers'))return '/owner/sellers';
 if(['/seller/settings','/seller/products','/account/security','/owner/security'].includes(r))return r;
 return null;
};
function onboarding(){
 if(!checklist?.steps?.length)return '';
 return '<section class="panel"><h3>Thiết lập tài khoản</h3><p>'+checklist.steps.filter(x=>x.done).length+' / '+checklist.steps.length+' mục hoàn tất</p>'+checklist.steps.map(x=>'<div class="summary-row"><span>'+esc(x.labelVi)+'</span>'+(x.done?'<b>Đã xong</b>':remediation(x.remediationRoute)?link(remediation(x.remediationRoute),'Cập nhật','textlink'):'<span>Chưa xong</span>')+'</div>').join('')+'</section>';
}
routeData=async function(r){
 await oldRoute(r);
 if(r==='/seller/settings'&&role==='Seller'&&liveToken){
  settingsData=liveCache.workspace;settingsProvinces=await api('/localities/provinces?limit=100','GET',null,false);settingsWards=settingsData?.pickupProvinceCode&&settingsProvinces.some(p=>p.code===settingsData.pickupProvinceCode)?await api('/localities/provinces/'+encodeURIComponent(settingsData.pickupProvinceCode)+'/wards?limit=200','GET',null,false):[];
 }
 if(['/seller','/seller/settings','/account','/owner'].includes(r)&&liveToken&&liveRequire(r)===role)checklist=await api('/onboarding/checklist');
 else checklist=null;
};
function settingsPage(){
 const s=settingsData;if(!s)return liveAccount('Cấu hình tiệm','<p>Không tải được cấu hình. Vui lòng thử lại.</p>');
 const officialProvince=settingsProvinces.some(p=>p.code===s.pickupProvinceCode)?s.pickupProvinceCode:'';
 const officialWard=settingsWards.some(w=>w.code===s.pickupWardCode)?s.pickupWardCode:'';
 return liveAccount('Cấu hình tiệm',`
 ${onboarding()}
 <section class="panel"><h3>Thông tin thương hiệu và liên hệ</h3><p>Các mục liên hệ được lưu tại đây có thể được hiển thị công khai. Không nhập địa chỉ riêng vào phần liên hệ nếu không muốn công khai.</p>
 <form id="storeSettingsForm">
 <div class="core-form-grid">${sfield('Tên tiệm (VI)','storeNameVi','text',s.storeNameVi,true,'maxlength="160"')}${sfield('Tên tiệm (EN)','storeNameEn','text',s.storeNameEn,true,'maxlength="160"')}${sfield('Điện thoại liên hệ công khai','contactPhone','tel',s.contactPhone)}${sfield('Email liên hệ công khai','contactEmail','email',s.contactEmail)}${sfield('Slogan VI','taglineVi','text',s.taglineVi,false,'maxlength="200"')}${sfield('Slogan EN','taglineEn','text',s.taglineEn,false,'maxlength="200"')}${sfield('Zalo (HTTPS)','zaloUrl','url',s.zaloUrl)}${sfield('Facebook (HTTPS)','facebookUrl','url',s.facebookUrl)}${sfield('Instagram (HTTPS)','instagramUrl','url',s.instagramUrl)}${sfield('TikTok (HTTPS)','tiktokUrl','url',s.tiktokUrl)}</div>
 <h3>Địa chỉ lấy hàng (riêng tư)</h3>
 <p>Chỉ dùng nội bộ để cấu hình vận chuyển sau này. Không phải địa chỉ của khách hàng.</p>
 <div class="core-form-grid"><div class="field"><label for="pickupProvinceCode">Tỉnh / thành phố</label>${pick('pickupProvinceCode',settingsProvinces,officialProvince,'Chưa chọn tỉnh')}</div><div class="field"><label for="pickupWardCode">Phường / xã</label>${pick('pickupWardCode',settingsWards,officialWard,'Chưa chọn phường/xã')}</div>${sfield('Số nhà, đường/phố','pickupAddressLine','text',s.pickupAddressLine,false,'maxlength="240"')}</div><p id="storeWardStatus" role="status"></p>
 ${s.pickupProvinceCode&&!officialProvince?'<p class="notice">Địa chỉ cũ không còn trong danh mục chính thức. Hãy chọn lại.</p>':''}
 <h3>Điều khoản bán hàng</h3>
 <div class="core-form-grid">${sfield('Giới hạn COD (VND)','maxCodAmountVnd','number',s.maxCodAmountVnd,true,'min="0" max="50000000"')}${sfield('Giới hạn làm thêm toàn tiệm','globalBackorderCapacityLimit','number',s.globalBackorderCapacityLimit,true,'min="0" max="1000"')}
 ${choose('Cọc hàng có sẵn','catalogDepositMode',s.catalogDepositMode)}${sfield('Cọc hàng có sẵn (%)','defaultCatalogDepositPercent','number',s.defaultCatalogDepositPercent,true,'min="0" max="100"')}${sfield('Cọc cố định hàng có sẵn (VND)','defaultCatalogDepositFixedVnd','number',s.defaultCatalogDepositFixedVnd||0,true,'min="0" max="50000000"')}
 ${choose('Cọc hàng đặt làm','madeToOrderDepositMode',s.madeToOrderDepositMode)}${sfield('Cọc hàng đặt làm (%)','madeToOrderDepositPercent','number',s.madeToOrderDepositPercent,true,'min="0" max="100"')}${sfield('Cọc cố định hàng đặt làm (VND)','madeToOrderDepositFixedVnd','number',s.madeToOrderDepositFixedVnd||0,true,'min="0" max="50000000"')}${sfield('Cọc thiết kế riêng mặc định (%)','customOrderDepositPercent','number',s.customOrderDepositPercent,true,'min="0" max="100"')}</div>
 ${cb('Bật COD khi đủ điều kiện', 'codEnabled',s.codEnabled)}${cb('COD với hàng có sẵn','codAllowedForStocked',s.codAllowedForStocked)}${cb('COD với hàng đặt làm','codAllowedForMadeToOrder',s.codAllowedForMadeToOrder)}${cb('COD với thiết kế riêng','codAllowedForCustom',s.codAllowedForCustom)}${cb('Bật chương trình thành viên','loyaltyProgramEnabled',s.loyaltyProgramEnabled)}${cb('Bật trợ lý AI miễn phí khi có cấu hình được xác minh','freeAiAssistantEnabled',s.freeAiAssistantEnabled)}
 <p class="notice">Đặt mua vẫn tạm dừng cho đến khi đơn vị vận chuyển được tích hợp và xác minh. Không bật phí giao giả hoặc mua hàng thật.</p>
 <button class="btn" id="storeSettingsSave">Lưu cấu hình</button></form></section>
 <section class="panel"><h3>Trạng thái tích hợp</h3><div class="summary-row"><span>Thanh toán</span><b>${s.paymentProviderVerified?'Đã ghi nhận xác minh':'Chưa xác minh'} · ${esc(s.paymentProviderMode)}</b></div><div class="summary-row"><span>Vận chuyển</span><b>Tạm dừng / ${esc(s.shippingProviderMode)}</b></div><div class="summary-row"><span>Email</span><b>${esc(s.emailProviderMode)}</b></div><div class="summary-row"><span>Trợ lý AI</span><b>${esc(s.aiProviderMode)}</b></div><p>Thông tin xác minh không thay thế bằng chứng kết nối live. Cấu hình bảo mật do người có quyền tích hợp thực hiện, token không hiển thị ở đây.</p></section>`);
}
seller=function(){if(path()==='/seller/settings')return settingsPage();const html=oldSeller();return path()==='/seller'?html.replace('</div></main>',onboarding()+'</div></main>'):html};
owner=function(){const html=oldOwner();return path()==='/owner'?html.replace('</div></main>',onboarding()+'</div></main>'):html};
customerHome=function(){const html=oldCustomer();return html.replace('</div></main>',onboarding()+'</div></main>')};
window.addEventListener('change',async e=>{
 if(e.target.id!=='pickupProvinceCode'||path()!=='/seller/settings'||role!=='Seller')return;
 const p=e.target.value,v=++settingsLoad,ward=$('#pickupWardCode'),status=$('#storeWardStatus'),save=$('#storeSettingsSave');
 if(!ward||!save)return;ward.innerHTML='<option value="">'+(p?'Đang tải…':'Chưa chọn tỉnh')+'</option>';ward.disabled=!!p;save.disabled=!!p;settingsWards=[];if(!p)return;
 try{const rows=await api('/localities/provinces/'+encodeURIComponent(p)+'/wards?limit=200','GET',null,false);if(v!==settingsLoad||$('#pickupProvinceCode')?.value!==p)return;settingsWards=rows;ward.innerHTML='<option value="">Chọn phường/xã</option>'+rows.map(x=>'<option value="'+esc(x.code)+'">'+esc(x.nameVi)+'</option>').join('');ward.disabled=!rows.length;save.disabled=!rows.length;status.textContent=rows.length+' phường/xã.'}
 catch(e){if(v===settingsLoad){status.textContent='Không tải được phường/xã. Hãy chọn lại tỉnh.';lerror(e)}}
},true);
window.addEventListener('submit',e=>{
 const f=e.target;if(f.id!=='storeSettingsForm'||role!=='Seller'||path()!=='/seller/settings')return;
 e.preventDefault();e.stopImmediatePropagation();if(liveBusy||!settingsData)return;
 const d=new FormData(f),o=Object.fromEntries(d),s=settingsData;
 if((o.pickupProvinceCode&&!o.pickupWardCode)||(o.pickupWardCode&&!o.pickupProvinceCode))return lerror(Error('Chọn đầy đủ tỉnh và phường/xã.'));
 for(const k of ['zaloUrl','facebookUrl','instagramUrl','tiktokUrl'])if(o[k]&&!safeLink(o[k]))return lerror(Error('Liên kết mạng xã hội phải sử dụng HTTPS.'));
 const payload={...s,storeNameVi:o.storeNameVi.trim(),storeNameEn:o.storeNameEn.trim(),contactPhone:o.contactPhone.trim()||null,contactEmail:o.contactEmail.trim()||null,pickupAddressLine:o.pickupAddressLine.trim()||null,pickupProvinceCode:o.pickupProvinceCode||null,pickupWardCode:o.pickupWardCode||null,taglineVi:o.taglineVi,taglineEn:o.taglineEn,zaloUrl:o.zaloUrl,facebookUrl:o.facebookUrl,instagramUrl:o.instagramUrl,tiktokUrl:o.tiktokUrl,isStorePaused:true,manualAlternateCarrierEnabled:false,expectedSettingsVersion:s.settingsVersion};
 for(const k of ['maxCodAmountVnd','globalBackorderCapacityLimit','defaultCatalogDepositPercent','defaultCatalogDepositFixedVnd','madeToOrderDepositPercent','madeToOrderDepositFixedVnd','customOrderDepositPercent'])payload[k]=Number(o[k]);
 for(const k of ['codEnabled','codAllowedForStocked','codAllowedForMadeToOrder','codAllowedForCustom','loyaltyProgramEnabled','freeAiAssistantEnabled'])payload[k]=d.has(k);
 for(const k of ['catalogDepositMode','madeToOrderDepositMode'])payload[k]=o[k];
 liveMutate(()=>api('/store/settings','PUT',payload),async()=>{fixture.storeSettings=await api('/store/settings','GET',null,false);await liveRefresh(true);toast('Đã lưu cấu hình cửa hàng.')});
},true);
})();
