@echo off
setlocal
pushd "%~dp0" || exit /b 1

where dotnet >nul 2>&1
if errorlevel 1 (
    echo Khong tim thay dotnet. Kiem tra cai dat .NET SDK.
    popd
    exit /b 1
)

call :launch "Auth Service" "services\auth-service" 5001
call :launch "Room Service" "services\room-service" 5002
call :launch "Contract Service" "services\contract-service" 5003
call :launch "Billing Service" "services\billing-service" 5004
call :launch "Commerce Service" "services\commerce-service" 5005
call :launch "RAG Service" "services\rag-service" 5006
call :launch "Frontend Web Portal" "frontend" 5000 watch

echo.
echo Dang kiem tra 7 thanh phan...
powershell -NoProfile -Command "$routes = @{5000='/Auth/Login';5001='/swagger/index.html';5002='/swagger/index.html';5003='/swagger/index.html';5004='/swagger/index.html';5005='/swagger/index.html';5006='/api/health'}; $pending = [System.Collections.Generic.List[int]]::new(); $pending.AddRange([int[]](5000..5006)); $deadline = (Get-Date).AddSeconds(90); do { foreach ($port in $pending.ToArray()) { $url = 'http://localhost:' + $port + $routes[$port]; try { $r = Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 2 -ErrorAction Stop; if ($r.StatusCode -eq 200) { Write-Host ('  OK ' + $url); [void]$pending.Remove($port) } } catch {} }; if ($pending.Count) { Start-Sleep -Milliseconds 750 } } while ($pending.Count -and (Get-Date) -lt $deadline); try { $models = Invoke-RestMethod 'http://127.0.0.1:11434/api/tags' -TimeoutSec 3 -ErrorAction Stop; if (-not ($models.models.name | Where-Object { $_ -like 'qwen3:1.7b*' -or $_ -like 'qwen3:4b*' })) { Write-Warning 'Ollama chua co qwen3:1.7b. Chay: ollama pull qwen3:1.7b' }; if (-not ($models.models.name | Where-Object { $_ -like 'bge-m3*' })) { Write-Warning 'Ollama chua co bge-m3. Chay: ollama pull bge-m3' } } catch { Write-Warning 'Ollama chua chay. Mo Ollama de dung Hoi dap.' }; if ($pending.Count) { Write-Host ('  LOI - Chua san sang o cong: ' + ($pending -join ', ')); exit 1 }; exit 0"
set "CHECK_EXIT=%ERRORLEVEL%"

if "%CHECK_EXIT%"=="0" (
    echo Ca 7 thanh phan da phan hoi. Mo http://localhost:5000/Auth/Login
) else (
    echo Xem log trong cua so cua dich vu chua san sang.
)
popd
exit /b %CHECK_EXIT%

:launch
if not exist "%~2\*.csproj" (
    echo [LOI] %~1 - Khong tim thay project trong %~2
    exit /b 1
)
powershell -NoProfile -Command "if (Get-NetTCPConnection -State Listen -LocalPort %~3 -ErrorAction SilentlyContinue) { exit 0 }; exit 1"
if not errorlevel 1 (
    echo [DANG CHAY] %~1 - cong %~3
    if "%~4"=="watch" echo   Neu frontend hien tai chay bang dotnet run, hay dong cua so do roi mo lai file BAT de bat Hot Reload.
    exit /b 0
)
echo [KHOI DONG] %~1 - cong %~3
if "%~4"=="watch" (
    start "%~1 - Hot Reload" /D "%CD%\%~2" "%ComSpec%" /d /k dotnet watch run
) else (
    start "%~1" /D "%CD%\%~2" "%ComSpec%" /d /k dotnet run
)
exit /b %ERRORLEVEL%
