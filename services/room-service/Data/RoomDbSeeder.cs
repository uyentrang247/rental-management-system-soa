using System;
using System.Collections.Generic;
using System.Linq;
using RentalManagement.Services.Room.Common;
using RentalManagement.Services.Room.Models.Entities;

namespace RentalManagement.Services.Room.Data;

public static class RoomDbSeeder
{
    public static void Seed(RoomDbContext db)
    {
        if (!db.Branches.Any())
        {
            SeedInitialBranchesAndRooms(db);
        }

        SeedAdditionalMapTestBranches(db);
    }

    private static void SeedInitialBranchesAndRooms(RoomDbContext db)
    {

        var branch1 = new Branch
        {
            Name = "Nhà trọ Ánh Dương - Cơ sở An Dương Vương",
            Address = "170 An Dương Vương, Nguyễn Văn Cừ",
            District = "Quy Nhơn",
            City = "Bình Định",
            Latitude = 13.7589,
            Longitude = 109.2186,
            Landmark = "Cách Đại học Quy Nhơn 200m",
            Description = "Dãy trọ sinh viên an ninh, có camera 24/7, nhà xe rộng.",
            LandlordId = 2,
            IsActive = true
        };

        var branch2 = new Branch
        {
            Name = "Nhà trọ Ánh Dương - Cơ sở Ngô Mây",
            Address = "45 Ngô Mây, Phường Ngô Mây",
            District = "Quy Nhơn",
            City = "Bình Định",
            Latitude = 13.7634,
            Longitude = 109.2162,
            Landmark = "Gần Đại học Quy Nhơn & Siêu thị Co.opmart",
            Description = "Phòng mới xây, có gác lửng, wifi tốc độ cao, đóng cổng 24h00.",
            LandlordId = 2,
            IsActive = true
        };

        var branch3 = new Branch
        {
            Name = "Nhà trọ Bình Minh - Cơ sở Ghềnh Ráng",
            Address = "88 Hàn Mặc Tử, Phường Ghềnh Ráng",
            District = "Quy Nhơn",
            City = "Bình Định",
            Latitude = 13.7512,
            Longitude = 109.2145,
            Landmark = "Gần Bến xe Quy Nhơn & Biển Ghềnh Ráng",
            Description = "Khu trọ thoáng mát gần biển, cho phép nuôi thú cưng nhỏ dưới 5kg.",
            LandlordId = 4,
            IsActive = true
        };

        var branch4 = new Branch
        {
            Name = "Khu trọ Cao cấp Hoa Sen - Cơ sở Xuân Diệu",
            Address = "120 Xuân Diệu, Phường Hải Cảng",
            District = "Quy Nhơn",
            City = "Bình Định",
            Latitude = 13.7705,
            Longitude = 109.2351,
            Landmark = "Mặt tiền biển Xuân Diệu, gần Cảng Quy Nhơn",
            Description = "Căn hộ mini & sleepbox cao cấp, nhận diện khuôn mặt 24/7, bếp chung tầng 5.",
            LandlordId = 7,
            IsActive = true
        };

        db.Branches.AddRange(branch1, branch2, branch3, branch4);
        db.SaveChanges();

        var rooms = new List<RoomEntity>
        {
            new()
            {
                BranchId = branch1.Id, RoomCode = "P101", Name = "Phòng 101 - Tiêu chuẩn", Floor = 1,
                Area = 20, BasePrice = 2200000, DepositAmount = 2200000, MaxOccupants = 2,
                RoomType = "Tiêu chuẩn", Amenities = "Wifi, WC riêng, Giường, Quạt",
                Status = RoomStatuses.Available, Description = "Phòng tầng trệt thoáng mát, gần cổng."
            },
            new()
            {
                BranchId = branch1.Id, RoomCode = "P102", Name = "Phòng 102 - Có gác", Floor = 1,
                Area = 24, BasePrice = 2600000, DepositAmount = 2600000, MaxOccupants = 3,
                RoomType = "Có gác", Amenities = "Máy lạnh, Wifi, WC riêng, Gác lửng",
                Status = RoomStatuses.Occupied, ActiveContractId = 1001, Description = "Đang có 2 sinh viên ở."
            },
            new()
            {
                BranchId = branch1.Id, RoomCode = "P103", Name = "Phòng 103 - Tiêu chuẩn", Floor = 1,
                Area = 18, BasePrice = 2000000, DepositAmount = 2000000, MaxOccupants = 2,
                RoomType = "Tiêu chuẩn", Amenities = "Wifi, WC riêng, Kệ bếp",
                Status = RoomStatuses.Maintenance, Description = "Đang bảo trì hệ thống vòi nước và sơn lại tường."
            },
            new()
            {
                BranchId = branch1.Id, RoomCode = "P201", Name = "Phòng 201 - Ban công", Floor = 2,
                Area = 25, BasePrice = 2800000, DepositAmount = 2800000, MaxOccupants = 3,
                RoomType = "Có gác", Amenities = "Máy lạnh, Ban công, Wifi, WC riêng, Gác lửng",
                Status = RoomStatuses.Available, Description = "Phòng có ban công đón nắng sáng."
            },
            new()
            {
                BranchId = branch1.Id, RoomCode = "P202", Name = "Phòng 202 - Studio", Floor = 2,
                Area = 28, BasePrice = 3200000, DepositAmount = 3200000, MaxOccupants = 3,
                RoomType = "Studio", Amenities = "Máy lạnh, Tủ lạnh, Máy nước nóng, Wifi, WC riêng",
                Status = RoomStatuses.Occupied, ActiveContractId = 1002, Description = "Phòng đầy đủ nội thất."
            },
            new()
            {
                BranchId = branch2.Id, RoomCode = "B101", Name = "Phòng B101 - Có gác", Floor = 1,
                Area = 22, BasePrice = 2500000, DepositAmount = 2500000, MaxOccupants = 2,
                RoomType = "Có gác", Amenities = "Máy lạnh, Gác lửng, Wifi, WC riêng",
                Status = RoomStatuses.Available, Description = "Gần cầu thang, yên tĩnh."
            },
            new()
            {
                BranchId = branch2.Id, RoomCode = "B102", Name = "Phòng B102 - Cao cấp", Floor = 1,
                Area = 30, BasePrice = 3500000, DepositAmount = 3500000, MaxOccupants = 4,
                RoomType = "Cao cấp", Amenities = "Máy lạnh, Tủ lạnh, Máy giặt chung, Ban công, Wifi",
                Status = RoomStatuses.Occupied, ActiveContractId = 1003, Description = "Phòng rộng phù hợp nhóm 3-4 sinh viên ở ghép."
            },
            new()
            {
                BranchId = branch2.Id, RoomCode = "B201", Name = "Phòng B201 - Tiêu chuẩn", Floor = 2,
                Area = 20, BasePrice = 2300000, DepositAmount = 2300000, MaxOccupants = 2,
                RoomType = "Tiêu chuẩn", Amenities = "Wifi, WC riêng, Kệ bếp",
                Status = RoomStatuses.Maintenance, Description = "Đang nâng cấp đường dây điện."
            },
            new()
            {
                BranchId = branch3.Id, RoomCode = "BM101", Name = "Phòng BM101 - Gần biển", Floor = 1,
                Area = 24, BasePrice = 2500000, DepositAmount = 2500000, MaxOccupants = 2,
                RoomType = "Tiêu chuẩn", Amenities = "Máy lạnh, Wifi, WC riêng, Cho nuôi thú cưng nhỏ",
                Status = RoomStatuses.Occupied, ActiveContractId = 1004, Description = "Đang có khách thuê Phạm Quốc Bảo ở."
            },
            new()
            {
                BranchId = branch3.Id, RoomCode = "BM102", Name = "Phòng BM102 - Ban công thoáng", Floor = 1,
                Area = 22, BasePrice = 2400000, DepositAmount = 2400000, MaxOccupants = 2,
                RoomType = "Có gác", Amenities = "Wifi, WC riêng, Gác lửng, Cho nuôi thú cưng nhỏ",
                Status = RoomStatuses.Available, Description = "Phòng trống thoáng mát, gần Bến xe Quy Nhơn."
            },
            new()
            {
                BranchId = branch3.Id, RoomCode = "BM201", Name = "Phòng BM201 - Studio View Biển", Floor = 2,
                Area = 28, BasePrice = 2900000, DepositAmount = 2900000, MaxOccupants = 3,
                RoomType = "Studio", Amenities = "Máy lạnh, Tủ lạnh, Ban công, Wifi, WC riêng",
                Status = RoomStatuses.Available, Description = "Phòng rộng rãi đón gió biển Ghềnh Ráng."
            },
            new()
            {
                BranchId = branch4.Id, RoomCode = "HS301", Name = "Căn hộ HS301 - View Biển Xuân Diệu", Floor = 3,
                Area = 32, BasePrice = 4200000, DepositAmount = 8400000, MaxOccupants = 2,
                RoomType = "Cao cấp", Amenities = "Máy lạnh, Tủ lạnh, Khóa khuôn mặt 24/7, Bếp chung tầng 5, Thang máy",
                Status = RoomStatuses.Occupied, ActiveContractId = 1005, Description = "Đang có khách thuê Đỗ Hoàng Nam ở."
            },
            new()
            {
                BranchId = branch4.Id, RoomCode = "HS302", Name = "Căn hộ HS302 - Full Nội Thất", Floor = 3,
                Area = 30, BasePrice = 4000000, DepositAmount = 8000000, MaxOccupants = 2,
                RoomType = "Cao cấp", Amenities = "Máy lạnh, Tủ lạnh, Máy nước nóng, Khóa khuôn mặt 24/7, Thang máy",
                Status = RoomStatuses.Available, Description = "Căn hộ mới bàn giao, miễn phí nước sinh hoạt."
            }
        };

        db.Rooms.AddRange(rooms);
        db.SaveChanges();

        var occupiedRoom = rooms.First(r => r.RoomCode == "P102");
        var occupiedRoom2 = rooms.First(r => r.RoomCode == "B102");

        db.RoomWaitlists.AddRange(
            new RoomWaitlist
            {
                RoomId = occupiedRoom.Id,
                FullName = "Nguyễn Minh Khoa",
                PhoneNumber = "0912345678",
                Email = "khoa.nm@qnu.edu.vn",
                DesiredMoveInDate = DateTime.UtcNow.AddDays(15),
                Note = "Muốn thuê vào đầu tháng sau, ở 2 người.",
                Status = WaitlistStatuses.Waiting,
                PriorityOrder = 1
            },
            new RoomWaitlist
            {
                RoomId = occupiedRoom2.Id,
                FullName = "Trần Thị Thảo Vy",
                PhoneNumber = "0987654321",
                Email = "vy.ttt@qnu.edu.vn",
                DesiredMoveInDate = DateTime.UtcNow.AddDays(20),
                Note = "Nhóm 3 sinh viên năm 2 muốn đăng ký chờ phòng rộng.",
                Status = WaitlistStatuses.Waiting,
                PriorityOrder = 1
            }
        );

        db.SaveChanges();
    }

