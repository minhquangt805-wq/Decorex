#!/usr/bin/env python3
"""Populate a fresh isolated paused shop with artificial product rows; optional reviewed external bundle."""
import argparse,hashlib,json,os,pathlib,re,urllib.request,urllib.error,uuid
if not __debug__:raise RuntimeError('Do not use Python -O')
p=argparse.ArgumentParser();p.add_argument('--bundle',type=pathlib.Path,help='Optional separately authorized portable DecorexStageCatalog-v1 directory (not in Git)');a=p.parse_args()
root=pathlib.Path(__file__).resolve().parents[1];runtime=root/'handoff/.runtime';cfg=json.loads((runtime/'local.json').read_text());assert cfg['apiPort'] in (5099,15199);base=f"http://127.0.0.1:{cfg['apiPort']}"
opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
class ApiError(Exception):
 def __init__(self,status):self.status=status;super().__init__(f'HTTP {status}; no automatic mutation retry')
def req(route,method='GET',body=None,token=None,ctype=None,raw=False):
 assert route.startswith('/api/v1/') or route=='/health/ready'
 h={};data=None
 if token:h['Authorization']='Bearer '+token
 if body is not None:h['Content-Type']=ctype or 'application/json';data=body if ctype else json.dumps(body,ensure_ascii=False).encode()
 try:
  with opener.open(urllib.request.Request(base+route,data=data,headers=h,method=method),timeout=45) as r:
   b=r.read();return (b,r.headers.get('Content-Type')) if raw else json.loads(b) if b else None
 except urllib.error.HTTPError as e:raise ApiError(e.code) from None
def login(email,pw):return req('/api/v1/auth/login','POST',{'email':email,'password':pw,'issueCookie':False})
def sha(b):return hashlib.sha256(b).hexdigest()
cats=[('hoa-len','Hoa len','Crochet flowers','winter-sunflower.webp'),('thu-bong','Thú bông','Crochet plush','winter-bunny.webp'),('khan','Khăn len','Crochet scarf','winter-scarf.webp'),('qua-tang','Quà tặng','Gifts','winter-gift.webp'),('trang-tri','Trang trí','Decor','festive-tree.webp'),('phu-kien','Phụ kiện','Accessories','winter-gift.webp'),('tui-len','Túi len','Crochet bags','winter-gift.webp'),('khac','Khác','Other','winter-gift.webp')]
occs=[('graduation','Tốt nghiệp','Graduation'),('dating','Hẹn hò','Dating'),('birthday','Sinh nhật','Birthday'),('women','Ngày Phụ nữ','Women’s Day'),('ngay-nha-giao','Ngày Nhà giáo','Teachers’ Day'),('giang-sinh','Giáng sinh','Christmas'),('self-decor','Tự thưởng & trang trí','Self & decor'),('valentine','Valentine','Valentine'),('tet','Tết','Lunar New Year'),('cuoi-hoi','Cưới hỏi','Wedding'),('ngay-cua-me','Ngày của Mẹ','Mother’s Day')]
assets=root/'frontend/noel-preview/dist/assets'
if a.bundle:
 bundle=a.bundle.resolve();assert bundle.is_dir();checks={}
 for line in (bundle/'SHA256SUMS').read_text().splitlines():
  digest,name=line.split('  ',1);assert re.fullmatch('[0-9a-f]{64}',digest) and (name=='catalog.json' or re.fullmatch(r'images/[a-f0-9]{16}\.(jpg|jpeg|png|webp)',name));f=bundle/name;assert f.resolve().is_relative_to(bundle) and f.is_file() and not f.is_symlink() and sha(f.read_bytes())==digest and name not in checks;checks[name]=digest
 m=json.loads((bundle/'catalog.json').read_text());assert m['format']=='DecorexStageCatalog-v1';products=m['products'];categories=m['categories'];occasions=m['occasions'];identity=checks['catalog.json'];cover_root=bundle
 assert len(products)==280 and sum(len(x['variants']) for x in products)==2944
 assert all(not x['publicationAllowed'] or (not x['semanticHold'] and x['cover']['file'] in checks and x['cover']['sha256']==checks[x['cover']['file']]) for x in products)
