# Starts the real SotaHub next to a made-up Prism Launcher and installs, changes and removes a Minecraft mod in it,
# using the buttons a person would use. Needs internet, but no Minecraft. Takes a picture after each step.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Pictures)

. "$PSScriptRoot/ui-tools.ps1"
$prism = Join-Path $env:APPDATA 'PrismLauncher'
$mods = Join-Path $prism 'instances\survival\minecraft\mods'
$log = Join-Path $prism 'instances\survival\minecraft\logs\latest.log'
if (Test-Path $prism) { throw 'This computer has a real Prism Launcher. The test would change it.' }

function Add-Instance($folder, $name, $minecraft, $loader) {
    $path = Join-Path $prism "instances\$folder"
    New-Item -ItemType Directory -Force "$path\minecraft\mods", "$path\minecraft\logs" | Out-Null
    Set-Content "$path\instance.cfg" "[General]`nConfigVersion=1.3`nname=$name"
    Set-Content "$path\mmc-pack.json" (@{ formatVersion = 1; components = @(
        @{ uid = 'net.minecraft'; version = $minecraft }, @{ uid = $loader; version = '0.20.1' }) } | ConvertTo-Json -Depth 4)
}

function Select-Item($box, $name) {
    $list = (Find-Element $box 'ComboBox').GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $list.Expand()
    Start-Sleep 1
    (Find-Element $name 'ListItem').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $list.Collapse()
    Start-Sleep 1
}

function Search-Apps($text) {
    $box = (Find-Element 'Search apps').FindFirst('Subtree', [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
    Start-Sleep 1
}

function Assert-Mods($expected) {
    $found = (Get-ChildItem $mods | ForEach-Object Name) -join ', '
    if ($found -ne $expected) { throw "Expected in the mods folder: '$expected', found: '$found'" }
}

Add-Instance 'survival' 'Survival' '26.3' 'net.fabricmc.fabric-loader'
Add-Instance 'old' 'Old world' '26.2' 'net.fabricmc.fabric-loader'
Add-Instance 'forge' 'With NeoForge' '26.3' 'net.neoforged'
Set-Content (Join-Path $prism 'prismlauncher.cfg') "[General]`nConfigVersion=1.3`nInstanceDir=instances"
Set-Content $log 'The last game.'

$releases = Invoke-RestMethod 'https://api.github.com/repos/sotadevop/story-quest/releases' -Headers @{ Authorization = "Bearer $env:GH_TOKEN" }
$newest = ($releases | Where-Object { -not $_.prerelease })[0].assets.name | Where-Object { $_ -like '*.jar' }

$hub = Start-Process (Resolve-Path $Exe) -PassThru
try {
    Find-Element 'Minecraft mods' | Out-Null
    # All mods have this in their description.
    Search-Apps 'Minecraft'
    Start-Sleep 3
    Save-Picture '20-mods'

    # Only the card of StoryQuest stays, so that there is one "Version" and one "More options".
    Search-Apps 'StoryQuest'

    # With two instances the person has to choose. The one with NeoForge is not in the list.
    Invoke-Button 'Install StoryQuest'
    Find-Element 'Choose a Minecraft instance first.' | Out-Null
    Select-Item 'Prism instance' 'Old world, Minecraft 26.2'
    Find-Element 'No version for this Minecraft yet' | Out-Null
    Save-Picture '21-other-minecraft'
    Select-Item 'Prism instance' 'Survival, Minecraft 26.3'

    Invoke-Button 'Install StoryQuest'
    Find-Element 'Installed StoryQuest' | Out-Null
    Assert-Mods $newest
    Find-Element 'StoryQuest needs Fabric API, which is missing. In Prism, edit the instance and add it under Mods.' | Out-Null
    Save-Picture '22-installed'

    Select-Item 'Version' 'Stay on 1.2.0'
    Invoke-Button 'Go back to 1.2.0 StoryQuest'
    Find-Element 'Go back to StoryQuest 1.2.0?' | Out-Null
    Start-Sleep 1
    Save-Picture '23-go-back-question'

    # What a running Minecraft does with its log.
    $game = [System.IO.File]::Open($log, 'Open', 'Write', 'ReadWrite, Delete')
    Invoke-Button 'Go back'
    Find-Element 'Minecraft is still open in Survival. Close it and try again.' | Out-Null
    Save-Picture '24-minecraft-open'
    Assert-Mods $newest
    $game.Close()

    Invoke-Button 'Go back to 1.2.0 StoryQuest'
    Find-Element 'Go back to StoryQuest 1.2.0?' | Out-Null
    Start-Sleep 1
    Invoke-Button 'Go back'
    Find-Element 'Installed StoryQuest' | Out-Null
    Assert-Mods 'storyquest-1.2.0+mc26.3.jar'
    Save-Picture '25-went-back'

    Invoke-Button 'More options'
    Invoke-Button 'Uninstall'
    Find-Element 'Uninstall StoryQuest?' | Out-Null
    Start-Sleep 1
    Save-Picture '26-uninstall-question'
    Invoke-Button 'Uninstall'
    Find-Element 'Install StoryQuest' | Out-Null
    Assert-Mods ''
    'All steps with mods worked.'
}
catch {
    Save-Picture 'failed-mods'
    Write-Crash
    throw
}
finally {
    if ($game) { $game.Close() }
    if (-not $hub.HasExited) { $hub.Kill() }
    Remove-Item $prism -Recurse -Force
}
