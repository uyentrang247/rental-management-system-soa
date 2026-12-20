using System.Net;
using System.Text.Json;
using RentalManagement.Tests;

namespace RentalManagement.Services.Contract.Tests;

public class RagDemoStartupTests
{
    [Theory]
    [InlineData("Development",5)]
    [InlineData("Production",1)]
    public async Task FreshServiceSeedsDemoOnlyInDevelopment(string environment,int expected)
    {
        var host=new DemoHost(environment);
        try
        {
            await host.InitializeAsync();
            using var response=await host.SendAsync(HttpMethod.Get,"/api/rag/documents",host.Token());
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var documents=body.RootElement.GetProperty("data").EnumerateArray().ToList();
            Assert.Equal(expected,documents.Count);
            Assert.Single(documents,d=>d.GetProperty("accessScope").GetString()=="SYSTEM_PUBLIC");
            if(environment=="Development")
            {
                var chains=documents.Where(d=>d.GetProperty("accessScope").GetString()=="LANDLORD_ALL").ToList();
                Assert.Equal(3,chains.Count);
                Assert.All(chains,d=>Assert.Equal(JsonValueKind.Null,d.GetProperty("branchId").ValueKind));
                Assert.Single(documents,d=>d.GetProperty("accessScope").GetString()=="LANDLORD_BRANCH");
            }
        }
        finally {await host.DisposeAsync();}
    }
    private sealed class DemoHost(string environment):ServiceApiFixture("rag-service","RentalManagement.Services.Rag")
    {
        protected override IReadOnlyDictionary<string,string> Settings=>new Dictionary<string,string>{
            ["environment"]=environment,["Ollama:BaseUrl"]="http://127.0.0.1:1"
        };
    }
}
