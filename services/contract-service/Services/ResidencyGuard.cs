using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Contract.Data;

namespace RentalManagement.Services.Contract.Services;

// Một người (theo CCCD) chỉ ở một phòng tại một thời điểm, dù đứng tên hợp đồng hay ở ghép
public static class ResidencyGuard
{
    // Trả về câu báo lỗi nếu có người đang ở phòng khác của cùng chủ trọ, null nếu hợp lệ
    public static async Task<string?> FindConflictAsync(ContractDbContext db, long landlordId,
        IReadOnlyCollection<string> identityCards, long exceptContractId)
    {
        var current = db.TenancyContracts.Where(c => c.LandlordId == landlordId && c.Id != exceptContractId
            && ContractRoomReservation.States.Contains(c.Status));
        var found = await current.Where(c => identityCards.Contains(c.Tenant!.IdentityCard))
                .Select(c => new { Name = c.Tenant!.FullName, c.RoomCode, c.ContractCode }).FirstOrDefaultAsync()
            ?? await current.SelectMany(c => c.Members.Where(m => m.IsActive && identityCards.Contains(m.IdentityCard)),
                (c, m) => new { Name = m.FullName, c.RoomCode, c.ContractCode }).FirstOrDefaultAsync();
        return found == null ? null
            : $"{found.Name} đang ở phòng {found.RoomCode} (hợp đồng {found.ContractCode}). Hãy thanh lý hoặc xóa khỏi danh sách ở phòng đó trước.";
    }
}