else:
 categories=[dict(slug=s,nameVi=v,nameEn=e) for s,v,e,_ in cats];occasions=[dict(slug=s,nameVi=v,nameEn=e) for s,v,e in occs];products=[]
 for i in range(280):
  slug=f'demo-artificial-{i+1:03d}';cat=cats[i%8];photo=cat[3];n=11 if i<144 else 10
  variants=[dict(sku=f'DEMO-{i+1:03d}-{j+1:02d}',nameVi=f'Mẫu thử {j+1}',nameEn=f'Demo variant {j+1}',priceVnd=35000+(i%47)*7000+j*3000,onHandQty=(j+1 if i%4!=0 and j%3!=0 else 0)) for j in range(n)]
  products.append(dict(sourceProductId=slug,slug=slug,nameVi=f'Mẫu thử · {cat[1]} {i+1:03d}',nameEn=f'DEMO · {cat[2]} {i+1:03d}',descriptionVi='Dữ liệu tổng hợp để kiểm thử phần mềm; không phải hàng hóa, giá bán hoặc tồn kho thật.',descriptionEn='Artificial software-test data; not real products, price offers or stock.',categorySlug=cat[0],occasionSlugs=[occs[i%11][0],occs[(i+3)%11][0]],variants=variants,publicationAllowed=i<256,cover=dict(file=photo,sha256=sha((assets/photo).read_bytes())) if i<256 else None))
 identity=sha(json.dumps(products,sort_keys=True).encode());cover_root=assets
assert len({x['slug'] for x in products})==len(products) and len({v['sku'] for x in products for v in x['variants']})==sum(len(x['variants']) for x in products)
owner=login('owner-demo@example.invalid','NoelOwnerDemo!123');assert owner['user']['roles']==['Owner'];ot=owner['accessToken']
try:seller=login('seller-demo@example.invalid','NoelSellerDemo!123')
except ApiError as e:
 if e.status!=401:raise
 invite=req('/api/v1/owner/sellers/invite','POST',{'email':'seller-demo@example.invalid','fullName':'Demo Seller'},ot);seller=req('/api/v1/auth/accept-seller-invitation','POST',{'email':'seller-demo@example.invalid','token':invite['invitationToken'],'password':'NoelSellerDemo!123'})
assert seller['user']['roles']==['Seller'];token=seller['accessToken']
try:customer=login('customer-demo@example.invalid','NoelCustomerDemo!123')
except ApiError as e:
 if e.status!=401:raise
 pol=req('/api/v1/policies/registration');r=req('/api/v1/auth/register','POST',{'email':'customer-demo@example.invalid','password':'NoelCustomerDemo!123','fullName':'Demo Customer','acceptedPolicies':[{'slug':x['slug'],'versionNumber':x['versionNumber']} for x in pol]})
 customer=req('/api/v1/auth/verify-email','POST',{'email':'customer-demo@example.invalid','code':r['devVerificationOtp'],'issueCookie':False})
assert customer['user']['roles']==['Customer']
s=req('/api/v1/store/settings',token=token)
if not s['storeNameVi']:
 pr=next(x for x in req('/api/v1/localities/provinces') if 'Thái Nguyên' in x['nameVi']);ward=req('/api/v1/localities/provinces/'+pr['code']+'/wards')[0]
 s=req('/api/v1/store/settings','PUT',{'storeNameVi':'DecoreX — Bản thử ngoại tuyến','storeNameEn':'DecoreX — Local demo','contactPhone':None,'contactEmail':None,'pickupAddressLine':'Địa chỉ giả lập, không giao hàng','pickupProvinceCode':pr['code'],'pickupWardCode':ward['code'],'isStorePaused':True,'codEnabled':False,'maxCodAmountVnd':0,'defaultCatalogDepositPercent':0,'madeToOrderDepositPercent':0,'customOrderDepositPercent':0,'globalBackorderCapacityLimit':0,'manualAlternateCarrierEnabled':False,'loyaltyProgramEnabled':False,'freeAiAssistantEnabled':False,'codAllowedForStocked':False,'codAllowedForMadeToOrder':False,'codAllowedForCustom':False,'taglineVi':'Dữ liệu thử nghiệm — chưa nhận đơn','taglineEn':'Demo data — no orders'},token)
assert s['storeNameEn']=='DecoreX — Local demo' and s['isStorePaused'] and not s['paymentProviderVerified'] and not s['shippingProviderVerified']
progresspath=runtime/'import-progress.json'
progress=json.loads(progresspath.read_text()) if progresspath.exists() else {'identity':identity,'products':{}}
assert progress['identity']==identity,'A different dataset was already imported; use fresh local database'
def checkpoint():
 tmp=progresspath.with_suffix('.tmp');tmp.write_text(json.dumps(progress));tmp.replace(progresspath)
def taxonomy(route,rows,extra=lambda i:{}):
 existing={x['slug']:x for x in req(route,token=token)};assert set(existing)<={x['slug'] for x in rows}
 result={}
 for i,x in enumerate(rows):
  y=existing.get(x['slug']) or req(route,'POST',{k:x[k] for k in ('slug','nameVi','nameEn')}|{'isActive':True}|extra(i),token)
  assert y['nameVi']==x['nameVi'] and y['nameEn']==x['nameEn'];result[x['slug']]=y['id']
 return result
