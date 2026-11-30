# GhostTrace — tek süreçli üretim derlemesi
# Frontend derlenir, backend'in wwwroot klasörüne kopyalanır ve backend yayınlanır.
# Sonuç:  publish\GhostTrace.Api.exe  →  http://localhost:5080 adresinde arayüz + API birlikte çalışır.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Push-Location "$root\frontend"
if (-not (Test-Path node_modules)) { npm install }
npm run build
Pop-Location

$wwwroot = "$root\backend\GhostTrace.Api\wwwroot"
if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
Copy-Item "$root\frontend\dist" $wwwroot -Recurse

dotnet publish "$root\backend\GhostTrace.Api\GhostTrace.Api.csproj" -c Release -o "$root\publish"
Write-Host "Hazır: $root\publish\GhostTrace.Api.exe --urls http://localhost:5080" -ForegroundColor Green
