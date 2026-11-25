@echo off
chcp 65001 >nul
echo ===============================================================================
echo     KHỞI CHẠY HỆ THỐNG QUẢN LÝ PHÒNG TRỌ THEO KIẾN TRÚC HƯỚNG DỊCH VỤ (SOA)
echo ===============================================================================
echo [1/6] Khởi chạy Auth Service (:5001 - auth.db)...
start "Auth Service (:5001)" cmd /k "cd services\auth-service && dotnet run"

echo [2/6] Khởi chạy Room Service (:5002 - room.db)...
start "Room Service (:5002)" cmd /k "cd services\room-service && dotnet run"

echo [3/6] Khởi chạy Contract Service (:5003 - contract.db)...
start "Contract Service (:5003)" cmd /k "cd services\contract-service && dotnet run"

echo [4/6] Khởi chạy Billing Service (:5004 - billing.db)...
start "Billing Service (:5004)" cmd /k "cd services\billing-service && dotnet run"

echo [5/6] Khởi chạy Commerce Service (:5005 - commerce.db)...
start "Commerce Service (:5005)" cmd /k "cd services\commerce-service && dotnet run"

echo [6/6] Khởi chạy Frontend Web Portal (:5000)...
start "Frontend Web Portal (:5000)" cmd /k "cd frontend && dotnet run"

echo ===============================================================================
echo     TẤT CẢ 5 DỊCH VỤ VÀ GIAO DIỆN ĐÃ ĐƯỢC MỞ TRÊN CÁC CỬA SỔ RIÊNG BIỆT!
echo     - Frontend Web:      http://localhost:5000
echo     - Auth Swagger:      http://localhost:5001/swagger
echo     - Room Swagger:      http://localhost:5002/swagger
echo     - Contract Swagger:  http://localhost:5003/swagger
echo     - Billing Swagger:   http://localhost:5004/swagger
echo     - Commerce Swagger:  http://localhost:5005/swagger
echo ===============================================================================
pause
