using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class AnswerVerifierTests
{
    private static RetrievedChunk Evidence(string content, string parent = "") => new(
        new KnowledgeChunk(1,"source-1",1,2,1,"NOI_QUY","Policy","policy.md","Bảng giá",null,null,0,
            content,TextChunker.NormalizeVietnamese(content),parent,30,"test",0,null,true),1,1,0,0,1,null);

    [Theory]
    [InlineData("Đúng, giá điện là 9.999 VNĐ/kWh.","Điện là 9.999 VNĐ/kWh đúng không?")]
    [InlineData("Giá điện là 9999 đồng/kWh.","Giá điện?")]
    [InlineData("Giá điện là 9k/kWh.","Giá điện?")]
    [InlineData("Giá điện là 9,5 nghìn đồng/kWh.","Giá điện?")]
    [InlineData("Miễn phí tiền điện.","Điện miễn phí đúng không?")]
    [InlineData("Đúng rồi bạn nhé.","Điện miễn phí đúng không?")]
    [InlineData("Giá điện là 18.000 VNĐ/kWh.","Giá điện?")]
    public void RejectsFinancialClaimsWithoutMatchingPolicy(string answer, string question)
    {
        var result=AnswerVerifier.Verify(answer,["source-1"],[Evidence("Giá điện là 3.500 VNĐ/kWh. Giá nước là 18.000 VNĐ/m3.")],question);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invented-source")]
    public void FinancialAnswerRequiresRealCitation(string? key)
    {
        Assert.False(AnswerVerifier.Verify("Giá điện là 3.500 VNĐ/kWh.",key is null?[]:[key],
            [Evidence("Giá điện là 3.500 VNĐ/kWh.")],"Giá điện?").IsValid);
    }

    [Fact]
    public void RejectsOneWrongCitationEvenWhenAnotherIsReal()
    {
        Assert.False(AnswerVerifier.Verify("Giá điện là 3.500 VNĐ/kWh.",["source-1","invented"],
            [Evidence("Giá điện là 3.500 VNĐ/kWh.")],"Giá điện?").IsValid);
    }

    [Fact]
    public void ParentTextCannotSupplyPriceAbsentFromCitedChunk()
    {
        Assert.False(AnswerVerifier.Verify("Giá điện là 9.999 VNĐ/kWh.",["source-1"],
            [Evidence("Giá điện là 3.500 VNĐ/kWh.","Giá điện là 9.999 VNĐ/kWh.")],"Giá điện?").IsValid);
    }

    [Fact]
    public void CompleteTariffWithCitationIsAccepted()
    {
        Assert.True(AnswerVerifier.Verify("Giá điện là 3.500 VNĐ/kWh. Giá nước là 18.000 VNĐ/m3.",["source-1"],
            [Evidence("Giá điện là 3.500 VNĐ/kWh. Giá nước là 18.000 VNĐ/m3.")],"Giá điện?").IsValid);
    }

    [Theory]
    [InlineData("Giá điện là -3.500 VNĐ/kWh.", "Giá điện là 3.500 VNĐ/kWh.")]
    [InlineData("Miễn phí.", "Không miễn phí.")]
    [InlineData("Giá điện là 3.500 VNĐ/kWh.", "Giá điện là 3.500 VNĐ/kWh. Chỉ áp dụng với hợp đồng còn hiệu lực.")]
    public void CannotOmitNegationOrFinancialConditions(string answer, string source)
    {
        Assert.False(AnswerVerifier.Verify(answer,["source-1"],[Evidence(source)],"Giá điện?").IsValid);
    }

    [Theory]
    [InlineData("Phí gửi xe máy 80.000 VNĐ/phòng/tháng.", "Phí gửi xe máy 80.000 VNĐ/xe/tháng.")]
    [InlineData("Phí nước 18.000 VNĐ/người/tháng.", "Phí nước 18.000 VNĐ/m3; tối thiểu 2 m3/phòng/tháng.")]
    [InlineData("Miễn phí ngủ qua đêm.", "Miễn phí tối đa 02 đêm/tháng; từ đêm thứ 3 thu 50.000 VNĐ/người/đêm.")]
    [InlineData("Được hoàn cọc 100%.", "Được hoàn cọc 100% nếu báo trước 30 ngày và thanh toán hết hóa đơn.")]
    public void MatchingAmountCannotHideWrongUnitOrOmittedConditions(string answer, string source)
    {
        Assert.False(AnswerVerifier.Verify(answer, ["source-1"], [Evidence(source)], "Phí và điều kiện?").IsValid);
    }

    [Fact]
    public void CannotInvertPermissionOrOmitItsCondition()
    {
        var source = Evidence("Chỉ được sơn lại tường nếu có văn bản đồng ý của quản lý.");
        Assert.False(AnswerVerifier.Verify("Được sơn lại tường.", ["source-1"], [source], "Có được sơn lại tường không?").IsValid);
        Assert.False(AnswerVerifier.Verify("Không được sơn lại tường.", ["source-1"], [source], "Có được sơn lại tường không?").IsValid);
    }

    [Fact]
    public void NumberSubstringCannotSupplyInventedAmount()
    {
        Assert.False(AnswerVerifier.Verify("Thời gian là 50 ngày.",["source-1"],
            [Evidence("Thời gian là 150 ngày.")]).IsValid);
    }
}
