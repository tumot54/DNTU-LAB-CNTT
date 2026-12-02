using System.Data;
using System.Security.Claims;
using DntuLab.Api.Data;
using DntuLab.Api.Domain;
using DntuLab.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DntuLab.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "AIHUB_SUPERVISOR,QL")]
public class AIHubController : ControllerBase
{

    // Quản lý xem lịch sử phiên trực AI-HUB, không trộn vào lịch giảng viên.
    [HttpGet("nhat-ky")]
    [Authorize(Roles = "QL,AIHUB_SUPERVISOR")]
    public async Task<IActionResult> GetNhatKy(CancellationToken cancellationToken)
    {
        var query = _context.NhatKyTrucAIHubs.AsNoTracking();
        if (!User.IsInRole("QL"))
        {
            if (!TryGetUserId(out var userId)) return Unauthorized();
            query = query.Where(x => x.NguoiDungId == userId);
        }
        var data = await query.OrderByDescending(x => x.ThoiGianCheckIn)
            .Select(x => new { x.Id, x.NguoiDungId, x.ThoiGianCheckIn, x.ThoiGianCheckOut })
            .ToListAsync(cancellationToken);
        return Ok(new { success = true, count = data.Count, data });
    }

    private static readonly TimeOnly SangBatDau = new(7, 0);
    private static readonly TimeOnly SangKetThuc = new(10, 55);
    private static readonly TimeOnly ChieuBatDau = new(12, 45);
    private static readonly TimeOnly ChieuKetThuc = new(16, 50);

    private readonly LabDbContext _context;
    private readonly IWebHostEnvironment _environment;

    public AIHubController(
        LabDbContext context,
        IWebHostEnvironment environment)
    {
        _context = context;
        _environment = environment;
    }

    // Đồng bộ theo thời gian Demo; chỉ đảo ngược những mốc do hệ thống tự tạo.
    // Check-in: sau giờ bắt đầu 30 phút. Check-out: sau giờ kết thúc 30 phút.
    [HttpPost("tu-dong-checkin-checkout")]
    [Authorize(Roles = "AIHUB_SUPERVISOR")]
    public async Task<IActionResult> DongBoTuDong(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new { success = false, message = "Không xác định được tài khoản." });

