
using System.Security.Claims;
using DntuLab.Api.Data;
using DntuLab.Api.Domain;
using DntuLab.Api.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DntuLab.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "KTV,QL,GV,AIHUB_SUPERVISOR")]
public class TicketController : ControllerBase
{
    private readonly LabDbContext _context;

    public TicketController(LabDbContext context)
    {
        _context = context;
    }

    // Phân loại màu ban đầu theo nội dung Ticket để không đánh dấu mọi sự cố là Hỏng.
    // Thiếu linh kiện thông thường/hỏng nhẹ vẫn có thể sử dụng: Đang bảo trì (vàng).
    // Hỏng rõ ràng hoặc thiếu bộ phận thiết yếu khiến không thể vận hành: Hỏng (đỏ).
    private static string GetInitialDeviceStatus(string? loaiLoi, string? ghiChu)
    {
        var text = $"{loaiLoi} {ghiChu}".Trim().ToLowerInvariant();

        var usableIndicators = new[]
        {
            "hỏng nhẹ", "hư hỏng nhẹ", "vẫn hoạt động", "vẫn sử dụng",
            "sử dụng tạm", "thiếu linh kiện", "thiếu phụ kiện",
            "chờ bổ sung linh kiện", "chờ thay thế linh kiện"
        };

        var criticalIndicators = new[]
        {
            "không thể sử dụng", "không sử dụng được", "không hoạt động",
            "ngừng hoạt động", "không lên nguồn", "không khởi động",
            "không thể vận hành", "thiếu linh kiện quan trọng",
            "thiếu bộ phận bắt buộc", "thiếu dây nguồn", "thiếu nguồn điện",
            "thiếu adapter", "thiếu bộ sạc", "thiếu pin", "thiếu động cơ",
            "thiếu bộ điều khiển", "bị cháy", "rò điện", "chập điện",
            "mất an toàn", "nguy hiểm", "vỡ màn hình"
        };

        // Tình huống không thể sử dụng luôn ưu tiên đỏ, kể cả có chữ thiếu linh kiện.
        if (criticalIndicators.Any(text.Contains))
            return TrangThaiThietBi.Hong;

        // Có bằng chứng rõ vẫn dùng được hoặc chỉ thiếu linh kiện thông thường: vàng.
        if (usableIndicators.Any(text.Contains))
            return TrangThaiThietBi.DangBaoTri;

        // Ticket ghi nhận hỏng/hư hỏng mà không có dấu hiệu giảm nhẹ: đỏ.
        if (text.Contains("hỏng") || text.Contains("hư hỏng") || text.Contains("bị hư"))
            return TrangThaiThietBi.Hong;

        // Giữ hành vi an toàn cũ cho loại sự cố không đủ thông tin: đỏ.
        return TrangThaiThietBi.Hong;
    }

