# Run from a dedicated conhost so hiding the window never hides other terminal tabs.
param([ValidateSet('server','web')][string]$Name)

function Initialize-ReleaseSdk {
    function Test-ToolDependency {
        if (!(Get-Command dotnet.exe -ErrorAction SilentlyContinue)) { return $false }
        $runtimes = @(& dotnet.exe --list-runtimes)
        if (!($runtimes -match '^Microsoft\.NETCore\.App 11\.0\.\d+ ')) { return $false }
        if (!($runtimes -match '^Microsoft\.AspNetCore\.App 11\.0\.\d+ ')) { return $false }
        return [bool](@(& dotnet.exe --list-sdks) -match '^11\.0\.\d+ ')
    }

    $package = 'Microsoft.DotNet.SDK.11'
    if (!(Test-ToolDependency)) {
        Write-Host "Installing $package ..." -ForegroundColor Cyan
        if (!(Get-Command winget.exe -ErrorAction SilentlyContinue)) {
            throw "WinGet is missing. Install App Installer from https://aka.ms/getwinget then retry, or install $package manually."
        }
        # Preserve the console handle for native Unicode output and live progress.
        $installer = Start-Process -FilePath winget.exe -ArgumentList "install --id $package --exact --source winget --accept-source-agreements --accept-package-agreements" -NoNewWindow -Wait -PassThru
        $code = $installer.ExitCode
        # Retain custom paths and make the installed tool visible before restarting the terminal.
        $env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' +
            [Environment]::GetEnvironmentVariable('Path','User') + ';' + $env:Path
        if (!(Test-ToolDependency)) {
            throw "Could not verify $package (WinGet exit $code). Check the installer output and restart the terminal."
        }
        Write-Host "[OK] $package"
    }
}

$ErrorActionPreference = 'Stop'
$restart = $args -contains '--restart'
$extra = @($args | Where-Object { $_ -ne '--restart' })
$sha = [Security.Cryptography.SHA256]::Create()
$key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($PSScriptRoot.ToUpperInvariant())))
$sha.Dispose()
$instance = "Local\UnityWork-$key-$Name"
$created = $false
$signal = [Threading.EventWaitHandle]::new($false, 'AutoReset', $instance, [ref]$created)
if (!$created -and !$restart) {
    $null = $signal.Set()
    $signal.Dispose()
    exit
}

