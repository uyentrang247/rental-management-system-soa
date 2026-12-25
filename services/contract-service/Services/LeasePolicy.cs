using System;
using RentalManagement.Services.Contract.Models.Entities;

namespace RentalManagement.Services.Contract.Services;

// Quy tắc nghiệp vụ về thời hạn thuê, tiền cọc và trả phòng trước hạn (đặt một chỗ để dễ đổi)
public static class LeasePolicy
{
    public const int MinTermMonths = 3;         // Thời hạn thuê tối thiểu khi lập hợp đồng mới
    public const int MaxDepositMonths = 3;      // Tiền cọc từ 1 đến 3 tháng tiền thuê
    public const int NoticeRequiredDays = 30;   // Trả phòng trước hạn phải báo trước 30 ngày
    public const int DefaultWarningDays = 45;   // Nhắc chủ trọ trước 45 ngày để kịp tìm khách mới

    public const int RenewalRequestWindowDays = 90; // Khách chỉ xin gia hạn khi hợp đồng còn từ 90 ngày trở xuống

    // Giới hạn nhập liệu
    public const int MaxTermMonths = 60;
    public const int StartDateWindowMonths = 3; // Ngày bắt đầu lệch tối đa 3 tháng so với hôm nay (nhập bù hợp đồng giấy / đặt trước)
    public const int MinSignerAge = 18;         // Người đứng tên hợp đồng phải đủ 18 tuổi
    public const int MinMonthlyRent = 500_000;
    public const int MaxMoney = 1_000_000_000;
    public const int MaxMeterReading = 9_999_999;
    public const int MinReceiptAmount = 1_000;
    // Tên người: chữ cái (có dấu), khoảng trắng, dấu . ' -
    public const string PersonNamePattern = @"^\s*\p{L}[\p{L}\p{M} .'’\-]*[\p{L}\p{M}.]\s*$";
    public const string PersonNameMessage = "Họ tên chỉ gồm chữ cái và phải có ít nhất 2 ký tự";

    public static DateTime VnDate(DateTime utc) => utc.AddHours(7).Date;
    public static DateTime Today => VnDate(DateTime.UtcNow);

    // Bàn giao/trả phòng chỉ ghi nhận khi đã diễn ra; riêng hợp đồng chưa tới ngày bắt đầu thì tối đa là ngày bắt đầu
    public static DateTime LatestEventDate(TenancyContract contract) =>
        contract.StartDate.Date > Today ? contract.StartDate.Date : Today;

    public static bool IsWholeMoney(decimal amount) => amount == decimal.Truncate(amount);

    public static string? CheckBirthDate(DateTime? birthDate)
    {
        if (birthDate == null) return null;
        var birth = birthDate.Value.Date;
        if (birth > Today) return "Ngày sinh không được ở tương lai.";
        if (birth < Today.AddYears(-120)) return "Ngày sinh không hợp lệ.";
        return birth > Today.AddYears(-MinSignerAge) ? $"Khách đứng tên hợp đồng phải đủ {MinSignerAge} tuổi." : null;
    }

    public static string? CheckRent(decimal rent) =>
        rent < MinMonthlyRent || rent > MaxMoney ? $"Giá thuê phải từ {MinMonthlyRent:N0} đ đến {MaxMoney:N0} đ."
        : IsWholeMoney(rent) ? null : "Giá thuê phải là số tiền chẵn đồng.";

    public static DateTime EndDateFor(DateTime startDate, int termMonths) => startDate.Date.AddMonths(termMonths);

    // Thiếu bao nhiêu ngày báo trước thì trừ bấy nhiêu ngày tiền thuê (30 ngày = 1 tháng),
    // không quá số ngày còn lại của hợp đồng và không quá tiền cọc đang giữ.
    public static EarlyMoveOut Evaluate(TenancyContract contract, DateTime moveOutDate, decimal heldDeposit)
    {
        var remainingDays = (contract.EndDate.Date - moveOutDate.Date).Days;
        if (remainingDays <= 0) return new EarlyMoveOut(false, 0, 0, 0);

        var noticeDays = contract.MoveOutNoticeAt.HasValue
            ? Math.Max(0, (moveOutDate.Date - VnDate(contract.MoveOutNoticeAt.Value)).Days)
            : 0;
        var missingDays = Math.Min(Math.Max(0, NoticeRequiredDays - noticeDays), remainingDays);
        var penalty = Math.Round(contract.MonthlyRent * missingDays / NoticeRequiredDays, 0, MidpointRounding.AwayFromZero);
        return new EarlyMoveOut(true, noticeDays, missingDays, Math.Min(penalty, heldDeposit));
    }
}

public record EarlyMoveOut(bool IsEarly, int NoticeDays, int MissingNoticeDays, decimal Penalty);
