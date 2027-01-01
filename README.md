# MicroStation MCP

Kết nối Claude với MicroStation 2025 để điều khiển bản vẽ bằng tiếng Việt: vẽ, sửa, đo, thống kê, tách diện tích GPMB, tô màu thửa đất, rải cọc, in PDF.

Dự án cá nhân, **không phải sản phẩm của Bentley Systems** và không được Bentley bảo trợ. MicroStation là nhãn hiệu của Bentley Systems.

## Cài đặt

Cần Windows 64-bit, MicroStation 2025 và Claude Desktop.

1. Tải `MicroStation-2025-MCP.mcpb` trong mục [Releases](../../releases/latest).
2. Nhấp đúp file, hoặc kéo vào **Settings → Extensions** của Claude Desktop, rồi bấm **Install**.
3. Mở MicroStation và một file DGN.
4. Hỏi Claude: "Bản vẽ đang mở là file nào?"

Bộ cài chưa ký số nên Claude có thể hiện cảnh báo. Mã nguồn nằm trong `src/`, bạn có thể đọc và tự biên dịch.

## Ví dụ

- "Ranh GPMB là Level 50. Tính diện tích từng thửa trong và ngoài ranh rồi ghi lên bản vẽ."
- "Tô cam phần trong ranh, tô xanh phần ngoài ranh."
- "Thống kê diện tích theo level, xuất ra CSV."
- "Rải cọc 20 m dọc tim tuyến này, ghi lý trình."

## An toàn

- **Sao lưu file trước khi cho AI sửa.** Luôn kiểm tra lại số liệu trước khi đưa vào hồ sơ.
- Công cụ chạy trên máy bạn, nhưng dữ liệu bản vẽ mà Claude đọc sẽ được gửi tới dịch vụ AI.
- Chế độ chỉ đọc và quyền chạy mã C#/VBA/Python nằm trong cài đặt tiện ích. Chạy mã tắt theo mặc định. Bộ lọc key-in chạy mã chặn theo tên lệnh, không phải lớp cách ly.
- Nếu tiện ích không khởi động được, xem `%LOCALAPPDATA%\MicroStationMCP\error.log`.
- MicroStation và Claude phải chạy cùng mức quyền Windows.

## Tự biên dịch

Dùng trình biên dịch `csc` của Microsoft (Mono `mcs` không dùng được). Cần `Bentley.Interop.MicroStationDGN.dll` trong thư mục `Assemblies` của MicroStation. File này thuộc Bentley và không có trong kho mã.

```
csc -langversion:5 -platform:x64 -optimize+ -out:server\MstnMcp.exe -r:System.Web.Extensions.dll -r:System.Drawing.dll -r:Bentley.Interop.MicroStationDGN.dll src\*.cs
npx @anthropic-ai/mcpb pack . MicroStation-2025-MCP.mcpb
```

## Giấy phép

MIT
