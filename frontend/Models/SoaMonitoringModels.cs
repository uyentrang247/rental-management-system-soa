namespace RentalManagement.Frontend.Models;

public class SoaOperationView
{
    public string Id { get; set; } = "";
    public long ContractId { get; set; }
    public long ActorId { get; set; }
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public long DurationMs { get; set; }
    public int? HttpStatus { get; set; }
    public int StepCount { get; set; }
    public int FailedSteps { get; set; }
    public List<SoaStepView> Steps { get; set; } = [];
    public string KindText => Kind switch { "ACTIVATE" => "Kích hoạt", "TERMINATE" => "Thanh lý", "RECOVER" => "Phục hồi", _ => Kind };
    public string StatusText => StateLabel(Status);
    public static string StateLabel(string state) => state switch
    {
        "RUNNING" => "Chưa kết thúc", "SUCCEEDED" => "Thành công", "FAILED" => "Không thành công", "UNKNOWN" => "Chưa xác định kết quả", _ => state
    };
    public static string StateClass(string state) => state switch
    { "SUCCEEDED" => "soa-success", "FAILED" => "soa-failed", _ => "soa-running" };
}
public class SoaStepView
{
    public long Id { get; set; }
    public string Service { get; set; } = "";
    public string Name { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public long DurationMs { get; set; }
    public int? HttpStatus { get; set; }
}
public class SoaOperationPage
{
    public List<SoaOperationView> Items { get; set; } = [];
    public int Total { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? FilterStatus { get; set; }
    public long? ContractId { get; set; }
}
public class SoaOperationDetail
{
    public SoaOperationView Operation { get; set; } = new();
    public string? ContractStatus { get; set; }
    public string? ContractCode { get; set; }
    public bool CanRecover { get; set; }
}
