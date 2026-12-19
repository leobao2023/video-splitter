$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$outExe = Join-Path $root "切视频小工具.exe"

& $csc /nologo /target:winexe /optimize+ `
    "/out:$outExe" `
    "/win32icon:$PSScriptRoot\app.ico" `
    "/win32manifest:$PSScriptRoot\app.manifest" `
    "/resource:$PSScriptRoot\app.ico,VideoSplitter.app.ico" `
    "/r:$wpfDir\PresentationFramework.dll" `
    "/r:$wpfDir\PresentationCore.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    "/r:System.Xaml.dll" `
    "/r:System.Windows.Forms.dll" `
    "$PSScriptRoot\FfmpegEngine.cs" `
    "$PSScriptRoot\MainWindow.cs"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}
Write-Host "Compiled successfully -> $outExe"
