$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Only run on an isolated GitHub-hosted Windows runner.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class IslandProbe {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr FindWindow(string cls, string name);
    public static IntPtr Island() { return FindWindow(null, "VigilWatt Island"); }
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
}
'@
$mini = $env:ISLAND_CONFIGURATION -eq 'Release'
$height = if ($mini) { 40 } else { 48 }
$configuration = if ($mini) { 'Release' } else { 'Debug' }
$exe = Resolve-Path "src/VigilWatt.App/bin/x64/$configuration/net8.0-windows10.0.19041.0/win-x64/VigilWatt.App.exe"
$env:VIGILWATT_DATA_DIR = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $env:VIGILWATT_DATA_DIR | Out-Null
@{ Island = @{ Enabled = $true; Mini = $mini; Quiet = $false; Hover = $false; Components = @('device','cpu') }
   DeviceImagesOnline = $false; SystemMonitorEnabled = $true; StartMinimized = $false
} | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $env:VIGILWATT_DATA_DIR 'settings.json') -Encoding UTF8
function Get-IslandBounds {
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    if ($element.Current.ProcessId -ne $app.Id) { throw 'Unexpected owner' }
    $scale = [IslandProbe]::GetDpiForWindow($handle) / 96.0
    $rect = $element.Current.BoundingRectangle
    $width = [Math]::Round($rect.Width / $scale)
    $height = [Math]::Round($rect.Height / $scale)
    Write-Host "Island DIP width=$width height=$height"
    return @($width, $height)
}
function Invoke-IslandButton([string]$name, [switch]$ById) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    $attribute = if ($ById) { [System.Windows.Automation.AutomationElement]::AutomationIdProperty } else {
        [System.Windows.Automation.AutomationElement]::NameProperty
    }
    $condition = [System.Windows.Automation.PropertyCondition]::new($attribute, $name)
    $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if (!$button) { throw "Missing island button $name" }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 700
}
$app = Start-Process -FilePath $exe.Path -PassThru
try {
    for ($i = 0; $i -lt 60; $i++) {
        if ($app.HasExited) { throw "App exit code $($app.ExitCode)" }
        $handle = [IslandProbe]::Island()
        if ($handle -eq [IntPtr]::Zero) {
            $trace = Get-ChildItem $env:VIGILWATT_DATA_DIR -Recurse -Filter '*.log' |
                Select-String 'Island HWND=(\d+)' | Select-Object -Last 1
            if ($trace) { $handle = [IntPtr]([long]$trace.Matches[0].Groups[1].Value) }
        }
        if ([IslandProbe]::IsWindowVisible($handle)) { break }
        Start-Sleep -Milliseconds 500
    }
    if (![IslandProbe]::IsWindowVisible($handle)) { throw 'No visible Island HWND' }
    Start-Sleep -Seconds 2
    if ([IslandProbe]::GetForegroundWindow() -eq $handle) { throw 'Island stole foreground' }
    $bounds = Get-IslandBounds
    if ([Math]::Abs($bounds[1] - $height) -gt 2) { throw 'Unexpected capsule height' }
    if ($mini) {
        Invoke-IslandButton 'IslandDevice' -ById
    } else {
        Invoke-IslandButton 'IslandMetric-cpu' -ById
    }
    $bounds = Get-IslandBounds
    if ([Math]::Abs($bounds[0] - 336) -gt 3) { throw 'Unexpected quick width' }
    if ($mini) { Invoke-IslandButton '查看全部设备 ›' }
    else { Invoke-IslandButton '打开系统面板 ›' }
    Invoke-IslandButton '概览'
    $bounds = Get-IslandBounds
    if ([Math]::Abs($bounds[0] - 464) -gt 3 -or $bounds[1] -lt 140) { throw 'Unexpected panel size' }
    Invoke-IslandButton '系统'
    Invoke-IslandButton '设备'
    Invoke-IslandButton '未来扩展'
    Invoke-IslandButton '收起'
    $bounds = Get-IslandBounds
    if ([Math]::Abs($bounds[1] - $height) -gt 2) { throw 'Did not collapse' }
    Invoke-IslandButton '展开概览'
    Invoke-IslandButton '收起'
    if ($app.HasExited) { throw 'Unexpected exit' }
    $errors = Get-ChildItem $env:VIGILWATT_DATA_DIR -Recurse -Filter '*.log' |
        Select-String '灵动岛显示失败|XAML 未处理异常|启动失败'
    if ($errors) { throw 'Window error in application logs' }
} finally {
    if (!$app.HasExited) { Stop-Process -Id $app.Id }
    Get-ChildItem $env:VIGILWATT_DATA_DIR -Recurse -Filter '*.log' |
        Select-String 'Island HWND|灵动岛|XAML 未处理异常|启动失败|UnhandledException|\[ERROR\]' -Context 0,4 |
        ForEach-Object { Write-Host $_.ToString() }
}
