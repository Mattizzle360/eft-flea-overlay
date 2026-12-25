$ErrorActionPreference = 'Stop'

if ([System.Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    Start-Process -FilePath 'powershell.exe' -ArgumentList @(
        '-STA',
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-WindowStyle', 'Hidden',
        '-File', ('"' + $MyInvocation.MyCommand.Path + '"')
    )
    exit 0
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$refDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpfDir = Join-Path $refDir 'WPF'
$winmdDir = 'C:\Windows\System32\WinMetadata'

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml, System.Xml, System.Web.Extensions, System.Drawing, System.Windows.Forms

$refs = @(
    (Join-Path $refDir 'System.dll'),
    (Join-Path $refDir 'System.Core.dll'),
    (Join-Path $refDir 'System.Runtime.dll'),
    (Join-Path $refDir 'System.Runtime.WindowsRuntime.dll'),
    (Join-Path $wpfDir 'PresentationFramework.dll'),
    (Join-Path $wpfDir 'PresentationCore.dll'),
    (Join-Path $wpfDir 'WindowsBase.dll'),
    (Join-Path $refDir 'System.Xaml.dll'),
    (Join-Path $refDir 'System.Xml.dll'),
    (Join-Path $refDir 'System.Web.Extensions.dll'),
    (Join-Path $refDir 'System.Drawing.dll'),
    (Join-Path $refDir 'System.Windows.Forms.dll'),
    (Join-Path $winmdDir 'Windows.Foundation.winmd'),
    (Join-Path $winmdDir 'Windows.Graphics.winmd'),
    (Join-Path $winmdDir 'Windows.Media.winmd'),
    (Join-Path $winmdDir 'Windows.Storage.winmd')
)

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

$cp = New-Object System.CodeDom.Compiler.CompilerParameters
$cp.GenerateInMemory = $true
$cp.GenerateExecutable = $false
foreach ($r in $refs) {
    [void]$cp.ReferencedAssemblies.Add($r)
}

try {
    $provider = New-Object Microsoft.CSharp.CSharpCodeProvider
    $results = $provider.CompileAssemblyFromFile($cp, [string[]]$sources)

    if ($results.Errors.HasErrors) {
        $msg = ($results.Errors | ForEach-Object { $_.ToString() }) -join "`r`n"
        $logDir = Join-Path $env:APPDATA 'TarkovFleaOverlay'
        if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
        Set-Content -Path (Join-Path $logDir 'startup.log') -Value ("[" + (Get-Date) + "] COMPILE ERROR:`r`n" + $msg) -Encoding UTF8
        [System.Windows.MessageBox]::Show("Compilation error:`r`n`r`n$msg", "EFT Flea Cursor Overlay", 'OK', 'Error') | Out-Null
        exit 1
    }

    [TarkovOverlay.Program]::Main([string[]]@())
} catch {
    $errText = $_.Exception.ToString()
    try {
        $logDir = Join-Path $env:APPDATA 'TarkovFleaOverlay'
        if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
        Set-Content -Path (Join-Path $logDir 'startup.log') -Value ("[" + (Get-Date) + "] LAUNCH ERROR:`r`n" + $errText) -Encoding UTF8
    } catch {}
    [System.Windows.MessageBox]::Show("Failed to launch EFT Flea Overlay:`r`n`r`n$errText", "EFT Flea Cursor Overlay", 'OK', 'Error') | Out-Null
    exit 1
}
