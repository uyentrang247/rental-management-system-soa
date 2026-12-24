# OTP, quên mật khẩu và email nhắc thanh toán

## Hiện có

- Đăng nhập có thể yêu cầu mã OTP 6 chữ số qua email sau khi kiểm tra mật khẩu. Mã hết hạn sau 5 phút, dùng một lần, tối đa 5 lần nhập sai. Tính năng mặc định tắt cho đến khi SMTP và email tài khoản được chuẩn bị.
- Trang **Quên mật khẩu** gửi mã 6 chữ số. Form đặt lại dùng email, mã và mật khẩu mới. Hệ thống không tiết lộ email có tài khoản hay không. Khi đổi thành công, refresh token cũ bị thu hồi.
- Email cấp tài khoản chỉ gửi tên đăng nhập và đường dẫn tự thiết lập mật khẩu; không gửi mật khẩu khởi tạo.
- Chủ trọ gửi email nhắc thanh toán thủ công từ danh sách hóa đơn. Nội dung gồm số tiền còn phải trả, hạn thanh toán, thông tin chuyển khoản và ảnh VietQR. Không gửi cho hóa đơn đã thanh toán hoặc hóa đơn ngoài quyền sở hữu. Người gửi chọn email trên hợp đồng hoặc chủ động nhập email khác và xác nhận địa chỉ trước khi gửi.
- Nếu chưa cấu hình SMTP, thư nhắc hóa đơn chỉ được lưu ở nhật ký với trạng thái **Chỉ lưu local**; không được coi là đã gửi.

## Dùng Brevo Free cho cả Auth và Billing

Có thể dùng Resend SMTP thay Brevo mà không đổi mã: `Smtp:Host=smtp.resend.com`, `Smtp:Port=587`, `Smtp:User=resend`, `Smtp:Password` là API key Resend. Để thử với `onboarding@resend.dev`, chỉ gửi tới email đăng ký Resend; muốn gửi cho khách thuê khác cần xác minh domain riêng và đổi `Smtp:From`. Giữ `Auth:RequireEmailOtp=false` cho đến khi tài khoản đăng nhập có email nhận được thư.

Brevo hỗ trợ SMTP relay ở `smtp-relay.brevo.com`, cổng `587`. Gói Free hiện cho phép 300 email/ngày. Cần xác minh địa chỉ người gửi hoặc domain trong Brevo. Dùng **SMTP key**, không dùng API key hay mật khẩu đăng nhập Brevo.

Hai service dùng chung `UserSecretsId` để đọc cấu hình local khi chạy `Development`. Trong Rider, mở **User Secrets** của project `services/billing-service` rồi nhập:

```json
{
  "Smtp": {
    "Host": "smtp-relay.brevo.com",
    "Port": "587",
    "From": "dia-chi-gui-da-xac-minh@example.com",
    "User": "SMTP_LOGIN_TREN_BREVO",
    "Password": "SMTP_KEY_CUA_BAN"
  },
  "Auth": {
    "RequireEmailOtp": true
  }
}
```

Không ghi SMTP key vào `appsettings.json` hoặc commit lên Git. Khi chạy ngoài `Development`, đặt các biến môi trường `Smtp__Host`, `Smtp__Port`, `Smtp__From`, `Smtp__User`, `Smtp__Password`, `Auth__RequireEmailOtp` và `FrontendUrl` (URL công khai của giao diện) ở máy chủ.

**Trước khi bật OTP:** bảo đảm tài khoản cần đăng nhập có email thật nhận thư được. Tài khoản demo `@rentalsystem.local` không thể nhận OTP. Giữ `RequireEmailOtp=false`, tạo một tài khoản quản trị có email thật và thử đăng nhập, sau đó mới bật OTP. Gửi thử một hóa đơn chưa thanh toán bằng nút **Gửi nhắc nợ** và kiểm tra nhật ký hiển thị **Đã gửi**. Một số ứng dụng mail chặn ảnh bên ngoài; email vẫn ghi số tài khoản, số tiền và nội dung chuyển khoản để khách thanh toán.

Đổi hoặc đặt lại mật khẩu sẽ làm các JWT cũ không còn hợp lệ, nên người dùng cần đăng nhập lại. Khi nâng cấp database cũ, phiên đăng nhập cũ cũng sẽ hết hiệu lực một lần.

Hiện thao tác nhắc hóa đơn do chủ trọ bấm từng hóa đơn. Lịch gửi tự động trước hạn thanh toán sẽ bổ sung sau khi đã kiểm chứng gửi thủ công và giới hạn email.

Nguồn: [Brevo Free 300 email/ngày](https://www.brevo.com/products/transactional-email/), [thiết lập SMTP Brevo](https://help.brevo.com/hc/en-us/articles/7924908994450-Send-transactional-emails-using-Brevo-SMTP).
