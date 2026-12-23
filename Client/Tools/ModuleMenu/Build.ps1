# Rebuild the two installers with MSBuild for Visual Studio, a JDK 21 and Rider's lib directory.
param(
    [Parameter(Mandatory)][string]$RiderLib,
    [string]$JdkBin = "$env:JAVA_HOME/bin",
    [string]$MSBuild
)

function Initialize-ModuleSdk {
    function Test-ToolDependency {
        if (!(Get-Command dotnet.exe -ErrorAction SilentlyContinue)) { return $false }
        $runtimes = @(& dotnet.exe --list-runtimes)
        if (!($runtimes -match '^Microsoft\.NETCore\.App 11\.0\.\d+ ')) { return $false }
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
Initialize-ModuleSdk
if (!$MSBuild) {
    $vswhere = "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe"
    $MSBuild = & $vswhere -latest -prerelease -products '*' -find 'MSBuild/Current/Bin/MSBuild.exe' | Select-Object -First 1
}
$project = Join-Path $PSScriptRoot 'Project'
$publish = Join-Path $PSScriptRoot 'publish'
$riderBin = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'bin/Rider'))
$stage = Join-Path $riderBin 'staging'
if (Test-Path -LiteralPath $stage) {
    $oldStage = Get-Item -LiteralPath $stage -Force
    if ($oldStage.FullName -ne $stage -or $oldStage.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected Rider staging directory: $stage"
    }
    Remove-Item -LiteralPath $oldStage.FullName -Recurse -Force
}
$classes = Join-Path $stage 'classes'
$plugin = Join-Path $stage 'package/UnityWork.ModuleMenu'
$lib = Join-Path $plugin 'lib'
$generator = Join-Path $plugin 'generator'
New-Item -ItemType Directory -Force -Path $publish, $classes, $lib, $generator | Out-Null

& $MSBuild "$project/VisualStudio/ModuleMenu.csproj" /restore /t:Rebuild /p:Configuration=Release /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw 'Visual Studio extension build failed.' }
& dotnet publish "$project/Generator/ModuleCreator.csproj" -c Release -o $generator -p:DebugType=None --nologo
if ($LASTEXITCODE -ne 0) { throw 'Module generator build failed.' }
$classpath = "$RiderLib/*$([IO.Path]::PathSeparator)$RiderLib/modules/*"
& "$JdkBin/javac" --release 17 -encoding UTF-8 -cp $classpath -d $classes "$project/Rider/ModuleMenuAction.java"
if ($LASTEXITCODE -ne 0) { throw 'Rider action build failed.' }
& "$JdkBin/jar" cf "$lib/menu.jar" -C $classes unitywork -C "$project/Rider" META-INF
if ($LASTEXITCODE -ne 0) { throw 'Rider action packaging failed.' }
Compress-Archive -Path $plugin -DestinationPath "$publish/UnityWork.ModuleMenu-Rider.zip" -Force
