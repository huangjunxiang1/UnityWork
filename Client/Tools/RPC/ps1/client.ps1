#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Status', PositionalBinding=$false)]
param(
    [Parameter(Position=0)][string] $Config,
    [switch] $Interactive,
    [string] $Server = '127.0.0.1',
    [ValidateRange(1,65535)][int] $Port = 8888,
    [Alias('Project')][string] $ProjectPath,
    [string] $ArgumentType,
    [string] $ArgsFile,
    [Alias('Code')][string] $VerifyCode = $env:UNITY_RPC_CODE,
    [Parameter(ParameterSetName='Menu',Mandatory)][switch] $Menu,
    [Parameter(ParameterSetName='Run',Mandatory)][switch] $Run,
    [Parameter(ParameterSetName='Methods',Mandatory)][AllowEmptyCollection()][string[]] $Methods,
    [Parameter(ParameterSetName='All',Mandatory)][switch] $All,
    [Parameter(ParameterSetName='Query',Mandatory)][switch] $Query,
    [Parameter(ParameterSetName='Status')][switch] $Status
)

$ErrorActionPreference = 'Stop'
if (!$Config -and !$Interactive -and !$ProjectPath) {
    $Config = if ($env:UNITY_BUILD_CLIENT) { $env:UNITY_BUILD_CLIENT } else { Join-Path $PSScriptRoot '../json/client_res.json' }
}

. (Join-Path $PSScriptRoot 'RpcCredential.ps1')

function Write-ClientError([string]$Message) {
    if ([Console]::IsErrorRedirected) { [Console]::Error.WriteLine($Message) }
    else { Write-Host $Message -ForegroundColor Red }
}

