[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProtoDir,
    [Parameter(Mandatory)][string]$OutputFile
)

function Update-GeneratedCode {
    param([string]$TargetDir)

    function Get-StableClassHash {
        param([string]$Text)

        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($Text)
            $hashBytes = $sha256.ComputeHash($bytes)
            $val = [System.BitConverter]::ToInt32($hashBytes, 0) -band 0x7FFFFFFF
            return $val
        } finally {
            $sha256.Dispose()
        }
    }

    $files = Get-ChildItem -LiteralPath $TargetDir -Filter *.cs -File
    $protoMap = @{}
    $s2cClasses = New-Object System.Collections.Generic.HashSet[string]

    Write-Host "`n=== 1. Start Scanning Code ==="

    # ==========================================
    # 阶段一：预扫描，收集所有的 C2S 和 S2C 协议
    # ==========================================
    foreach ($file in $files) {
        $content = [System.IO.File]::ReadAllText($file.FullName)

        $regex = '\[(?:global::ProtoBuf\.)?ProtoContract(?:\(Name\s*=\s*@"(.*?)"\))?\][\s\S]*?public\s+partial\s+class\s+(\w+)'
        $matches = [regex]::Matches($content, $regex)
        foreach ($m in $matches) {
            if ($m.Groups[1].Success) {
                $protoName = $m.Groups[1].Value.ToLower()
                $className = $m.Groups[2].Value
                $protoMap[$protoName] = $className

                if ($protoName -match '^s2c_') {
                    [void]$s2cClasses.Add($className)
                }
            }
        }
    }

    $injectList = @{}
    foreach ($key in $protoMap.Keys) {
        if ($key -match '^c2s_') {
            $s2cKey = $key -replace '^c2s_', 's2c_'
            if ($protoMap.ContainsKey($s2cKey)) {
                $c2sClass = $protoMap[$key]
                $s2cClass = $protoMap[$s2cKey]
                $injectList[$c2sClass] = $s2cClass
            }
        }
    }

    # ==========================================
    # 阶段二：正式清洗代码，替换基类，剔除冗余接口实现
    # ==========================================
    Write-Host "=== 2. Start Cleaning and Injecting ==="

    foreach ($file in $files) {
        $content = [System.IO.File]::ReadAllText($file.FullName)

        # 1. 清理 global:: 前缀及括号
        $content = $content -replace '\[global::ProtoBuf\.', '['
        $content = $content -replace 'global::ProtoBuf\.', ''
        $content = $content -replace 'global::System\.Collections\.Generic\.', ''
        $content = $content -replace 'global::System\.ComponentModel\.', ''
        $content = $content -replace 'global::System\.', ''
        $content = $content -replace 'global::', ''
        $content = $content -replace 'ProtoContract\(\)', 'ProtoContract'
        $content = $content -replace 'ProtoMap\(\)', 'ProtoMap'

        # 2. 插入 using (如果你有基类所在的其他命名空间，记得在这里的字符串里加上)
        $usingStr = "using System;`r`nusing System.Collections.Generic;`r`nusing System.ComponentModel;`r`nusing ProtoBuf;`r`n"
        if ($content -match '(namespace\s+)') {
            $content = $content -replace '(namespace\s+)', "$usingStr`r`n`$1"
        } elseif ($content -match '(#region\s+Designer\s+generated\s+code)') {
            $content = $content -replace '(#region\s+Designer\s+generated\s+code)', "`$1`r`n`r`n$usingStr"
        }

        # ==========================================
        # 3. 【核心修改 1】：替换继承为 Message 基类
        # ==========================================
        $content = $content -replace '(public\s+partial\s+class\s+\w+)\s*:\s*IExtensible', '$1 : Message'

        # ==========================================
        # 4. 【核心修改 2】：剔除冗长的 IExtensible 实现（修复缩进）
        # ==========================================
        $content = $content -replace '(?s)\r?\n[ \t]*private\s+IExtension\s+__pbn__extensionData;\s*IExtension\s+IExtensible\.GetExtensionObject\(bool\s+createIfMissing\)\s*=>\s*Extensible\.GetExtensionObject\(ref\s+__pbn__extensionData,\s*createIfMissing\);(\r?\n)*', "`r`n"

        # ==========================================
        # 5. 【核心注入】消息标签（C2S 带 ResponseType，S2C 不带）
        # ==========================================
        foreach ($c2sClass in $injectList.Keys) {
            $s2cClass = $injectList[$c2sClass]
            $msgId = Get-StableClassHash -Text $c2sClass
            $pattern = "(?m)^([ \t]*)(public\s+partial\s+class\s+$c2sClass\b)"
            $replacement = "`$1[Message($msgId, typeof($s2cClass))]`r`n`$1`$2"
            $oldContent = $content
            $content = $content -replace $pattern, $replacement
            if ($oldContent -ne $content) {
                Write-Host "  Injected: [Message($msgId, typeof($s2cClass))] -> $c2sClass" -ForegroundColor Green
            }
        }

        foreach ($s2cClass in $s2cClasses) {
            $msgId = Get-StableClassHash -Text $s2cClass
            $pattern = "(?m)^([ \t]*)(public\s+partial\s+class\s+$s2cClass\b)"
            $replacement = "`$1[Message($msgId)]`r`n`$1`$2"
            $oldContent = $content
            $content = $content -replace $pattern, $replacement
            if ($oldContent -ne $content) {
                Write-Host "  Injected: [Message($msgId)] -> $s2cClass" -ForegroundColor Green
            }
        }

        # 6. 写回文件
        [System.IO.File]::WriteAllText($file.FullName, $content, [System.Text.Encoding]::UTF8)
    }

    Write-Host "`n[SUCCESS] Code cleaned, inherited Message base class!" -ForegroundColor Cyan
}

