# What the tests that click through SotaHub share. Expects $hub (the running SotaHub) and $Pictures (a folder).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
New-Item -ItemType Directory -Force $Pictures | Out-Null

function Save-Picture($name) {
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = [System.Drawing.Bitmap]::new($screen.Width, $screen.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
    $bitmap.Save((Join-Path (Resolve-Path $Pictures) "$name.png"))
}

# $type tells apart elements with the same name, for example 'ComboBox'.
function Find-Element($name, $type, $seconds = 40) {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    if ($type) {
        $condition = [System.Windows.Automation.AndCondition]::new($condition, [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::$type))
    }
    for ($i = 0; $i -lt $seconds * 4; $i++) {
        # Menus are windows of their own, so the search starts at the desktop but stays inside this process.
        $root = [System.Windows.Automation.AutomationElement]::RootElement
        foreach ($window in $root.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition)) {
            if ($window.Current.ProcessId -ne $hub.Id) { continue }
            $found = $window.FindFirst('Subtree', $condition)
            if ($found) { return $found }
        }
        if ($hub.HasExited) { throw "SotaHub closed by itself with code $($hub.ExitCode)" }
        Start-Sleep -Milliseconds 250
    }
    Save-Picture 'failed'
    throw "Not found in the window: $name"
}

function Invoke-Button($name) {
    (Find-Element $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Write-Crash {
    $crash = Join-Path $env:LOCALAPPDATA 'SotaHub\crash.txt'
    if (Test-Path $crash) { Get-Content $crash }
}
