$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpfDir = Join-Path $refDir 'WPF'
$winmdDir = 'C:\Windows\System32\WinMetadata'
$outExe = Join-Path $root 'TarkovOverlay.exe'

if (-not (Test-Path $csc)) {
    throw "Could not find .NET Framework C# compiler at $csc"
}

$sources = @(
    (Join-Path $root 'src\NativeMethods.cs'),
    (Join-Path $root 'src\Models.cs'),
    (Join-Path $root 'src\TarkovApiService.cs'),
    (Join-Path $root 'src\MapDataService.cs'),
    (Join-Path $root 'src\MapImageService.cs'),
    (Join-Path $root 'src\TarkovLogWatcher.cs'),
    (Join-Path $root 'src\ScreenshotWatcher.cs'),
    (Join-Path $root 'src\MapWindow.cs'),
    (Join-Path $root 'src\ItemMatcher.cs'),
    (Join-Path $root 'src\HoverOcrScanner.cs'),
    (Join-Path $root 'src\StateStore.cs'),
    (Join-Path $root 'src\OverlayWindow.cs'),
    (Join-Path $root 'src\Program.cs')
)

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    "/win32icon:$(Join-Path $root 'icon.ico')",
    "/out:$outExe",
    "/r:$(Join-Path $refDir 'System.Runtime.dll')",
    "/r:$(Join-Path $refDir 'System.Runtime.WindowsRuntime.dll')",
    "/r:$(Join-Path $wpfDir 'PresentationFramework.dll')",
    "/r:$(Join-Path $wpfDir 'PresentationCore.dll')",
    "/r:$(Join-Path $wpfDir 'WindowsBase.dll')",
    "/r:$(Join-Path $refDir 'System.Xaml.dll')",
    "/r:$(Join-Path $refDir 'System.Xml.dll')",
    "/r:$(Join-Path $refDir 'System.Web.Extensions.dll')",
    "/r:$(Join-Path $refDir 'System.Drawing.dll')",
    "/r:$(Join-Path $refDir 'System.Windows.Forms.dll')",
    "/r:$(Join-Path $winmdDir 'Windows.Foundation.winmd')",
    "/r:$(Join-Path $winmdDir 'Windows.Graphics.winmd')",
    "/r:$(Join-Path $winmdDir 'Windows.Media.winmd')",
    "/r:$(Join-Path $winmdDir 'Windows.Storage.winmd')"
) + $sources

Write-Host "Compiling TarkovOverlay.exe..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Build succeeded: $outExe"
