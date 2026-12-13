namespace RentalManagement.Services.Contract.Services;

// A failed response is not proof that the remote database was unchanged.
public class UnknownRemoteOutcomeException(string service, Exception? inner = null)
    : Exception($"Chưa xác định kết quả cập nhật {service}. Cần đối soát trước khi thực hiện tiếp.", inner);
