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

function Get-LubanRuntime {
    param([string]$Need)
    function Test-ToolDependency {
        if (!(Get-Command dotnet.exe -ErrorAction SilentlyContinue)) { return $false }
        $runtimes = @(& dotnet.exe --list-runtimes)
        if ($Need -eq 'Runtime8') { return [bool]($runtimes -match '^Microsoft\.NETCore\.App 8\.0\.\d+ ') }
        if (!($runtimes -match '^Microsoft\.NETCore\.App 11\.0\.\d+ ')) { return $false }
        return $true
    }

    $package = if ($Need -eq 'Runtime8') { 'Microsoft.DotNet.Runtime.8' } else { 'Microsoft.DotNet.SDK.11' }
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

    $major = if ($Need -eq 'Runtime8') { 8 } else { 11 }
    $versions = & dotnet.exe --list-runtimes | ForEach-Object {
        if ($_ -match '^Microsoft\.NETCore\.App (\d+\.0\.\d+) ') { [version]$Matches[1] }
    }
    $latest = $versions | Where-Object Major -eq $major | Sort-Object -Descending | Select-Object -First 1
    if (!$latest) { throw "Missing .NET $major runtime." }
    $latest.ToString()
}

function ConvertTo-NativeTables {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CodeDir
    )

    if (-not (Test-Path -Path $CodeDir)) {
        throw "CodeDir not found: $CodeDir"
    }

    function Add-UnsafeUsings {
        param(
            [string]$Code,
            [string]$Eol
        )

        if ($Code -notmatch '\bUnsafe(List|HashMap|HashSet)<') {
            return $Code
        }

        $normalized = $Code -replace "`r`n", "`n" -replace "`r", "`n"
        $lines = [System.Collections.Generic.List[string]]($normalized -split "`n")

        $hasCollections = $false
        $hasUnsafe = $false
        $lastUsingIndex = -1

        for ($i = 0; $i -lt $lines.Count; $i++) {
            $trim = $lines[$i].Trim()
            if ($trim -eq "using Unity.Collections;") { $hasCollections = $true }
            if ($trim -eq "using Unity.Collections.LowLevel.Unsafe;") { $hasUnsafe = $true }
            if ($trim -match '^using\s+[^;]+;\s*$') { $lastUsingIndex = $i }
        }

        $inserts = New-Object System.Collections.Generic.List[string]
        if (-not $hasCollections) { $inserts.Add("using Unity.Collections;") }
        if (-not $hasUnsafe) { $inserts.Add("using Unity.Collections.LowLevel.Unsafe;") }

        if ($inserts.Count -gt 0) {
            $pos = if ($lastUsingIndex -ge 0) { $lastUsingIndex + 1 } else { 0 }
            for ($i = 0; $i -lt $inserts.Count; $i++) {
                $lines.Insert($pos + $i, $inserts[$i])
            }
        }

        return (($lines -join "`n") -replace "`n", $Eol)
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $count = 0

    Get-ChildItem -Path $CodeDir -Filter "*.cs" -Recurse -File | ForEach-Object {
        $raw = [System.IO.File]::ReadAllText($_.FullName, [System.Text.Encoding]::UTF8)
        if ([string]::IsNullOrEmpty($raw)) { return }

        $eol = if ($raw.Contains("`r`n")) { "`r`n" } else { "`n" }
        $text = $raw

        # 1. 容器与数组类型替换
        $text = [regex]::Replace(
            $text,
            "\b(?:System\.Collections\.Generic\.)?(?:Dictionary|IDictionary|IReadOnlyDictionary)<([^,\r\n<>]+?)\s*,\s*([^>\r\n]+?)>",
            "UnsafeHashMap<`$1, `$2>"
        )
        $text = [regex]::Replace(
            $text,
            "\b(?:System\.Collections\.Generic\.)?(?:List|IList|IReadOnlyList)<([^>\r\n]+?)>",
            "UnsafeList<`$1>"
        )
        $text = [regex]::Replace(
            $text,
            "\b(?:System\.Collections\.Generic\.)?(?:HashSet|ISet|IReadOnlySet)<([^>\r\n]+?)>",
            "UnsafeHashSet<`$1>"
        )
        $text = [regex]::Replace(
            $text,
            "\b([A-Za-z_][A-Za-z0-9_.]*)\[\]",
            "UnsafeList<`$1>"
        )

        # 2. 构造函数与数组分配补 Allocator.Persistent（自动剥离 /*...*/ 注释并保留容量参数）
        $text = [regex]::Replace(
            $text,
            "\bnew\s+UnsafeHashMap<([^,\r\n<>]+?)\s*,\s*([^>\r\n]+?)>\(([^()\r\n]*)\)",
            {
                param($m)
                $t1 = $m.Groups[1].Value.Trim()
                $t2 = $m.Groups[2].Value.Trim()
                $arg = [regex]::Replace($m.Groups[3].Value, '/\*.*?\*/', '').Trim()
                if ([string]::IsNullOrEmpty($arg)) {
                    "new UnsafeHashMap<$t1, $t2>(16, Allocator.Persistent)"
                } elseif ($arg -match '\bAllocator\.') {
                    "new UnsafeHashMap<$t1, $t2>($arg)"
                } else {
                    "new UnsafeHashMap<$t1, $t2>($arg, Allocator.Persistent)"
                }
            }
        )

        $text = [regex]::Replace(
            $text,
            "\bnew\s+UnsafeList<([^>\r\n]+?)>\(([^()\r\n]*)\)",
            {
                param($m)
                $t1 = $m.Groups[1].Value.Trim()
                $arg = [regex]::Replace($m.Groups[2].Value, '/\*.*?\*/', '').Trim()
                if ([string]::IsNullOrEmpty($arg)) {
                    "new UnsafeList<$t1>(16, Allocator.Persistent)"
                } elseif ($arg -match '\bAllocator\.') {
                    "new UnsafeList<$t1>($arg)"
                } else {
                    "new UnsafeList<$t1>($arg, Allocator.Persistent)"
                }
            }
        )

     $text = [regex]::Replace(
        $text,
        "\bnew\s+UnsafeHashSet<([^>\r\n]+?)>\(([^()\r\n]*)\)",
        {
            param($m)
            $t1 = $m.Groups[1].Value.Trim()
            # 只去掉 /* 和 */，保留里面的表达式（如 n0 * 3 / 2）
            $arg = [regex]::Replace($m.Groups[2].Value, '/\*|\*/', '').Trim()
            if ([string]::IsNullOrEmpty($arg)) {
                "new UnsafeHashSet<$t1>(16, Allocator.Persistent)"
            } elseif ($arg -match '\bAllocator\.') {
                "new UnsafeHashSet<$t1>($arg)"
            } else {
                "new UnsafeHashSet<$t1>($arg, Allocator.Persistent)"
            }
        }
    )

        $text = [regex]::Replace(
            $text,
            "\bnew\s+([A-Za-z_][A-Za-z0-9_.]*)\[([^\[\]\r\n]+)\]",
            {
                param($m)
                $elemType = $m.Groups[1].Value.Trim()
                $sizeExpr = [regex]::Replace($m.Groups[2].Value, '/\*.*?\*/', '').Trim()
                if ($sizeExpr -match '\bAllocator\.') {
                    "new UnsafeList<$elemType>($sizeExpr)"
                } else {
                    "new UnsafeList<$elemType>($sizeExpr, Allocator.Persistent)"
                }
            }
        )

        # 3. 索引赋值改用 .Add(...)（不直接 set）
        $text = [regex]::Replace(
            $text,
            "\b([A-Za-z_][A-Za-z0-9_]*)\[([^\[\]\r\n]+)\]\s*=(?!=)\s*([^;\r\n]+);",
            "`$1.Add(`$3);"
        )

        # 4. 添加 using
        $text = Add-UnsafeUsings -Code $text -Eol $eol

        if ($text -ne $raw) {
            [System.IO.File]::WriteAllText($_.FullName, $text, $utf8NoBom)
            $count++
            Write-Host "Updated: $($_.FullName)"
        }
    }

    Write-Host "Done. Modified $count files."
}