        var now = DemoClock.GetNow(Request, _environment);
        var ngay = DateOnly.FromDateTime(now);
        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _context.ChangeTracker.Clear();
            await using var tx = await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);

            // Chỉ xử lý ngày Demo hiện tại. Không xóa nhật ký thủ công hoặc ngày khác.
            var startDay = ngay.ToDateTime(TimeOnly.MinValue);
            var endDay = startDay.AddDays(1);
            // Khi Demo Clock sang ngày mới, tự đóng các phiên còn mở của những ngày trước.
            // Thời điểm đóng dùng đúng mốc auto Check-out của ca, không dùng giờ hiện tại
            // và không sửa bất kỳ phiên nào đã có Check-out thủ công/tự động.
            var oldOpenRows = await _context.NhatKyTrucAIHubs
                .Where(x => x.NguoiDungId == userId &&
                    x.ThoiGianCheckIn < startDay &&
                    x.ThoiGianCheckOut == null)
                .OrderBy(x => x.ThoiGianCheckIn)
                .ToListAsync(cancellationToken);

            var changed = 0;
            foreach (var oldRow in oldOpenRows)
            {
                var oldDate = DateOnly.FromDateTime(oldRow.ThoiGianCheckIn);
                var oldTime = TimeOnly.FromDateTime(oldRow.ThoiGianCheckIn);
                var oldShiftEnd = oldTime >= ChieuBatDau.AddMinutes(-30)
                    ? ChieuKetThuc
                    : SangKetThuc;

                oldRow.ThoiGianCheckOut = oldDate.ToDateTime(oldShiftEnd.AddMinutes(30));
                oldRow.CheckOutTuDong = true;
                changed++;
            }

            var rows = await _context.NhatKyTrucAIHubs
                .Where(x => x.NguoiDungId == userId &&
                    x.ThoiGianCheckIn >= startDay && x.ThoiGianCheckIn < endDay)
                .OrderBy(x => x.ThoiGianCheckIn)
                .ToListAsync(cancellationToken);

            foreach (var (start, end) in new[] {
                (SangBatDau, SangKetThuc), (ChieuBatDau, ChieuKetThuc) })
            {
                var startAt = ngay.ToDateTime(start);
                var endAt = ngay.ToDateTime(end);
                var autoInAt = startAt.AddMinutes(30);
                var autoOutAt = endAt.AddMinutes(30);
                var row = rows.FirstOrDefault(x =>
                    x.ThoiGianCheckIn >= startAt.AddMinutes(-30) &&
                    x.ThoiGianCheckIn < autoOutAt);

                // Demo Clock là timeline mô phỏng: tua về trước mốc Check-in
                // thì chỉ hoàn tác phiên do hệ thống tự Check-in, không đảo ngược thao tác thủ công.
                if (row != null && row.CheckInTuDong && now < row.ThoiGianCheckIn)
                {
                    _context.NhatKyTrucAIHubs.Remove(row);
                    rows.Remove(row);
                    row = null;
                    changed++;
                }

                // Tua về trước mốc Check-out tự động thì mở lại phiên; Check-out thủ công
                // được giữ nguyên, không tự đảo ngược khi tua Demo Clock.
                if (row != null && row.CheckOutTuDong && row.ThoiGianCheckOut.HasValue &&
                    now < row.ThoiGianCheckOut.Value)
                {
                    row.ThoiGianCheckOut = null;
                    row.CheckOutTuDong = false;
                    changed++;
                }

                if (now < autoInAt)
                    continue;

                if (row == null)
                {
                    // Chỉ phiên đang mở cùng ngày mới chặn tạo phiên tự động.
                    var hasOpenSameDay = rows.Any(x => x.ThoiGianCheckOut == null);
                    if (hasOpenSameDay) continue;

                    row = new NhatKyTrucAIHub {
                        NguoiDungId = userId,
                        ThoiGianCheckIn = autoInAt,
                        CheckInTuDong = true
                    };
                    _context.NhatKyTrucAIHubs.Add(row);
                    rows.Add(row);
                    changed++;
                }

                if (now >= autoOutAt && row.ThoiGianCheckOut == null)
                {
                    row.ThoiGianCheckOut = autoOutAt;
                    row.CheckOutTuDong = true;
                    changed++;
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return Ok(new { success = true, changed, date = ngay.ToString("yyyy-MM-dd"),
                time = now.ToString("HH:mm") });
        });
    }

    // Trả về phiên đang mở của tài khoản phụ trách AI-HUB.
    [HttpGet("phien-truc")]
    [Authorize(Roles = "AIHUB_SUPERVISOR")]
    public async Task<IActionResult> GetPhienTruc(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new { success = false, message = "Không xác định được tài khoản." });

        var now = DemoClock.GetNow(Request, _environment);
        var ngay = DateOnly.FromDateTime(now);
        var gio = TimeOnly.FromDateTime(now);
        var isAfternoon = gio >= new TimeOnly(12, 15);
        var shiftStart = isAfternoon ? ChieuBatDau : SangBatDau;
        var shiftEnd = isAfternoon ? ChieuKetThuc : SangKetThuc;
        var from = ngay.ToDateTime(shiftStart.AddMinutes(-30));
        var to = ngay.ToDateTime(shiftEnd.AddMinutes(30));

        // Trả cả phiên đã Check-out của đúng ngày/buổi đang được chọn,
        // không lấy phiên mở ở ngày khác hoặc buổi khác.
        var phien = await _context.NhatKyTrucAIHubs
            .AsNoTracking()
            .Where(x => x.NguoiDungId == userId &&
                        x.ThoiGianCheckIn >= from &&
                        x.ThoiGianCheckIn < to)
            .OrderByDescending(x => x.ThoiGianCheckIn)
            .Select(x => new
            {
                x.Id,
                x.NguoiDungId,
                x.ThoiGianCheckIn,
                x.ThoiGianCheckOut,
                x.CheckInTuDong,
                x.CheckOutTuDong
            })
            .FirstOrDefaultAsync(cancellationToken);

        return Ok(new { success = true, data = phien });
    }

    // Mỗi ngày cho phép một phiên sáng và một phiên chiều.
    // Thời gian được lấy từ DemoClock để đồng bộ với cơ chế giờ Demo hiện tại.
    [HttpPost("check-in")]
    [Authorize(Roles = "AIHUB_SUPERVISOR")]
    public async Task<IActionResult> CheckIn(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new { success = false, message = "Không xác định được tài khoản." });

        var thoiDiem = DemoClock.GetNow(Request, _environment);
        var thoiGian = TimeOnly.FromDateTime(thoiDiem);

        if (!TryGetKhungBuoi(thoiGian, out var batDauBuoi, out var ketThucBuoi, out var tenBuoi))
        {
            return BadRequest(new
            {
                success = false,
                message = "Chỉ Check-in thủ công trong khoảng 30 phút trước đến trước 30 phút sau giờ bắt đầu: sáng 07:00, chiều 12:45."
            });
        }

        var ngay = DateOnly.FromDateTime(thoiDiem);
        var mocBatDau = ngay.ToDateTime(batDauBuoi);
        var mocKetThuc = ngay.ToDateTime(ketThucBuoi);

        var strategy = _context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _context.ChangeTracker.Clear();

            // Serializable giúp hai yêu cầu Check-in đồng thời không cùng tạo
            // hai phiên cho một buổi trong cùng ngày.
            await using var transaction = await _context.Database
                .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var ngayBatDau = ngay.ToDateTime(TimeOnly.MinValue);
            var ngayKetThuc = ngayBatDau.AddDays(1);
            var phienDangMo = await _context.NhatKyTrucAIHubs
                .FirstOrDefaultAsync(
                    x => x.NguoiDungId == userId &&
                         x.ThoiGianCheckIn >= ngayBatDau &&
                         x.ThoiGianCheckIn < ngayKetThuc &&
                         x.ThoiGianCheckOut == null,
                    cancellationToken);

            if (phienDangMo != null)
            {
                return Conflict(new
                {
                    success = false,
                    message = "Bạn vẫn còn một phiên trực chưa Check-out. Vui lòng Check-out phiên hiện tại trước."
                });
            }

            var daCoPhienTrongBuoi = await _context.NhatKyTrucAIHubs
                .AnyAsync(
                    x => x.NguoiDungId == userId
                         && x.ThoiGianCheckIn >= mocBatDau.AddMinutes(-30)
                         && x.ThoiGianCheckIn < mocKetThuc,
                    cancellationToken);

            if (daCoPhienTrongBuoi)
            {
                return Conflict(new
                {
                    success = false,
                    message = $"Bạn đã có phiên trực {tenBuoi} trong ngày {ngay:dd/MM/yyyy}. Mỗi buổi chỉ được Check-in một lần."
                });
            }

            var phien = new NhatKyTrucAIHub
            {
                NguoiDungId = userId,
                ThoiGianCheckIn = thoiDiem,
                CheckInTuDong = false
            };

            _context.NhatKyTrucAIHubs.Add(phien);
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Ok(new
            {
                success = true,
                message = $"Check-in phiên trực {tenBuoi} thành công.",
                data = new
                {
                    phien.Id,
                    phien.NguoiDungId,
                    phien.ThoiGianCheckIn,
                    phien.ThoiGianCheckOut
                }
            });
        });
    }

    // Check-out đóng phiên đang mở; không tự động đóng Ticket hoặc phiên khác.
    [HttpPost("check-out")]
    [Authorize(Roles = "AIHUB_SUPERVISOR")]
    public async Task<IActionResult> CheckOut(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new { success = false, message = "Không xác định được tài khoản." });

        var thoiDiem = DemoClock.GetNow(Request, _environment);
        var strategy = _context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            _context.ChangeTracker.Clear();

            await using var transaction = await _context.Database
                .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

            var ngay = DateOnly.FromDateTime(thoiDiem);
            var gio = TimeOnly.FromDateTime(thoiDiem);
            var isAfternoon = gio >= new TimeOnly(12, 15);
            var shiftStart = isAfternoon ? ChieuBatDau : SangBatDau;
            var shiftEnd = isAfternoon ? ChieuKetThuc : SangKetThuc;
            var from = ngay.ToDateTime(shiftStart.AddMinutes(-30));
            var to = ngay.ToDateTime(shiftEnd.AddMinutes(30));

            var phien = await _context.NhatKyTrucAIHubs
                .Where(x => x.NguoiDungId == userId &&
                            x.ThoiGianCheckIn >= from &&
                            x.ThoiGianCheckIn < to &&
                            x.ThoiGianCheckOut == null)
                .OrderByDescending(x => x.ThoiGianCheckIn)
                .FirstOrDefaultAsync(cancellationToken);

            if (phien == null)
            {
                return Conflict(new
                {
                    success = false,
                    message = "Không tìm thấy phiên trực đang mở. Vui lòng Check-in trước."
                });
            }

            if (thoiDiem < phien.ThoiGianCheckIn)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Thời gian Check-out không được trước thời gian Check-in."
                });
            }

            phien.ThoiGianCheckOut = thoiDiem;
            phien.CheckOutTuDong = false;
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Ok(new
            {
                success = true,
                message = "Check-out phiên trực thành công.",
                data = new
                {
                    phien.Id,
                    phien.NguoiDungId,
                    phien.ThoiGianCheckIn,
                    phien.ThoiGianCheckOut
                }
            });
        });
    }

    private static bool TryGetKhungBuoi(
        TimeOnly gio,
        out TimeOnly batDau,
        out TimeOnly ketThuc,
        out string tenBuoi)
    {
        if (gio >= SangBatDau.AddMinutes(-30) && gio < SangBatDau.AddMinutes(30))
        {
            batDau = SangBatDau;
            ketThuc = SangKetThuc;
            tenBuoi = "buổi sáng";
            return true;
        }

        if (gio >= ChieuBatDau.AddMinutes(-30) && gio < ChieuBatDau.AddMinutes(30))
        {
            batDau = ChieuBatDau;
            ketThuc = ChieuKetThuc;
            tenBuoi = "buổi chiều";
            return true;
        }

        batDau = default;
        ketThuc = default;
        tenBuoi = string.Empty;
        return false;
    }

    private bool TryGetUserId(out int userId)
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out userId);
    }
}
