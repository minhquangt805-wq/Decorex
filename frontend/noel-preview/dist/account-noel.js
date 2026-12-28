/* View-only Noël journal. Loaded after app/live/operations/ai-support; existing API and event handlers unchanged. */
(() => {
 const oldLayout=layout,oldWelcome=welcome;
 const chapters={
 '/account':['home','01','THE WINTER JOURNAL','Một mùa để nhớ','Những món quà đã gửi, những điều đang chờ và những lời yêu thương chưa thành hình.','winter-gifts','64% 47%','✧'],
 '/account/orders':['orders','02','THE GIFT JOURNEY','Theo dấu yêu thương','Từ mũi len đầu tiên tới khoảnh khắc món quà đến tay bạn.','winter-gift','65% 56%','↗'],
 '/account/custom':['custom','03','THE MAKER’S NOTEBOOK','Một món quà của riêng bạn','Ý tưởng, mẫu thử và từng bước để biến câu chuyện thành một món quà thủ công.','winter-workshop','70% 50%','✦'],
 '/account/wishlist':['wishlist','04','A LITTLE WISH LIST','Góc lưu giữ yêu thích','Cất lại những món quà làm bạn mỉm cười, để tìm về bất cứ lúc nào.','winter-bunny','68% 39%','♡'],
 '/account/support':['support','05','LETTERS TO THE ATELIER','Gửi một lời nhắn','Hỏi về món quà hoặc viết vài dòng cho người thợ của Decorex.','winter-workshop','75% 38%','✉'],
 '/account/membership':['membership','06','THE KEEPSAKE CLUB','Những mùa đã đi cùng nhau','Mỗi lần ghé thăm là một dấu mốc nhỏ trong câu chuyện của bạn với Decorex.','noel-footer-scene','73% 46%','❈'],
 '/account/profile':['profile','07','PERSONAL STATIONERY','Dấu ấn cá nhân','Giữ thông tin của bạn chính xác, theo cách bạn muốn.','winter-scarf','73% 55%','◇'],
 '/account/addresses':['addresses','08','THE ADDRESS BOOK','Những nơi yêu thương đến','Lưu những nơi món quà có thể ghé tới, trước khi gửi đi.','winter-village','78% 51%','⌂'],
 '/account/notifications':['notifications','09','WINTER POST','Điều mới hôm nay','Những lời nhắn và cập nhật về hành trình quà tặng của bạn.','festive-tree','65% 43%','◌'],
 '/account/after-sales':['after-sales','10','MADE WITH CARE','Tiệm vẫn ở đây','Khi có điều cần điều chỉnh, hãy mở hồ sơ để cùng tiệm tìm cách giải quyết.','winter-scarf','77% 42%','↶'],
 '/account/security':['security','11','YOUR PRIVATE JOURNAL','Giữ an toàn cho câu chuyện','Xem thông tin phiên và bảo vệ sự riêng tư của tài khoản.','winter-village','77% 65%','⊙']
 };
 const route=()=>path().split('?')[0],chapter=()=>chapters[route()]||chapters['/account'];
 const active=()=>theme==='christmas'&&role==='Customer'&&(route()==='/account'||route().startsWith('/account/'));
 const groups=[
 ['I. Những món quà',['/account','/account/orders','/account/custom','/account/wishlist','/account/large-quantity','/account/reviews']],
 ['II. Cùng Decorex',['/account/support','/account/membership','/account/notifications','/account/vouchers']],
 ['III. Của riêng bạn',['/account/profile','/account/addresses','/account/security']]
 ];
 welcome=function(title,sub){
  if(!active())return oldWelcome(title,sub);
  const [key,num,tag,headline,note,art,pos,glyph]=chapter();
  return '<section class="welcome enter journal-hero" style="--journal-art:url('+String.fromCharCode(39)+asset(art)+String.fromCharCode(39)+');--journal-art-position:'+pos+'"><div class="journal-hero-illustration" aria-hidden="true"></div><div class="journal-hero-glow" aria-hidden="true"></div><div class="journal-hero-copy"><div class="journal-titleline"><span>'+esc(tag)+'</span><i aria-hidden="true">✦</i><span>CHAPTER '+num+'</span></div><h1 class="section-title">'+title+'</h1><h2>'+esc(headline)+'</h2><p>'+esc(note)+'</p><span class="journal-api-note">'+esc(sub)+'</span></div><div class="journal-ribbonmark" aria-hidden="true"><span>DECOREX</span><strong>'+glyph+'</strong><small>ÉDITION NOËL</small></div></section>';
 };
 layout=function(content){
  if(!active())return oldLayout(content);
  const c=chapter(),name=liveUser?.fullName||'Khách Decorex',initials=name.replace(/\s*\([^)]*\)\s*$/,'').trim().split(/\s+/).slice(-2).map(x=>x[0]||'').join('').toUpperCase();
  const navMap=new Map(customerNav());
  const nav=groups.map(([label,paths])=>'<section class="journal-nav-group"><h3>'+esc(label)+'</h3><div>'+paths.filter(p=>navMap.has(p)).map(p=>'<a href="#'+p+'" class="journal-chapter-link '+(route()===p?'current':'')+'" '+(route()===p?'aria-current="page"':'')+'><i aria-hidden="true">'+(chapters[p]?.[7]||'·')+'</i><span>'+esc(navMap.get(p))+'</span></a>').join('')+'</div></section>').join('');
  return '<main id="main" class="dashboard page noel-workspace account-journal journal-'+c[0]+'" data-journal-route="'+c[0]+'"><aside class="sidebar journal-index"><div class="journal-identity"><a class="journal-return" href="#/products">← Bộ sưu tập</a><div class="profile"><div class="avatar">'+esc(initials)+'</div><div><small>NOËL / KHU VƯỜN RIÊNG</small><b>'+esc(name)+'</b></div></div><button data-action="logout" class="journal-signout">Đăng xuất ↗</button></div><nav class="journal-navigation" aria-label="Các chương tài khoản">'+nav+'</nav><div class="journal-index-edge" aria-hidden="true"><span>✦</span><i></i><span>MADE SLOWLY · GIVEN WITH LOVE</span><i></i><span>✦</span></div></aside><div class="dash-main journal-dash">'+content+'</div></main>';
 };
})();
