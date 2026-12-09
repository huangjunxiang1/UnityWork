[CmdletBinding()]
param(
    [string] $Config,
    [ValidateRange(1,65535)][int] $Port,
    [System.Net.IPAddress] $ListenAddress,
    [switch] $Web
)
$ErrorActionPreference = 'Stop'
if (!$Config) { $Config = Join-Path $PSScriptRoot 'config.json' }
$Config = [IO.Path]::GetFullPath($Config)
$arguments = @('--config', $Config)
if ($Web) {
    $published = Join-Path $PSScriptRoot 'bin/web/RpcWeb.dll'
    $project = Join-Path $PSScriptRoot 'WebServer/RpcWeb.csproj'
} else {
    $published = Join-Path $PSScriptRoot 'bin/server/RpcServer.dll'
    $project = Join-Path $PSScriptRoot 'RpcServer/RpcServer.csproj'
}
$startupPort = if ($Port) { $Port } else { $env:UNITY_RPC_PORT }
if ($startupPort) { $arguments += @('--port', [string]$startupPort) }
if ($ListenAddress) { $arguments += @('--host', $ListenAddress.ToString()) }
if (Test-Path -LiteralPath $published) { & dotnet $published @arguments }
else { & dotnet run --no-launch-profile --project $project -c Release -- @arguments }
exit $LASTEXITCODE
