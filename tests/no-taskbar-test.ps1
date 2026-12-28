# Starts SotaHub and installs GroupLauncher while Windows has no taskbar, as when Explorer hangs or another program replaces it.
# The progress on the taskbar button is left out then, and everything else has to work. Needs internet.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Pictures)

. "$PSScriptRoot/ui-tools.ps1"
$app = Join-Path $env:LOCALAPPDATA 'Programs\GroupLauncher\GroupLauncher.exe'
if (Test-Path $app) { Remove-Item (Split-Path $app) -Recurse }

function Test-Taskbar {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'Shell_TrayWnd')
    $null -ne [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $condition)
}

# Windows would start Explorer again right away.
$winlogon = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
$restart = (Get-ItemProperty $winlogon).AutoRestartShell
Set-ItemProperty $winlogon AutoRestartShell 0
$hub = $null
try {
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force
    for ($i = 0; (Test-Taskbar) -and $i -lt 40; $i++) { Start-Sleep -Milliseconds 250 }
    if (Test-Taskbar) { throw 'The taskbar is still there, so this would test nothing' }

    $hub = Start-Process (Resolve-Path $Exe) -PassThru
    Invoke-Button 'Install GroupLauncher'
    Find-Element 'Open GroupLauncher' | Out-Null
    Save-Picture '10-no-taskbar'
    if (-not (Test-Path $app)) { throw 'The app was not installed' }
    if (Test-Taskbar) { throw 'The taskbar came back during the test' }
    'SotaHub works without a taskbar.'
}
catch {
    Save-Picture 'failed'
    Write-Crash
    throw
}
finally {
    if ($hub -and -not $hub.HasExited) { $hub.Kill() }
    Set-ItemProperty $winlogon AutoRestartShell $restart
    Start-Process explorer
}