# Each target owns its connection and streams tagged records to the shared console.
$invokeTarget = {
    $Target = $_
    $Task = $using:task
    $ErrorActionPreference = 'Stop'
    $Server = $Target.Server
    $Port = $Target.Port
    $ProjectPath = $Target.ProjectPath
    $VerifyCode = $Target.VerifyCode
    $ArgumentType = $Task.ArgumentType
    $names = $Task.Names
    $All = $Task.All
    $Query = $Task.Query

    function Write-TargetMessage([string]$Text, [string]$Kind = 'Log') {
        [pscustomobject]@{ Target = $Target.Label; Kind = $Kind; Text = $Text }
    }

    $limit = 4 * 1024 * 1024
    $protocol = [Text.Encoding]::ASCII.GetBytes('BRP1')

    function Send-Command([int] $Command, [string] $Id) {
        $memory = [IO.MemoryStream]::new()
        $writer = [Text.Json.Utf8JsonWriter]::new($memory)
        try {
            $writer.WriteStartObject()
            $writer.WriteNumber('cmd', $Command)
            $writer.WriteString('requestId', $Id)
            $writer.WriteString('projectPath', $ProjectPath)
            $writer.WriteString('argumentType', $ArgumentType)
            if ($Command -eq 1 -and $names.Count) {
                $writer.WriteStartArray('methods')
                foreach ($name in $names) { $writer.WriteStringValue($name) }
                $writer.WriteEndArray()
            }
            $writer.WriteStartObject('arguments')
            foreach ($property in $fields.EnumerateObject()) {
                if ($property.NameEquals('code') -or $property.NameEquals('verifyCode')) { continue }
                if ($Task.Overrides.ContainsKey($property.Name)) { continue }
                $property.WriteTo($writer)
            }
            foreach ($override in $Task.Overrides.GetEnumerator()) {
                $writer.WritePropertyName($override.Key)
                $override.Value.WriteTo($writer)
            }
            $writer.WriteString('code', $VerifyCode)
            $writer.WriteEndObject()
            $writer.WriteEndObject()
            $writer.Flush()
            $payload = $memory.ToArray()
            if ($payload.Length -gt $limit) { throw '请求超过 4 MiB' }
            $header = [BitConverter]::GetBytes([int]$payload.Length)
            if (![BitConverter]::IsLittleEndian) { [Array]::Reverse($header) }
            $stream.Write($protocol,0,4)
            $stream.Write($header,0,4)
            $stream.Write($payload,0,$payload.Length)
        } finally { $writer.Dispose(); $memory.Dispose() }
    }

    function Read-Bytes([byte[]] $Buffer) {
        for ($offset = 0; $offset -lt $Buffer.Length;) {
            $read = $stream.Read($Buffer,$offset,$Buffer.Length-$offset)
            if (!$read) { throw 'RPC 连接中断。可用 -Status 查询任务状态。' }
            $offset += $read
        }
    }

    function Read-Reply {
        $header = [byte[]]::new(4)
        Read-Bytes $header
        if ([Text.Encoding]::ASCII.GetString($header) -cne 'BRP1') { throw '目标端口没有返回 PowerShell 构建协议 BRP1' }
        Read-Bytes $header
        if (![BitConverter]::IsLittleEndian) { [Array]::Reverse($header) }
        $length = [BitConverter]::ToInt32($header,0)
        if ($length -lt 1 -or $length -gt $limit) { throw '无效的 RPC 响应长度' }
        $bytes = [byte[]]::new($length)
        Read-Bytes $bytes
        $reply = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -AsHashtable
        if ($reply['projectPath'] -and $reply['projectPath'] -cne $ProjectPath) { throw '响应工程路径不匹配' }
        $reply
    }

    function Show-Status($Reply) {
        $state = $Reply['currentExcuteInfo']
        if ($state['isExecuting']) { Write-TargetMessage ($state['display'] ?? "【任务执行中】 $($state['methods'][$state['currentMethodIndex']])") Running }
        else { Write-TargetMessage '空闲' }
        if ($null -ne $Reply['methods']) { Write-TargetMessage "远程函数  $($Reply['methods'] -join ', ')" }
        if ($null -ne $Reply['envVar']) { Write-TargetMessage (ConvertTo-Json -InputObject $Reply['envVar'] -Depth 100) Data }
    }

    $socket = $null
    $document = $null
    try {
        $document = [Text.Json.JsonDocument]::Parse($Task.FieldsJson, [Text.Json.JsonDocumentOptions]@{MaxDepth=100})
        $fields = $document.RootElement
        Write-TargetMessage '正在连接'
        $socket = [Net.Sockets.TcpClient]::new()
        $connect = $socket.ConnectAsync($Server,$Port)
        if (!$connect.Wait(5000)) { throw '连接 RPC 服务器超时' }
        $stream = $socket.GetStream()
        $socket.ReceiveTimeout = 30000
        $statusId = [guid]::NewGuid().ToString('N')
        Send-Command 0 $statusId
        do { $statusReply = Read-Reply } until ($statusReply['requestId'] -eq $statusId)
        if ($statusReply['code'] -eq 0) { throw $statusReply['message'] }
        if (!$All -and !$names.Count -and !$Query) {
            Show-Status $statusReply
        } else {
            $jobId = [guid]::NewGuid().ToString('N')
            $kind = if ($Query) { 2 } else { 1 }
            Send-Command $kind $jobId
            $accepted = $false
            $failed = $false
            $lastStep = ''
            while ($true) {
                $r = Read-Reply
                if ($r['requestId'] -eq $statusId -and $r['cmd'] -eq 0 -and $r['code'] -eq -1) { $statusReply = $r; continue }
                if ($r['requestId'] -ne $jobId) { continue }
                if ($r['completed']) { $failed = $failed -or !$r['success']; break }
                if ($r['code'] -eq 0) {
                    if (!$accepted) { throw $r['message'] }
                    Write-TargetMessage $r['message'] Error; $failed = $true
                } elseif ($r['code'] -ne -1) {
                    if ($r['isError']) { Write-TargetMessage $r['message'] Error } elseif ($r['message']) { Write-TargetMessage $r['message'] }
                    if (!$accepted) { throw $r['message'] }
                } elseif ($r['currentExcuteInfo']['isExecuting']) {
                    $accepted = $true
                    $socket.ReceiveTimeout = 0
                    $state = $r['currentExcuteInfo']
                    $index = $state['currentMethodIndex']
                    $step = $state['display'] ?? "【任务执行中】 $($index+1)/$($state['totalMethodCount']) $($state['methods'][$index])"
                    if ($step -ne $lastStep) { Write-TargetMessage $step Running; $lastStep = $step }
                }
            }
            if ($Query -and $null -ne $statusReply['envVar']) { Write-TargetMessage (ConvertTo-Json -InputObject $statusReply['envVar'] -Depth 100) Data }
            $duration = if ($r.Contains('elapsedSeconds')) { " 总用时 $($r['elapsedSeconds']) 秒" }
            if ($failed) { throw "【任务失败】$duration" }
            Write-TargetMessage "【任务完成】$duration" Completed
        }
        Write-TargetMessage '' Succeeded
    } catch {
        Write-TargetMessage $_.Exception.GetBaseException().Message Failed
    } finally {
        if ($socket) { $socket.Dispose() }
        if ($document) { $document.Dispose() }
    }
}

