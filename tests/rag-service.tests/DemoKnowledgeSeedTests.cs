using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class DemoKnowledgeSeedTests : IDisposable
{
    private readonly string directory=Path.Combine(Path.GetTempPath(),"rag-demo-seed-"+Guid.NewGuid().ToString("N"));
    private readonly RagVectorStore store;
    private readonly string knowledge=Path.Combine(AppContext.BaseDirectory,"Knowledge");
    public DemoKnowledgeSeedTests(){Directory.CreateDirectory(directory);store=new RagVectorStore(Path.Combine(directory,"rag.db"));}
    public void Dispose(){Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();Directory.Delete(directory,true);}
    private DocumentIngestionService Service(Dictionary<string,string?>? values=null)=>new(store,new FullRagPipelineTests.FakeEmbeddingClient(),new ConfigurationBuilder().AddInMemoryCollection(values??[]).Build());

    [Fact]
    public async Task SystemFaqRefreshesWhenGuideChangesButKeepsOneActiveVersion()
    {
        var guideDir = Path.Combine(directory, "guide");
        Directory.CreateDirectory(guideDir);
        var guidePath = Path.Combine(guideDir, "huong-dan-cong-khach-thue.md");
        await File.WriteAllTextAsync(guidePath, "# Hướng dẫn\n## FAQ-01 Xem hóa đơn\nMở trang hóa đơn.");
        var service = Service();
        await service.SeedDefaultKnowledgeIfEmptyAsync(guideDir);
        await File.WriteAllTextAsync(guidePath, "# Hướng dẫn\n## FAQ-01 Xem hóa đơn\nMở trang hóa đơn và xem số tiền.");
        await service.SeedDefaultKnowledgeIfEmptyAsync(guideDir);
        await service.SeedDefaultKnowledgeIfEmptyAsync(guideDir);

        var active = Assert.Single(store.GetDocuments(null));
        Assert.Equal(2, active.Version);
        Assert.Equal(2, store.GetDocuments(null, includeArchived: true).Count);
        Assert.Contains(store.GetAccessibleChunks(null, null), c => c.Content.Contains("xem số tiền"));
    }

    [Fact]
    public async Task SeedReplacesLegacySystemFaqWithoutKeepingDuplicateChunks()
    {
        var service = Service();
        await service.IngestTextAsync(0, null, "FAQ cũ", "HUONG_DAN_HE_THONG", "faq-demo.md",
            "# FAQ cũ\nHướng dẫn cũ.", "SYSTEM_PUBLIC", "system");

        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge);

        var docs = store.GetDocuments(null);
        Assert.Single(docs);
        Assert.Equal("huong-dan-cong-khach-thue.md", docs[0].FileName);
        Assert.DoesNotContain(store.GetAccessibleChunks(null, null), c => c.Content.Contains("Hướng dẫn cũ."));
    }

    [Fact]
    public async Task DemoSeedPreservesInheritanceOverrideAndIdempotency()
    {
        var service=Service();
        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true);
        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true);
        var docs=store.GetDocuments(null);
        Assert.Equal(5,docs.Count);Assert.All(docs,d=>Assert.Equal(1,d.Version));
        Assert.Equal(new long[]{2,4,7},docs.Where(d=>d.AccessScope=="LANDLORD_ALL").Select(d=>d.LandlordId).Order().ToArray());
        var inherited=store.GetAccessibleChunks(2,99).Where(c=>c.LandlordId>0).ToList();
        Assert.NotEmpty(inherited);Assert.All(inherited,c=>{Assert.Equal(2,c.LandlordId);Assert.Null(c.BranchId);});
        var overridden=store.GetAccessibleChunks(2,2).Where(c=>c.LandlordId>0).ToList();
        Assert.NotEmpty(overridden);Assert.All(overridden,c=>{Assert.Equal(2,c.LandlordId);Assert.Equal(2,c.BranchId);});
        Assert.All(store.GetAccessibleChunks(4,99),c=>Assert.True(c.LandlordId is 0 or 4));
        Assert.All(store.GetAccessibleChunks(null,null),c=>Assert.Equal(0,c.LandlordId));
    }
    [Fact]
    public async Task ExistingFaqDoesNotPreventAddingMissingDemoPolicies()
    {
        var service=Service();await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge);
        var faq=Assert.Single(store.GetDocuments(null));
        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true);
        Assert.Equal(5,store.GetDocuments(null).Count);
        Assert.Equal(faq.Id,store.GetDocuments(null).Single(d=>d.FileName=="huong-dan-cong-khach-thue.md").Id);
    }
    [Fact]
    public async Task ExistingOwnerPolicyIsNotOverwritten()
    {
        var service=Service();
        var original=await service.IngestTextAsync(2,null,"Owner-confirmed tariff","NOI_QUY","noi-quy-nha-tro-mau.md","## Giá điện\nGiá điện chủ trọ xác nhận là 9.000 VNĐ/kWh.","LANDLORD_ALL","chutro");
        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true);
        var doc=store.GetDocuments(2).Single(d=>d.FileName==original.FileName);
        Assert.Equal(original.Id,doc.Id);Assert.Equal(original.Version,doc.Version);
        Assert.Contains(store.GetAccessibleChunks(2,99),c=>c.Content.Contains("9.000"));
    }
    [Fact]
    public async Task ExistingInstallationsCanConfigureRealLandlordIds()
    {
        var service=Service(new(){["Rag:DemoLandlordIds:chutro2"]="5",["Rag:DemoLandlordIds:chutro3"]="8"});
        await service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true);
        Assert.Equal(new long[]{2,5,8},store.GetDocuments(null).Where(d=>d.AccessScope=="LANDLORD_ALL").Select(d=>d.LandlordId).Order().ToArray());
    }
    [Fact]
    public async Task DuplicateOwnerMappingDoesNotMixChains()
    {
        var service=Service(new(){["Rag:DemoLandlordIds:chutro2"]="2"});
        await Assert.ThrowsAsync<InvalidDataException>(()=>service.SeedDefaultKnowledgeIfEmptyAsync(knowledge,includeDemoPolicies:true));
        Assert.All(store.GetDocuments(null),d=>Assert.Equal(0,d.LandlordId));
    }
}
