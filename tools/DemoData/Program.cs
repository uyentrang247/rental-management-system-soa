using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RentalManagement.Services.Auth.Data;
using RentalManagement.Services.Auth.Models.Entities;
using RentalManagement.Services.Room.Data;
using RentalManagement.Services.Room.Models.Entities;
using RentalManagement.Services.Contract.Data;
using RentalManagement.Services.Contract.Models.Entities;
using RentalManagement.Services.Billing.Data;
using RentalManagement.Services.Billing.Models.Entities;
using RentalManagement.Services.Commerce.Data;
using RentalManagement.Services.Commerce.Models.Entities;

Console.OutputEncoding = Encoding.UTF8;
if (!args.Contains("--apply"))
{
    Console.WriteLine("Offline synthetic demo seed. Stop project services first. Usage: dotnet run --project tools/DemoData -- --apply [--data-root <services-directory>]");
    return;
}
var repository = new DirectoryInfo(AppContext.BaseDirectory);
while (repository is not null && !File.Exists(Path.Combine(repository.FullName,"RentalSystem.slnx"))) repository = repository.Parent;
if (repository is null) throw new InvalidOperationException("Repository root not found.");
var rootArg = Array.IndexOf(args,"--data-root");
var dataRoot = Path.GetFullPath(rootArg >= 0 ? args.ElementAtOrDefault(rootArg+1) ?? throw new ArgumentException("Missing data root") : Path.Combine(repository.FullName,"services"));
if (dataRoot == Path.GetPathRoot(dataRoot)) throw new ArgumentException("Data root must be a project data directory.");
if (dataRoot.Equals(Path.Combine(repository.FullName,"services"),StringComparison.OrdinalIgnoreCase))
{
    if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port is >= 5001 and <= 5005))
        throw new InvalidOperationException("Stop services on ports5001-5005 before applying demo data.");
    foreach (var name in new[] { "Auth", "Room", "Contract", "Billing", "Commerce" })
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("RentalManagement.Services."+name))
            using (process)
                if (process.MainModule?.FileName?.StartsWith(repository.FullName+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)==true)
                    throw new InvalidOperationException("Stop local project services before applying demo data.");
}
var services = new[] { "auth", "room", "contract", "billing", "commerce" };
var backup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RentalSystem","demo-backups",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
Directory.CreateDirectory(backup);
string Database(string service) => Path.Combine(dataRoot,service+"-service",service+".db");
foreach (var service in services)
{
    var file = Database(service);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    if (!File.Exists(file)) continue;
    using var source = new SqliteConnection($"Data Source={file};Mode=ReadOnly;Pooling=False");
    using var destination = new SqliteConnection($"Data Source={Path.Combine(backup,service+".db")};Pooling=False");
    source.Open(); destination.Open(); source.BackupDatabase(destination);
}
DbContextOptions<T> Options<T>(string name) where T : DbContext => new DbContextOptionsBuilder<T>().UseSqlite($"Data Source={Database(name)};Pooling=False").Options;
await using var auth = new AuthDbContext(Options<AuthDbContext>("auth"));
await using var room = new RoomDbContext(Options<RoomDbContext>("room"));
await using var contract = new ContractDbContext(Options<ContractDbContext>("contract"));
await using var billing = new BillingDbContext(Options<BillingDbContext>("billing"));
await using var commerce = new CommerceDbContext(Options<CommerceDbContext>("commerce"));
await auth.Database.EnsureCreatedAsync(); await room.Database.EnsureCreatedAsync();
await contract.Database.EnsureCreatedAsync(); await billing.Database.EnsureCreatedAsync();
await commerce.Database.MigrateAsync();
await using var authTx = await auth.Database.BeginTransactionAsync();
await using var roomTx = await room.Database.BeginTransactionAsync();
await using var contractTx = await contract.Database.BeginTransactionAsync();
await using var billingTx = await billing.Database.BeginTransactionAsync();
await using var commerceTx = await commerce.Database.BeginTransactionAsync();
var today = DateTime.UtcNow.AddHours(7).Date;
var year = today.Year;
DateTime UtcDate(int month,int day) => new DateTime(year,month,Math.Min(day, month == today.Month ? today.Day : DateTime.DaysInMonth(year,month)),10,0,0).AddHours(-7);
var passwordHash = BCrypt.Net.BCrypt.HashPassword("123456"); // Synthetic local demo accounts only.
var ownerNames = new[] { "Nguyễn Minh Dương", "Trần Thị Bình Minh", "Lê Minh Quang" };
var surnames = new[] { "Nguyễn", "Trần", "Lê", "Phạm", "Hoàng", "Võ", "Đặng" };
var givenNames = new[] { "Minh Anh", "Quốc Bảo", "Thu Hà", "Hoàng Nam", "Ngọc Linh", "Thanh Tùng" };
var locations = new[] { "Quy Nhơn", "An Nhơn", "Tuy Phước", "Phù Cát", "Pleiku", "Đắk Lắk" };
var tenantAccounts = new List<object>();
var owners = new List<User>();
for (var i=0;i<3;i++)
{
    var username = i == 0 ? "chutro" : $"chutro{i+1}";
    var owner = await auth.Users.SingleOrDefaultAsync(u=>u.Username==username);
    if (owner is null)
    {
        owner = new User { Username=username, PasswordHash=passwordHash, FullName=ownerNames[i], Email=$"{username}@example.invalid", Phone=$"09080000{i+1:D2}", Role="LANDLORD", IsActive=true };
        auth.Users.Add(owner); await auth.SaveChangesAsync();
    }
    if (owner.Role != "LANDLORD" || !owner.IsActive || owner.IsDeleted) throw new InvalidOperationException($"Existing owner {username} is not an active landlord; no changes committed.");
    owners.Add(owner);
}
var products = new Dictionary<long, List<UtilityProduct>>();
foreach (var owner in owners)
{
    var list = new List<UtilityProduct>();
    var definitions = new[] { ("Nước bình 20L (demo)",30000m,18000m), ("Giặt sấy 5kg (demo)",65000m,35000m), ("Vệ sinh phòng (demo)",180000m,110000m), ("Nước uống 500ml (demo)",6000m,3500m) };
    foreach (var (name,price,cost) in definitions)
    {
        var product=await commerce.UtilityProducts.SingleOrDefaultAsync(p=>p.LandlordId==owner.Id && p.Name==name);
        if (product is null) { product=new UtilityProduct { LandlordId=owner.Id,Name=name,UnitPrice=price,CostPrice=cost,StockQuantity=5000 }; commerce.UtilityProducts.Add(product); await commerce.SaveChangesAsync(); }
        list.Add(product);
    }
    products[owner.Id]=list;
}
for (var b=0;b<6;b++)
{
    var owner=owners[b/2];
    var branchName=$"{new[]{"Ánh Dương","Bình Minh","Hoa Sen"}[b/2]} - {new[]{"Khu sinh viên","Vườn xanh"}[b%2]} (Demo)";
    var branch=await room.Branches.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.Name==branchName && x.LandlordId==owner.Id);
    if (branch is null)
    {
        branch=new Branch { Name=branchName,LandlordId=owner.Id,Address=$"Khu mô phỏng số {b+1}, Quy Nhơn",District="Quy Nhơn",City="Gia Lai",Latitude=13.756+b*.002,Longitude=109.213+b*.001,Landmark="Khu dữ liệu demo gần trường đại học",Description="Chi nhánh giả lập phục vụ trình diễn, không phải địa chỉ người dùng thật.",IsActive=true };
        room.Branches.Add(branch); await room.SaveChangesAsync();
    }
    for(var r=1;r<=8;r++)
    {
        var roomCode=$"DM{b+1}-{r:D2}";
        var unit=await room.Rooms.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.BranchId==branch.Id && x.RoomCode==roomCode);
        if(unit is null)
        {
            var rent=2200000m+(b/2)*600000+r*100000;
            unit=new RoomEntity { BranchId=branch.Id,RoomCode=roomCode,Name=$"Phòng {r:D2} - {(r%2==0?"Có gác":"Studio")}",Floor=1+(r-1)/4,Area=20+r,BasePrice=rent,DepositAmount=rent,MaxOccupants=r%2==0?3:2,RoomType=r%2==0?"Có gác":"Studio",Amenities="Wifi, WC riêng, kệ bếp, máy lạnh",Status=r==8 && b%2==1?"MAINTENANCE":"AVAILABLE",Description="Phòng giả lập trong bộ dữ liệu demo Sprint 2." };
            room.Rooms.Add(unit); await room.SaveChangesAsync();
        }
        if(r==8)
        {
            var email=$"waitlist{b+1}@example.invalid";
            if(!await room.RoomWaitlists.IgnoreQueryFilters().AnyAsync(x=>x.RoomId==unit.Id && x.Email==email))
                room.RoomWaitlists.Add(new RoomWaitlist { RoomId=unit.Id,FullName=$"{surnames[b]} {givenNames[b]}",PhoneNumber=$"09099900{b+1:D2}",Email=email,DesiredMoveInDate=today.AddDays(7),PriorityOrder=1,Status="WAITING",Note="Khách chờ giả lập cho demo" });
            continue;
        }
        var index=b*7+r;
        var username=$"demo.khach{index:D2}";
        var fullName=$"{surnames[(index-1)%7]} {givenNames[(index-1)/7]}";
        var phone=$"0909{index:D6}";
        var status=r<=5?"ACTIVE":r==6?"DRAFT":"ENDED";
        var user=await auth.Users.SingleOrDefaultAsync(u=>u.Username==username);
        if(user is null)
        {
            user=new User { Username=username,PasswordHash=passwordHash,FullName=fullName,Email=$"{username}@example.invalid",Phone=phone,Role="TENANT",IsActive=status!="ENDED" };
            auth.Users.Add(user); await auth.SaveChangesAsync();
        }
        var identity=$"999000{index:D6}";
        var tenant=await contract.TenantProfiles.IgnoreQueryFilters().SingleOrDefaultAsync(t=>t.LandlordId==owner.Id && t.IdentityCard==identity);
        if(tenant is null)
        {
            tenant=new TenantProfile { LandlordId=owner.Id,UserId=user.Id,FullName=fullName,IdentityCard=identity,PhoneNumber=phone,Email=user.Email,DateOfBirth=new DateTime(1998+index%9,1+index%12,1+index%26),Hometown=locations[index%6] };
            contract.TenantProfiles.Add(tenant); await contract.SaveChangesAsync();
        }
        var contractCode=$"HD-DEMO-S2-{index:D3}";
        var agreement=await contract.TenancyContracts.IgnoreQueryFilters().SingleOrDefaultAsync(c=>c.ContractCode==contractCode);
        if(agreement is null)
        {
            agreement=new TenancyContract { ContractCode=contractCode,LandlordId=owner.Id,BranchId=branch.Id,RoomId=unit.Id,RoomCode=roomCode,TenantId=tenant.Id,RoomMaxOccupants=unit.MaxOccupants,StartDate=r==6?today.AddDays(10):new DateTime(year,1,1),EndDate=new DateTime(year+1,12,31),MonthlyRent=unit.BasePrice,DepositAmount=unit.DepositAmount,Status=status };
            if(status=="ENDED") { agreement.ActualEndDate=new DateTime(year,Math.Min(9,today.Month),Math.Min(10,today.Day)); agreement.DepositRefundAmount=unit.DepositAmount; agreement.DeductionAmount=0;agreement.TerminationNote="Đã bàn giao và hoàn cọc - dữ liệu demo."; }
            contract.TenancyContracts.Add(agreement); await contract.SaveChangesAsync();
            if(status=="ACTIVE") { unit.Status="OCCUPIED";unit.ActiveContractId=agreement.Id; }
        }
        tenantAccounts.Add(new { username, fullName, owner=owner.Username, room=roomCode, contract=contractCode, status });
        if(status=="DRAFT") continue;
        if(!await contract.HandoverRecords.IgnoreQueryFilters().AnyAsync(h=>h.ContractId==agreement.Id && h.HandoverType=="CHECK_IN"))
            contract.HandoverRecords.Add(new HandoverRecord { ContractId=agreement.Id,HandoverType="CHECK_IN",HandoverDate=agreement.StartDate,ElectricMeterReading=1000+index*10,WaterMeterReading=100+index,AssetChecklistJson="[]",Notes="Bàn giao 2 chìa khóa, giường, tủ, máy lạnh hoạt động tốt (demo)." });
        var maxMonth=status=="ENDED"?Math.Min(9,today.Month):today.Month;
        for(var m=1;m<=maxMonth;m++)
        {
            var invoiceCode=$"INV-DM-{year}{m:D2}-{index:D3}";
            if(!await billing.Invoices.AnyAsync(i=>i.InvoiceCode==invoiceCode))
            {
                var electricity=(45+index*3+m*2)*3500m;
                var water=(3+index%5)*15000m;
                var total=agreement.MonthlyRent+electricity+water+50000;
                var paid=status=="ENDED" || m<today.Month-1 || index%3!=0;
                var partial=!paid && index%2==0;
                var paidAmount=paid?total:partial?1000000m:0m;
                var invoice=new Invoice { InvoiceCode=invoiceCode,ContractId=agreement.Id,RoomId=unit.Id,RoomCode=roomCode,TenantName=fullName,TenantUserId=user.Id,BillingMonth=m,BillingYear=year,RoomCharge=agreement.MonthlyRent,ElectricityCharge=electricity,WaterCharge=water,ServiceCharge=50000,TotalAmount=total,PaidAmount=paidAmount,Status=paid?"PAID":partial?"PARTIALLY_PAID":"ISSUED",DueDate=new DateTime(year,m,7).AddHours(-7),PaidAt=paid?UtcDate(m,5):null,CreatedAt=UtcDate(m,1),Notes="Dữ liệu demo giả lập Sprint 2" };
                billing.Invoices.Add(invoice);await billing.SaveChangesAsync();
                if(paidAmount>0) billing.Payments.Add(new Payment { InvoiceId=invoice.Id,Amount=paidAmount,IdempotencyKey=$"demo-s2-{invoiceCode}",PaymentMethod=index%2==0?"VIETQR":"CASH",RecordedByUserId=owner.Id,PaidAt=UtcDate(m,5),Notes="Giao dịch mô phỏng, không chuyển tiền thật." });
                if(!await billing.MeterReadings.AnyAsync(x=>x.RoomId==unit.Id && x.BillingMonth==m && x.BillingYear==year))
                    billing.MeterReadings.Add(new MeterReading { RoomId=unit.Id,RoomCode=roomCode,BillingMonth=m,BillingYear=year,ElectricityOld=1000+index*10+(m-1)*(45+index*3)+(m-1)*m,ElectricityNew=1000+index*10+m*(45+index*3)+m*(m+1),WaterOld=100+index+(m-1)*(3+index%5),WaterNew=100+index+m*(3+index%5),RecordedByUserId=owner.Id });
            }
            var product=products[owner.Id][(index+m)%4];
            var created=UtcDate(m,8).AddSeconds(index);
            if(!await commerce.ServiceOrders.AnyAsync(o=>o.TenantUserId==user.Id && o.UtilityProductId==product.Id && o.CreatedAt==created))
            {
                var paid=m<today.Month || index%4!=0;
                var quantity=1+index%3;
                commerce.ServiceOrders.Add(new ServiceOrder { LandlordId=owner.Id,TenantUserId=user.Id,ContractId=agreement.Id,RoomId=unit.Id,UtilityProductId=product.Id,Quantity=quantity,UnitPrice=product.UnitPrice,UnitCost=product.CostPrice,TotalAmount=product.UnitPrice*quantity,PaymentStatus=paid?"PAID":"UNPAID",PaidAt=paid?created:null,CreatedAt=created });
            }
        }
        if(r==1)
        {
            for(var m=1;m<=today.Month;m++)
            {
                var description=$"{(m%2==0?"Máy lạnh không mát":"Vòi sen rò nước")} — mẫu S2-{b+1}-{m:D2}";
                if(await commerce.MaintenanceTickets.AnyAsync(t=>t.LandlordId==owner.Id && t.Description==description)) continue;
                var resolved=m<today.Month || b%3==0;
                commerce.MaintenanceTickets.Add(new MaintenanceTicket { TenantUserId=user.Id,LandlordId=owner.Id,ContractId=agreement.Id,RoomId=unit.Id,Description=description,Location=m%2==0?"Máy lạnh phòng ngủ":"Nhà vệ sinh",Status=resolved?"RESOLVED":b%2==0?"OPEN":"IN_PROGRESS",RepairCost=resolved?400000m+m*20000:null,TenantCharge=resolved && m%3==0?100000m:resolved?0m:null,CreatedAt=UtcDate(m,2),UpdatedAt=resolved?UtcDate(m,4):null });
            }
        }
    }
}
foreach(var owner in owners)
{
    for(var m=1;m<=today.Month;m++)
    {
        foreach(var category in new[]{"ELECTRICITY","WATER","OTHER"})
        {
            var supplier=category=="ELECTRICITY"?"EVN - Bộ mẫu S2":category=="WATER"?"Cấp nước - Bộ mẫu S2":"Vệ sinh và nâng cấp - Bộ mẫu S2";
            if(await commerce.SupplierExpenses.AnyAsync(e=>e.LandlordId==owner.Id && e.Year==year && e.Month==m && e.SupplierName==supplier)) continue;
            var amount=category=="ELECTRICITY"?3200000L+m*85000:category=="WATER"?650000L+m*10000:m==8?45000000L:350000L;
            commerce.SupplierExpenses.Add(new SupplierExpense { LandlordId=owner.Id,Year=year,Month=m,Category=category,SupplierName=supplier,PaidOn=new DateOnly(year,m,Math.Min(6,m==today.Month?today.Day:28)),Amount=amount,Note=m==8 && category=="OTHER"?"Nâng cấp nội thất toàn dãy, minh họa tháng lỗ (demo)":"Khoản chi giả lập phục vụ báo cáo demo." });
        }
    }
}
await auth.SaveChangesAsync();await room.SaveChangesAsync();await contract.SaveChangesAsync();await billing.SaveChangesAsync();await commerce.SaveChangesAsync();
await authTx.CommitAsync();await roomTx.CommitAsync();await contractTx.CommitAsync();await billingTx.CommitAsync();await commerceTx.CommitAsync();
var manifest=new { synthetic=true,createdAtUtc=DateTime.UtcNow,dataRoot,backup,owners=owners.Select(o=>new{o.Username,o.FullName}),tenants=tenantAccounts,counts=new { users=await auth.Users.CountAsync(),branches=await room.Branches.CountAsync(),rooms=await room.Rooms.CountAsync(),tenants=await contract.TenantProfiles.CountAsync(),contracts=await contract.TenancyContracts.CountAsync(),invoices=await billing.Invoices.CountAsync(),payments=await billing.Payments.CountAsync(),orders=await commerce.ServiceOrders.CountAsync(),tickets=await commerce.MaintenanceTickets.CountAsync(),expenses=await commerce.SupplierExpenses.CountAsync() } };
var manifestPath=Path.Combine(backup,"demo-manifest.json");
await File.WriteAllTextAsync(manifestPath,JsonSerializer.Serialize(manifest,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine(JsonSerializer.Serialize(manifest.counts));
Console.WriteLine($"Backup and account manifest: {backup}");
Console.WriteLine("New demo.khach01..42 accounts use local demo password 123456; ENDED tenant accounts are inactive. Existing passwords unchanged.");