$ErrorActionPreference = 'Stop'
$version = '3.4.40'
$packageId = 'protobuf-net.protogen'
$dotnet = (Get-Command dotnet -CommandType Application).Source
$packageRoot = $env:NUGET_PACKAGES
if (-not $packageRoot) {
    $packageRoot = Join-Path $env:USERPROFILE '.nuget/packages'
}
$generatorPath = 'tools/net8.0/any/protogen.dll'
$generator = Join-Path $packageRoot "$packageId/$version/$generatorPath"
$workspace = Join-Path ([IO.Path]::GetTempPath()) ("unitywork-pb-" + [guid]::NewGuid())

try {
    New-Item -ItemType Directory -Path $workspace | Out-Null
    if (-not (Test-Path -LiteralPath $generator -PathType Leaf)) {
        $archive = Join-Path $workspace 'protogen.nupkg'
        $url = "https://api.nuget.org/v3-flatcontainer/$packageId/$version/$packageId.$version.nupkg"
        Write-Host "Downloading $packageId $version from NuGet..."
        Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $package = Join-Path $workspace 'package'
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $package)
        $generator = Join-Path $package $generatorPath
    }

    $staging = Join-Path $workspace 'output'
    $inputs = @(Get-ChildItem -LiteralPath $ProtoDir -Filter '*.proto' -File | Sort-Object Name)
    if ($inputs.Count -eq 0) {
        throw "No .proto files found in $ProtoDir"
    }

    New-Item -ItemType Directory -Path $staging | Out-Null
    Push-Location -LiteralPath $ProtoDir
    try {
        $protoFiles = @($inputs.Name)
        & $dotnet exec --roll-forward Major $generator '--proto_path=.' "--csharp_out=$staging" @protoFiles
        if ($LASTEXITCODE -ne 0) {
            throw "Protogen failed for $ProtoDir (exit code $LASTEXITCODE)."
        }
    } finally {
        Pop-Location
    }

    Update-GeneratedCode -TargetDir $staging
    $root = Get-Item $PSScriptRoot
    while ($root -and !(Test-Path (Join-Path $root.FullName '.git')) -and !(Test-Path (Join-Path $root.FullName '.svn'))) { $root = $root.Parent }
    if (!$root) { throw 'Git/SVN root not found' }
    $paths = ConvertFrom-StringData (Get-Content (Join-Path $root.FullName 'Repository.config') -Raw -Encoding UTF8)
    if (!$paths.Excel) { throw 'Missing Excel in Repository.config' }
    & (Join-Path $root.FullName "$($paths.Excel)/ps/Merge-GeneratedCSharp.ps1") -SourceDir $staging -OutputFile $OutputFile
    Write-Host "Protobuf code exported to $OutputFile."
} finally {
    if (Test-Path -LiteralPath $workspace -PathType Container) {
        $resolved = (Resolve-Path -LiteralPath $workspace).ProviderPath
        if ($resolved -eq [IO.Path]::GetFullPath($workspace)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
