using System;
using System.Text;
using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Billing.Models.DTOs;
using RentalManagement.Services.Billing.Models.Entities;

namespace RentalManagement.Services.Billing.Services;

public interface IVietQrService
{
    VietQrResultDto GenerateDynamicQr(string invoiceCode, decimal amount);
    VietQrResultDto GenerateDynamicQr(string invoiceCode, decimal amount, LandlordBankAccount? bankAccount)
        => GenerateDynamicQr(invoiceCode, amount);
}

public class VietQrService : IVietQrService
{
    private readonly IConfiguration _configuration;

    public VietQrService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public VietQrResultDto GenerateDynamicQr(string invoiceCode, decimal amount)
        => GenerateDynamicQr(invoiceCode, amount, null);

    public VietQrResultDto GenerateDynamicQr(string invoiceCode, decimal amount, LandlordBankAccount? bankAccount)
    {
        var hasCustomBank = bankAccount != null && !string.IsNullOrWhiteSpace(bankAccount.AccountNo);
        var bankId = hasCustomBank ? bankAccount!.BankId.Trim() : (_configuration["VietQr:BankId"] ?? "MB");
        var bankBin = hasCustomBank ? bankAccount!.BankBin.Trim() : (_configuration["VietQr:BankBin"] ?? "970422");
        var accountNo = hasCustomBank ? bankAccount!.AccountNo.Trim() : (_configuration["VietQr:AccountNo"] ?? "0900000002");
        var accountName = hasCustomBank ? bankAccount!.AccountName.Trim() : (_configuration["VietQr:AccountName"] ?? "CHU NHA TRO");

        var cleanAmount = (long)Math.Max(0, Math.Round(amount, 0));
        var description = $"Thanh toan {invoiceCode}";

        var payload = BuildNapas247Payload(bankBin, accountNo, cleanAmount, description);
        var encodedDesc = Uri.EscapeDataString(description);
        var encodedName = Uri.EscapeDataString(accountName);
        var qrImageUrl = $"https://img.vietqr.io/image/{bankId}-{accountNo}-compact2.png?amount={cleanAmount}&addInfo={encodedDesc}&accountName={encodedName}";

        return new VietQrResultDto
        {
            BankId = bankId,
            AccountNo = accountNo,
            AccountName = accountName,
            Amount = cleanAmount,
            Description = description,
            Payload = payload,
            QrImageUrl = qrImageUrl
        };
    }

    private static string BuildNapas247Payload(string bankBin, string accountNo, long amount, string purpose)
    {
        string Tlv(string tag, string value) => $"{tag}{value.Length:D2}{value}";

        var bankInfo = Tlv("00", bankBin) + Tlv("01", accountNo);
        var merchantAccountInfo = Tlv("00", "A000000727") + Tlv("01", bankInfo) + Tlv("02", "QRIBFTTA");
        var additionalData = Tlv("08", purpose);

        var raw = new StringBuilder();
        raw.Append(Tlv("00", "01"));
        raw.Append(Tlv("01", "12"));
        raw.Append(Tlv("38", merchantAccountInfo));
        raw.Append(Tlv("53", "704"));
        if (amount > 0)
        {
            raw.Append(Tlv("54", amount.ToString()));
        }
        raw.Append(Tlv("58", "VN"));
        raw.Append(Tlv("62", additionalData));
        raw.Append("6304");

        var crc = ComputeCrc16Ccitt(raw.ToString());
        return raw.ToString() + crc;
    }

    private static string ComputeCrc16Ccitt(string input)
    {
        ushort crc = 0xFFFF;
        var bytes = Encoding.ASCII.GetBytes(input);
        foreach (var b in bytes)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }
        return crc.ToString("X4");
    }
}