function Read-ServerList([Text.Json.JsonElement]$List) {
    if ($List.ValueKind -ne 'Array' -or !$List.GetArrayLength()) { throw 'servers 必须是非空数组。' }
    foreach ($item in $List.EnumerateArray()) {
        if ($item.ValueKind -eq 'String') { @{ ip = $item.GetString() }; continue }
        if ($item.ValueKind -ne 'Object') { throw 'servers 中每项应为地址字符串或含 ip 的对象。' }
        $entry = @{}
        foreach ($property in $item.EnumerateObject()) {
            switch ($property.Name) {
                'port' { $entry.port = $property.Value.GetInt32() }
                'projects' {
                    if ($property.Value.ValueKind -ne 'Array' -or !$property.Value.GetArrayLength()) { throw '服务器的 projects 必须是非空工程路径数组。' }
                    $entry.projects = @(foreach ($project in $property.Value.EnumerateArray()) {
                        if ($project.ValueKind -ne 'String' -or [string]::IsNullOrWhiteSpace($project.GetString())) {
                            throw 'projects 中每个实例都需要一个非空的工程目录字符串。'
                        }
                        $project.GetString()
                    })
                }
                'verifyCode' { $entry.code = $property.Value.GetString() }
                'verifyCodeFile' { $entry.codeFile = $property.Value.GetString() }
                { $_ -in 'ip','projectPath','code','codeFile' } { $entry[$property.Name] = $property.Value.GetString() }
                default { throw "未知服务器字段 $($property.Name)。可选 ip、port、projects、projectPath、code、codeFile。" }
            }
        }
        if ($entry.ContainsKey('projects') -and $entry.ContainsKey('projectPath')) { throw '同一服务器请只填写 projects 或 projectPath 其中之一。' }
        $entry
    }
}

$sessionOverrides = [Collections.Generic.Dictionary[string,Text.Json.JsonElement]]::new([StringComparer]::Ordinal)