function Convert-TableVectors {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CodeDir,
        [Parameter(Mandatory = $true)]
        [string]$SchemaFile
    )

    $ErrorActionPreference = 'Stop'
    if (-not (Test-Path -LiteralPath $CodeDir -PathType Container)) {
        throw "CodeDir not found: $CodeDir"
    }

    [xml]$schema = Get-Content -LiteralPath $SchemaFile -Raw
    $readers = @{ float = 'ReadFloat'; int = 'ReadInt'; bool = 'ReadBool'; double = 'ReadDouble' }
    $mapped = @{}
    $constructors = @{}
    foreach ($bean in $schema.module.bean) {
        $options = @($bean.mapper.option)
        if ($options.Where({ $_.name -eq 'constructor' -and $_.value -eq 'LubanConvert.Convert' }).Count -eq 0) {
            continue
        }
        $target = ($options | Where-Object name -eq 'type').value
        if ($target -cnotmatch '^Unity\.Mathematics\.(\w+)$') {
            continue
        }
        $constructors[$bean.name] = $Matches[1]
        $mapped[$bean.name] = @(
            foreach ($field in $bean.var) {
                if (-not $readers.ContainsKey($field.type)) {
                    throw "No binary reader for $($bean.name).$($field.name) ($($field.type))."
                }
                $readers[$field.type]
            }
        )
    }

    $names = ($mapped.Keys | Sort-Object | ForEach-Object { [regex]::Escape($_) }) -join '|'
    $deserialize = '(?<mapper>\bLubanConvert\.Convert\(\s*)?(?:\b[\w.:]+\.)?\bDeserialize(?<type>{0})\s*\(\s*(?<buf>\w+)\s*\)(?(mapper)\s*\))' -f $names
    $encoding = [Text.UTF8Encoding]::new($false)

    foreach ($file in Get-ChildItem -LiteralPath $CodeDir -Filter '*.cs' -Recurse -File) {
        $raw = [IO.File]::ReadAllText($file.FullName)
        if ($mapped.ContainsKey($file.BaseName) -and $raw -cmatch "\bstruct\s+$([regex]::Escape($file.BaseName))\b") {
            Remove-Item -LiteralPath $file.FullName
            continue
        }

        $updated = [regex]::Replace($raw, $deserialize, {
            param($match)
            $type = $match.Groups['type'].Value
            $buffer = $match.Groups['buf'].Value
            $args = $mapped[$type] | ForEach-Object { "$buffer.$_()" }
            "new $($constructors[$type])($($args -join ', '))"
        })
        if ($updated -match "\bnew\s+(?:$names)\(" -and $updated -notmatch '(?m)^using\s+Unity\.Mathematics\s*;') {
            $eol = if ($updated.Contains("`r`n")) { "`r`n" } else { "`n" }
            $updated = [regex]::Replace($updated, '(?m)^using Luban;\r?\n', "`$0using Unity.Mathematics;$eol")
        }
        if ($updated -ne $raw) {
            [IO.File]::WriteAllText($file.FullName, $updated, $encoding)
        }
    }
}

