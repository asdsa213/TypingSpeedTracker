$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x 编译器: $csc"
}

$outExe = Join-Path $root 'TypingSpeedTracker.exe'
$srcFiles = @(
    (Join-Path $root 'src\Models.cs'),
    (Join-Path $root 'src\SpeedEngine.cs'),
    (Join-Path $root 'src\KeyboardHook.cs'),
    (Join-Path $root 'src\AutoStartManager.cs'),
    (Join-Path $root 'src\ChartControls.cs'),
    (Join-Path $root 'src\DashboardForm.cs'),
    (Join-Path $root 'src\TrayAppContext.cs'),
    (Join-Path $root 'src\Program.cs')
)

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/utf8output',
    "/out:$outExe",
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:Microsoft.CSharp.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll'
) + $srcFiles

Write-Host '正在编译 TypingSpeedTracker.exe ...'
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host ("编译成功: {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB))