    // Giang vien chi xem Ticket thuoc phong dang thao tac; KTV/QL co the xem tuong tu.
    [HttpGet("phong/{maPhong}")]
    [Authorize(Roles = "GV,KTV,QL,AIHUB_SUPERVISOR")]
    public async Task<IActionResult> GetByRoom(string maPhong)
    {
        if (string.IsNullOrWhiteSpace(maPhong))
            return BadRequest(new { success = false, message = "Mã phòng không hợp lệ." });

        var room = maPhong.Trim().ToUpperInvariant();

        var roomQuery = _context.Tickets
            .AsNoTracking()
            .Where(x => x.ThietBi.MaPhong == room);

        // Giang vien/KTV chi xem Ticket dang xu ly; lich su da khac phuc chi danh cho QL.
        if (!User.IsInRole(Roles.QL))
            roomQuery = roomQuery.Where(x => x.TrangThai != TrangThaiTicket.DaKhacPhuc);

        var roomRows = await roomQuery
            .OrderByDescending(x => x.ThoiGianTao)
            .ThenByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.MaTicket,
                x.ThietBiId,
                MaThietBi = x.ThietBi.MaThietBi,
                TenThietBi = x.ThietBi.Ten,
                MaPhong = x.ThietBi.MaPhong,
                TenNguoiBao = x.NguoiBao.HoTen,
                x.LoaiLoi,
                x.GhiChu,
                x.NguoiBaoId,
                x.ThoiGianTao,
                x.TrangThai,
                x.KtvXuLyId,
                x.ThoiGianCapNhat,
                x.ThoiGianHoanTat,
                DaSuDungQuyenHoanTac = x.DaSuDungQuyenHoanTac,
                CoTheHoanTac = !x.DaSuDungQuyenHoanTac && x.TrangThai == TrangThaiTicket.ChoXuLy
            })
            .ToListAsync();

        // Mot thiet bi chi hien mot Ticket dang mo; neu du lieu cu co trung, lay Ticket moi nhat.
        var tickets = User.IsInRole(Roles.QL)
            ? roomRows
            : roomRows.GroupBy(x => x.ThietBiId).Select(g => g.First()).ToList();

        return Ok(new { success = true, count = tickets.Count, data = tickets });
    }

    [HttpGet]
    [Authorize(Roles = "KTV,QL")]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? trangThai = null)
    {
        // Đồng bộ ngược các trạng thái thiết bị đã tồn tại trước khi có cơ chế tự tạo Ticket.
        // Thiết bị Hỏng -> Ticket Chờ xử lý; Đang bảo trì -> Ticket Đang sửa chữa.
        // Chỉ tạo mới khi chưa có Ticket đang mở, tránh trùng lặp.
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdValue, out var nguoiBaoId)) return Unauthorized();

        var devicesCanSync = await _context.ThietBis
            .Where(d => d.TrangThai == TrangThaiThietBi.Hong ||
                        d.TrangThai == TrangThaiThietBi.DangBaoTri)
            .ToListAsync();

        // Thiết bị xanh/Sẵn sàng không nằm trong Kanban đang xử lý.
        // Nếu còn Ticket mở do dữ liệu cũ, đóng Ticket để trạng thái nhất quán.
        var readyDeviceCodes = await _context.ThietBis
            .Where(d => d.TrangThai == TrangThaiThietBi.SanSang)
            .Select(d => d.Id)
            .ToListAsync();
        var staleOpenTickets = await _context.Tickets
            .Where(t => readyDeviceCodes.Contains(t.ThietBiId) && t.TrangThai != TrangThaiTicket.DaKhacPhuc)
            .ToListAsync();
        foreach (var staleTicket in staleOpenTickets)
        {
            staleTicket.TrangThai = TrangThaiTicket.DaKhacPhuc;
            staleTicket.ThoiGianHoanTat ??= DateTime.Now;
            staleTicket.ThoiGianCapNhat = DateTime.Now;
        }

        foreach (var device in devicesCanSync)
        {
            var targetStatus = device.TrangThai == TrangThaiThietBi.Hong
                ? TrangThaiTicket.ChoXuLy
                : TrangThaiTicket.DangSuaChua;

            var openTicket = await _context.Tickets
                .Where(t => t.ThietBiId == device.Id && t.TrangThai != TrangThaiTicket.DaKhacPhuc)
                .OrderByDescending(t => t.ThoiGianTao)
                .FirstOrDefaultAsync();

            if (openTicket == null)
            {
                _context.Tickets.Add(new TicketSuCo
                {
                    ThietBiId = device.Id,
                    LoaiLoi = device.TrangThai == TrangThaiThietBi.Hong ? "Thiết bị hỏng" : "Bảo trì thiết bị",
                    GhiChu = "Ticket được hệ thống đồng bộ từ trạng thái thiết bị đã có.",
                    NguoiBaoId = nguoiBaoId,
                    ThoiGianTao = DateTime.Now,
                    TrangThai = targetStatus,
                    KtvXuLyId = targetStatus == TrangThaiTicket.DangSuaChua ? nguoiBaoId : null,
                    ThoiGianCapNhat = targetStatus == TrangThaiTicket.DangSuaChua ? DateTime.Now : null
                });
            }
            else if (openTicket.TrangThai != TrangThaiTicket.BaoCaoCapTren)
            {
                openTicket.TrangThai = targetStatus;
                if (targetStatus == TrangThaiTicket.DangSuaChua)
                {
                    openTicket.KtvXuLyId ??= nguoiBaoId;
                    openTicket.ThoiGianCapNhat ??= DateTime.Now;
                }
                else
                {
                    openTicket.KtvXuLyId = null;
                }
            }
        }

        if (devicesCanSync.Count > 0 || staleOpenTickets.Count > 0)
            await _context.SaveChangesAsync();

        var query = _context.Tickets
            .AsNoTracking()
            .AsQueryable();

        // KTV chi can Ticket dang xu ly; lich su Ticket da khac phuc chi danh cho QL.
        if (!User.IsInRole(Roles.QL))
            query = query.Where(x => x.TrangThai != TrangThaiTicket.DaKhacPhuc);

        if (!string.IsNullOrWhiteSpace(trangThai))
        {
            query = query.Where(x => x.TrangThai == trangThai);
        }

        var tickets = await query
            .OrderByDescending(x => x.ThoiGianTao)
            .Select(x => new
            {
                x.Id,
                x.MaTicket,
                x.ThietBiId,
                MaThietBi = x.ThietBi.MaThietBi,
                TenThietBi = x.ThietBi.Ten,
                MaPhong = x.ThietBi.MaPhong,
                TenNguoiBao = x.NguoiBao.HoTen,
                x.LoaiLoi,
                x.GhiChu,
                x.NguoiBaoId,
                x.ThoiGianTao,
                x.TrangThai,
                x.KtvXuLyId,
                x.ThoiGianCapNhat,
                x.ThoiGianHoanTat,
                DaSuDungQuyenHoanTac = x.DaSuDungQuyenHoanTac,
                CoTheHoanTac = !x.DaSuDungQuyenHoanTac && x.TrangThai == TrangThaiTicket.ChoXuLy
            })
            .ToListAsync();

        return Ok(new
        {
            success = true,
            count = tickets.Count,
            data = tickets
        });
    }

    [HttpPost]
    [Authorize(Roles = "KTV,QL,GV,AIHUB_SUPERVISOR")]
    public async Task<IActionResult> Tao(
        [FromBody] TaoTicketRequest request)
    {
        var userIdValue = User.FindFirstValue(
            ClaimTypes.NameIdentifier);

        if (!int.TryParse(userIdValue, out var nguoiBaoId))
        {
            return Unauthorized(new
            {
                success = false,
                message = "Không xác định được tài khoản đăng nhập."
            });
        }

        var thietBi = await _context.ThietBis
            .FirstOrDefaultAsync(x => x.Id == request.ThietBiId);

        if (thietBi == null)
        {
            return NotFound(new
            {
                success = false,
                message = "Không tìm thấy thiết bị."
            });
        }

        // KTV khong duoc tu tao su co tren thiet bi xanh; chi xu ly thiet bi da co co loi do/vang.
        if (User.IsInRole(Roles.KTV) && thietBi.TrangThai == TrangThaiThietBi.SanSang)
            return Conflict(new { success = false, message = "KTV chỉ được thao tác trên thiết bị màu đỏ hoặc vàng. Thiết bị màu xanh không thể tạo Ticket từ tài khoản KTV." });

        var ticket = await _context.Tickets
            .Where(x => x.ThietBiId == thietBi.Id && x.DaSuDungQuyenHoanTac &&
                        x.TrangThai == TrangThaiTicket.DaKhacPhuc)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync();

        if (ticket == null)
        {
            var ticketDangMo = await _context.Tickets.AnyAsync(x =>
                x.ThietBiId == request.ThietBiId && x.TrangThai != TrangThaiTicket.DaKhacPhuc);
            if (ticketDangMo)
                return Conflict(new { success = false, message = "Thiết bị đã có Ticket chưa hoàn tất. Không tạo Ticket trùng." });

            ticket = new TicketSuCo
            {
                ThietBiId = thietBi.Id,
                ThietBi = thietBi,
                LoaiLoi = request.LoaiLoi,
                GhiChu = request.GhiChu,
                NguoiBaoId = nguoiBaoId,
                ThoiGianTao = DateTime.Now,
                TrangThai = TrangThaiTicket.ChoXuLy
            };
            _context.Tickets.Add(ticket);
        }
        else
        {
            // Kích hoạt lại chính Ticket đã gỡ; giữ nguyên cờ đã dùng quyền hoàn tác.
            ticket.LoaiLoi = request.LoaiLoi;
            ticket.GhiChu = request.GhiChu;
            ticket.NguoiBaoId = nguoiBaoId;
            ticket.ThoiGianTao = DateTime.Now;
            ticket.TrangThai = TrangThaiTicket.ChoXuLy;
            ticket.KtvXuLyId = null;
            ticket.ThoiGianCapNhat = null;
            ticket.ThoiGianHoanTat = null;
        }
        // Trạng thái thiết bị phải phản ánh mức độ sự cố, không mặc định mọi Ticket là đỏ.
        thietBi.TrangThai = GetInitialDeviceStatus(ticket.LoaiLoi, ticket.GhiChu);
        await _context.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetAll),
            new { },
            new
            {
                success = true,
                message = "Tạo Ticket thành công.",
                id = ticket.Id,
                thietBiId = ticket.ThietBiId,
                maThietBi = ticket.ThietBi.MaThietBi,
                trangThai = ticket.TrangThai,
                daSuDungQuyenHoanTac = ticket.DaSuDungQuyenHoanTac,
                coTheHoanTac = !ticket.DaSuDungQuyenHoanTac
            });
    }

    [HttpPut("{id:int}/trang-thai")]
    [Authorize(Roles = "KTV,QL")]
    public async Task<IActionResult> CapNhatTrangThai(
        int id,
        [FromBody] CapNhatTicketRequest request)
    {
        var ticket = await _context.Tickets
            .FirstOrDefaultAsync(x => x.Id == id);

        if (ticket == null)
        {
            return NotFound(new
            {
                success = false,
                message = "Không tìm thấy Ticket."
            });
        }

        var trangThaiHopLe = new[]
        {
        TrangThaiTicket.ChoXuLy,
        TrangThaiTicket.DangSuaChua,
        TrangThaiTicket.BaoCaoCapTren,
        TrangThaiTicket.DaKhacPhuc
    };

        if (!trangThaiHopLe.Contains(request.TrangThai))
        {
            return BadRequest(new
            {
                success = false,
                message = "Trạng thái Ticket không hợp lệ."
            });
        }

        var trangThaiCu = ticket.TrangThai;

        // Không cho mở lại Ticket đã khắc phục.
        if (trangThaiCu == TrangThaiTicket.DaKhacPhuc)
        {
            return BadRequest(new
            {
                success = false,
                message = "Ticket đã khắc phục, không thể cập nhật lại."
            });
        }

        // Kiểm tra chuyển trạng thái theo quy trình.
        var chuyenTrangThaiHopLe =
            trangThaiCu == TrangThaiTicket.ChoXuLy &&
            (request.TrangThai == TrangThaiTicket.DangSuaChua ||
             request.TrangThai == TrangThaiTicket.BaoCaoCapTren)
            ||
            trangThaiCu == TrangThaiTicket.DangSuaChua &&
            (request.TrangThai == TrangThaiTicket.DaKhacPhuc ||
             request.TrangThai == TrangThaiTicket.BaoCaoCapTren)
            ||
            trangThaiCu == TrangThaiTicket.BaoCaoCapTren &&
            request.TrangThai == TrangThaiTicket.DangSuaChua;

        if (!chuyenTrangThaiHopLe)
        {
            return BadRequest(new
            {
                success = false,
                message = "Không thể chuyển từ trạng thái hiện tại sang trạng thái yêu cầu."
            });
        }

        var userIdValue = User.FindFirstValue(
            System.Security.Claims.ClaimTypes.NameIdentifier);

        if (!int.TryParse(userIdValue, out var ktvId))
        {
            return Unauthorized(new
            {
                success = false,
                message = "Không xác định được tài khoản đăng nhập."
            });
        }

        ticket.TrangThai = request.TrangThai;
        ticket.KtvXuLyId = ktvId;
        ticket.ThoiGianCapNhat = DateTime.Now;
        var thietBiCapNhat = await _context.ThietBis.FirstOrDefaultAsync(x => x.Id == ticket.ThietBiId);
        if (thietBiCapNhat != null)
        {
            thietBiCapNhat.TrangThai = request.TrangThai == TrangThaiTicket.DaKhacPhuc
                ? TrangThaiThietBi.SanSang
                : request.TrangThai == TrangThaiTicket.ChoXuLy
                    ? TrangThaiThietBi.Hong : TrangThaiThietBi.DangBaoTri;
        }
        if (request.TrangThai == TrangThaiTicket.DaKhacPhuc)
            ticket.ThoiGianHoanTat = DateTime.Now;

        await _context.SaveChangesAsync();

        return Ok(new
        {
            success = true,
            message = "Cập nhật Ticket thành công.",
            id = ticket.Id,
            trangThaiCu,
            trangThaiMoi = ticket.TrangThai,
            ticket.KtvXuLyId,
            ticket.ThoiGianCapNhat,
            ticket.ThoiGianHoanTat
        });
    }

    // Hoàn tác Ticket: ẩn khỏi danh sách đang xử lý, giữ nguyên bản ghi và khóa quyền gỡ trên chính Ticket.
    [HttpPost("{id:int}/hoan-tac")]
    [Authorize(Roles = "GV,KTV,QL,AIHUB_SUPERVISOR")]
    public async Task<IActionResult> HoanTac(int id)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdValue, out var userId)) return Unauthorized();

        // NpgsqlRetryingExecutionStrategy yêu cầu transaction do ứng dụng mở phải
        // nằm hoàn toàn bên trong delegate của execution strategy.
        var strategy = _context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync<IActionResult>(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable);

            var ticket = await _context.Tickets.FirstOrDefaultAsync(x => x.Id == id);
            if (ticket == null)
                return NotFound(new { success = false, message = "Ticket không còn tồn tại hoặc đã được hoàn tác." });

            // Giảng viên chỉ được hoàn tác Ticket do chính mình tạo; KTV/QL được quyền hỗ trợ.
            if (User.IsInRole(Roles.GV) && ticket.NguoiBaoId != userId)
                return Forbid();

            var device = await _context.ThietBis.FirstOrDefaultAsync(x => x.Id == ticket.ThietBiId);
            if (device == null)
                return NotFound(new { success = false, message = "Không tìm thấy thiết bị của Ticket." });

            if (ticket.DaSuDungQuyenHoanTac)
                return Conflict(new { success = false, message = "Ticket đã sử dụng quyền hoàn tác. Vui lòng liên hệ Kỹ thuật viên (KTV) để được hỗ trợ xử lý sự cố." });

            if (ticket.TrangThai != TrangThaiTicket.ChoXuLy)
                return Conflict(new { success = false, message = "Chỉ Ticket mới ở trạng thái Chờ xử lý mới được hoàn tác." });


            ticket.DaSuDungQuyenHoanTac = true;
            ticket.TrangThai = TrangThaiTicket.DaKhacPhuc;
            ticket.ThoiGianHoanTat = DateTime.Now;
            ticket.ThoiGianCapNhat = DateTime.Now;
            device.TrangThai = TrangThaiThietBi.SanSang;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = "Đã gỡ Ticket. Ticket đã sử dụng quyền hoàn tác.",
                thietBiId = device.Id,
                daSuDungQuyenHoanTac = ticket.DaSuDungQuyenHoanTac
            });
        });
    }

    [HttpGet("{id:int}")]
    [Authorize(Roles = "KTV,QL")]
    public async Task<IActionResult> GetById(int id)
    {
        var ticket = await _context.Tickets
            .AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new
            {
                x.Id,
                x.MaTicket,

                x.ThietBiId,
                MaThietBi = x.ThietBi.MaThietBi,
                TenThietBi = x.ThietBi.Ten,
                LoaiThietBi = x.ThietBi.Loai,
                MaPhong = x.ThietBi.MaPhong,
                TrangThaiThietBi = x.ThietBi.TrangThai,

                x.LoaiLoi,
                x.GhiChu,

                x.NguoiBaoId,
                TenNguoiBao = x.NguoiBao.HoTen,

                x.ThoiGianTao,
                x.TrangThai,

                x.KtvXuLyId,
                TenKtvXuLy = x.KtvXuLy != null
                    ? x.KtvXuLy.HoTen
                    : null,

                x.ThoiGianCapNhat,
                x.ThoiGianHoanTat,
                DaSuDungQuyenHoanTac = x.DaSuDungQuyenHoanTac,
                CoTheHoanTac = !x.DaSuDungQuyenHoanTac && x.TrangThai == TrangThaiTicket.ChoXuLy
            })
            .FirstOrDefaultAsync();

        if (ticket == null || (User.IsInRole(Roles.KTV) && ticket.TrangThai == TrangThaiTicket.DaKhacPhuc))
        {
            return NotFound(new
            {
                success = false,
                message = "Không tìm thấy Ticket đang xử lý. Lịch sử Ticket chỉ dành cho Quản lý."
            });
        }

        return Ok(new
        {
            success = true,
            data = ticket
        });
    }


    [HttpGet("loc")]
    [Authorize(Roles = "KTV,QL")]
    public async Task<IActionResult> Loc(
        [FromQuery] LocTicketRequest request)
    {
        if (request.Trang < 1)
        {
            return BadRequest(new
            {
                success = false,
                message = "Trang phải lớn hơn hoặc bằng 1."
            });
        }

        if (request.KichThuocTrang < 1 ||
            request.KichThuocTrang > 100)
        {
            return BadRequest(new
            {
                success = false,
                message = "Kích thước trang phải từ 1 đến 100."
            });
        }

        if (request.TuNgay.HasValue &&
            request.DenNgay.HasValue &&
            request.TuNgay.Value > request.DenNgay.Value)
        {
            return BadRequest(new
            {
                success = false,
                message = "Từ ngày không được lớn hơn đến ngày."
            });
        }

        var query = _context.Tickets
            .AsNoTracking()
            .AsQueryable();

        // Bao cao lich su day du chi danh cho QL.
        if (!User.IsInRole(Roles.QL))
            query = query.Where(x => x.TrangThai != TrangThaiTicket.DaKhacPhuc);

        if (!string.IsNullOrWhiteSpace(request.TrangThai))
        {
            query = query.Where(x =>
                x.TrangThai == request.TrangThai);
        }

        if (!string.IsNullOrWhiteSpace(request.MaPhong))
        {
            query = query.Where(x =>
                x.ThietBi.MaPhong == request.MaPhong);
        }

        if (request.TuNgay.HasValue)
        {
            query = query.Where(x =>
                x.ThoiGianTao >= request.TuNgay.Value);
        }

        if (request.DenNgay.HasValue)
        {
            query = query.Where(x =>
                x.ThoiGianTao <= request.DenNgay.Value);
        }

        var tongSoTicket = await query.CountAsync();

        var tongSoTrang = (int)Math.Ceiling(
            tongSoTicket / (double)request.KichThuocTrang);

        var tickets = await query
            .OrderByDescending(x => x.ThoiGianTao)
            .ThenByDescending(x => x.Id)
            .Skip((request.Trang - 1) *
                  request.KichThuocTrang)
            .Take(request.KichThuocTrang)
            .Select(x => new
            {
                x.Id,
                x.MaTicket,
                x.ThietBiId,
                MaThietBi = x.ThietBi.MaThietBi,
                TenThietBi = x.ThietBi.Ten,
                MaPhong = x.ThietBi.MaPhong,
                x.LoaiLoi,
                x.ThoiGianTao,
                x.TrangThai,
                x.NguoiBaoId,
                TenNguoiBao = x.NguoiBao.HoTen,
                x.KtvXuLyId,
                TenKtvXuLy = x.KtvXuLy != null
                    ? x.KtvXuLy.HoTen
                    : null
            })
            .ToListAsync();

        return Ok(new
        {
            success = true,
            pagination = new
            {
                trangHienTai = request.Trang,
                kichThuocTrang = request.KichThuocTrang,
                tongSoTicket,
                tongSoTrang
            },
            filters = request,
            data = tickets
        });
    }

}
