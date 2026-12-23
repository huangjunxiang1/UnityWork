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
    # 阶段二：正式清洗代码，组合消息类型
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
        # 3. 【核心修改 1】：替换继承为 ProtobufMessage 基类
        # ==========================================
        $content = $content -replace '(public\s+partial\s+class\s+\w+)\s*:\s*IExtensible', '$1 : ProtobufMessage'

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

        [System.IO.File]::WriteAllText($file.FullName, $content, [System.Text.Encoding]::UTF8)
    }

    Write-Host "`n[SUCCESS] Code cleaned, inherited ProtobufMessage base class!" -ForegroundColor Cyan
}

$ErrorActionPreference = 'Stop'

function Initialize-ProtogenSdk {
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

Initialize-ProtogenSdk
$workspace = Join-Path ([IO.Path]::GetTempPath()) ("unitywork-pb-" + [guid]::NewGuid())

try {
    New-Item -ItemType Directory -Path $workspace | Out-Null
    $staging = Join-Path $workspace 'output'
    $inputs = @(Get-ChildItem -LiteralPath $ProtoDir -Filter '*.proto' -File | Sort-Object Name)
    if ($inputs.Count -eq 0) {
        throw "No .proto files found in $ProtoDir"
    }

    New-Item -ItemType Directory -Path $staging | Out-Null
    $protoRoot = (Resolve-Path -LiteralPath $ProtoDir).Path
    Push-Location -LiteralPath $PSScriptRoot
    try {
        & dotnet.exe tool restore --tool-manifest "$PSScriptRoot/.config/dotnet-tools.json"
        if ($LASTEXITCODE -ne 0) { throw 'Failed to restore the PB tool manifest.' }
        $protoFiles = @($inputs.Name)
        & dotnet.exe tool run protogen --allow-roll-forward -- "--proto_path=$protoRoot" "--csharp_out=$staging" @protoFiles
        if ($LASTEXITCODE -ne 0) {
            throw "Protogen failed for $ProtoDir (exit code $LASTEXITCODE)."
        }
    } finally {
        Pop-Location
    }

    Update-GeneratedCode -TargetDir $staging
    Merge-GeneratedCSharp -SourceDir $staging -OutputFile $OutputFile
    Write-Host "Protobuf code exported to $OutputFile."
} finally {
    if (Test-Path -LiteralPath $workspace -PathType Container) {
        $resolved = (Resolve-Path -LiteralPath $workspace).ProviderPath
        if ($resolved -eq [IO.Path]::GetFullPath($workspace)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
