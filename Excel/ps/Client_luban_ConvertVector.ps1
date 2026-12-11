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
