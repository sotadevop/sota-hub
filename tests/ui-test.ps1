# Starts the real SotaHub, updates GroupLauncher from an old version, goes back to that version, and uninstalls it,
# using the buttons a person would use. Needs internet. Takes a picture after each step.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Pictures)

. "$PSScriptRoot/ui-tools.ps1"
$app = Join-Path $env:LOCALAPPDATA 'Programs\GroupLauncher\GroupLauncher.exe'
$link = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\GroupLauncher.lnk'

# Both sides need the same empty space, or something is cut off.
function Assert-Centred {
    $window = (Find-Element 'SotaHub').Current.BoundingRectangle
    $left = (Find-Element 'Apps').Current.BoundingRectangle.Left - $window.Left
    $right = $window.Right - (Find-Element 'Check for updates').Current.BoundingRectangle.Right
    "Window $($window.Width) wide, empty space on the left $left, on the right $right"
    if ([Math]::Abs($left - $right) -gt 20) { throw 'The page is not centred in the window' }
}

function Select-Version($name) {
    $box = (Find-Element 'Version' 'ComboBox').GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $box.Expand()
    Start-Sleep 1
    Save-Picture 'versions'
    (Find-Element $name 'ListItem').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $box.Collapse()
    Start-Sleep 1
}

$newest = 'Newest stable, ' + (Invoke-RestMethod 'https://api.github.com/repos/sotadevop/group-launcher/releases/latest' -Headers @{
    Authorization = "Bearer $env:GH_TOKEN" }).tag_name.TrimStart('v')

# An old version that was installed by hand, as on a computer that had GroupLauncher before SotaHub.
New-Item -ItemType Directory -Force (Split-Path $app) | Out-Null
Invoke-WebRequest 'https://github.com/sotadevop/group-launcher/releases/download/v1.0.1/GroupLauncher.exe' -OutFile $app
$old = (Get-FileHash $app).Hash

# Dark mode, because that is where unreadable text shows up first.
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme 0

# What the previous version leaves behind when SotaHub updates itself.
$leftover = "$(Resolve-Path $Exe).old"
Set-Content $leftover 'old version'

$hub = Start-Process (Resolve-Path $Exe) -PassThru
try {
    Find-Element 'Update GroupLauncher' | Out-Null
    Start-Sleep 2
    Save-Picture '1-update-ready'

    Assert-Centred
    $window = (Find-Element 'SotaHub').GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    foreach ($width in 700, 1000, 800) {
        $window.Resize($width, 600)
        Start-Sleep 1
        Assert-Centred
    }
    Save-Picture '1b-narrow'

    # An open program can't be replaced, so SotaHub has to close it first.
    $running = Start-Process $app -PassThru
    Start-Sleep 3
    if ($running.HasExited) { throw 'GroupLauncher did not stay open' }
    Invoke-Button 'Update GroupLauncher'
    Find-Element 'Open GroupLauncher' | Out-Null
    Save-Picture '2-updated'
    if ((Get-FileHash $app).Hash -eq $old) { throw 'The file was not replaced' }
    if (-not $running.HasExited) { throw 'GroupLauncher was not closed' }
    if (-not (Test-Path $link)) { throw 'The Start menu entry is missing' }

    Select-Version 'Stay on 1.0.1'
    Save-Picture '2b-older-version-chosen'
    Invoke-Button 'Go back to 1.0.1 GroupLauncher'
    Find-Element 'Open GroupLauncher' | Out-Null
    if ((Get-FileHash $app).Hash -ne $old) { throw 'It did not go back to 1.0.1' }
    $toggle = Find-Element 'Update by itself' 'Button'
    if ($toggle.Current.IsEnabled) { throw 'A version to stay on must not update by itself' }
    Save-Picture '2c-went-back'
    Select-Version $newest
    Invoke-Button 'Update GroupLauncher'
    Find-Element 'Open GroupLauncher' | Out-Null
    if ((Get-FileHash $app).Hash -eq $old) { throw 'It did not return to the newest version' }

    # GroupLauncher was open, so SotaHub opens it again. Its window comes to the front, which would close the menu.
    for ($i = 0; $i -lt 40 -and -not (Get-Process GroupLauncher -ErrorAction Ignore); $i++) { Start-Sleep -Milliseconds 250 }
    if (-not (Get-Process GroupLauncher -ErrorAction Ignore)) { throw 'GroupLauncher was not opened again' }
    Start-Sleep 3
    Invoke-Button 'More options'
    Invoke-Button 'Uninstall'
    Find-Element 'Uninstall GroupLauncher?' | Out-Null
    Start-Sleep 1
    Save-Picture '3-uninstall-question'
    Invoke-Button 'Uninstall'
    Find-Element 'Install GroupLauncher' | Out-Null
    Save-Picture '4-not-installed'
    if (Test-Path (Split-Path $app)) { throw 'The program folder is still there' }
    if (Test-Path $link) { throw 'The Start menu entry is still there' }

    Invoke-Button 'Install GroupLauncher'
    Find-Element 'Open GroupLauncher' | Out-Null
    Save-Picture '5-installed'
    if (-not (Test-Path $app)) { throw 'The app was not installed' }
    if (Test-Path $leftover) { throw 'The previous SotaHub was not removed' }

    # The key only matters once the browser comes back, so any text does for getting that far.
    Invoke-Button 'Sign in to GitHub'
    (Find-Element 'Key' 'Edit').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('made-up')
    Save-Picture '6-key'
    Invoke-Button 'Continue'
    Find-Element 'Waiting for GitHub' | Out-Null
    Start-Sleep 5
    Save-Picture '7-sign-in'
    Invoke-Button 'Cancel'
    Start-Sleep 2
    if (-not (Find-Element 'Sign in to GitHub').Current.IsEnabled) { throw 'The sign-in was not cancelled' }
    'All steps worked.'
}
catch {
    Save-Picture 'failed'
    Write-Crash
    throw
}
finally {
    if (-not $hub.HasExited) { $hub.Kill() }
}
