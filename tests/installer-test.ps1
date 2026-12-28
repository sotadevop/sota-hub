# Installs SotaHub with its installer, uninstalls it in both ways, and checks what stays and what doesn't.
# Expects GroupLauncher to be installed, which is how ui-test.ps1 ends.
# DANGER: it deletes the SotaHub, settings, GitHub sign-in and GroupLauncher of the Windows account it runs in. So outside
# GitHub's own machines it needs -DeleteMySotaHub, which is only for an account or sandbox made for tests.
param([Parameter(Mandatory)] [string] $Setup, [switch] $DeleteMySotaHub)

$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted' -and -not $DeleteMySotaHub) {
    throw 'This test deletes SotaHub, its settings, the sign-in and its apps from this Windows account. Only run it in an account made for tests, with -DeleteMySotaHub.'
}

. "$PSScriptRoot/credentials.ps1"
$Setup = Resolve-Path $Setup
$version = ([xml](Get-Content "$PSScriptRoot/../Directory.Build.props")).Project.PropertyGroup.Version
$programs = Join-Path $env:LOCALAPPDATA 'Programs'
$exe = Join-Path $programs 'SotaHub\SotaHub.exe'
$data = Join-Path $env:LOCALAPPDATA 'SotaHub'
$list = Join-Path $data 'installed apps.txt'
$mods = Join-Path $data 'Replaced mods'
$unpacked = Join-Path ([IO.Path]::GetTempPath()) '.net\SotaHub'
$links = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\SotaHub_is1'
$signIn = 'SotaHub GitHub sign-in'
$groupLauncher = Join-Path $programs 'GroupLauncher'
$stranger = Join-Path $programs 'Stranger'

function Assert-Exists([bool] $wanted, [string[]] $paths) {
    foreach ($path in $paths) {
        if ((Test-Path $path) -ne $wanted) { throw "$path $(if ($wanted) { 'is missing' } else { 'is still there' })" }
    }
}

function Wait-For($what, [scriptblock] $condition) {
    for ($i = 0; $i -lt 240; $i++) {
        if (& $condition) { return }
        Start-Sleep -Milliseconds 250
    }
    throw "This didn't happen within a minute: $what"
}

# Installs SotaHub, starts it and waits until it has noted what is installed. It stays open, so uninstalling has to close it.
function Install-SotaHub {
    Start-Process $Setup '/VERYSILENT', '/SUPPRESSMSGBOXES' -Wait
    Assert-Exists $true $exe, "$links\SotaHub.lnk", $entry
    $found = (Get-ItemProperty $entry).DisplayVersion
    if ($found -ne $version) { throw "Windows shows version $found instead of $version" }

    # As after an update that SotaHub did itself.
    Set-ItemProperty $entry DisplayVersion '0.0.1'
    Save-SignIn $env:GH_TOKEN
    Start-Process $exe
    Wait-For 'SotaHub corrects its version in Windows' { (Get-ItemProperty $entry).DisplayVersion -eq $version }
    Wait-For 'SotaHub puts GroupLauncher on its list' { (Test-Path $list) -and (Get-Content $list) -contains 'GroupLauncher' }
    Assert-Exists $true $unpacked

    if (-not [Test.Credentials]::Exists($signIn)) { throw 'SotaHub lost the sign-in' }
    New-Item -ItemType Directory -Force $mods, $stranger | Out-Null
    Set-Content (Join-Path $mods 'old.jar') 'mod'
}

function Uninstall-SotaHub([string[]] $options) {
    Start-Process (Join-Path $programs 'SotaHub\unins000.exe') (@('/VERYSILENT', '/SUPPRESSMSGBOXES') + $options) -Wait
    # The uninstaller deletes itself a moment later.
    Wait-For 'The program folder is removed' { -not (Test-Path (Split-Path $exe)) }
    if (Get-Process SotaHub -ErrorAction SilentlyContinue) { throw 'SotaHub is still open' }
    if ([Test.Credentials]::Exists($signIn)) { throw 'The sign-in is still there' }
    Assert-Exists $false "$links\SotaHub.lnk", $entry, $unpacked
    Assert-Exists $true $stranger
}

Assert-Exists $true $groupLauncher

Install-SotaHub
Uninstall-SotaHub
Assert-Exists $true $groupLauncher, "$links\GroupLauncher.lnk", (Join-Path $mods 'old.jar')
$left = (Get-ChildItem $data).Name
if ("$left" -ne 'Replaced mods') { throw "SotaHub's folder still has: $left" }
'Only SotaHub: worked.'

Install-SotaHub
Uninstall-SotaHub '/REMOVEAPPS', '/REMOVEMODS'
Assert-Exists $false $groupLauncher, "$links\GroupLauncher.lnk", $data
'SotaHub and its apps: worked.'

Remove-Item $stranger