function Convert-FieldOverrides([string]$Text) {
    $values = [Collections.Generic.Dictionary[string,Text.Json.JsonElement]]::new([StringComparer]::Ordinal)
    $assignment = [regex]'\G\s*(?<field>[\p{L}_][\p{L}\p{Nd}_]*)\s*=\s*(?:"(?<quoted>(?:\\.|[^"\\])*)"|“(?<smart>[^”]*)”|(?<bare>[^\s="“”]+))(?=\s|$)'
    $offset = 0
    $Text = $Text.Trim()
    while ($offset -lt $Text.Length) {
        $match = $assignment.Match($Text,$offset)
        if (!$match.Success) { throw "第 $($offset+1) 个字符附近格式有误。示例：fielda=5 fieldb=""sdgg""。" }
        $field = $match.Groups['field'].Value
        if ($field -in 'code','verifyCode') { $field = 'code' }
        if ($values.ContainsKey($field)) { throw "字段 $field 重复填写。" }
        if ($match.Groups['quoted'].Success) {
            $value = '"' + $match.Groups['quoted'].Value + '"'
        } elseif ($match.Groups['smart'].Success) {
            $value = ConvertTo-Json -InputObject $match.Groups['smart'].Value -Compress
        } else {
            $value = $match.Groups['bare'].Value
            if ($field -ceq 'code' -or $value -cnotmatch '^(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)$') {
                $value = ConvertTo-Json -InputObject $value -Compress
            }
        }
        $jsonValue = [Text.Json.JsonDocument]::Parse($value)
        try { $values.Add($field,$jsonValue.RootElement.Clone()) }
        finally { $jsonValue.Dispose() }
        $offset += $match.Length
    }
    return ,$values
}

function Show-Fields($Fields,$Overrides,$Targets) {
    Write-Host '当前参数'
    foreach ($endpoint in ($Targets.Endpoint | Select-Object -Unique)) {
        Write-Host "  [$endpoint] code=$($sessionCodes[$endpoint])"
    }
    foreach ($field in $Fields.EnumerateObject()) {
        if ($field.Name -in 'code','verifyCode' -or $Overrides.ContainsKey($field.Name)) { continue }
        Write-Host "  $($field.Name)=$($field.Value.GetRawText())"
    }
    foreach ($field in $Overrides.GetEnumerator()) {
        Write-Host "  $($field.Key)=$($field.Value.GetRawText())"
    }
}

