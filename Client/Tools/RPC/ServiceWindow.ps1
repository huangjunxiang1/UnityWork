# Run from a dedicated conhost so hiding the window never hides other terminal tabs.
param([ValidateSet('server','web')][string]$Name)
$ErrorActionPreference = 'Stop'
$extra = $args
$sha = [Security.Cryptography.SHA256]::Create()
$key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($PSScriptRoot.ToUpperInvariant())))
$sha.Dispose()
$created = $false
$signal = [Threading.EventWaitHandle]::new($false, 'AutoReset', "Local\UnityWork-$key-$Name", [ref]$created)
if (!$created) {
    $null = $signal.Set()
    $signal.Dispose()
    exit
}

try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ServiceConsole {
    [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint type, uint group);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
}
"@
    $window = [ServiceConsole]::GetConsoleWindow()
    if ($window -eq [IntPtr]::Zero) { throw 'This launcher requires a dedicated Windows console.' }
    $title = if ($Name -eq 'web') { 'Unity RPC Web' } else { 'Unity RPC Server' }
    [Console]::Title = "$title    |    Ctrl+B  Background    Ctrl+C  Stop"
    function Show-ServiceConsole {
        $null = [ServiceConsole]::ShowWindow($window, 9)
        $null = [ServiceConsole]::SetForegroundWindow($window)
    }
    function Hide-ServiceConsole {
        $null = [ServiceConsole]::ShowWindow($window, 0)
    }
    $folder = Get-Item -LiteralPath $PSScriptRoot
    $settings = @{}
    while ($folder) {
        $file = Join-Path $folder.FullName 'Repository.config'
        if (Test-Path -LiteralPath $file) {
            foreach ($line in Get-Content -LiteralPath $file) {
                if ($line -match '^([A-Za-z]+Port)=(.*)$') {
                    $port = [int]$Matches[2]
                    if ($port -lt 1 -or $port -gt 65535) { throw "Invalid port: $line" }
                    $settings[$Matches[1]] = $port
                }
            }
            break
        }
        $folder = $folder.Parent
    }
    $key = 'RpcWebPort'
    if (!$folder) { throw 'Repository.config not found' }
    if (!$settings.ContainsKey($key)) { throw "Missing $key in Repository.config" }
    $ports = $settings[$key]
    $dll = if ($Name -eq 'web') { 'RpcWeb.dll' } else { 'RpcServer.dll' }
    $entry = Join-Path $PSScriptRoot "bin\$Name\$dll"
    $null = Get-Command dotnet.exe

    $listeners = @(Get-NetTCPConnection -State Listen | Where-Object { $_.LocalPort -in $ports })
    $owners = @(if ($Name -eq 'web') {
        @($listeners | Select-Object -ExpandProperty OwningProcess -Unique)
    } else {
        @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" | Where-Object {
            $_.CommandLine -and $_.CommandLine.Contains($entry)
        } | Select-Object -ExpandProperty ProcessId)
    })
    if ($owners.Count -gt 1) { throw "Ports $ports are in use by different processes." }
    if ($owners.Count) {
        $id = $owners[0]
        $process = Get-Process -Id $id
        $null = $process.Handle
        $command = (Get-CimInstance Win32_Process -Filter "ProcessId=$id").CommandLine
        $known = $process.ProcessName -eq 'dotnet' -and $entry -in $process.Modules.FileName
        if (!$known) { throw "Port conflict on $ports. PID $id is not the expected $Name service." }
        if ($command -match '(?:^|\s)--manual-window(?:\s|$)') {
            Write-Host "$Name is already running in a manual window (PID $id)."
            throw "A previous manual instance is running. Close it once to upgrade."
        }
        Write-Host "Found background $Name (PID $id) on $ports."
        Stop-Process -InputObject $process -ErrorAction Stop
        if (!$process.WaitForExit(10000)) { throw "Could not stop PID $id." }
    }
    $exe = 'dotnet.exe'
    $arguments = if (Test-Path -LiteralPath $entry) { '"' + $entry + '"' }
    else { 'run --no-launch-profile --project "' + $PSScriptRoot + '\' + $(if ($Name -eq 'web') { 'WebServer' } else { 'RpcServer' }) + '" -c Release --' }
    $arguments = @($arguments,'--config',('"' + $PSScriptRoot + '\config.json"'),'--manual-window','true')
    foreach ($value in $extra) { $arguments += '"' + $value.Replace('"','\"') + '"' }
    $tray = [Windows.Forms.NotifyIcon]::new()
    $tray.Icon = [Drawing.SystemIcons]::Application
    $tray.Text = "$title ($ports)"
    $menu = [Windows.Forms.ContextMenuStrip]::new()
    $null = $menu.Items.Add("显示 $title", $null, { Show-ServiceConsole })
    $null = $menu.Items.Add('转入后台   Ctrl+B', $null, { Hide-ServiceConsole })
    $null = $menu.Items.Add('停止服务   Ctrl+C', $null, {
        Show-ServiceConsole
        $null = [ServiceConsole]::GenerateConsoleCtrlEvent(0,0)
    })
    $tray.ContextMenuStrip = $menu
    $tray.add_DoubleClick({ Show-ServiceConsole })
    $tray.Visible = $true
    Write-Host 'Ctrl+B: background | Double-click the tray icon or launcher to restore | Ctrl+C: stop' -ForegroundColor Cyan
    $child = Start-Process -FilePath $exe -ArgumentList $arguments -NoNewWindow -PassThru -WorkingDirectory $PSScriptRoot
    $timer = [Windows.Forms.Timer]::new()
    $timer.Interval = 50
    $timer.add_Tick({
        if ($child.HasExited) { [Windows.Forms.Application]::ExitThread(); return }
        if ($signal.WaitOne(0)) { Show-ServiceConsole }
        if ([ServiceConsole]::GetForegroundWindow() -eq $window -and
            [ServiceConsole]::GetAsyncKeyState(0x11) -lt 0 -and [ServiceConsole]::GetAsyncKeyState(0x42) -lt 0) {
            Hide-ServiceConsole
        }
    })
    $timer.Start()
    [Windows.Forms.Application]::Run()
    # Windows PowerShell can lose the exit code after an external restart.
    $code = $child.ExitCode
    if ($null -ne $code -and $code -notin 0, -1, -1073741510) { throw "Service exited with code $code." }
} catch {
    if ($window) { Show-ServiceConsole }
    Write-Host $_ -ForegroundColor Red
    $null = Read-Host 'Press Enter to close'
} finally {
    if ($timer) { $timer.Dispose() }
    if ($tray) { $tray.Dispose() }
    if ($menu) { $menu.Dispose() }
    $signal.Dispose()
}
