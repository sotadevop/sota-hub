# Starts an old SotaHub and lets it replace itself with the newest release, using the button a person would use.
# SotaHub looks for its own versions without a sign-in, so this only works with a public release. Before the first one, there is nothing to test.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Pictures)

. "$PSScriptRoot/ui-tools.ps1"
$Exe = Resolve-Path $Exe
$release = Invoke-RestMethod https://api.github.com/repos/sotadevop/sota-hub/releases/latest -SkipHttpErrorCheck -StatusCodeVariable status
if ($status -eq 404) {
    '::warning::There is no public release of SotaHub yet, so updating itself was not tested.'
    return
}
$version = $release.tag_name.TrimStart('v')
$expected = ($release.assets | Where-Object name -eq 'SotaHub.exe').digest -replace '^sha256:'
if (-not $expected) { throw 'There is no released SotaHub.exe to update to' }

$hub = Start-Process $Exe -PassThru
$old = $hub
try {
    Find-Element "SotaHub $version is ready" | Out-Null
    Start-Sleep 2
    Save-Picture '8-own-update-ready'
    Invoke-Button 'Update SotaHub'
    Find-Element "Downloading SotaHub $version" | Out-Null
    Save-Picture '9-own-update-downloading'

    if (-not $old.WaitForExit(120000)) { throw 'The old SotaHub did not close' }
    for ($i = 0; $i -lt 40; $i++) {
        $hub = Get-Process SotaHub -ErrorAction SilentlyContinue | Where-Object Path -eq $Exe | Select-Object -First 1
        if ($hub) { break }
        Start-Sleep -Milliseconds 250
    }
    if (-not $hub) { throw 'The new SotaHub was not started' }
    Find-Element 'Check for updates' | Out-Null
    Start-Sleep 3
    if ($hub.HasExited) { throw 'The new SotaHub did not stay open' }
    Save-Picture '10-own-update-done'

    $actual = (Get-FileHash $Exe).Hash
    if ($actual -ne $expected) { throw "The file is $actual instead of $expected" }
    "SotaHub updated itself to $version."
}
catch {
    Save-Picture 'failed'
    Write-Crash
    throw
}
finally {
    if ($hub -and -not $hub.HasExited) { $hub.Kill() }
}
