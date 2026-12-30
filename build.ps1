param(
    [switch]$Run,
    [switch]$AutoStart
)

$ErrorActionPreference = "Stop"
$BaseDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $BaseDir "WenyanDict.cs"
$Out = Join-Path $BaseDir "WenyanDict.exe"

if (-not [Environment]::Is64BitOperatingSystem) {
    throw "Unsupported OS architecture: 64-bit Windows 10 (1803+) or Windows 11 is required."
}
if (-not (Test-Path "C:\Windows\System32\winsqlite3.dll")) {
    throw "Missing C:\Windows\System32\winsqlite3.dll. Please upgrade to Windows 10 1803+ / Windows 11."
}
if (-not (Test-Path "C:\Windows\System32\WinMetadata\Windows.Media.winmd")) {
    throw "Missing C:\Windows\System32\WinMetadata\Windows.Media.winmd (WinRT OCR metadata)."
}

# Stop existing instance if running
Stop-Process -Name WenyanDict -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 250

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$wm  = "C:\Windows\System32\WinMetadata"
$rt  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll"

if (-not (Test-Path $csc)) { throw "Missing .NET Framework 4.x compiler: $csc" }

Write-Host "Compiling WenyanDict.cs -> WenyanDict.exe ..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    /out:"$Out" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Runtime.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:"$wpf\UIAutomationClient.dll" `
    /r:"$wpf\UIAutomationTypes.dll" `
    /r:"$wpf\WindowsBase.dll" `
    /r:"$rt" `
    /r:"$wm\Windows.Foundation.winmd" `
    /r:"$wm\Windows.Globalization.winmd" `
    /r:"$wm\Windows.Graphics.winmd" `
    /r:"$wm\Windows.Media.winmd" `
    /r:"$wm\Windows.Storage.winmd" `
    "$Src"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Build succeeded: $Out"

if ($AutoStart) {
    $startupDir = [Environment]::GetFolderPath("Startup")
    $lnkPath = Join-Path $startupDir "WenyanDict.lnk"
    $ws = New-Object -ComObject WScript.Shell
    $sc = $ws.CreateShortcut($lnkPath)
    $sc.TargetPath = $Out
    $sc.WorkingDirectory = $BaseDir
    $sc.Description = "purplenoggin Wenyan Dictionary - Classical Chinese Original vs Modern Hover Dictionary"
    $sc.Save()
    Write-Host "Added to Windows Startup: $lnkPath"
}

if ($Run) {
    if (-not (Test-Path (Join-Path $BaseDir "wenyan.db"))) {
        Write-Warning "wenyan.db not found yet. Run 'python build_db.py' first before launching."
    } else {
        # Detach cleanly via Task Scheduler (/IT interactive session) so temporary terminal/agent JobObjects never kill the tray process
        $taskName = "WenyanDict_LaunchOnce"
        cmd /c "schtasks /Create /TN `"$taskName`" /TR `"\`"$Out\`"`" /SC ONCE /ST 00:00 /IT /F >nul 2>&1"
        if ($LASTEXITCODE -eq 0) {
            cmd /c "schtasks /Run /TN `"$taskName`" >nul 2>&1"
            Start-Sleep -Milliseconds 800
            cmd /c "schtasks /Delete /TN `"$taskName`" /F >nul 2>&1"
        } else {
            Start-Process -FilePath $Out -WorkingDirectory $BaseDir
        }
        Write-Host "Launched WenyanDict.exe"
    }
}