    private static void SeedAdditionalMapTestBranches(RoomDbContext db)
    {
        var extraBranches = new (Branch Branch, RoomEntity[] Rooms)[]
        {
            (
                new Branch
                {
                    Name = "Nhà trọ Sinh Viên An Phú - Cơ sở ĐH FPT",
                    Address = "24 Võ Nguyên Giáp, KĐT An Phú Thịnh, Phường Nhơn Bình",
                    District = "Quy Nhơn",
                    City = "Bình Định",
                    Latitude = 13.8028,
                    Longitude = 109.2179,
                    Landmark = "Cách Đại học FPT Quy Nhơn 300m",
                    Description = "Khu trọ mới dành cho sinh viên ĐH FPT, wifi cáp quang, bãi giữ xe rộng có camera.",
                    LandlordId = 2,
                    IsActive = true
                },
                new[]
                {
                    new RoomEntity
                    {
                        RoomCode = "AP101", Name = "Phòng AP101 - Sinh viên FPT", Floor = 1,
                        Area = 20, BasePrice = 2100000, DepositAmount = 2100000, MaxOccupants = 2,
                        RoomType = "Tiêu chuẩn", Amenities = "Wifi, WC riêng, Bàn học, Quạt, Kệ bếp",
                        Status = RoomStatuses.Available, Description = "Phòng thoáng gần cổng ĐH FPT Quy Nhơn."
                    },
                    new RoomEntity
                    {
                        RoomCode = "AP102", Name = "Phòng AP102 - Gác lửng máy lạnh", Floor = 2,
                        Area = 25, BasePrice = 2700000, DepositAmount = 2700000, MaxOccupants = 3,
                        RoomType = "Có gác", Amenities = "Máy lạnh, Gác lửng, Wifi, WC riêng, Ban công",
                        Status = RoomStatuses.Available, Description = "Phòng rộng rãi cho nhóm 2-3 sinh viên."
                    }
                }
            ),
            (
                new Branch
                {
                    Name = "Nhà trọ Nguyễn Huệ - Gần Bệnh viện Đa khoa",
                    Address = "112 Nguyễn Huệ, Phường Trần Phú",
                    District = "Quy Nhơn",
                    City = "Bình Định",
                    Latitude = 13.7729,
                    Longitude = 109.2304,
                    Landmark = "Đối diện Bệnh viện Đa khoa tỉnh Bình Định",
                    Description = "Khu trung tâm thành phố, thuận tiện đi làm, gần bệnh viện và công viên biển.",
                    LandlordId = 4,
                    IsActive = true
                },
                new[]
                {
                    new RoomEntity
                    {
                        RoomCode = "NH201", Name = "Phòng NH201 - Trung tâm", Floor = 2,
                        Area = 24, BasePrice = 2900000, DepositAmount = 2900000, MaxOccupants = 2,
                        RoomType = "Tiêu chuẩn", Amenities = "Máy lạnh, Máy nước nóng, Wifi, WC riêng",
                        Status = RoomStatuses.Available, Description = "Yên tĩnh, an ninh khóa vân tay."
                    },
                    new RoomEntity
                    {
                        RoomCode = "NH202", Name = "Phòng NH202 - Studio Full đồ", Floor = 3,
                        Area = 28, BasePrice = 3400000, DepositAmount = 3400000, MaxOccupants = 2,
                        RoomType = "Studio", Amenities = "Máy lạnh, Tủ lạnh, Máy giặt chung, Ban công, Wifi",
                        Status = RoomStatuses.Available, Description = "Đầy đủ nội thất, dọn vào ở ngay."
                    }
                }
            ),
            (
                new Branch
                {
                    Name = "Khu trọ Xanh Vũng Chua - Gần Siêu thị GO!",
                    Address = "56 Tây Sơn, Phường Ghềnh Ráng",
                    District = "Quy Nhơn",
                    City = "Bình Định",
                    Latitude = 13.7544,
                    Longitude = 109.2096,
                    Landmark = "Cách Siêu thị GO! Quy Nhơn 250m, gần Bến xe",
                    Description = "Khu trọ giá hợp lý gần siêu thị GO!, tiện mua sắm và di chuyển.",
                    LandlordId = 7,
                    IsActive = true
                },
                new[]
                {
                    new RoomEntity
                    {
                        RoomCode = "VC101", Name = "Phòng VC101 - Tiết kiệm", Floor = 1,
                        Area = 18, BasePrice = 1900000, DepositAmount = 1900000, MaxOccupants = 2,
                        RoomType = "Tiêu chuẩn", Amenities = "Wifi, WC riêng, Giường, Quạt",
                        Status = RoomStatuses.Available, Description = "Phòng giá tốt gần siêu thị GO! và Bến xe."
                    },
                    new RoomEntity
                    {
                        RoomCode = "VC102", Name = "Phòng VC102 - Có gác thoáng", Floor = 2,
                        Area = 23, BasePrice = 2600000, DepositAmount = 2600000, MaxOccupants = 3,
                        RoomType = "Có gác", Amenities = "Máy lạnh, Gác lửng, Wifi, WC riêng, Chỗ phơi đồ",
                        Status = RoomStatuses.Available, Description = "Phòng sáng thoáng, gần tuyến xe buýt."
                    }
                }
            )
        };

        var existingNames = db.Branches
            .Select(b => b.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (branch, branchRooms) in extraBranches)
        {
            if (existingNames.Contains(branch.Name))
            {
                continue;
            }

            db.Branches.Add(branch);
            db.SaveChanges();

            foreach (var room in branchRooms)
            {
                room.BranchId = branch.Id;
                db.Rooms.Add(room);
            }
            db.SaveChanges();
            existingNames.Add(branch.Name);
        }
    }
}
