$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Only run on an isolated GitHub-hosted Windows runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe = Resolve-Path 'src/VigilWatt.App/bin/x64/Debug/net8.0-windows10.0.19041.0/win-x64/VigilWatt.App.exe'
$env:VIGILWATT_DATA_DIR = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $env:VIGILWATT_DATA_DIR | Out-Null
@{ StartMinimized = $false; DeviceImagesOnline = $false; Island = @{ UpdateChannel = 2 } } |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $env:VIGILWATT_DATA_DIR 'settings.json') -Encoding UTF8

function Find-SettingsElement([string]$Id, [string]$Expected = '') {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    for ($i = 0; $i -lt 50; $i++) {
        Start-Sleep -Milliseconds 300
        $app.Refresh()
        if ($app.HasExited) { throw "Unexpected exit $($app.ExitCode)" }
        $handle = $app.MainWindowHandle
        if ($handle -eq [IntPtr]::Zero) { continue }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        $item = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($item -and (!$Expected -or $item.Current.Name -eq $Expected)) { return $item }
    }
    throw "Missing $Id $Expected"
}

function Invoke-SettingsElement([string]$Id) {
    $item = Find-SettingsElement $Id
    $pattern = $null
    if ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } else {
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    }
}

$app = Start-Process -FilePath $exe.Path -PassThru
try {
    Invoke-SettingsElement 'OpenSettings'
    foreach ($section in '桌面灵动岛','任务栏贴片','桌面小组件','系统监控设置','通知与提醒','设备与插件','常规','外观','历史与日志') {
        Write-Host "Opening $section"
        Invoke-SettingsElement "Settings.$section"
        $null = Find-SettingsElement 'SettingsHeading' $section
        Invoke-SettingsElement 'SettingsBack'
        $null = Find-SettingsElement 'SettingsHeading' '设置'
        Write-Host "Verified round trip: $section"
    }
} finally {
    if (!$app.HasExited) { Stop-Process -Id $app.Id -Force }
}
