param(
    [Parameter(Mandatory)][ValidateSet('client', 'clientNative')][string]$Target,
    [Parameter(Mandatory)][string]$OutputFile,
    [Parameter(Mandatory)][string]$DataDir
)

$ErrorActionPreference = 'Stop'
$excelDir = Split-Path -Parent $PSScriptRoot
$toolDir = Join-Path $excelDir '../Client/Tools'
$staging = Join-Path ([IO.Path]::GetTempPath()) ('luban-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($staging)
try {
    $arguments = @(
        '-t', $Target, '-c', 'cs-bin', '-d', 'bin',
        '--conf', (Join-Path $excelDir 'Client_luban.conf'),
        '-x', "outputCodeDir=$staging", '-x', "outputDataDir=$DataDir"
    )
    if ($Target -eq 'clientNative') {
        $arguments += @('--customTemplateDir', (Join-Path $excelDir 'Client_Templates_Native'))
    } else {
        $arguments += @('-x', 'l10n.provider=default', '-x', "l10n.textFile.path=$excelDir/l10n/text.xlsx",
                        '-x', 'l10n.textFile.keyFieldName=key')
    }
    & dotnet (Join-Path $toolDir 'Luban/Luban.dll') @arguments
    if ($LASTEXITCODE -ne 0) { throw "Luban failed for $Target (exit code $LASTEXITCODE)." }

    if ($Target -eq 'clientNative') {
        & (Join-Path $PSScriptRoot 'Client_luban_toNative.ps1') -CodeDir $staging
    }
    & (Join-Path $PSScriptRoot 'Client_luban_ConvertVector.ps1') -CodeDir $staging
    & (Join-Path $PSScriptRoot 'Merge-GeneratedCSharp.ps1') -SourceDir $staging -OutputFile $OutputFile
    Write-Host "Exported $Target to $OutputFile"
} finally {
    if ((Resolve-Path -LiteralPath $staging).ProviderPath -eq [IO.Path]::GetFullPath($staging)) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
