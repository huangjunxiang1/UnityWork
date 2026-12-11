param(
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$OutputFile,
    [Parameter(Mandatory)][string]$DataDir,
    [string]$NativeTemplate,
    [string]$TextFile,
    [switch]$Strict
)

$ErrorActionPreference = 'Stop'
$staging = Join-Path ([IO.Path]::GetTempPath()) ('luban-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($staging)
try {
    $arguments = @(
        '-t', $Target, '-c', $env:LUBAN_CODE_FORMAT, '-d', $env:LUBAN_DATA_FORMAT,
        '--conf', $env:LUBAN_CONFIG,
        '-x', "outputCodeDir=$staging", '-x', "outputDataDir=$DataDir"
    )
    if ($NativeTemplate) {
        $arguments += @('--customTemplateDir', $NativeTemplate)
    }
    if ($Strict) { $arguments += '--strict' }
    if ($TextFile) {
        $arguments += @('-x', "l10n.provider=$env:LUBAN_TEXT_PROVIDER", '-x', "l10n.textFile.path=$TextFile",
                        '-x', "l10n.textFile.keyFieldName=$env:LUBAN_TEXT_KEY")
    }
    & dotnet $env:LUBAN_DLL @arguments
    if ($LASTEXITCODE -ne 0) { throw "Luban failed for $Target (exit code $LASTEXITCODE)." }

    if ($NativeTemplate) {
        & (Join-Path $PSScriptRoot 'Client_luban_toNative.ps1') -CodeDir $staging
    }
    & (Join-Path $PSScriptRoot 'Client_luban_ConvertVector.ps1') -CodeDir $staging -SchemaFile $env:LUBAN_VECTOR_SCHEMA
    & (Join-Path $PSScriptRoot 'Merge-GeneratedCSharp.ps1') -SourceDir $staging -OutputFile $OutputFile
    Write-Host "Exported $Target to $OutputFile"
} finally {
    if ((Resolve-Path -LiteralPath $staging).ProviderPath -eq [IO.Path]::GetFullPath($staging)) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
