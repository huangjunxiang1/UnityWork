param(
    [Parameter(Mandatory)][string]$Target,
    [Parameter(Mandatory)][string]$OutputFile,
    [Parameter(Mandatory)][string]$DataDir,
    [ValidatePattern('^[A-Za-z0-9_]*$')][string]$DataPrefix = '',
    [string]$NativeTemplate,
    [string]$TextFile,
    [switch]$Strict
)

$ErrorActionPreference = 'Stop'
$DataDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDir)
$staging = Join-Path ([IO.Path]::GetTempPath()) ('luban-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($staging)
try {
    $codeOutput = Join-Path $staging 'code'
    $tableOutput = if ($DataPrefix) { Join-Path $staging 'tables' } else { $DataDir }
    $arguments = @(
        '-t', $Target, '-c', $env:LUBAN_CODE_FORMAT, '-d', $env:LUBAN_DATA_FORMAT,
        '--conf', $env:LUBAN_CONFIG,
        '-x', "outputCodeDir=$codeOutput", '-x', "outputDataDir=$tableOutput"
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
        & (Join-Path $PSScriptRoot 'Client_luban_toNative.ps1') -CodeDir $codeOutput
    }
    & (Join-Path $PSScriptRoot 'Client_luban_ConvertVector.ps1') -CodeDir $codeOutput -SchemaFile $env:LUBAN_VECTOR_SCHEMA
    & (Join-Path $PSScriptRoot 'Merge-GeneratedCSharp.ps1') -SourceDir $codeOutput -OutputFile $OutputFile
    if ($DataPrefix) {
        [void][IO.Directory]::CreateDirectory($DataDir)
        $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($table in Get-ChildItem -LiteralPath $tableOutput -File -Filter '*.bytes') {
            $name = $DataPrefix + $table.Name
            [void]$expected.Add($name)
            $output = Join-Path $DataDir $name
            if (![IO.File]::Exists($output) -or ![Linq.Enumerable]::SequenceEqual([IO.File]::ReadAllBytes($output), [IO.File]::ReadAllBytes($table.FullName))) {
                [IO.File]::Copy($table.FullName, $output, $true)
            }
        }
        # Each export owns only the generated tables with its format prefix.
        foreach ($table in Get-ChildItem -LiteralPath $DataDir -File -Filter '*.bytes') {
            if ($table.Name.StartsWith($DataPrefix, [StringComparison]::Ordinal) -and !$expected.Contains($table.Name)) {
                [IO.File]::Delete($table.FullName)
                [IO.File]::Delete($table.FullName + '.meta')
            }
        }
    }
    Write-Host "Exported $Target to $OutputFile"
} finally {
    if ((Resolve-Path -LiteralPath $staging).ProviderPath -eq [IO.Path]::GetFullPath($staging)) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
