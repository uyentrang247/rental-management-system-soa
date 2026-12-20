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
var realisticTenantNames = new[]
{
    "Nguyễn Minh Anh", "Trần Quốc Bảo", "Lê Thu Hà", "Phạm Hoàng Nam", "Hoàng Ngọc Linh", "Võ Gia Huy",
    "Đặng Khánh Vy", "Bùi Đức Thịnh", "Đỗ Mai Phương", "Ngô Tuấn Kiệt", "Dương Thảo Nhi", "Phan Anh Quân",
    "Huỳnh Mỹ Duyên", "Trương Công Minh", "Lý Bảo Trâm", "Đinh Nhật Hào", "Mai Phương Thảo", "Vũ Tiến Đạt",
    "Cao Thùy Trang", "Lương Hải Đăng", "Tạ Ngọc Ánh", "Kiều Minh Khôi", "Châu Yến Nhi", "Hồ Trọng Nghĩa",
    "Đào Thanh Trúc", "Nguyễn Hữu Phước", "Trần Lan Anh", "Lê Văn Hậu", "Phạm Kiều Oanh", "Hoàng Phúc An",
    "Võ Thị Như Ý", "Đặng Quốc Khánh", "Bùi Minh Tâm", "Đỗ Quang Vinh", "Ngô Hồng Ngọc", "Phan Tấn Phát",
    "Huỳnh Gia Hân", "Trương Vĩnh Khang", "Lý Thị Bích", "Đinh Hoài Nam", "Mai Thanh Hằng", "Vũ Minh Quân"
};
var phonePrefixes = new[] { "0905", "0914", "0935", "0987", "0972", "0963", "0948", "0903" };
var branchConfigs = new[]
{
    ("Ánh Dương - Cơ sở Nguyễn Tất Thành", "124 Nguyễn Tất Thành, Phường Lý Thường Kiệt, Quy Nhơn", "Gần Đại học Quy Nhơn & Quảng trường Trung tâm", 13.7608, 109.2178),
    ("Ánh Dương - Cơ sở Lê Hồng Phong", "86 Lê Hồng Phong, Phường Trần Phú, Quy Nhơn", "Gần siêu thị Co.opmart & trung tâm TP", 13.7665, 109.2226),
    ("Bình Minh - Cơ sở Hoàng Văn Thụ", "42 Hoàng Văn Thụ, Phường Ngô Mây, Quy Nhơn", "Cách cổng sau Đại học Quy Nhơn 400m", 13.7574, 109.2145),
    ("Bình Minh - Cơ sở Xuân Diệu", "158 Xuân Diệu, Phường Hải Cảng, Quy Nhơn", "Gần bãi biển Quy Nhơn & phố ẩm thực", 13.7642, 109.2335),
    ("Hoa Sen - Cơ sở Tây Sơn", "210 Tây Sơn, Phường Quang Trung, Quy Nhơn", "Gần Bến xe Quy Nhơn & Bệnh viện Đa khoa tỉnh", 13.7512, 109.2054),
    ("Hoa Sen - Cơ sở Trần Hưng Đạo", "305 Trần Hưng Đạo, Phường Thị Nại, Quy Nhơn", "Khu dân cư yên tĩnh, gần chợ Đầm", 13.7718, 109.2261)
};
var maintenanceTemplates = new[]
{
    ("Máy lạnh kém lạnh, cần kiểm tra gas", "Máy lạnh phòng ngủ"),
    ("Vòi sen bị rò nước ở khớp nối", "Nhà vệ sinh"),
    ("Bóng đèn LED trần chập chờn không sáng", "Phòng chính"),
    ("Ổ cắm điện cạnh bàn học bị lỏng", "Góc học tập"),
    ("Khóa cửa phòng hơi kẹt khi mở từ bên trong", "Cửa chính"),
    ("Ống thoát nước bồn rửa mặt chảy chậm", "Nhà vệ sinh"),
    ("Quạt treo tường phát tiếng kêu lớn", "Phòng chính"),
    ("Bình nóng lạnh lên nước chậm", "Nhà vệ sinh")
};
var locations = new[] { "Quy Nhơn", "An Nhơn", "Tuy Phước", "Phù Cát", "Pleiku", "Đắk Lắk" };
var tenantAccounts = new List<object>();
var owners = new List<User>();
for (var i=0;i<3;i++)
{
    var username = i == 0 ? "chutro" : $"chutro{i+1}";
    var owner = await auth.Users.SingleOrDefaultAsync(u=>u.Username==username);
    if (owner is null)
    {
        owner = new User { Username=username, PasswordHash=passwordHash, FullName=ownerNames[i], Email=$"{username}.troquynhon@gmail.com", Phone=$"09051234{i+1:D2}", Role="LANDLORD", IsActive=true };
        auth.Users.Add(owner); await auth.SaveChangesAsync();
    }
    if (owner.Role != "LANDLORD" || !owner.IsActive || owner.IsDeleted) throw new InvalidOperationException($"Existing owner {username} is not an active landlord; no changes committed.");
    owners.Add(owner);
}
var products = new Dictionary<long, List<UtilityProduct>>();
foreach (var owner in owners)
{
    var list = new List<UtilityProduct>();
    var definitions = new[]
    {
        ("Nước bình Lavie 20L", 45000m, 28000m, 45),
        ("Giặt sấy quần áo (5kg)", 60000m, 30000m, 80),
        ("Vệ sinh phòng định kỳ", 150000m, 90000m, 30),
        ("Thùng nước suối 500ml (24 chai)", 110000m, 75000m, 25)
    };
    foreach (var (name,price,cost,stock) in definitions)
    {
        var product=await commerce.UtilityProducts.SingleOrDefaultAsync(p=>p.LandlordId==owner.Id && p.Name==name);
        if (product is null) { product=new UtilityProduct { LandlordId=owner.Id,Name=name,UnitPrice=price,CostPrice=cost,StockQuantity=stock }; commerce.UtilityProducts.Add(product); await commerce.SaveChangesAsync(); }
        list.Add(product);
    }
    products[owner.Id]=list;
}
static string Slugify(string s)
{
    var norm = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
    var sb = new StringBuilder();
    foreach (var ch in norm)
    {
        var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch);
        if (cat == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
        if (ch == 'đ') sb.Append('d');
        else if (char.IsLetterOrDigit(ch)) sb.Append(ch);
    }
    return sb.ToString();
}
for (var b=0;b<6;b++)
{
    var owner=owners[b/2];
    var (branchName, branchAddr, branchLandmark, branchLat, branchLng) = branchConfigs[b];
    var branch=await room.Branches.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.Name==branchName && x.LandlordId==owner.Id);
    if (branch is null)
    {
        branch=new Branch { Name=branchName,LandlordId=owner.Id,Address=branchAddr,District="Quy Nhơn",City="Bình Định",Latitude=branchLat,Longitude=branchLng,Landmark=branchLandmark,Description="Khu trọ an ninh, có camera 24/7, nhà xe rộng và wifi tốc độ cao.",IsActive=true };
        room.Branches.Add(branch); await room.SaveChangesAsync();
    }
    for(var r=1;r<=8;r++)
    {
        var roomCode=$"DM{b+1}-{r:D2}";
        var unit=await room.Rooms.IgnoreQueryFilters().SingleOrDefaultAsync(x=>x.BranchId==branch.Id && x.RoomCode==roomCode);
        if(unit is null)
        {
            var rent=2200000m+(b/2)*600000+r*100000;
            unit=new RoomEntity { BranchId=branch.Id,RoomCode=roomCode,Name=$"Phòng {r:D2} - {(r%2==0?"Có gác":"Studio")}",Floor=1+(r-1)/4,Area=20+r,BasePrice=rent,DepositAmount=rent,MaxOccupants=r%2==0?3:2,RoomType=r%2==0?"Có gác":"Studio",Amenities="Wifi, WC riêng, kệ bếp, máy lạnh",Status=r==8 && b%2==1?"MAINTENANCE":"AVAILABLE",Description="Phòng thoáng mát, sạch sẽ, ánh sáng tự nhiên và an ninh tốt." };
            room.Rooms.Add(unit); await room.SaveChangesAsync();
        }
        if(r==8)
        {
            var wlName = realisticTenantNames[(b * 5) % realisticTenantNames.Length];
            var email=$"{Slugify(wlName)}.{b+1}@gmail.com";
            if(!await room.RoomWaitlists.IgnoreQueryFilters().AnyAsync(x=>x.RoomId==unit.Id && x.Email==email))
                room.RoomWaitlists.Add(new RoomWaitlist { RoomId=unit.Id,FullName=wlName,PhoneNumber=$"{phonePrefixes[b%phonePrefixes.Length]}{102340+b*137:D6}",Email=email,DesiredMoveInDate=today.AddDays(7+b*2),PriorityOrder=1,Status="WAITING",Note="Mong muốn xem phòng vào cuối tuần." });
            continue;
        }
        var index=b*7+r;
        var fullName=realisticTenantNames[(index-1)%realisticTenantNames.Length];
        var username=$"{Slugify(fullName)}{index:D2}";
        var phone=$"{phonePrefixes[index%phonePrefixes.Length]}{210400+index*173:D6}";
        var emailAddr=$"{Slugify(fullName)}.{index:D2}@gmail.com";
        var status=r<=5?"ACTIVE":r==6?"DRAFT":"ENDED";
        var user=await auth.Users.SingleOrDefaultAsync(u=>u.Username==username);
        if(user is null)
        {
            user=new User { Username=username,PasswordHash=passwordHash,FullName=fullName,Email=emailAddr,Phone=phone,Role="TENANT",IsActive=status!="ENDED" };
            auth.Users.Add(user); await auth.SaveChangesAsync();
        }
        var identity=$"05220{index%10}{104500+index*311:D6}";
        var tenant=await contract.TenantProfiles.IgnoreQueryFilters().SingleOrDefaultAsync(t=>t.LandlordId==owner.Id && t.IdentityCard==identity);
        if(tenant is null)
        {
            tenant=new TenantProfile { LandlordId=owner.Id,UserId=user.Id,FullName=fullName,IdentityCard=identity,PhoneNumber=phone,Email=user.Email,DateOfBirth=new DateTime(1998+index%9,1+index%12,1+index%26),Hometown=locations[index%6] };
            contract.TenantProfiles.Add(tenant); await contract.SaveChangesAsync();
        }
        var contractCode=$"HD-{year}-{b+1}{r:D2}";
        var agreement=await contract.TenancyContracts.IgnoreQueryFilters().SingleOrDefaultAsync(c=>c.ContractCode==contractCode);
        if(agreement is null)
        {
            agreement=new TenancyContract { ContractCode=contractCode,LandlordId=owner.Id,BranchId=branch.Id,RoomId=unit.Id,RoomCode=roomCode,TenantId=tenant.Id,RoomMaxOccupants=unit.MaxOccupants,StartDate=r==6?today.AddDays(10):new DateTime(year,1,1),EndDate=new DateTime(year+1,12,31),MonthlyRent=unit.BasePrice,DepositAmount=unit.DepositAmount,Status=status };
            if(status=="ENDED") { agreement.ActualEndDate=new DateTime(year,Math.Min(9,today.Month),Math.Min(10,today.Day)); agreement.DepositRefundAmount=unit.DepositAmount; agreement.DeductionAmount=0;agreement.TerminationNote="Đã bàn giao hiện trạng tốt và hoàn trả tiền cọc."; }
            contract.TenancyContracts.Add(agreement); await contract.SaveChangesAsync();
            if(status=="ACTIVE") { unit.Status="OCCUPIED";unit.ActiveContractId=agreement.Id; }
        }
        tenantAccounts.Add(new { username, fullName, owner=owner.Username, room=roomCode, contract=contractCode, status });
        if(status=="DRAFT") continue;
        if(!await contract.HandoverRecords.IgnoreQueryFilters().AnyAsync(h=>h.ContractId==agreement.Id && h.HandoverType=="CHECK_IN"))
            contract.HandoverRecords.Add(new HandoverRecord { ContractId=agreement.Id,HandoverType="CHECK_IN",HandoverDate=agreement.StartDate,ElectricMeterReading=1000+index*10,WaterMeterReading=100+index,AssetChecklistJson="[]",Notes="Bàn giao 2 chìa khóa, giường, tủ, máy lạnh hoạt động ổn định." });
        var maxMonth=status=="ENDED"?Math.Min(9,today.Month):today.Month;
        for(var m=1;m<=maxMonth;m++)
        {
            var invoiceCode=$"INV-{year}{m:D2}-{index:D3}";
            if(!await billing.Invoices.AnyAsync(i=>i.InvoiceCode==invoiceCode))
            {
                var electricity=(45+index*3+m*2)*3500m;
                var water=(3+index%5)*15000m;
                var total=agreement.MonthlyRent+electricity+water+50000;
                var paid=status=="ENDED" || m<today.Month-1 || index%3!=0;
                var partial=!paid && index%2==0;
                var paidAmount=paid?total:partial?1000000m:0m;
                var invoice=new Invoice { InvoiceCode=invoiceCode,ContractId=agreement.Id,RoomId=unit.Id,RoomCode=roomCode,TenantName=fullName,TenantUserId=user.Id,BillingMonth=m,BillingYear=year,RoomCharge=agreement.MonthlyRent,ElectricityCharge=electricity,WaterCharge=water,ServiceCharge=50000,TotalAmount=total,PaidAmount=paidAmount,Status=paid?"PAID":partial?"PARTIALLY_PAID":"ISSUED",DueDate=new DateTime(year,m,7).AddHours(-7),PaidAt=paid?UtcDate(m,5):null,CreatedAt=UtcDate(m,1),Notes=$"Tiền phòng & điện nước kỳ {m:D2}/{year}" };
                billing.Invoices.Add(invoice);await billing.SaveChangesAsync();
                if(paidAmount>0) billing.Payments.Add(new Payment { InvoiceId=invoice.Id,Amount=paidAmount,IdempotencyKey=$"seed-{invoiceCode}",PaymentMethod=index%2==0?"VIETQR":"CASH",RecordedByUserId=owner.Id,PaidAt=UtcDate(m,5),Notes=index%2==0?"Chuyển khoản VietQR":"Thanh toán tiền mặt" });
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
        // Rải phiếu báo hỏng trên nhiều phòng khác nhau (r = 1..5) thay vì dồn hết vào 1 phòng
        if(r<=5 && (b+r)%2==0)
        {
            var ticketMonth = Math.Max(1, today.Month - ((index % 6)));
            var (tDesc, tLoc) = maintenanceTemplates[(index + ticketMonth) % maintenanceTemplates.Length];
            var description = $"{tDesc} (Phòng {roomCode})";
            if(!await commerce.MaintenanceTickets.AnyAsync(t=>t.LandlordId==owner.Id && t.Description==description))
            {
                var resolved = ticketMonth < today.Month || r % 2 == 1;
                commerce.MaintenanceTickets.Add(new MaintenanceTicket { TenantUserId=user.Id,LandlordId=owner.Id,ContractId=agreement.Id,RoomId=unit.Id,Description=description,Location=tLoc,Status=resolved?"RESOLVED":b%2==0?"OPEN":"IN_PROGRESS",RepairCost=resolved?250000m+(index%5)*75000:null,TenantCharge=resolved && r%3==0?100000m:resolved?0m:null,CreatedAt=UtcDate(ticketMonth,3+(index%12)),UpdatedAt=resolved?UtcDate(ticketMonth,Math.Min(25,5+(index%12))):null });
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
            var supplier=category=="ELECTRICITY"?"Điện lực Quy Nhơn (EVN)":category=="WATER"?"Cấp thoát nước Bình Định":"Phí vệ sinh & bảo trì khu trọ";
            if(await commerce.SupplierExpenses.AnyAsync(e=>e.LandlordId==owner.Id && e.Year==year && e.Month==m && e.SupplierName==supplier)) continue;
            var amount=category=="ELECTRICITY"?3200000L+m*85000:category=="WATER"?650000L+m*10000:m==8?45000000L:350000L;
            commerce.SupplierExpenses.Add(new SupplierExpense { LandlordId=owner.Id,Year=year,Month=m,Category=category,SupplierName=supplier,PaidOn=new DateOnly(year,m,Math.Min(6,m==today.Month?today.Day:28)),Amount=amount,Note=m==8 && category=="OTHER"?"Nâng cấp nội thất và sơn sửa toàn dãy":"Chi phí vận hành định kỳ hàng tháng" });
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
Console.WriteLine("New tenant demo accounts use local password 123456; ENDED tenant accounts are inactive. Existing passwords unchanged.");
