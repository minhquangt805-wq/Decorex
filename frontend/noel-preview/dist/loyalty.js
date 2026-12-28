/* Monthly ranking reward, no permanent carryover; weekly standings are information only. */
(()=>{
const priorRoute=routeData,priorMembership=membership,priorSeller=seller,priorReset=resetOperational;
let period='Monthly',myRank=null,rule=null;
resetOperational=function(){period='Monthly';myRank=rule=null;return priorReset()};
async function loadRank(){[liveCache.leaderboard,myRank]=await Promise.all([api('/leaderboard/v2?period='+period,'GET',null,false),api('/leaderboard/v2/my-rank?period='+period)])}
routeData=async function(r){await priorRoute(r);if(r==='/account/membership'&&role==='Customer')await loadRank();if(r==='/seller/marketing'&&role==='Seller')rule=await api('/seller/leaderboard/reward-rules');};
membership=function(){
 let html=priorMembership();
 if(!myRank)return html;
 return html.replace('<h3>Bảng xếp hạng tham khảo</h3>','<h3>Bảng xếp hạng tham khảo</h3><div class="button-row"><button class="btn small '+(period==='Monthly'?'':'secondary')+'" data-loyalty="period" data-period="Monthly">Theo tháng</button><button class="btn small '+(period==='Weekly'?'':'secondary')+'" data-loyalty="period" data-period="Weekly">Theo tuần</button></div><p>Vị trí của bạn: '+esc(myRank.rankPosition??'Chưa xếp hạng')+' · '+esc(myRank.periodKey)+'</p><p>'+ (period==='Weekly'?'Bảng tuần chỉ để tham khảo.':myRank.rewardGranted?'Phần thưởng đã được ghi nhận trong ví ưu đãi.':myRank.eligibleForReward?'Đang ở hạng đầu đủ chi tiêu; quyền lợi chỉ xác định sau khi chốt tháng và có quy tắc thưởng.':'Chưa đứng đầu tháng.')+'</p>');
};
seller=function(){let h=priorSeller();if(path()!=='/seller/marketing')return h;
 return h.replace('</div></main>','<section class="panel"><h3>Phần thưởng hạng nhất tháng</h3><p>Chỉ hạng 1 tháng được thưởng khi tháng đã chốt. Ví riêng, tối đa một lần và hết hiệu lực chậm nhất cuối tháng kế tiếp; bảng tuần không phát thưởng.</p><form id="loyaltyRewardRule">'+opSelect('Loại giảm','discountType',[['FixedVnd','Số tiền'],['Percentage','Phần trăm']],rule?.discountType||'FixedVnd')+wsField('Giá trị','discountValue','number',rule?.discountValue??'',true,'min="1" max="50000000"')+wsField('Mức giảm tối đa (tùy chọn)','maxDiscountVnd','number',rule?.maxDiscountVnd??'',false,'min="1"')+wsField('Tiền hàng tối thiểu','minOrderSubtotalVnd','number',rule?.minOrderSubtotalVnd??0,true,'min="0" max="100000000"')+wsField('Số ngày hiệu lực tối đa (còn bị giới hạn bởi cuối tháng kế tiếp)','validDays','number',rule?.validDays??30,true,'min="1" max="31"')+'<label class="radio-line"><input type="checkbox" name="active" '+(rule?.isActive?'checked':'')+'> Bật thưởng hạng nhất tháng</label><button class="btn">Lưu quy tắc thưởng</button></form></section></div></main>');
};
window.addEventListener('click',e=>{const a=e.target.closest('[data-loyalty=period]');if(!a||role!=='Customer'||path()!=='/account/membership')return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy||!['Weekly','Monthly'].includes(a.dataset.period))return;period=a.dataset.period;liveMutate(loadRank,()=>liveDraw())},true);
window.addEventListener('submit',e=>{
 const f=e.target;if(f.id!=='loyaltyRewardRule'||role!=='Seller')return;e.preventDefault();e.stopImmediatePropagation();if(liveBusy)return;const d=new FormData(f),o=Object.fromEntries(d);
 if(o.discountType==='Percentage'&&Number(o.discountValue)>100)return lerror(Error('Phần trăm giảm không quá 100.'));
 if(d.has('active')&&!confirm('Bật quy tắc thưởng hạng nhất tháng theo các điều kiện vừa nhập?'))return;
 liveMutate(()=>api('/seller/leaderboard/reward-rules','PUT',{periodType:'Monthly',rankPosition:1,discountType:o.discountType,discountValue:Number(o.discountValue),maxDiscountVnd:o.maxDiscountVnd?Number(o.maxDiscountVnd):null,minOrderSubtotalVnd:Number(o.minOrderSubtotalVnd),validDays:Number(o.validDays),isActive:d.has('active')}),r=>{rule=r;liveDraw();toast('Đã lưu quy tắc thưởng tháng.')});
},true);
})();
