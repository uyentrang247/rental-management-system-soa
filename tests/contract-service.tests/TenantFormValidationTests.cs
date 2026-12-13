using System.ComponentModel.DataAnnotations;
using RentalManagement.Frontend.Models;

namespace RentalManagement.Services.Contract.Tests;

public class TenantFormValidationTests
{
    [Theory]
    [InlineData("090000001", false)]
    [InlineData("0900000001", true)]
    [InlineData("1900000001", false)]
    public void PhoneValidation_MatchesContractApi(string phone, bool expected)
    {
        var model = new TenantViewModel { FullName = "Test", IdentityCard = "123456789012", PhoneNumber = phone };
        var results = new List<ValidationResult>();
        Assert.Equal(expected, Validator.TryValidateObject(model, new ValidationContext(model), results, true));
        if (!expected) Assert.Contains(results, result => result.MemberNames.Contains(nameof(model.PhoneNumber)));
    }
}
