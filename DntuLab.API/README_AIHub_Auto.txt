PATCH AI-HUB - đồng bộ Demo theo buổi (chỉ DEV)

Các file code được thay đổi:
- Controllers/AIHubController.cs
- Domain/Entities.cs
- wwwroot/index.html
- Migrations/20261127203000_AIHubAutoShiftFlags.cs
- Migrations/LabDbContextModelSnapshot.cs

Cách áp dụng: chỉ copy các file trên vào đường dẫn tương ứng của project đang chạy; sao lưu trước.
Chạy dotnet build, sau đó cập nhật Neon DEV bằng MỘT trong hai cách:
  A. dotnet ef database update (nếu project đang dùng EF migrations)
  B. Chạy AIHUB_AUTO_MIGRATION_DEV.sql trên Neon DEV (nếu bạn quản lý schema bằng SQL thủ công).
Không chạy cả A và B một cách tùy tiện. Nếu dùng SQL B, EF migration history không tự ghi nhận migration mới.
Khởi động lại dotnet run, Ctrl+F5, đăng nhập hub01.

Tự động check-in lúc 07:30 / 13:15; tự check-out lúc 11:25 / 17:20.
Tua ngược sẽ đảo ngược mốc tự động; nhật ký thao tác thủ công không bị xóa.
Mỗi buổi một phiên; chỉ một nút Check-in/Check-out, trạng thái đọc từ API.

LƯU Ý: Chưa chạy dotnet build vì môi trường tạo patch không có .NET SDK.
