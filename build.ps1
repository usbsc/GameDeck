param([string]$OutPath = "")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrEmpty($OutPath)) { $OutPath = Join-Path $root "GameDeck.exe" }
$winDir = $env:WINDIR
$fx = Join-Path $winDir "Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path (Join-Path $fx "PresentationFramework.dll"))) {
    $fx = Join-Path $winDir "Microsoft.NET\Framework\v4.0.30319"
}
$csc = Join-Path $fx "csc.exe"
if (-not (Test-Path $csc)) {
    throw "GameDeck needs the .NET Framework 4 compiler. It was not found at $csc"
}
$wpf = Join-Path $fx "WPF"
$refs = @(
    (Join-Path $wpf "PresentationCore.dll"),
    (Join-Path $wpf "PresentationFramework.dll"),
    (Join-Path $wpf "WindowsBase.dll"),
    (Join-Path $fx "System.Xaml.dll"),
    (Join-Path $fx "System.Drawing.dll"),
    (Join-Path $fx "System.Windows.Forms.dll"),
    (Join-Path $fx "System.Runtime.Serialization.dll"),
    "System.dll",
    "System.Core.dll"
)
$cscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/win32manifest:$root\src\GameDeck.exe.manifest",
    "/win32icon:$root\assets\GameDeck.ico",
    "/resource:$root\src\GameDeck.xaml,GameDeck.xaml",
    "/out:$OutPath"
)
foreach ($r in $refs) { $cscArgs += "/r:$r" }
foreach ($cover in Get-ChildItem (Join-Path $root "assets\covers") -Filter "*.jpg" -File | Sort-Object Name) {
    $cscArgs += "/resource:$($cover.FullName),covers/$($cover.Name)"
}
$cscArgs += @("$root\src\GameDeck.Backend.cs", "$root\src\GameDeck.Scanner.cs", "$root\src\GameDeck.Upscaler.cs", "$root\src\GameDeck.UI.cs", "$root\src\GameDeck.Bind.cs")
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built $OutPath"