function Merge-GeneratedCSharp {
    param(
        [Parameter(Mandatory)][string]$SourceDir,
        [Parameter(Mandatory)][string]$OutputFile
    )

    $ErrorActionPreference = 'Stop'
    $files = @(Get-ChildItem -LiteralPath $SourceDir -Filter '*.cs' -Recurse -File | Sort-Object FullName)
    if ($files.Count -eq 0) { throw "No generated C# files in $SourceDir" }

    $imports = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    $sections = foreach ($file in $files) {
        $source = [IO.File]::ReadAllText($file.FullName).TrimStart()
        # Drop the tool banner, and collect only imports in the generated file's preamble.
        $source = $source -replace '\A(?://-+\r?\n)?// <auto-generated>[^\n]*\n[\s\S]*?// </auto-generated>\r?\n(?://-+\r?\n)?', ''
        $preamble = [regex]::Match($source, '\A(?:(?:[ \t]*|#region[^\r\n]*|#pragma warning[^\r\n]*|using [\w.]+;)[ \t]*\r?\n)*')
        $prefix = [regex]::Replace($preamble.Value, '(?m)^(using [\w.]+;)[ \t]*\r?\n', {
            param($match)
            [void]$imports.Add($match.Groups[1].Value)
            return ''
        })
        ($prefix + $source.Substring($preamble.Length)).Trim()
    }

    $content = (@('// <auto-generated />', '') + @($imports) + @('', ($sections -join "`r`n`r`n"), '')) -join "`r`n"
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile)
    if ([IO.File]::Exists($path) -and [IO.File]::ReadAllText($path) -ceq $content) { return }
    $directory = [IO.Path]::GetDirectoryName($path)
    [void][IO.Directory]::CreateDirectory($directory)
    $temporary = Join-Path $directory ('.' + [guid]::NewGuid() + '.tmp')
    try {
        [IO.File]::WriteAllText($temporary, $content, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($path)) {
            [IO.File]::Replace($temporary, $path, [System.Management.Automation.Language.NullString]::Value)
        } else {
            [IO.File]::Move($temporary, $path)
        }
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

$DataDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDir)
$staging = Join-Path ([IO.Path]::GetTempPath()) ('luban-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($staging)
try {
    foreach ($kind in 'Luban','Runtime8') {
        $codeOutput = Join-Path $staging "code-$kind"
        $tableOutput = if ($DataPrefix) { Join-Path $staging "tables-$kind" } else { $DataDir }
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
        try {
            $runtime = Get-LubanRuntime -Need $kind
            Write-Host "Luban $Target (.NET $runtime)"
            & dotnet exec --fx-version $runtime $env:LUBAN_DLL @arguments
            if ($LASTEXITCODE -ne 0) { throw "Luban failed for $Target (exit code $LASTEXITCODE)." }
            break
        } catch {
            if ($kind -eq 'Runtime8') { throw }
            Write-Warning "$_ Retrying Luban with .NET 8."
        }
    }

    if ($NativeTemplate) {
        ConvertTo-NativeTables -CodeDir $codeOutput
    }
    Convert-TableVectors -CodeDir $codeOutput -SchemaFile $env:LUBAN_VECTOR_SCHEMA
    Merge-GeneratedCSharp -SourceDir $codeOutput -OutputFile $OutputFile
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