try {
    if ($restart) {
        $updating = $false
        $gate = [Threading.EventWaitHandle]::new($false, 'AutoReset', "$instance-updating", [ref]$updating)
        if (!$updating) { return }
    }
    if ($created) {
        $stop = [Threading.EventWaitHandle]::new($false, 'AutoReset', "$instance-stop")
    }
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ServiceConsole {
    [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] public static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll")] public static extern bool GenerateConsoleCtrlEvent(uint type, uint group);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
}
"@
    $window = [ServiceConsole]::GetConsoleWindow()
    if ($window -eq [IntPtr]::Zero) { throw 'This launcher requires a dedicated Windows console.' }
    $title = if ($Name -eq 'web') { 'Release Console' } else { 'Build Server' }
    [Console]::Title = "$title    |    Ctrl+B  Background    Ctrl+C  Stop"
    function Show-ServiceConsole {
        $null = [ServiceConsole]::ShowWindow($window, 9)
        $null = [ServiceConsole]::SetForegroundWindow($window)
    }
    function Hide-ServiceConsole {
        $null = [ServiceConsole]::ShowWindow($window, 0)
    }
    $dll = if ($Name -eq 'web') { 'ReleaseWeb.dll' } else { 'BuildServer.dll' }
    $entry = Join-Path $PSScriptRoot "bin\$Name\$dll"
    $project = if ($Name -eq 'web') { 'WebServer\ReleaseWeb.csproj' } else { 'BuildServer\BuildServer.csproj' }
    $project = Join-Path $PSScriptRoot $project
    $output = Split-Path -Parent $entry
    if (Test-Path -LiteralPath $project -PathType Leaf) {
        Initialize-ReleaseSdk
        # Build while the old instance is still available. Its published DLL may be locked.
        Write-Host "Building Release $Name..." -ForegroundColor Cyan
        & dotnet.exe build $project -c Release --nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed. The existing service was left running." }
    } elseif (!(Test-Path -LiteralPath $entry -PathType Leaf)) {
        throw "Missing both $project and $entry."
    }

    if (!$created) {
        # Keep the previous instance running until validation succeeds.
        $signal.Dispose()
        try {
            $previous = [Threading.EventWaitHandle]::OpenExisting("$instance-stop")
            try { $null = $previous.Set() } finally { $previous.Dispose() }
        } catch [Threading.WaitHandleCannotBeOpenedException] {
            throw 'The previous launcher cannot restart automatically. Close it once and retry.'
        }
        $wait = [Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 100
            $signal = [Threading.EventWaitHandle]::new($false, 'AutoReset', $instance, [ref]$created)
            if ($created) { break }
            $signal.Dispose()
            if ($wait.Elapsed.TotalSeconds -ge 30) { throw 'Previous launcher did not exit. Restart cancelled.' }
        } while ($true)
        $stop = [Threading.EventWaitHandle]::new($false, 'AutoReset', "$instance-stop")
    }
    if ($gate) { $gate.Dispose() }
    if (Test-Path -LiteralPath $project -PathType Leaf) {
        & dotnet.exe publish $project -c Release --no-build --nologo -o $output
        if ($LASTEXITCODE -ne 0) { throw "Publish failed. Refusing to start a stale DLL." }
    }
    $exe = 'dotnet.exe'
    $arguments = @('"' + $entry + '"')
    foreach ($value in $extra) { $arguments += '"' + $value.Replace('"','\"') + '"' }
    $tray = [Windows.Forms.NotifyIcon]::new()
    $tray.Icon = [Drawing.SystemIcons]::Application
    $menu = [Windows.Forms.ContextMenuStrip]::new()
    $null = $menu.Items.Add("显示 $title", $null, { Show-ServiceConsole })
    $null = $menu.Items.Add('转入后台   Ctrl+B', $null, { Hide-ServiceConsole })
    $launcher = Join-Path $PSScriptRoot "$Name.bat"
    $null = $menu.Items.Add('重启服务', $null, {
        Start-Process -FilePath $launcher -ArgumentList '--restart' -WindowStyle Hidden -WorkingDirectory $PSScriptRoot
    })
    $null = $menu.Items.Add('停止服务   Ctrl+C', $null, {
        Show-ServiceConsole
        $null = [ServiceConsole]::GenerateConsoleCtrlEvent(0,0)
    })
    $tray.ContextMenuStrip = $menu
    $tray.add_DoubleClick({ Show-ServiceConsole })

    Write-Host 'Ctrl+B: background | Double-click the tray icon or launcher to restore | Ctrl+C: stop' -ForegroundColor Cyan
    # Keep the process handle so Windows PowerShell can read even an immediate failure.
    $info = [Diagnostics.ProcessStartInfo]::new($exe, ($arguments -join ' '))
    $info.UseShellExecute = $false
    $info.WorkingDirectory = $PSScriptRoot
    $child = [Diagnostics.Process]::Start($info)
    $tray.Text = "$title  PID $($child.Id)"
    $tray.Visible = $true
    if ($restart) { Hide-ServiceConsole }
    # Only the child handles Ctrl+C. Hold the instance until it exits.
    $null = [ServiceConsole]::SetConsoleCtrlHandler([IntPtr]::Zero, $true)
    $timer = [Windows.Forms.Timer]::new()
    $timer.Interval = 50
    $timer.add_Tick({
        if ($child.HasExited) { [Windows.Forms.Application]::ExitThread(); return }
        if ($stop.WaitOne(0)) {
            $null = [ServiceConsole]::GenerateConsoleCtrlEvent(0,0)
            return
        }
        if ($signal.WaitOne(0)) { Show-ServiceConsole }
        if ([ServiceConsole]::GetForegroundWindow() -eq $window -and
            [ServiceConsole]::GetAsyncKeyState(0x11) -lt 0 -and [ServiceConsole]::GetAsyncKeyState(0x42) -lt 0) {
            Hide-ServiceConsole
        }
    })
    $timer.Start()
    [Windows.Forms.Application]::Run()
    $child.WaitForExit()
    $code = $child.ExitCode
    if ($code -notin 0, -1073741510) { throw "Service exited with code $code." }
} catch {
    if ($window -and $window -ne [IntPtr]::Zero) { [void][ServiceConsole]::ShowWindow($window, 9) }
    Write-Host $_ -ForegroundColor Red
    Write-Host $_.InvocationInfo.PositionMessage -ForegroundColor Red
    $failed = $true
} finally {
    if ($timer) { $timer.Dispose() }
    if ($tray) { $tray.Dispose() }
    if ($menu) { $menu.Dispose() }
    if ($stop) { $stop.Dispose() }
    if ($gate) { $gate.Dispose() }
    $signal.Dispose()
}
if ($failed) { exit 1 }
