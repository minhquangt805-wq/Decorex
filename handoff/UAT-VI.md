# DECOREX NOËL — SỔ TAY KIỂM THỬ VẬN HÀNH (UAT)

> **Mục tiêu:** tự đóng vai khách vãng lai, người mua, nhân viên bán hàng và chủ cửa hàng. Bấm từng bước như người dùng thật, nhìn kết quả, rồi đổi vai để xem dữ liệu có đến đúng người hay không. Test này bổ sung cho bộ test tự động, không thay thế nó.
>
> **Phạm vi:** hệ thống chạy local với dữ liệu giả. Không kết nối bank, email thật, GHN/SPX/Viettel Post thật. Không dùng website đang host để thử. Những nghiệp vụ mua thật đang được khóa có chủ đích; không mở khóa trong môi trường A. Môi trường B có đơn mô phỏng riêng để thử đơn và hậu mãi.

## 0. Chuẩn bị (5–15 phút)

| Hạng mục | Cần có |
|---|---|
| Mã nguồn | Nhánh `feat/noel-ready-test-handover` trên [GitHub](https://github.com/minhquangt805-wq/Decorex/tree/feat/noel-ready-test-handover) |
| Công cụ | Git, .NET SDK 10, Python 3.10+, Docker Desktop đang chạy |
| Trình duyệt | Chrome, Edge hoặc Brave; DevTools để kiểm tra lỗi Console/Network |
| Dữ liệu | 280 sản phẩm giả, 256 công khai, 2.944 biến thể, 11 dịp; không dùng ảnh hoặc thông tin khách thật |
| Kết quả | Đánh dấu từng mã ca test: PASS / FAIL / BLOCKED / N/A, không ghi PASS chỉ vì đã hiện nút |

### A — cửa hàng mô phỏng có đầy đủ catalog

Mở PowerShell ở thư mục làm việc, **clone vào thư mục mới** (không ghi đè bản trước):

```powershell
git clone --branch feat/noel-ready-test-handover --single-branch https://github.com/minhquangt805-wq/Decorex.git Decorex-Noel-Ready
cd Decorex-Noel-Ready
git rev-parse --short HEAD
py -3 handoff/run-local.py
```

Đợi dòng READY, giữ nguyên terminal đang chạy. Truy cập [http://127.0.0.1:3092/](http://127.0.0.1:3092/). API health: [http://127.0.0.1:5099/health/ready](http://127.0.0.1:5099/health/ready). API trả Healthy. Nếu bản cũ chiếm cổng, dừng **chỉ** server demo cũ và Compose cũ theo [README](README.md), không xóa volume. Nếu khởi tạo thất bại, giữ logs và báo lỗi; không chạy lại tùy tiện gây trùng dữ liệu.

| Vai trò | Email demo | Mật khẩu demo |
|---|---|---|
| Guest | Không đăng nhập | — |
| Customer | customer-demo@example.invalid | NoelCustomerDemo!123 |
| Seller | seller-demo@example.invalid | NoelSellerDemo!123 |
| Owner | owner-demo@example.invalid | NoelOwnerDemo!123 |

Mở một cửa sổ thường cho Customer; dùng profile trình duyệt riêng cho Seller/Owner hoặc đăng xuất trước khi đổi vai. **Các cửa sổ ẩn danh của cùng browser có thể dùng chung phiên.** Không đổi mật khẩu tài khoản demo chính; dùng tài khoản mới để thử thay đổi, đặt lại mật khẩu, MFA và khóa tài khoản. Ghi lại slug/SKU, mã yêu cầu, mã đơn mà mình tạo, để đối chiếu giữa các vai.

## 1. Guest — người chưa đăng nhập (15–25 phút)

| ID | Thao tác | Kết quả phải thấy |
|---|---|---|
| G01 | Mở trang chủ; cuộn xuống rồi lên từ đầu đến cuối | Xe Noel và tuần lộc liền nhóm; cuộn len và dây vàng nối đúng; tiêu đề không đè nhau; không dòng rỗng kéo dài |
| G02 | Thu cửa sổ xuống ~390px, rồi thử 768px, 1440px; mở các trang chính | Không tràn ngang, ảnh không bị cắt sai, nút và chữ đọc được |
| G03 | Theo dịp → bấm Next 33 lần, lần thứ hai bấm nhanh 5 lần, chuyển Prev qua 1→11 | Đi đúng 1 dịp/lần, vòng 11→1→2 không kẹt, không nhảy 6→10 |
| G04 | Bấm thẻ dịp bất kỳ; mở, đóng bằng X/Esc nếu hỗ trợ, rồi mở lại | Thẻ nhấc lên, trả đúng vị trí, không giật hoặc chồng hình; chú thích và nút xem quà nằm trong thẻ |
| G05 | Bấm “Xem quà cho dịp này” từ ít nhất 3 dịp | Vào đúng danh sách có tag đã chọn, Back quay lại được |
| G06 | Bấm ba món trong cửa sổ quà trang chủ | Mở đúng từng sản phẩm. Chưa có doanh số thật thì hiện gợi ý, không ghi Top giả |
| G07 | Bộ sưu tập: tìm chữ có dấu/không dấu, chọn category, dịp, giá, màu/cỡ nếu có; xóa bộ lọc | Kết quả đúng điều kiện, số lượng phù hợp; không có lỗi khi 0 kết quả |
| G08 | Sắp giá tăng rồi giảm; chuyển trang | Cùng dựa trên giá hiển thị, không lặp/mất sản phẩm |
| G09 | Chọn sản phẩm có sẵn, đổi biến thể còn/hết, tăng số lượng qua tồn | Chọn mặc định mẫu còn hàng khi có; giá/tồn cập nhật; hết mẫu thì không thêm vượt khả năng |
| G10 | Thêm 2 món vào giỏ chưa đăng nhập; sửa SL, chọn/bỏ chọn, tải lại trang | Giỏ khách vẫn giữ dữ liệu và lựa chọn; không bắt đăng nhập chỉ để lưu giỏ |
| G11 | Bấm theo dõi biến thể hoặc Đăng nhập để mua của món còn hàng | Đi tới đăng nhập, giữ đúng biến thể/số lượng/ý định. Đặt hàng thật vẫn bị khóa |
| G12 | Thử link Giao hàng, Chính sách, Liên hệ, Câu chuyện, quay lại | Đúng trang/đúng nội dung; không dùng thông tin liên hệ bịa; phần chưa cấu hình phải nói rõ |
| G13 | Gõ trực tiếp `#/seller`, `#/owner`, `#/account` khi chưa đăng nhập | Không thấy dữ liệu riêng; chuyển đăng nhập hoặc từ chối đúng quyền |

## 2. Customer — tài khoản, giỏ và yêu cầu (25–40 phút)

### 2A. Danh tính và địa chỉ

| ID | Thao tác | Kết quả phải thấy |
|---|---|---|
| C01 | Đăng ký một email thử chưa tồn tại, nhập 2 mật khẩu khác nhau; sửa khớp và đồng ý chính sách | Không chấp nhận mismatch; trường bắt buộc; chỉ khi hợp lệ mới đến OTP |
| C02 | Nhập OTP sai, sau đó mã hiển thị trên local simulation; thử resend ngay | Sai bị từ chối, đúng xác minh; giới hạn resend rõ. Không có mail thật |
| C03 | Thử quên mật khẩu với **tài khoản vừa tạo**; OTP sai rồi đúng; nhập mật khẩu xác nhận không khớp rồi sửa | Mật khẩu cũ không đăng nhập được, mật khẩu mới đăng nhập được; challenge không còn |
| C04 | Đăng nhập Customer demo; refresh, đăng xuất và refresh | Phiên tồn tại qua refresh; logout không tự trở lại tài khoản |
| C05 | Tài khoản → Địa chỉ (`#/account/addresses`); tạo địa chỉ thử: tên người nhận, điện thoại giả, tỉnh/thành, xã/phường | Có đủ 34 tỉnh/thành, chọn tỉnh trước thì xã/phường mới đúng danh sách; không tự chọn bừa |
| C06 | Tìm xã/phường có dấu/không dấu; đổi tỉnh, chọn lại xã; để trống trường bắt buộc | Xã cũ bị xóa khi đổi tỉnh; không lưu địa chỉ thiếu hoặc sai địa phương |
| C07 | Lưu 2 địa chỉ, chọn mặc định, sửa tên/số nhà, refresh rồi xóa địa chỉ thử | Thay đổi lưu thật, mặc định nhất quán; không lộ địa chỉ của tài khoản khác |
| C08 | Trong trang bảo mật của tài khoản thử, thử đổi mật khẩu, MFA/Authenticator, mã khôi phục, thu hồi phiên nếu có thiết bị thứ hai | Hành động nhạy cảm có xác minh; thu hồi đúng phiên; không mất quyền tài khoản demo chính |
| C09 | Dùng tài khoản mới rỗng để thử đóng tài khoản; nhập cụm xác nhận sai rồi đúng | Sai không đóng; đúng thu hồi phiên, không thể đăng nhập lại. Không đóng tài khoản demo |

### 2B. Mua sắm (giữ cửa hàng paused)

| ID | Thao tác | Kết quả phải thấy |
|---|---|---|
| C10 | Từ Guest có giỏ, đăng nhập Customer; kiểm tra món đã chọn và số lượng | Giỏ hợp nhất không nhân đôi, không thêm hàng ẩn, quay lại đúng trang |
| C11 | Thêm hàng khi đã login; tăng/giảm/xóa; refresh | API lưu thay đổi thật; giỏ khác với khách vãng lai nếu chưa hợp nhất |
| C12 | Chọn 1 trong 2 món; đi checkout, thêm địa chỉ từ checkout; quay về | Đúng món đã chọn, địa chỉ mới hiện đúng; không chọn toàn giỏ thay cho 1 món |
| C13 | Thử chọn mua hoặc thanh toán | Báo rõ vận chuyển/mở bán chưa sẵn sàng; **không tạo đơn hoặc QR thật** |
| C14 | Theo dõi đúng biến thể; xem Yêu thích; bỏ theo dõi | Chỉ đúng biến thể được lưu và bỏ; reload vẫn đúng |
| C15 | Mở thông báo và đọc một mục/nhiều mục (nếu có); click link | Trạng thái đọc lưu; vào đúng tài nguyên. Không có dữ liệu thì empty state rõ |
| C16 | Xem Hội viên, bảng tuần/tháng và voucher | Bảng tuần chỉ xem; quyền lợi xếp hạng nhất tháng có kỳ hạn tháng kế tiếp; không tự cấp voucher khi chưa đủ điều kiện |

### 2C. Luồng liên vai (lưu mã để Seller tiếp tục)

| ID | Thao tác Customer | Kết quả phải thấy |
|---|---|---|
| C17 | Đặt thiết kế riêng (`#/custom-design`): mô tả quà, số lượng, ảnh thử không PII; gửi yêu cầu | Có mã yêu cầu, dữ liệu/ảnh lưu; người ngoài không mở được ảnh riêng |
| C18 | Vào tài khoản → yêu cầu thiết kế; gửi tin nhắn và ảnh bổ sung | Đúng cuộc hội thoại, tin nhắn xuất hiện sau tải lại |
| C19 | Mở hỗ trợ; gửi câu hỏi và ảnh thử | Seller nhìn được đúng thread; người mua khác không đọc được |
| C20 | Chọn sản phẩm/biến thể; gửi yêu cầu số lượng lớn nếu có nút | SKU và số lượng đúng, yêu cầu xuất hiện trong khu quản lý; chưa tạo đơn thật |
| C21 | Sau S06/S07, đổi lại Customer: xem báo giá/thiết kế, thử yêu cầu sửa rồi chấp nhận bản phù hợp | Chỉ chấp nhận đúng phiên bản mới nhất; rõ giá và cọc đã thống nhất. Checkout chỉ món báo giá, vẫn khóa mua thật |
| C22 | Gõ đường dẫn Seller/Owner khi login Customer | Không thấy chức năng và dữ liệu quản trị; từ chối cả API nếu thao tác không đủ quyền |

## 3. Seller — vận hành cửa hàng (25–40 phút)

Đăng xuất Customer rồi đăng nhập Seller. Dùng danh mục, sản phẩm nháp và voucher mang tiền tố **UAT-** để dễ nhận diện; không sửa/xóa mọi sản phẩm seed vì sẽ làm lệch mốc 256.

| ID | Thao tác | Kết quả phải thấy |
|---|---|---|
| S01 | Mở dashboard/tổng quan, hộp thư, sản phẩm, đơn, thiết kế, marketing, cài đặt | Các mục đúng quyền, không có nút chết; dữ liệu trống được diễn giải rõ |
| S02 | Cài đặt cửa hàng (`#/seller/settings`): nhập liên hệ giả, thời gian chuẩn bị, địa chỉ lấy hàng đầy đủ | Lưu/refresh đúng. Địa chỉ lấy hàng riêng không bị xuất ra giao diện công khai; chưa cấu hình carrier thật |
| S03 | Sản phẩm (`#/seller/products`): tạo/sửa danh mục thử; tạo sản phẩm nháp; nhập tên, giá, ảnh, biến thể | Seller thấy nháp; Guest không thấy nháp ngay cả khi gõ slug. Ảnh nháp trực tiếp Guest bị 404 hoặc từ chối |
| S04 | Sửa giá, trạng thái tồn, SKU, giới hạn đặt thêm của biến thể thử; nhập sai giá/SL | Giá và tồn cập nhật đúng, không chấp nhận số âm/vượt hạn; khách không thể mua tùy ý |
| S05 | Tạo/chỉnh một dịp mới, gắn nhiều tag hiện có và tag mới vào sản phẩm, lưu, lọc ở Guest | Tag chỉnh được, không mất các tag còn lại. Chỉ công bố nếu đáp ứng điều kiện; nếu không hãy ghi lý do. Khôi phục trạng thái nháp sau thử |
| S06 | Thiết kế (`#/seller/custom`): mở mã C17, trả lời, đính ảnh thử, tạo thiết kế mới; sau Customer duyệt mới gửi báo giá | Đúng khách/yêu cầu; có phiên bản, không gửi báo giá sai/đã lỗi thời; không lộ ảnh ra công khai |
| S07 | Tìm yêu cầu số lượng lớn C20; báo giá theo đúng SKU/SL, thay đổi phiên bản nếu cần | Đúng khách thấy báo giá, chỉ phiên bản mới nhất được chấp nhận |
| S08 | Hộp thư (`#/seller/inbox`): mở câu hỏi C19, phản hồi/ảnh thử rồi đổi Customer đọc | Phản hồi vào đúng thread và chỉ người có quyền thấy |
| S09 | Marketing (`#/seller/marketing`): tạo voucher thử có thời hạn tương lai, giới hạn, mức giảm; thử ngày/số giảm bất hợp lệ; vô hiệu | Voucher chưa đến ngày không xuất hiện cho Guest; sai bị chặn; vô hiệu thực sự, không cấp ưu đãi quá phạm vi |
| S10 | Tạo FAQ/CMS nháp, mở Guest; publish có chủ đích trong local, kiểm tra Guest; unpublish | Nháp không lộ; publish hiện nội dung, unpublish ẩn; không ghi template vào trang thật |
| S11 | Cấu hình phần thưởng xếp hạng tháng ở mức thử | Chỉ hạng nhất tháng đủ điều kiện; không cấp thưởng tuần/nhiều tháng. Không tự tạo doanh số |
| S12 | Gõ trực tiếp khu Owner (quản trị tài khoản/kiểm toán) | Seller không dùng được quyền riêng Owner |
| S13 | Kiểm tra danh sách đơn, thanh toán, đổi trả | Dữ liệu trống đúng vì chưa có đơn ở môi trường A. Sang B để thử nghiệp vụ có đơn, không mở bán A |

## 4. Owner — chủ hệ thống (10–20 phút)

Đăng xuất đúng cách, đăng nhập Owner. Không giả định Owner có mọi quyền Seller.

| ID | Thao tác | Kết quả phải thấy |
|---|---|---|
| O01 | Mở tổng quan (`#/owner`), doanh thu, audit, người bán | Chỉ số ban đầu phản ánh dữ liệu mô phỏng, không dựng doanh thu giả |
| O02 | Người bán (`#/owner/sellers`): xem danh sách, thử tạo lời mời cho email test riêng; kiểm tra trạng thái, hủy lời mời chưa dùng nếu UI hỗ trợ | Lời mời có trạng thái rõ, không tạo Seller đang hoạt động chỉ nhờ tự đăng ký; không sử dụng email thật |
| O03 | Xem/chỉnh chính sách (`#/owner/policies`): chỉ tạo phiên bản thử hợp lệ, không thay chính sách thật | Phiên bản/lịch sử/hiệu lực rõ, khách không chấp nhận vô hình |
| O04 | Audit (`#/owner/audit`): tìm thao tác đã thực hiện ở phần Seller/Owner | Mốc và đối tượng đúng; dữ liệu nhạy cảm không lộ |
| O05 | Thử vào quản lý giá/tồn/cọc, hộp thư riêng của Seller hoặc dữ liệu khách | Phải chặn quyền. Owner giám sát, **không** thay Seller quản lý giá/tồn/cọc hay xem nội dung riêng không được phép |

## 5. B — role-play đơn hàng, đánh giá, hoàn tiền (30–45 phút)

**Không dùng A để tạo đơn thật.** QA này khởi tạo một DB mới tên ngẫu nhiên, chứa đơn đã giao, đơn chờ thanh toán và một khoản chuyển khoản giả. Chỉ hoạt động qua localhost alternate port. Có thể chạy song song A vì khác API/UI/db; cần Compose PostgreSQL demo đang chạy. Mở terminal thứ hai trong cùng clone:

```powershell
py -3 handoff/run-order-qa.py --pg-port 55441 --manual
```

Giữ terminal qua dòng `READY MANUAL, SIMULATION ONLY` và mở [http://127.0.0.1:13092/](http://127.0.0.1:13092/). Ghi mã **delivered order**, **pending order**, **unmatched receipt** in ra; không nhầm với môi trường A.

| Vai | Email seed B | Mật khẩu |
|---|---|---|
| Customer 1 (người mua) | customer1@decorex.local | DevPassword@123 |
| Customer 2 (người không mua) | customer2@decorex.local | DevPassword@123 |
| Seller | seller@decorex.local | DevPassword@123 |

| ID | Vai / thao tác | Kết quả phải thấy |
|---|---|---|
| B01 | Customer 1 → Chi tiết đơn đã giao theo mã terminal | Đúng sản phẩm, trạng thái, tiền và lịch sử. Không có menu “Hậu mãi” riêng, hỗ trợ ngay trong chi tiết đơn |
| B02 | Customer 1 gửi khiếu nại cùng ảnh thử và yêu cầu đổi hàng cùng mã đơn | Hai yêu cầu xuất hiện đúng đơn; reload không biến mất; không tự cấp tiền hoàn hoặc tạo đơn mới |
| B03 | Customer 1 chọn sản phẩm của đơn đã giao, gửi đánh giá + ảnh thử; vào đánh giá của mình, bổ sung lần 1 rồi thử lần 2 | Chỉ người mua đủ điều kiện được đánh giá; đánh giá xuất hiện đúng sản phẩm; giới hạn bổ sung đúng |
| B04 | Customer 2 vào sản phẩm, thử trang chi tiết đơn Customer 1; thử đánh giá | Không thể coi đơn hoặc đánh giá khi chưa mua; nếu báo cáo review thì ghi nhận đúng và không hiển thị danh tính riêng |
| B05 | Seller → xử lý đổi trả (`#/seller/after-sales`): chọn đúng case B02, tìm sản phẩm/biến thể đổi, đề xuất phương án | Lưu đúng case/biến thể/phiên bản; không tự duyệt phía Customer hoặc trừ tồn sai |
| B06 | Customer 1 mở lại đơn, xem đề xuất đổi, chấp nhận/từ chối theo trường hợp | Chỉ thao tác được ở đúng trạng thái; Seller thấy quyết định. Giao vận thay thế thật vẫn bị giữ |
| B07 | Seller → Thanh toán (`#/seller/payments`), tìm khoản mô phỏng bằng mã unmatched receipt; tìm **đúng mã đơn pending**, xác nhận bằng bằng chứng mô phỏng | Khoản thuộc đúng đơn/nghĩa vụ; không ghép nhầm mã. Bấm lại không ghi hai khoản. Không chuyển tiền thật |
| B08 | Customer 1 quay lại đơn pending đã nhận một phần tiền; gửi yêu cầu hủy | Thao tác lưu đúng đơn và trạng thái. Không hiển thị đã hoàn nếu Seller chưa xử lý |
| B09 | Seller xử lý hủy trong workspace; thử duyệt không đủ điều kiện và sau đó duyệt hợp lệ | Chặn sai trạng thái; trả lại tồn đúng, tính hoàn phần đã ghi nhận; không hoàn trùng |
| B10 | Seller làm bước hoàn tiền **mô phỏng** với chứng cứ, quay lại Customer 1 xem lịch sử | Số tiền và trạng thái khớp chứng cứ; không có chuyển khoản thật |
| B11 | Seller xử lý báo cáo/kiểm duyệt review; Guest mở sản phẩm và ảnh đã ẩn | Ảnh đã ẩn không còn public; nội dung và quyền tác giả đúng; không lộ đơn/PII |
| B12 | Reload từng trang, đổi hai vai, tìm mã đơn sai hoặc không có, thử bấm trùng thao tác | Không chuyển trạng thái bất hợp lệ, không mất dữ liệu, không xử lý hai lần |
| B13 | Trang homepage B: kiểm tra ranking chỉ có doanh số hợp lệ | Đơn demo mô phỏng không phải bằng chứng bán thật; không gán số lượng giả cho môi trường A |

Lưu ý: tùy trạng thái, nút xử lý có thể chỉ mở sau bước trước. Nếu không xuất hiện, ghi trạng thái đơn/case và lý do; không tự chỉnh DB để “qua test”. Ctrl+C terminal B chỉ dừng QA mới, giữ DB riêng để đối chiếu lỗi.

## 6. Chạy test tự động sau khi test tay

Sau khi đã giữ bằng chứng, dừng launcher A/B bằng Ctrl+C. Docker demo còn chạy để dùng DB test riêng.

```powershell
$env:DECOREX_TEST_CONNECTION = "Host=127.0.0.1;Port=55441;Database=decorex_test;Username=postgres;Password=postgres_dev_only"
dotnet test Decorex.slnx -c Release
```

Kỳ vọng baseline lúc bàn giao: **141/141 backend**. Không trộn `decorex_test` với `decorex_noel_handoff` hoặc DB order QA. Nếu dùng CLI test browser, đặt đường dẫn Chromium đang cài trên máy, ví dụ:

```powershell
$env:DECOREX_CHROMIUM_PATH = "C:\Program Files\Google\Chrome\Application\chrome.exe"
py -3 handoff/run-local.py --smoke
```

Dùng đường dẫn thực của Edge/Chrome/Brave trên máy. Smoke chạy cả test handoff và hoạt ảnh (baseline **17 + 14 = 31**). Nếu kho đã bị thay đổi do test tay, smoke có thể không còn đúng baseline; **không xóa dữ liệu để ép pass**. Dùng môi trường synthetic fresh riêng theo README khi cần. Lượt `--verify-full` chứa test ghi dữ liệu demo, chỉ dùng database test đã xác minh. Nếu chỉ chạy backend mà browser fail, không kết luận toàn bộ app PASS. Luồng B có thể tự động kiểm thử bằng `py -3 handoff/run-order-qa.py --pg-port 55441` (không `--manual`; với Chromium path đã đặt).

## 7. Mẫu báo lỗi cho nhóm

| Ô cần điền | Ví dụ |
|---|---|
| ID / mức độ | C06 / P1 |
| Commit / môi trường | SHA từ git; A hoặc B; Windows/Chrome; 390px |
| Vai trò | Customer (tài khoản giả) |
| Link / sản phẩm / case | `#/account/addresses`, tên tỉnh và xã đã chọn |
| Các bước | 1. Chọn tỉnh X; 2. Chọn xã Y; 3. Đổi sang tỉnh Z; 4. Bấm lưu |
| Mong đợi | Xã cũ bị xóa, chưa chọn xã mới thì nút lưu bị chặn |
| Thực tế | Nếu sai: vẫn lưu xã Y của tỉnh X |
| Bằng chứng | Screenshot/Console/Network status; che OTP, token, cookie, dữ liệu thật |
| Tần suất | Luôn xảy ra / thi thoảng / 1 lần (thử 3 lần) |

**Mức độ:** P0 = lộ dữ liệu/chéo quyền, tiền/tồn sai, tạo giao dịch trùng; P1 = luồng chính không hoàn thành hoặc dữ liệu không lưu; P2 = giao diện/animation, lỗi nhỏ không cản luồng. Ghi rõ các bước **BLOCKED** vì vận chuyển thật đang khóa hoặc thiếu dữ liệu seed; không gọi đó là lỗi nếu hệ thống chặn đúng. Nếu phát hiện P0, dừng thao tác tương ứng, gửi bằng chứng, không tìm cách vượt quyền.

### Tổng hợp cuối

- Guest: ___ PASS / ___ FAIL / ___ BLOCKED
- Customer: ___ PASS / ___ FAIL / ___ BLOCKED
- Seller: ___ PASS / ___ FAIL / ___ BLOCKED
- Owner: ___ PASS / ___ FAIL / ___ BLOCKED
- Đơn hàng mô phỏng: ___ PASS / ___ FAIL / ___ BLOCKED
- P0/P1: ___ ; commit: ___ ; test tự động: ___

Không bật mở bán, không deploy, không đổi main. Gửi kết quả cho Quang và nhóm. Luồng production vận chuyển + SePay Live/SMTP thực, dữ liệu cửa hàng và các điều kiện mở bán vẫn phải xác minh riêng trước khi khách thật sử dụng.