catids=taxonomy('/api/v1/catalog/categories',categories);occids=taxonomy('/api/v1/catalog/occasions',occasions,lambda i:{'displayOrder':i+1})
def upload(c,pid):
 f=cover_root/c['file'];payload=f.read_bytes();assert sha(payload)==c['sha256'];ctype='image/webp' if payload[:4]==b'RIFF' and payload[8:12]==b'WEBP' else 'image/png' if payload[:8]==b'\x89PNG\r\n\x1a\n' else 'image/jpeg' if payload[:3]==b'\xff\xd8\xff' else None;assert ctype
 b='decorex'+uuid.uuid4().hex;parts=[f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode() for k,v in {'scope':'PublicCatalog','relatedEntityId':pid}.items()];parts.append(f'--{b}\r\nContent-Disposition: form-data; name="file"; filename="{f.name}"\r\nContent-Type: {ctype}\r\n\r\n'.encode()+payload+f'\r\n--{b}--\r\n'.encode());r=req('/api/v1/media','POST',b''.join(parts),token,f'multipart/form-data; boundary={b}');assert r['scope']=='PublicCatalog' and r['relatedEntityId']==pid;return r
published=0
for i,x in enumerate(products,1):
 route='/api/v1/catalog/products/'+x['slug'];ids=[occids[o] for o in x['occasionSlugs']];variants=[{k:v[k] for k in ('sku','nameVi','nameEn','priceVnd','onHandQty')}|dict(allowBackorder=False,backorderCapacityLimit=0,estimatedLeadTimeDays=1,packingProfileId=None,colorCode=None,sizeCode=None) for v in x['variants']]
 payload=dict(slug=x['slug'],nameVi=x['nameVi'],nameEn=x['nameEn'],descriptionVi=x['descriptionVi'],descriptionEn=x['descriptionEn'] or x['descriptionVi'],categoryId=catids[x['categorySlug']],occasionId=ids[0] if ids else None,occasionIds=ids,kind='Stocked',isPublished=False,variants=variants)
 try:actual=req(route,token=token)
 except ApiError as e:
  if e.status!=404:raise
  req('/api/v1/catalog/products','POST',payload,token);actual=req(route,token=token)
 assert actual['nameVi']==x['nameVi'] and actual['category']['id']==payload['categoryId'] and set(o['id'] for o in actual['occasions'])==set(ids)
 bysku={v['sku']:v for v in actual['variants']};assert len(bysku)==len(variants) and all(bysku[v['sku']]['priceVnd']==v['priceVnd'] and bysku[v['sku']]['availableStock']==v['onHandQty'] for v in variants)
 pid=actual['id'];entry=progress['products'].setdefault(x['slug'],{'productId':pid});assert entry['productId']==pid;checkpoint()
 if x['publicationAllowed']:
  c=x['cover']
  if not entry.get('mediaId'):
   assert not actual['isPublished'] and not actual['images'];r=upload(c,pid);entry.update(mediaId=r['id'],downloadUrl=r['downloadUrl']);checkpoint()
  # Staged catalog media is Seller-only until the product is published and the gallery is attached.
  assert sha(req(entry['downloadUrl'],token=token,raw=True)[0])==c['sha256']
  if not actual['images']:
   req('/api/v1/catalog/products/'+pid+'/gallery','PUT',{'images':[{'mediaId':entry['mediaId'],'imageUrl':entry['downloadUrl'],'altTextVi':x['nameVi'],'altTextEn':x['nameEn'],'displayOrder':0,'isCover':True}]},token)
  if not actual['isPublished']:req('/api/v1/catalog/products/'+pid+'/publish','POST',{},token)
  public=req(route);assert public['isPublished'] and public['primaryImageUrl']==entry['downloadUrl']
  assert sha(req(entry['downloadUrl'],raw=True)[0])==c['sha256'];published+=1
 else:assert not actual['isPublished']
 if i%25==0 or i==len(products):print(f'Verified {i}/{len(products)} products',flush=True)
assert req('/api/v1/catalog/products?pageSize=1',token=token)['totalCount']==len(products)
assert req('/api/v1/catalog/products?pageSize=1')['totalCount']==published and len(req('/api/v1/catalog/occasions'))==len(occasions)
assert req('/api/v1/store/settings',token=token)['isStorePaused']
print(f'READY: {published} public demo products / {len(products)} Seller products, {sum(len(x["variants"]) for x in products)} variants, {len(occasions)} occasions. Store paused; simulation only.')
