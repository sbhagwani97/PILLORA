param(
    [string]$InstallDir = "$env:LOCALAPPDATA\Programs\Pillora"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $repoRoot "src\Pillora\Pillora.csproj"
$dotnet = if (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe") {
    "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"
} else {
    "dotnet"
}

Get-Process -Name Pillora -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

& $dotnet publish $proj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o $InstallDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Ensure WinUI 3 compiled resources (PRI/XBF) are present for unpackaged self-contained builds
$relBin = Join-Path $repoRoot "src\Pillora\bin\x64\Release\net9.0-windows10.0.19041.0\win-x64"
Copy-Item (Join-Path $relBin "Pillora.pri") $InstallDir -Force
Copy-Item (Join-Path $relBin "*.xbf") $InstallDir -Force
Copy-Item (Join-Path $relBin "UI") $InstallDir -Recurse -Force

# Desktop & Start Menu shortcuts
$ws = New-Object -ComObject WScript.Shell
$exe = Join-Path $InstallDir "Pillora.exe"
$ico = Join-Path $InstallDir "Assets\pillora.ico"
$shortcuts = @(
    (Join-Path ([Environment]::GetFolderPath("Desktop")) "PILLORA.lnk"),
    (Join-Path ([Environment]::GetFolderPath("Programs")) "PILLORA.lnk")
)
foreach ($path in $shortcuts) {
    $sc = $ws.CreateShortcut($path)
    $sc.TargetPath = $exe
    $sc.WorkingDirectory = $InstallDir
    $sc.IconLocation = $ico
    $sc.Description = "PILLORA — Everything, one little pill."
    $sc.Save()
}

Write-Host "Installed standalone PILLORA to $InstallDir"
Write-Host "Desktop & Start Menu shortcuts updated!"
