
/* Actual seller catalog administration: category, variant contract, packing profile and gallery. */
(() => {
const oldPanel=opProductPanel,oldLoad=opLoadProduct,oldRoute=routeData;
let variantsFor=null,managed=[],editVariantId=null,editCategoryId=null;
const field=(label,n,type,v='',req=true,attrs='')=>wsField(label,n,type,v??'',req,attrs);
const form=(id,label,body)=>'<form id="'+id+'" class="core-work-form">'+body+'<button class="btn">'+esc(label)+'</button></form>';
const button=(label,k,id='')=>'<button type="button" class="btn small secondary" data-catalog-admin="'+esc(k)+'" data-id="'+esc(id)+'">'+esc(label)+'</button>';
const toggle=(label,k,v)=>'<label class="radio-line"><input type="checkbox" name="'+esc(k)+'" '+(v?'checked':'')+'> '+esc(label)+'</label>';
async function loadManage(){
 if(!opProduct?.id||role!=='Seller'){managed=[];variantsFor=null;return}
 variantsFor=opProduct.id;managed=await api('/catalog/products/'+opProduct.id+'/variants/manage');
}
opLoadProduct=async function(slug){await oldLoad(slug);editVariantId=null;await loadManage()};
routeData=async function(r){await oldRoute(r);if(r==='/seller/products'&&role==='Seller'&&liveToken&&opProduct){await loadManage();}else if(r!=='/seller/products'){editCategoryId=editVariantId=null;managed=[];variantsFor=null;}};
function categoryPanel(){
 const c=(fixture.categories||[]).find(x=>x.id===editCategoryId);
 return '<section class="panel"><h3>Danh mục sản phẩm</h3>'+ (fixture.categories||[]).map(x=>'<div class="summary-row"><span>'+esc(x.nameVi)+' · '+esc(x.slug)+'</span>'+button('Sửa tên','category-edit',x.id)+'</div>').join('')+
 form('catalogCategory',c?'Lưu thay đổi':'Tạo danh mục',field('Tên VI','nameVi','text',c?.nameVi||'',true,'maxlength="120"')+field('Tên EN','nameEn','text',c?.nameEn||'',true,'maxlength="120"')+(c?'<p>Mã danh mục: '+esc(c.slug)+' (giữ nguyên liên kết).</p>'+button('Hủy','category-cancel'):field('Mã đường dẫn (có thể để trống để tự tạo)','slug','text','',false,'maxlength="100" pattern="[a-z0-9-]*"')) )+'</section>';
}
function packingPanel(){
 return '<section class="panel"><h3>Quy cách đóng gói</h3><p>Quy cách được dùng khi cấu hình hãng vận chuyển. Không tạo giao hàng trong bước này.</p>'+opPacking.map(x=>'<div class="summary-row"><span>'+esc(x.name)+'</span><b>'+esc(String(x.weightGrams))+'g · '+esc([x.lengthCm,x.widthCm,x.heightCm].join(' × '))+' cm</b></div>').join('')+
 form('catalogPacking','Thêm quy cách',field('Tên','name','text','',true,'maxlength="120"')+field('Trọng lượng g','weightGrams','number','',true,'min="50" max="50000"')+field('Dài cm','lengthCm','number','',true,'min="1" max="200"')+field('Rộng cm','widthCm','number','',true,'min="1" max="200"')+field('Cao cm','heightCm','number','',true,'min="1" max="200"')+toggle('Có thể gộp kiện','canShareParcel',true))+'</section>';
}
function variantForm(m){
 const v=m.variant,mode=v.depositModeOverride||'Inherit';
 return form('catalogVariant','Lưu biến thể','<h3>Chỉnh sửa '+esc(v.sku)+'</h3><p>SKU không thay đổi để bảo toàn lịch sử đơn và kho. Thay số lượng bằng điều chỉnh tồn kho có lý do.</p>'+
 field('Tên VI','nameVi','text',v.nameVi,true,'maxlength="120"')+field('Tên EN','nameEn','text',v.nameEn,true,'maxlength="120"')+field('Giá VND','priceVnd','number',v.priceVnd,true,'min="1000" max="100000000"')+
 toggle('Đang bán biến thể','isActive',m.isActive)+toggle('Nhận đặt thêm','allowBackorder',v.allowBackorder)+field('Năng lực đặt làm','backorderCapacityLimit','number',m.backorderCapacityLimit,true,'min="0" max="1000"')+field('Thời gian làm mới (ngày)','estimatedLeadTimeDays','number',v.estimatedLeadTimeDays,true,'min="1" max="90"')+field('Ngưỡng báo sắp hết','lowStockThreshold','number',m.lowStockThreshold,true,'min="0" max="10000"')+
 opSelect('Đóng gói','packingProfileId',[['','Chưa chọn']],m.packingProfileId||'').replace('</select>',opPacking.map(x=>'<option value="'+esc(x.id)+'" '+(x.id===m.packingProfileId?'selected':'')+'>'+esc(x.name)+'</option>').join('')+'</select>')+
 '<div class="core-form-grid">'+field('Mã màu','colorCode','text',v.colorCode,false,'maxlength="64"')+field('Màu VI','colorNameVi','text',v.colorNameVi,false,'maxlength="120"')+field('Màu EN','colorNameEn','text',v.colorNameEn,false,'maxlength="120"')+field('Mã cỡ','sizeCode','text',v.sizeCode,false,'maxlength="64"')+field('Cỡ VI','sizeNameVi','text',v.sizeNameVi,false,'maxlength="120"')+field('Cỡ EN','sizeNameEn','text',v.sizeNameEn,false,'maxlength="120"')+'</div>'+
 opSelect('Chính sách cọc','depositMode',[['Inherit','Theo chính sách cửa hàng'],['Percentage','Phần trăm riêng'],['FixedPerUnit','Cọc tiền cố định mỗi sản phẩm']],mode)+field('Phần trăm cọc riêng','depositPercentOverride','number',v.depositPercentOverride??'',false,'min="0" max="100"')+field('Cọc cố định mỗi sản phẩm','depositFixedVndOverride','number',v.depositFixedVndOverride??'',false,'min="0" max="50000000"')+button('Thoát chỉnh sửa','variant-cancel'));
}
function managementPanel(){
 if(!opProduct)return '';
 const m=managed.find(x=>x.variant.id===editVariantId);
 const pics=(opProduct.images||[]).filter(x=>omMediaAllowed(x.imageUrl));
 return '<section class="panel"><h3>Thông tin chi tiết biến thể</h3>'+button('Tải lại bảng biến thể','variants-refresh',opProduct.id)+
 (variantsFor===opProduct.id?managed.map(x=>'<div class="notification"><b>'+esc(x.variant.sku)+' · '+esc(x.variant.nameVi)+'</b><p>'+money(x.variant.priceVnd)+' · '+(x.isActive?'Đang bán':'Ngừng bán mẫu')+' · Tồn vật lý '+x.onHandQty+' / Giữ '+x.reservedQty+' / Cam kết '+x.committedQty+' / Còn '+x.variant.availableStock+'</p><p>Đặt làm: '+x.backorderUsedQty+' / '+x.backorderCapacityLimit+'</p>'+button('Chỉnh sửa biến thể','variant-edit',x.variant.id)+'</div>').join(''):'<p>Chọn tải lại để xem đầy đủ trạng thái.</p>')+(m?variantForm(m):'')+
 '<h3>Quản lý ảnh gallery</h3>'+pics.map((x,i)=>'<div class="item-row"><img src="'+esc(x.imageUrl)+'" alt="'+esc(x.altTextVi||'Ảnh sản phẩm')+'" width="70"><span>'+(x.isCover?'Ảnh đại diện':'Ảnh '+(i+1))+'</span>'+(!x.isCover?button('Đặt đại diện','gallery-cover',x.id):'')+button('Gỡ ảnh khỏi gallery','gallery-remove',x.id)+'</div>').join('')+
 (!opProduct.isPublished&&pics.length?'<p>Ảnh được giữ trong dữ liệu của cửa hàng; việc gỡ ảnh không xóa tệp vật lý ngay.</p>':'')+
 button('Ngừng kinh doanh sản phẩm','discontinue',opProduct.id)+'</section>';
}
opProductPanel=function(){let html=oldPanel();return html.replaceAll('value="Synthetic inventory test"','value=""').replace('</div></main>',categoryPanel()+packingPanel()+managementPanel()+'</div></main>')};
function run(work,done){return liveMutate(work,done||(()=>liveRefresh(true)))}
async function reloadProd(){if(opProduct?.slug)await opLoadProduct(opProduct.slug);await liveRefresh(true)}
window.addEventListener('click',e=>{
 const a=e.target.closest('[data-catalog-admin]');if(!a||role!=='Seller'||path()!=='/seller/products')return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;
 const k=a.dataset.catalogAdmin,id=a.dataset.id;
 if(k==='category-edit'){editCategoryId=id;liveDraw()}
 if(k==='category-cancel'){editCategoryId=null;liveDraw()}
 if(k==='variant-edit'&&managed.some(x=>x.variant.id===id)){editVariantId=id;liveDraw()}
 if(k==='variant-cancel'){editVariantId=null;liveDraw()}
 if(k==='variants-refresh'&&opProduct)run(loadManage,()=>liveDraw());
 if(k==='discontinue'&&opProduct?.id===id&&confirm('Ngừng kinh doanh sản phẩm? Sản phẩm sẽ bị ẩn và không thể công bố lại; đơn đã có được giữ.'))run(()=>api('/catalog/products/'+id+'/discontinue','POST'),reloadProd);
 if(['gallery-cover','gallery-remove'].includes(k)&&opProduct){
  const p=opProduct,old=(p.images||[]);let images=old.filter(x=>k!=='gallery-remove'||x.id!==id).map((x,i)=>({mediaId:x.mediaId,imageUrl:x.imageUrl,altTextVi:x.altTextVi,altTextEn:x.altTextEn,displayOrder:i,isCover:k==='gallery-cover'?x.id===id:x.isCover}));
  if(k==='gallery-remove'){if(p.isPublished&&!images.length)return lerror(Error('Ẩn sản phẩm trước khi bỏ ảnh cuối cùng.'));if(!confirm('Gỡ ảnh khỏi bộ sưu tập này?'))return;}
  if(images.length&&!images.some(x=>x.isCover))images[0].isCover=true;
  run(()=>api('/catalog/products/'+p.id+'/gallery','PUT',{images}),reloadProd);
 }
},true);
window.addEventListener('submit',e=>{
 const f=e.target;if(!['catalogCategory','catalogPacking','catalogVariant'].includes(f.id)||role!=='Seller'||path()!=='/seller/products')return;
 e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;const d=new FormData(f),o=Object.fromEntries(d);
 if(f.id==='catalogCategory'){
  const c=(fixture.categories||[]).find(x=>x.id===editCategoryId),slug=c?.slug||(o.slug.trim()||opOccasionSlug(o.nameVi));if(!slug)return lerror(Error('Chọn mã danh mục hợp lệ.'));
  run(()=>api('/catalog/categories'+(c?'/'+c.id:''),c?'PUT':'POST',{slug,nameVi:o.nameVi.trim(),nameEn:o.nameEn.trim(),isActive:true}),async()=>{editCategoryId=null;await liveRefresh(true);toast('Đã lưu danh mục.')});
 }
 if(f.id==='catalogPacking')run(()=>api('/catalog/packing-profiles','POST',{name:o.name.trim(),weightGrams:Number(o.weightGrams),lengthCm:Number(o.lengthCm),widthCm:Number(o.widthCm),heightCm:Number(o.heightCm),canShareParcel:d.has('canShareParcel')}));
 if(f.id==='catalogVariant'){
  const m=managed.find(x=>x.variant.id===editVariantId);if(!m)return;
  const mode=o.depositMode==='Inherit'?null:o.depositMode;
  if(mode==='Percentage'&&o.depositPercentOverride==='')return lerror(Error('Nhập phần trăm cọc riêng hoặc chọn theo chính sách tiệm.'));
  if(mode==='FixedPerUnit'&&o.depositFixedVndOverride==='')return lerror(Error('Nhập số tiền cọc cố định hoặc chọn theo chính sách tiệm.'));
  if(!d.has('isActive')&&m.isActive&&!confirm('Ngừng bán biến thể này cho các đơn mới?'))return;
  run(()=>api('/catalog/variants/'+m.variant.id,'PUT',{expectedFingerprint:m.stateFingerprint,nameVi:o.nameVi.trim(),nameEn:o.nameEn.trim(),priceVnd:Number(o.priceVnd),allowBackorder:d.has('allowBackorder'),backorderCapacityLimit:Number(o.backorderCapacityLimit),estimatedLeadTimeDays:Number(o.estimatedLeadTimeDays),lowStockThreshold:Number(o.lowStockThreshold),packingProfileId:o.packingProfileId||null,isActive:d.has('isActive'),colorCode:o.colorCode||null,colorNameVi:o.colorNameVi||null,colorNameEn:o.colorNameEn||null,sizeCode:o.sizeCode||null,sizeNameVi:o.sizeNameVi||null,sizeNameEn:o.sizeNameEn||null,depositModeOverride:mode,depositPercentOverride:mode==='Percentage'?Number(o.depositPercentOverride):null,depositFixedVndOverride:mode==='FixedPerUnit'?Number(o.depositFixedVndOverride):null}),reloadProd);
 }
},true);
})();
