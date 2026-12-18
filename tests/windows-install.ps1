# Run on a clean Windows desktop CI account.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
$setup = (Resolve-Path 'dist/GTA6-Mod-Manager-Setup-win-x64.exe').Path
$exe = Join-Path $env:LOCALAPPDATA 'Programs/GTA6-Mod-Manager/GTA6-Mod-Manager.exe'
if ((Test-Path $exe) -or (Get-Process GTA6-Mod-Manager -ErrorAction SilentlyContinue) -or
    (Test-Path (Join-Path $env:APPDATA 'GTA6-Mod-Manager/config.json'))) {
    throw 'This installation test needs a clean desktop account.'
}
function Wait-AppControl($property, $value) {
    $condition = [Windows.Automation.AndCondition]::new(
        [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id),
        [Windows.Automation.PropertyCondition]::new($property, $value))
    $deadline = (Get-Date).AddSeconds(45)
    do {
        if ($app.HasExited) { throw "Manager exited while waiting for $value" }
        $control = [Windows.Automation.AutomationElement]::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($control -and $control.Current.IsEnabled) { return $control }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    throw "Timed out waiting for $value"
}
try {
    if ((Start-Process $setup -ArgumentList '--setup','--silent' -PassThru -Wait).ExitCode) { throw 'Setup failed' }
    $app = Start-Process $exe -PassThru
    $name = [Windows.Automation.AutomationElement]::NameProperty
    $invoke = [Windows.Automation.InvokePattern]::Pattern
    (Wait-AppControl $name 'Skip for now').GetCurrentPattern($invoke).Invoke()
    (Wait-AppControl ([Windows.Automation.AutomationElement]::AutomationIdProperty) 'AddModButton').GetCurrentPattern($invoke).Invoke()
    Wait-AppControl $name 'Add a Mod' | Out-Null
} finally {
    if ((Start-Process $setup -ArgumentList '--uninstall','--silent' -PassThru -Wait).ExitCode) { throw 'Uninstall failed' }
}
