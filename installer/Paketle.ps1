<#
.SYNOPSIS
  Oyun Çevirmen'i dağıtıma hazırlar: testleri çalıştırır, uygulamayı tek klasör olarak yayımlar (.NET gömülü,
  kullanıcıya ayrıca bir şey kurdurmaz) ve Velopack ile kurulum dosyası + taşınabilir zip + güncelleme paketi üretir.

.EXAMPLE
  .\installer\Paketle.ps1 -Version 1.0.0
  .\installer\Paketle.ps1 -Version 1.0.1 -Repository https://github.com/kullanici/OyunCevirmen

  Çıktı: dist\  →  OyunCevirmen-win-Setup.exe (kullanıcılara verilecek dosya), OyunCevirmen-win-Portable.zip,
  *.nupkg ve releases.win.json (GitHub sürümüne yüklenir; otomatik güncelleme bunları okur).

  GitHub'a etiket (v1.0.1) itildiğinde .github/workflows/release.yml aynı işi kendisi yapar; bu betik elle
  denemek içindir.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Repository = "",
    [string] $SupabaseUrl = "",
    [string] $SupabaseAnonKey = "",
    [string] $CounterUrl = "",
    [switch] $SkipTests
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

# SDK'sı olan bir dotnet bul (PATH'teki yalnız çalışma zamanı olabilir; kullanıcıya özel kurulumu da dene).
$dotnet = $null
foreach ($candidate in @((Get-Command dotnet -ErrorAction SilentlyContinue).Source,
                         (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet-sdk\dotnet.exe"),
                         (Join-Path $env:ProgramFiles "dotnet\dotnet.exe"))) {
    if ($candidate -and (Test-Path $candidate) -and (& $candidate --list-sdks 2>$null | Select-String "^10\.")) { $dotnet = $candidate; break }
}
if (-not $dotnet) { throw ".NET 10 SDK bulunamadı: https://dotnet.microsoft.com/download" }

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Sürüm 1.2.3 biçiminde olmalı." }

Write-Host "== Testler" -ForegroundColor Cyan
if (-not $SkipTests) {
    & $dotnet test tests/OyunCevirmen.Tests -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Testler başarısız." }
}

Write-Host "== Yayımlama ($Version)" -ForegroundColor Cyan
# Her paketleme temiz başlar (aynı sürüm numarası yeniden paketlenebilsin). Önceki yayınlanmış sürüm, fark
# güncellemesi için aşağıda GitHub'dan indirilir.
$out = Join-Path $root "dist"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$publish = Join-Path $out "publish"
$props = @("-p:Version=$Version")
if ($Repository) { $props += "-p:UpdateRepository=$Repository" }
if ($SupabaseUrl) { $props += "-p:SupabaseUrl=$SupabaseUrl" }
if ($SupabaseAnonKey) { $props += "-p:SupabaseAnonKey=$SupabaseAnonKey" }
if ($CounterUrl) { $props += "-p:CounterUrl=$CounterUrl" }
& $dotnet publish src/OyunCevirmen.App -c Release -r win-x64 --self-contained true -o $publish --nologo -v q @props
if ($LASTEXITCODE -ne 0) { throw "Yayımlama başarısız." }

Write-Host "== Velopack paketi" -ForegroundColor Cyan
& $dotnet tool restore | Out-Null
if ($Repository) {
    # Önceki sürümü indir ki küçük "fark" güncellemesi de üretilsin (yoksa sorun değil).
    & $dotnet vpk download github --repoUrl $Repository --outputDir $out 2>$null
}
& $dotnet vpk pack `
    --packId OyunCevirmen `
    --packVersion $Version `
    --packDir $publish `
    --mainExe OyunCevirmen.exe `
    --packTitle "Oyun Çevirmen" `
    --icon src/OyunCevirmen.App/Assets/app.ico `
    --outputDir $out
if ($LASTEXITCODE -ne 0) { throw "Velopack paketlemesi başarısız." }

Write-Host ""
Write-Host "Hazır: $out" -ForegroundColor Green
Get-ChildItem $out -File | ForEach-Object { "  {0,-40} {1,7:N1} MB" -f $_.Name, ($_.Length / 1MB) }
