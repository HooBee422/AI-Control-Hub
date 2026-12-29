[CmdletBinding()]
param([switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'build'
$release = Join-Path $root 'AI中控台.exe'
$preview = Join-Path $root 'AI中控台预览.png'
$fw = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path -LiteralPath $build)) { $null = New-Item -ItemType Directory -Path $build }
if ((Get-Item -LiteralPath $build).LinkType) { throw 'Unexpected build link' }
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Xaml.dll','/r:System.Web.Extensions.dll',"/r:$fw\WPF\PresentationFramework.dll","/r:$fw\WPF\PresentationCore.dll","/r:$fw\WPF\WindowsBase.dll","/r:$fw\WPF\UIAutomationClient.dll","/r:$fw\WPF\UIAutomationTypes.dll")
$argsBuild = @('/nologo','/codepage:65001','/target:winexe','/platform:x64','/optimize+',"/win32manifest:$PSScriptRoot\rail.manifest") + $refs + @("$PSScriptRoot\Desktop.cs","$PSScriptRoot\Dock.cs","$PSScriptRoot\Guard.cs","$PSScriptRoot\Tray.cs","$PSScriptRoot\Bound.cs","$PSScriptRoot\InputPosition.cs","$PSScriptRoot\Activity.cs","$PSScriptRoot\Completions.cs","$PSScriptRoot\OtherFeeds.cs","$PSScriptRoot\Rail.cs","$PSScriptRoot\AppOrder.cs","$PSScriptRoot\SidebarWidth.cs","$PSScriptRoot\Program.cs")
$argsBuild+=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll',"$PSScriptRoot\Folders.cs")
foreach($i in 0..5){$argsBuild+="/resource:$root\icons\$i.png,logo$i"}
Push-Location -LiteralPath $build
try {
    & "$fw\csc.exe" /define:TEST /out:Verify.exe @argsBuild
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
    $job = Start-Process -FilePath "$build\Verify.exe" -WorkingDirectory $build -WindowStyle Hidden -PassThru -Wait
    Get-Content -LiteralPath '.\check.log' -Encoding UTF8
    if ($job.ExitCode -ne 0 -or (Get-Content -LiteralPath '.\check.log' -Encoding UTF8 -Tail 1) -ne 'DONE') { throw 'Verification failed' }
    if ($CheckOnly) {
        & "$fw\csc.exe" '/out:ReleaseCheck.exe' /win32icon:app.ico '/resource:app.ico,tray' @argsBuild
        if ($LASTEXITCODE -ne 0) { throw 'Release compilation failed' }
        Get-Item -LiteralPath '.\ReleaseCheck.exe' | Select-Object Name,Length
    } else {
        & "$fw\csc.exe" "/out:$release" /win32icon:app.ico '/resource:app.ico,tray' @argsBuild
        if ($LASTEXITCODE -ne 0) { throw 'Release compilation failed' }
        Copy-Item -LiteralPath '.\preview.png' -Destination $preview -Force
        # The desktop shortcut uses its own stable path so Explorer can
        # refresh the icon without clearing any system-wide caches.
        Copy-Item -LiteralPath '.\app.ico' -Destination (Join-Path $root 'icons\AI中控台.ico') -Force
        Get-Item -LiteralPath $release | Select-Object Name,Length
    }
} finally {
    Pop-Location
}
