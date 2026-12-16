using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class EvidenceCoverageTests
{
    [Theory]
    [InlineData("Có giảm phí Wi-Fi cho khách thuê lâu năm không?", "Wi-Fi 100.000 VNĐ/phòng/tháng.", false)]
    [InlineData("Có được sơn lại tường không?", "Không tự ý khoan đục tường.", false)]
    [InlineData("Có được nuôi thỏ không?", "Không được nuôi chó mèo.", false)]
    [InlineData("Có giảm phí Wi-Fi cho khách thuê lâu năm không?", "Khách thuê lâu năm được giảm phí Wi-Fi 10%.", true)]
    [InlineData("Có được sơn lại tường không?", "Không được sơn lại tường khi chưa có đồng ý của quản lý.", true)]
    [InlineData("Phí gửi xe máy bao nhiêu?", "Phí gửi xe máy 80.000 VNĐ/xe/tháng; xe đạp miễn phí.", true)]
    public void EvidenceMustAddressRequestedPolicy(string question, string source, bool expected)
    {
        Assert.Equal(expected, EvidenceCoverage.Covers(question, [GroundedContextTests.Chunk("a", source)]));
    }
}