$clientOptions = $PSBoundParameters
$sessionCodes = @{}
$menuEndpoints = @()
function Set-FieldOverrides([string]$Text,$Endpoints) {
    $updates = Convert-FieldOverrides $Text
    if ($updates.ContainsKey('code')) {
        $newCode = $updates['code'].GetString()
        if ([string]::IsNullOrWhiteSpace($newCode)) { throw '校验码不能为空。' }
        $choices = @($Endpoints | Select-Object -Unique)
        if (!$choices.Count) { throw '未找到要覆盖参数的服务器。' }
        $index = 1
        if ($choices.Count -gt 1) {
            for ($i=0; $i -lt $choices.Count; $i++) { Write-Host "[$($i+1)] $($choices[$i])" }
            Write-Host '选择要覆盖 code 的服务器编号：' -NoNewline
            if (![int]::TryParse([Console]::ReadLine(),[ref]$index) -or $index -lt 1 -or $index -gt $choices.Count) {
                throw '服务器编号无效。'
            }
        }
        $sessionCodes[$choices[$index-1]] = $newCode
        [void]$updates.Remove('code')
    }
    foreach ($field in $updates.GetEnumerator()) { $sessionOverrides[$field.Key] = $field.Value }
}
function Invoke-Client([string]$Operation) {
    $Run = $Run -or $Operation -eq 'run'
    $Query = $Query -or $Operation -eq 'query'
    $settings = @{}
    $document = $null
    $configDocument = $null
    $script:exitCode = 0
    try {
        $json = '{}'
        if ($Config) {
            if ($Interactive) { throw '请分别使用 -Config 或 -Interactive。' }
            $configPath = (Resolve-Path -LiteralPath $Config).Path
            $configDir = [IO.Path]::GetDirectoryName($configPath)
            $configDocument = [Text.Json.JsonDocument]::Parse([IO.File]::ReadAllText($configPath))
            foreach ($entry in $configDocument.RootElement.EnumerateObject()) { $settings[$entry.Name] = $entry.Value }
            if (!$clientOptions.ContainsKey('Server') -and $settings.ContainsKey('server')) { $Server = $settings.server.GetString() }
            if (!$clientOptions.ContainsKey('Port') -and $settings.ContainsKey('port')) { $Port = $settings.port.GetInt32() }
            if (!$clientOptions.ContainsKey('ArgumentType') -and $settings.ContainsKey('argumentType')) { $ArgumentType = $settings.argumentType.GetString() }
            if ($settings.ContainsKey('arguments')) {
                if ($settings.arguments.ValueKind -ne 'Object') { throw 'client.json 的 arguments 必须是 JSON 对象' }
                $json = $settings.arguments.GetRawText()
            }
            if (!$settings.ContainsKey('code') -and $settings.ContainsKey('verifyCode')) { $settings.code = $settings.verifyCode }
            if (!$settings.ContainsKey('codeFile') -and $settings.ContainsKey('verifyCodeFile')) { $settings.codeFile = $settings.verifyCodeFile }
            if (!$VerifyCode -and $settings.ContainsKey('code')) { $VerifyCode = $settings.code.GetString() }
        }
        if ($clientOptions.ContainsKey('Methods')) {
            $All = !$Methods.Count
        } elseif ($Operation -ne 'prepare' -and ($Run -or ($Config -and !$Status -and !$Query -and !$All))) {
            $action = if ($Run) { 'run' } elseif ($settings.ContainsKey('action')) { $settings.action.GetString() } elseif ($settings.ContainsKey('methods')) { 'run' } else { 'status' }
            switch ($action) {
                'status' { $Status = $true }
                'query'  { $Query = $true }
                'all'    { $All = $true }
                'run'    {
                    if ($settings.ContainsKey('methods') -and $settings.methods.ValueKind -ne 'Null') {
                        if ($settings.methods.ValueKind -ne 'Array') { throw 'methods 必须是函数名数组，例如 [] 或 ["Build_Bundle"]。' }
                        $Methods = @(foreach ($item in $settings.methods.EnumerateArray()) {
                            if ($item.ValueKind -ne 'String' -or [string]::IsNullOrWhiteSpace($item.GetString())) { throw 'methods 中的函数名必须是非空字符串。' }
                            $item.GetString()
                        })
                    }
                    $All = !$Methods.Count
                }
                default { throw "未知的客户端 action '$action'，可选 status、query、run、all" }
            }
        }
        if ($interactive) {
            $endpoint = Read-Host '服务器地址（回车使用 127.0.0.1）'
            if ($endpoint) { $Server = $endpoint }
            $number = Read-Host '端口（回车使用 8888）'
            if ($number) { $Port = [int]$number }
            $ProjectPath = Read-Host '构建机上的 Unity 工程路径'
            $ArgsFile = (Read-Host '参数 JSON 文件（可使用 RPC 窗口「复制整组」保存的 JSON，回车跳过）').Trim('"')
            $choice = Read-Host '函数名按执行顺序用逗号分隔。* 执行整组，? 运行查询，回车查看状态'
            if ($choice -eq '*') { $All = $true } elseif ($choice -eq '?') { $Query = $true } elseif ($choice) { $Methods = @($choice) }
        }
        if ($ArgsFile) { $json = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ArgsFile).Path) }
        $document = [Text.Json.JsonDocument]::Parse([string]$json)
        $fields = $document.RootElement
        $profile = [Text.Json.JsonElement]::new()
        $type = [Text.Json.JsonElement]::new()
        if ($fields.ValueKind -ne 'Object') { throw '参数文件必须是 JSON 对象' }
        if ($fields.TryGetProperty('type',[ref]$type) -and ($type.ValueKind -eq 'String') -and
            ($fields.TryGetProperty('fields',[ref]$profile) -or !$ArgumentType)) {
            if ($profile.ValueKind -ne 'Object') { throw '整组参数需要包含 fields 对象。' }
            if ($ArgumentType -and $type.GetString() -cne $ArgumentType) { throw '参数文件中的类型与 -ArgumentType 不一致' }
            $ArgumentType = $type.GetString()
            $fields = $profile
        }
        if (!$ArgumentType -and ($Methods -or $All -or $Query)) {
            if ($interactive) { $ArgumentType = Read-Host '参数类型（例如 Builder_res, Game.Editor）' }
            if (!$ArgumentType) { throw '执行或查询函数需要指定 arguments.type，例如 Builder_res, Game.Editor。' }
        }
        $codeField = [Text.Json.JsonElement]::new()
        $hasFieldCode = ($fields.TryGetProperty('code',[ref]$codeField) -or $fields.TryGetProperty('verifyCode',[ref]$codeField)) -and $codeField.ValueKind -eq 'String' -and $codeField.GetString()
        $names = @(foreach ($item in $Methods) { foreach ($part in $item.Split(',')) { $part.Trim() } })
        if ($names -contains '') { throw '函数名不能为空' }

        $listed = $settings.ContainsKey('servers')
        if ($listed -and $settings.ContainsKey('server')) { throw '配置中请只填写 servers 或 server 其中之一。' }
        $entries = @(if ($listed) { Read-ServerList $settings.servers } else { @{ ip = $Server } })
        $grouped = $entries.projects.Count -gt 0
        $defaultPath = if ($settings.ContainsKey('projectPath')) { $settings.projectPath.GetString() } else { $ProjectPath }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $targets = @(foreach ($entry in $entries) {
            $ip = ([string]$entry.ip).Trim()
            if (!$ip) { throw 'servers 中的地址 ip 不能为空。' }
            if ($listed -and $clientOptions.ContainsKey('Server') -and $Server -ine $ip) { continue }
            $targetPort = if ($clientOptions.ContainsKey('Port')) { $Port } else { $entry.port ?? $Port }
            if ($targetPort -lt 1 -or $targetPort -gt 65535) { throw "服务器 $ip 的端口必须在 1 到 65535 之间。" }
            $label = if ($ip.Contains(':')) { "[$($ip.Trim('[]'))]:$targetPort" } else { "${ip}:$targetPort" }

            $code = $VerifyCode
            $file = $null
            if (!$clientOptions.ContainsKey('VerifyCode') -and ($entry.code -or $entry.codeFile)) {
                if ($entry.code -and $entry.codeFile) { throw "$label 只需填写 code 或 codeFile。" }
                $code = $entry.code
                $file = $entry.codeFile
            } elseif (!$code -and !$hasFieldCode -and $settings.ContainsKey('codeFile')) {
                $file = $settings.codeFile.GetString()
            }
            if ($file) { $file = [IO.Path]::GetFullPath($file, $configDir) }
            if ($entry.ContainsKey('projects')) {
                $paths = $entry.projects
            } else {
                $paths = if (!$grouped -and $clientOptions.ContainsKey('ProjectPath')) { $ProjectPath } else { $entry.projectPath ?? $defaultPath }
                if ([string]::IsNullOrWhiteSpace($paths)) { throw "请在服务器 $label 的 projects 中填写工程目录。" }
            }
            foreach ($path in $paths) {
                if ($grouped -and $clientOptions.ContainsKey('ProjectPath') -and $path -cne $ProjectPath) { continue }
                if (!$seen.Add("$($label.ToLowerInvariant())`n$path")) { throw "重复的执行目标：$label $path" }
                if (!$sessionCodes.ContainsKey($label)) {
                    if (!$code -and !$file -and $hasFieldCode) { $code = $codeField.GetString() }
                    $hash = [Security.Cryptography.SHA256]::Create()
                    try { $digest = $hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($label.ToLowerInvariant())) }
                    finally { $hash.Dispose() }
                    $keyName = [BitConverter]::ToString($digest).Replace('-','') + '.code'
                    $cache = Join-Path (Get-RpcDataDirectory) "clients/$keyName"
                    $ask = $Menu -or $Interactive -or (!($clientOptions.ContainsKey('VerifyCode') -or $env:UNITY_RPC_CODE) -and ![Console]::IsInputRedirected)
                    $sessionCodes[$label] = Read-RpcCredential $cache $label $code ($ask -and !$clientOptions.ContainsKey('VerifyCode')) $file
                }
                @{ Label="$label | $path"; Endpoint=$label; Server=$ip; Port=$targetPort; ProjectPath=$path; VerifyCode=$sessionCodes[$label] }
            }
        })
        if (!$targets.Count) { throw '配置中没有匹配命令行筛选条件的服务器和工程实例。' }
        if ($Operation -eq 'prepare') {
            $script:menuEndpoints = @($targets.Endpoint | Select-Object -Unique)
            Show-Fields $fields $sessionOverrides $targets
            return
        }
        if ($Interactive) {
            Show-Fields $fields $sessionOverrides $targets
            Write-Host '输入覆盖参数后回车：' -NoNewline
            $line = [Console]::ReadLine()
            if ($null -eq $line) { return }
            Set-FieldOverrides $line $targets.Endpoint
            foreach ($target in $targets) { $target.VerifyCode = $sessionCodes[$target.Endpoint] }
            Show-Fields $fields $sessionOverrides $targets
        }
        foreach ($endpoint in ($targets.Endpoint | Select-Object -Unique)) {
            Write-Host "[$endpoint] 发送校验码：$($sessionCodes[$endpoint])"
        }
        $task = @{ ArgumentType=$ArgumentType; FieldsJson=$fields.GetRawText(); Overrides=$sessionOverrides; Names=$names; All=[bool]$All; Query=[bool]$Query }
        $succeeded = 0
        $targets | ForEach-Object -Parallel $invokeTarget -ThrottleLimit $targets.Count | ForEach-Object {
            if ($_.Kind -eq 'Succeeded') { $succeeded++; return }
            $message = $_.Text
            if ($targets.Count -gt 1 -or $_.Kind -ne 'Data') {
                $prefix = "[$($_.Target)] "
                $message = $prefix + (($message -split '\r?\n') -join ([Environment]::NewLine + $prefix))
            }
            switch ($_.Kind) {
                { $_ -in 'Error','Failed' } { Write-ClientError $message }
                'Data' { Write-Output $message }
                'Running' { Write-Host $message -ForegroundColor Cyan }
                'Completed' { Write-Host $message -ForegroundColor Green }
                default { Write-Host $message }
            }
        }
        if ($succeeded -ne $targets.Count) { $script:exitCode = 1 }
        if ($targets.Count -gt 1) {
            $summary = "执行结果：成功 $succeeded，失败 $($targets.Count - $succeeded)，共 $($targets.Count) 个工程实例。"
            if ($succeeded -lt $targets.Count) { Write-ClientError $summary } else { Write-Host $summary }
        }
    } catch {
        Write-ClientError $_.Exception.GetBaseException().Message
        $script:exitCode = 1
    } finally {
        if ($document) { $document.Dispose() }
        if ($configDocument) { $configDocument.Dispose() }
        if ($interactive) { [void](Read-Host '按回车关闭') }
    }
}

if ($Menu) {
    Write-Host "任务配置　$Config"
    Write-Host '[回车 / E] 执行　[Q] 查询　[X] 退出。输入 code=7777 fielda=1 fieldb="ss" 可覆盖本次会话参数。'
    Invoke-Client prepare
    :menuLoop while ($true) {
        Write-Host '> ' -NoNewline
        $answer = [Console]::ReadLine()
        if ($null -eq $answer) { break }
        switch ($answer.Trim()) {
            { $_ -in '', 'E' } { Invoke-Client run }
            'Q' { Invoke-Client query }
            'X' { break menuLoop }
            default {
                try { Set-FieldOverrides $answer $menuEndpoints }
                catch { Write-ClientError $_.Exception.GetBaseException().Message; continue menuLoop }
                Invoke-Client prepare
            }
        }
    }
} else { Invoke-Client }
exit $exitCode
