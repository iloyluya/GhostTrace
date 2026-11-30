# GhostTrace — geliştirme ortamını başlatır (Windows PowerShell)
# Kullanım:  powershell -ExecutionPolicy Bypass -File .\start-dev.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "[GhostTrace] Backend bağımlılıkları geri yükleniyor..." -ForegroundColor Cyan
dotnet restore "$root\GhostTrace.sln"

if (-not (Test-Path "$root\frontend\node_modules")) {
    Write-Host "[GhostTrace] Frontend bağımlılıkları kuruluyor (npm install)..." -ForegroundColor Cyan
    Push-Location "$root\frontend"; npm install; Pop-Location
}

Write-Host "[GhostTrace] Backend: http://localhost:5080  (Swagger: /swagger)" -ForegroundColor Green
Start-Process powershell -ArgumentList '-NoExit', '-Command', "Set-Location '$root\backend\GhostTrace.Api'; dotnet run --launch-profile GhostTrace.Api"

Write-Host "[GhostTrace] Frontend: http://localhost:5173" -ForegroundColor Green
Start-Process powershell -ArgumentList '-NoExit', '-Command', "Set-Location '$root\frontend'; npm run dev"

Start-Sleep -Seconds 6
Start-Process 'http://localhost:5173'
