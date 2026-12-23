param([switch]$CheckOnly)
$ErrorActionPreference = 'Stop'

function Find-DotNet {
    foreach ($exe in Get-Command dotnet.exe -CommandType Application -All -ErrorAction SilentlyContinue) {
        if (!(@(& $exe.Source --list-sdks) -match '^11\.0\.\d+ ')) { continue }
        if (@(& $exe.Source --list-runtimes) -match '^Microsoft\.NETCore\.App 11\.0\.\d+ ') { return $exe.Source }
    }
}

$package = 'Microsoft.DotNet.SDK.11'
$dotnet = Find-DotNet
if (!$dotnet) {
    if ($CheckOnly) { throw "Missing dependency: $package" }
    [Console]::Error.WriteLine("Installing $package ...")
    if (!(Get-Command winget.exe -ErrorAction SilentlyContinue)) {
        throw "WinGet is missing. Install App Installer from https://aka.ms/getwinget then retry, or install $package manually."
    }
    # BAT captures stdout for the SDK path. Keep WinGet on the console via stderr.
    $installer = Start-Process -FilePath $env:ComSpec -ArgumentList "/d /c winget.exe install --id $package --exact --source winget --accept-source-agreements --accept-package-agreements 1>&2" -NoNewWindow -Wait -PassThru
    $code = $installer.ExitCode
    # Retain custom paths and make the installed tool visible before restarting the terminal.
    $env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' +
        [Environment]::GetEnvironmentVariable('Path','User') + ';' + $env:Path
    $dotnet = Find-DotNet
    if (!$dotnet) {
        throw "Could not verify $package (WinGet exit $code). Check the installer output and restart the terminal."
    }
}
$dotnet
