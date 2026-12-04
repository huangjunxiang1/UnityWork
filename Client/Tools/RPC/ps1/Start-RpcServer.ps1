#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateRange(1,65535)][int] $Port = 8888,
    [Net.IPAddress] $ListenAddress = [Net.IPAddress]::Any,
    [string] $ClearState
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RpcCredential.ps1')
function Resolve-ProjectRoot([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw '请在客户端指定构建机上的 projectPath。' }
    $root = [IO.Path]::GetFullPath($Path, (Split-Path -Parent $PSScriptRoot))
    if ($root.Length -gt [IO.Path]::GetPathRoot($root).Length) { $root = $root.TrimEnd([IO.Path]::DirectorySeparatorChar) }
    if (![IO.Directory]::Exists((Join-Path $root 'Assets')) -or
        ![IO.File]::Exists((Join-Path $root 'ProjectSettings/ProjectVersion.txt'))) {
        throw "找不到 Unity 工程（需要 Assets 和 ProjectSettings/ProjectVersion.txt）：$root"
    }
    return $root
}

function Get-UnityEditor([string] $Root) {
    $versionFile = Join-Path $Root 'ProjectSettings/ProjectVersion.txt'
    $line = Select-String -LiteralPath $versionFile -Pattern '^m_EditorVersion:\s*(\S+)' | Select-Object -First 1
    if (!$line) { throw "Missing Unity version in $versionFile" }
    $version = $line.Matches[0].Groups[1].Value
    if ($version -cnotmatch '^\d+\.\d+\.\d+[abfp]\d+[a-zA-Z0-9.-]*$') { throw "无效的 Unity 版本：$version" }
    if ($IsWindows) {
        $hub = Join-Path $env:APPDATA 'UnityHub'
        $default = Join-Path $env:ProgramFiles 'Unity/Hub/Editor'
        $binary = 'Editor/Unity.exe'
    } elseif ($IsMacOS) {
        $hub = Join-Path $HOME 'Library/Application Support/UnityHub'
        $default = '/Applications/Unity/Hub/Editor'
        $binary = 'Unity.app/Contents/MacOS/Unity'
    } else {
        $hub = Join-Path $HOME '.config/UnityHub'
        $default = Join-Path $HOME 'Unity/Hub/Editor'
        $binary = 'Editor/Unity'
    }
    $hubSettings = Join-Path $hub 'secondaryInstallPath.json'
    $custom = if (Test-Path -LiteralPath $hubSettings) { Get-Content -LiteralPath $hubSettings -Raw | ConvertFrom-Json }
    foreach ($dir in @($custom, $default)) {
        if ($dir) {
            $exe = Join-Path $dir "$version/$binary"
            if ([IO.File]::Exists($exe)) { return $exe }
        }
    }
    throw "Unity Hub 的安装目录中找不到工程 $Root 所需的 Unity $version。"
}

$pathComparer = if ($IsWindows) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
$projects = [Collections.Hashtable]::new($pathComparer)
function Get-Project([string] $Path) {
    $root = Resolve-ProjectRoot $Path
    if ($projects.ContainsKey($root)) { return $projects[$root] }
    $project = @{
        Root = $root; Dir = (Join-Path $root 'Library/RpcHost')
        Worker = $null; Job = $null; Revision = 0
        Catalog = [Collections.Generic.Dictionary[string,string[]]]::new([StringComparer]::Ordinal)
        QueryKey = $null; QueryResult = $null
    }
    $projects[$root] = $project
    return $project
}
if ($ClearState) {
    $p = Get-Project $ClearState
    [void][IO.Directory]::CreateDirectory($p.Dir)
    [IO.File]::WriteAllText((Join-Path $p.Dir "clear-$Port"), '')
    Write-Host "[$ClearState] Requested cancellation from the PowerShell host."
    return
}

$frameLimit = 4 * 1024 * 1024
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$magic = [Text.Encoding]::ASCII.GetBytes('BRP1')
$peers = [Collections.Generic.List[object]]::new()

# Preserve dates and case-sensitive dictionary keys in user-supplied function arguments.
function Convert-BuildValue([Text.Json.JsonElement]$Value) {
    switch ($Value.ValueKind) {
        Object {
            $map = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
            foreach ($field in $Value.EnumerateObject()) { $map.Add($field.Name, (Convert-BuildValue $field.Value)) }
            return $map
        }
        Array {
            $items = [Collections.Generic.List[object]]::new()
            foreach ($element in $Value.EnumerateArray()) { $items.Add((Convert-BuildValue $element)) }
            return ,$items.ToArray()
        }
        String { return $Value.GetString() }
        Number {
            [long]$integer = 0
            [decimal]$decimalValue = 0
            if ($Value.TryGetInt64([ref]$integer)) { return $integer }
            if ($Value.TryGetDecimal([ref]$decimalValue)) { return $decimalValue }
            return $Value.GetDouble()
        }
        True { return $true }
        False { return $false }
        Null { return $null }
        default { throw 'Invalid JSON value' }
    }
}

function Read-BuildObject([string]$Json) {
    $doc = [Text.Json.JsonDocument]::Parse($Json, [Text.Json.JsonDocumentOptions]@{ MaxDepth = 100 })
    try {
        if ($doc.RootElement.ValueKind -ne 'Object') { throw '请求必须是 JSON 对象' }
        return Convert-BuildValue $doc.RootElement
    } finally { $doc.Dispose() }
}

# Parameter order in a JSON object does not change which query snapshot it identifies.
function Get-SortedValue($Value) {
    if ($Value -is [Collections.IDictionary]) {
        $sorted = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
        [string[]]$keys = @($Value.psbase.Keys)
        [Array]::Sort($keys,[StringComparer]::Ordinal)
        foreach ($key in $keys) { $sorted.Add($key,(Get-SortedValue $Value[$key])) }
        return $sorted
    }
    if ($Value -is [array]) {
        $items = [Collections.Generic.List[object]]::new()
        foreach ($element in $Value) { $items.Add((Get-SortedValue $element)) }
        return ,$items.ToArray()
    }
    return $Value
}

function Get-QueryKey($Group,$Fields) {
    $json = ConvertTo-Json -InputObject (Get-SortedValue $Fields) -Compress -Depth 100
    $hash = [Security.Cryptography.SHA256]::Create()
    try { return $Group + '/' + [Convert]::ToBase64String($hash.ComputeHash($utf8.GetBytes($json))) }
    finally { $hash.Dispose() }
}

function New-Client($Socket) {
    $Socket.NoDelay = $true
    $stream = $Socket.GetStream()
    $header = [byte[]]::new(8)
    return @{
        Socket = $Socket; Stream = $stream; Buffer = $header; Offset = 0; Header = $true
        Read = $stream.ReadAsync($header,0,8); Write = $null; Closed = $false; QueuedBytes = 0
        Outbox = [Collections.Generic.Queue[byte[]]]::new(); Routes = [Collections.Hashtable]::new($pathComparer)
    }
}

function Send-Reply($Peer,$Packet) {
    if ($Peer.Closed) { return }
    $bytes = $utf8.GetBytes((ConvertTo-Json -InputObject $Packet -Depth 100 -Compress))
    if ($bytes.Length -gt $frameLimit -or $Peer.QueuedBytes + $bytes.Length -gt 4 * $frameLimit) {
        $Peer.Closed = $true
        return
    }
    $frame = [byte[]]::new(8 + $bytes.Length)
    $magic.CopyTo($frame,0)
    $size = [BitConverter]::GetBytes($bytes.Length)
    if (![BitConverter]::IsLittleEndian) { [Array]::Reverse($size) }
    $size.CopyTo($frame,4)
    $bytes.CopyTo($frame,8)
    $Peer.Outbox.Enqueue($frame)
    $Peer.QueuedBytes += $frame.Length
}

function Update-Client($Peer) {
    if ($Peer.Closed) { throw '响应帧或客户端发送队列超过大小限制' }
    if ($Peer.Write -and $Peer.Write.IsCompleted) {
        [void]$Peer.Write.GetAwaiter().GetResult()
        $Peer.Write = $null
    }
    if (!$Peer.Write -and $Peer.Outbox.Count) {
        $frame = $Peer.Outbox.Dequeue()
        $Peer.QueuedBytes -= $frame.Length
        $Peer.Write = $Peer.Stream.WriteAsync($frame,0,$frame.Length)
    }
    if (!$Peer.Read.IsCompleted) { return }
    $count = $Peer.Read.GetAwaiter().GetResult()
    if (!$count) {
        if ($Peer.Offset -or !$Peer.Header) { throw '客户端在发送完整帧之前断开' }
        throw [IO.EndOfStreamException]::new('客户端已断开')
    }
    $Peer.Offset += $count
    $content = $null
    if ($Peer.Header -and $Peer.Offset -ge 4 -and [Text.Encoding]::ASCII.GetString($Peer.Buffer,0,4) -cne 'BRP1') {
        throw '未知的构建协议'
    }
    if ($Peer.Offset -eq $Peer.Buffer.Length) {
        if ($Peer.Header) {
            if (![BitConverter]::IsLittleEndian) { [Array]::Reverse($Peer.Buffer,4,4) }
            $size = [BitConverter]::ToInt32($Peer.Buffer,4)
            if ($size -lt 1 -or $size -gt $frameLimit) { throw '无效的帧长度' }
            $Peer.Buffer = [byte[]]::new($size)
        } else {
            $content = $utf8.GetString($Peer.Buffer)
            $Peer.Buffer = [byte[]]::new(8)
        }
        $Peer.Offset = 0
        $Peer.Header = !$Peer.Header
    }
    $Peer.Read = $Peer.Stream.ReadAsync($Peer.Buffer,$Peer.Offset,$Peer.Buffer.Length-$Peer.Offset)
    if ($null -ne $content) { Receive-Request $Peer (Read-BuildObject $content) }
}

function Get-ExecutionState($p) {
    $job = $p.Job
    $steps = @()
    $index = 0
    if ($job) {
        switch ($job.Op) {
            'describe' { $steps = @(if ($p.Worker.Connected) { '获取 Unity 函数列表' } else { '等待 Unity 就绪' }) }
            'invoke' { $steps = $job.Steps; $index = $job.Index }
            'query' { $steps = @('正在查询') }
            'exit' { $steps = @('Unity 正在退出') }
        }
    }
    $display = if ($job) {
        $kind = if ($job.Kind -eq 2) { '查询中' } else { '任务执行中' }
        $step = if ($job.Op -eq 'invoke') { "步骤 $($index+1)/$($steps.Count)　" } else { '' }
        "【$kind】 $($job.Group)　$step$($steps[$index])　已用 $([long][Math]::Floor($job.Timer.Elapsed.TotalSeconds)) 秒"
    }
    return @{
        display = $display
        revision = $p.Revision; requestId = $job.Id; argumentType = $job.Group; isExecuting = ($null -ne $job)
        methods = $steps; currentMethodIndex = $index; totalMethodCount = $steps.Count
    }
}

function Send-Status($p,$Peer,$Route) {
    $value = $null
    if ($Route.Key -ceq $p.QueryKey) { $value = $p.QueryResult }
    Send-Reply $Peer @{ projectPath=$Route.Path; requestId=$Route.Id; cmd=0; code=-1; methods=$p.Catalog[$Route.Group]
        envVar=$value; currentExcuteInfo=(Get-ExecutionState $p) }
}

function Get-ServerLogPath([int]$ProcessId) {
    $process = [Diagnostics.Process]::GetProcessById($ProcessId)
    try { $start = $process.StartTime.ToUniversalTime().ToString('yyyyMMdd-HHmmss') }
    finally { $process.Dispose() }
    Join-Path $logDir "server-$port-$ProcessId-$start.log"
}

function Write-ServerLog([string]$Message, [switch]$IsError, [ConsoleColor]$Color) {
    $line = "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $Message"
    if ($IsError) { Write-Host $line -ForegroundColor Red }
    elseif ($PSBoundParameters.ContainsKey('Color')) { Write-Host $line -ForegroundColor $Color }
    else { Write-Host $line }
    if ($script:serverLog) {
        try { $script:serverLog.WriteLine($line) }
        catch [IO.IOException] {
            $script:serverLog = $null
            Write-Host "服务日志写入失败：$($_.Exception.Message)" -ForegroundColor Red
        }
    }
}

function Publish-Event($p,$Packet) {
    $Packet.cmd = 1
    if ($Packet.completed) {
        $outcome = if ($Packet.success) { '任务完成' } else { '任务失败' }
        Write-ServerLog "[$($p.Root)] 【$outcome】 总用时 $($Packet.elapsedSeconds) 秒" -Color Green -IsError:(!$Packet.success)
    } elseif ($Packet.message) {
        Write-ServerLog "[$($p.Root)] $($Packet.message)" -IsError:($Packet.code -eq 0 -or $Packet.isError)
    } elseif ($Packet.currentExcuteInfo.isExecuting) {
        $state = $Packet.currentExcuteInfo
        Write-ServerLog "[$($p.Root)] $($state.display)" -Color Cyan
    }
    foreach ($peer in $peers) {
        $route = $peer.Routes[$p.Root]
        if ($route) {
            $Packet.projectPath = $route.Path
            Send-Reply $peer $Packet
        }
    }
}

function Publish-Progress($p) {
    $p.Job.NextUpdate = $p.Job.Timer.ElapsedMilliseconds + 10000
    $p.Revision++
    Publish-Event $p @{ requestId=$p.Job.Id; code=-1; currentExcuteInfo=(Get-ExecutionState $p) }
}

function Receive-Request($Peer,$Request) {
    $id = $Request['requestId']
    $kind = $Request['cmd']
    $projectPath = $Request['projectPath']
    try {
        if ($id -isnot [string] -or !$id -or $kind -isnot [long] -or $kind -notin 0,1,2) { throw '无效的构建请求' }
        $fields = $Request['arguments']
        $group = [string]$Request['argumentType']
        if ($fields -isnot [Collections.IDictionary] -or ($kind -ne 0 -and !$group)) { throw '缺少参数或参数类型' }
        if (!$fields.Contains('code') -and $fields.Contains('verifyCode')) {
            $fields['code'] = $fields['verifyCode']
            $fields.Remove('verifyCode')
        }
        if ($fields['code'] -isnot [string] -or $fields['code'] -cne $hostCode) {
            $Peer.Routes.Clear()
            throw '校验码错误'
        }
        if ($projectPath -isnot [string]) { throw '请求缺少构建机上的 projectPath，请更新客户端。' }
        $p = Get-Project $projectPath
        $key = Get-QueryKey $group $fields
        if ($kind -eq 0) {
            $route = @{ Id=$id; Group=$group; Key=$key; Path=$projectPath }
            $Peer.Routes[$p.Root] = $route
            Send-Status $p $Peer $route
            Write-ServerLog "[$($p.Root)] 状态查询"
            return
        }
        if ($p.Job) { throw '该工程已有任务正在执行' }
        $selected = $Request['methods']
        if ($null -ne $selected) {
            if ($selected -isnot [array]) { throw 'methods 必须是函数名数组' }
            $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            foreach ($item in $selected) {
                if ($item -isnot [string] -or [string]::IsNullOrWhiteSpace($item) -or !$seen.Add($item)) { throw '函数名无效或重复' }
            }
            if (!$selected.Count) { $selected = $null }
        }
        if (!$Peer.Routes.ContainsKey($p.Root)) { $Peer.Routes[$p.Root] = @{ Group=$group; Key=$key; Id=$null; Path=$projectPath } }
        $p.Job = @{
            Id=$id; Group=$group; Key=$key; Kind=$kind; Fields=$fields
            Selected=$selected; Steps=@(); Index=0; Op='describe'; CallId=$null; Failure=$null; Cancel=$false
            Timer=[Diagnostics.Stopwatch]::StartNew()
        }
        Publish-Progress $p
        try { Start-Worker $p }
        catch {
            $failure=$_.Exception.GetBaseException().Message
            Stop-Worker $p
            Complete-Job $p $failure
        }
    } catch {
        $reason = $_.Exception.GetBaseException().Message
        Write-ServerLog "[$($Peer.Socket.Client.RemoteEndPoint)] 请求失败：$reason" -IsError
        Send-Reply $Peer @{ projectPath=$projectPath; cmd=$kind; requestId=$id; code=0; message=$reason }
    }
}

# The worker reconnects after each call, including across a Unity domain reload.
function Open-WorkerPipe($worker) {
    $options = [IO.Pipes.PipeOptions]::Asynchronous -bor [IO.Pipes.PipeOptions]::CurrentUserOnly
    $worker.Pipe = [IO.Pipes.NamedPipeServerStream]::new($worker.PipeName,[IO.Pipes.PipeDirection]::InOut,1,
        [IO.Pipes.PipeTransmissionMode]::Byte,$options)
    $worker.Accept = $worker.Pipe.WaitForConnectionAsync()
    $worker.Connected = $false
    $worker.Returned = $false
    if ($worker.Invitation) {
        $temp = $worker.Invitation + '.tmp'
        try {
            [IO.File]::WriteAllText($temp,$worker.PipeName)
            [IO.File]::Move($temp,$worker.Invitation,$true)
        } finally { [IO.File]::Delete($temp) }
        $worker.Wait = [Diagnostics.Stopwatch]::StartNew()
    }
}

function Close-WorkerPipe($worker) {
    if ($worker.Pipe) { $worker.Pipe.Dispose() }
    if ($worker.Reader) { $worker.Reader.Dispose() }
    # Each command is auto-flushed. StreamWriter.Dispose can try another flush on the closed peer.
    if ($worker.Writer) {
        try { $worker.Writer.Dispose() }
        catch [IO.IOException] {}
        catch [ObjectDisposedException] {}
        catch [InvalidOperationException] {}
    }
    $worker.Pipe=$null; $worker.Reader=$null; $worker.Writer=$null; $worker.Read=$null; $worker.Write=$null
}

function Stop-Worker($p) {
    $worker = $p.Worker
    if (!$worker) { return }
    try {
        Close-WorkerPipe $worker
    } finally {
        if ($worker.Process) {
            try {
                if (!$worker.Invitation -and !$worker.Process.HasExited) {
                    $worker.Process.Kill()
                    $worker.Process.WaitForExit()
                }
            } finally { $worker.Process.Dispose() }
        }
        if ($worker.Lock) {
            try { if ($worker.Invitation) { [IO.File]::Delete($worker.Invitation) } }
            finally { $worker.Lock.Dispose() }
        }
        $p.Worker=$null
    }
}

function Start-Worker($p) {
    [void][IO.Directory]::CreateDirectory($p.Dir)
    if ($p.Worker -and !$p.Worker.Process.HasExited -and
        ($p.Worker.Invitation -or (Get-UnityEditor $p.Root) -ceq $p.Worker.Editor)) { return }
    Stop-Worker $p
    $worker = @{ PipeName=('unity-build-'+[guid]::NewGuid().ToString('N')) }
    $p.Worker=$worker
    try {
        $worker.Lock = [IO.File]::Open((Join-Path $p.Dir 'worker.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    } catch [IO.IOException] { throw "无法独占工程构建锁（可能已有其他服务在执行）：$($p.Dir)/worker.lock" }
    [IO.File]::Delete((Join-Path $p.Dir "clear-$Port"))
    foreach ($registration in [IO.Directory]::EnumerateFiles($p.Dir,'editor-*.ready')) {
        if ([IO.Path]::GetFileName($registration) -notmatch '^editor-(\d+)\.ready$') { continue }
        $process = Get-Process -Id $Matches[1] -ErrorAction SilentlyContinue
        if (!$process) { continue }
        if ($process.ProcessName -ne 'Unity' -or $process.StartTime.ToUniversalTime() -gt [IO.File]::GetLastWriteTimeUtc($registration)) {
            $process.Dispose()
            continue
        }
        $worker.Process = $process
        $worker.Invitation = $registration + '.pipe'
        Open-WorkerPipe $worker
        Write-ServerLog "[$($p.Root)] 使用已打开的 Unity 编辑器，PID $($process.Id)"
        return
    }
    $projectLock = Join-Path $p.Root 'Temp/UnityLockfile'
    if ([IO.File]::Exists($projectLock)) {
        try { [IO.File]::Open($projectLock,'Open','Read','ReadWrite').Dispose() }
        catch [IO.IOException] { throw '工程已打开，编辑器尚未就绪。请等待 Unity 完成脚本编译后重试。' }
    }
    $editor = Get-UnityEditor $p.Root
    $worker.Editor = $editor
    $session = Join-Path $p.Dir ([guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($session)
    $worker.Log = Join-Path $session 'Unity.log'
    Open-WorkerPipe $worker
    $start = [Diagnostics.ProcessStartInfo]::new($editor)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $p.Root
    foreach ($arg in @('-batchmode','-projectPath',$p.Root,'-logFile',$worker.Log,'-executeMethod','PowerShellBuildWorker.Start')) {
        $start.ArgumentList.Add($arg)
    }
    $start.Environment['POWERSHELL_BUILD_PIPE'] = $worker.PipeName
    $worker.Process = [Diagnostics.Process]::Start($start)
    Write-ServerLog "[$($p.Root)] Starting Unity, PID $($worker.Process.Id). Log: $($worker.Log)"
}

function Complete-Job($p,[string]$Failure) {
    $job = $p.Job
    $p.Job=$null
    $p.Revision++
    if ($Failure) { Publish-Event $p @{ requestId=$job.Id; code=0; message=$Failure } }
    Publish-Event $p @{ requestId=$job.Id; code=-1; completed=$true; success=(!$Failure); elapsedSeconds=[long][Math]::Floor($job.Timer.Elapsed.TotalSeconds); currentExcuteInfo=(Get-ExecutionState $p) }
}

function Send-WorkerCommand($worker,$job) {
    $job.CallId = [guid]::NewGuid().ToString('N')
    $command = @{ op=$job.Op; id=$job.CallId; type=$job.Group }
    switch ($job.Op) {
        'invoke' {
            $command.method=$job.Steps[$job.Index]
            $command.fields=$job.Fields
        }
        'query' { $command.fields=$job.Fields }
        'exit' { $command.code=[int]([bool]$job.Failure) }
    }
    $json = ConvertTo-Json -InputObject $command -Depth 100 -Compress
    $worker.Write = $worker.Writer.WriteLineAsync($json)
}

function Update-QueryCache($p,$Value) {
    $p.QueryKey=$p.Job.Key
    $p.QueryResult=$Value
    foreach ($peer in $peers) {
        $route=$peer.Routes[$p.Root]
        if ($route.Id -and $route.Group -ceq $p.Job.Group) { Send-Status $p $peer $route }
    }
}

function Receive-WorkerReturn($p,$Reply) {
    $job = $p.Job
    if ($job.Cancel -and $job.Op -eq 'exit') { return }
    if (!$job.CallId -or $Reply.id -cne $job.CallId) { throw 'Unity 返回了不匹配的调用 ID' }
    if ($Reply.kind -ceq 'log') {
        Publish-Event $p @{ requestId=$job.Id; code=3; message=$Reply.message }
        return
    }
    $p.Worker.Returned=$true
    $job.CallId=$null
    if ($job.Cancel) { $job.Op=if ($p.Worker.Invitation) { 'done' } else { 'exit' } }
    elseif ($Reply.kind -ceq 'error') {
        if ($job.Op -eq 'query') { Update-QueryCache $p $null }
        if ($job.Op -eq 'query' -and $job.Kind -eq 1) {
            Publish-Event $p @{ requestId=$job.Id; code=3; isError=$true; message=("查询失败："+$Reply.message) }
        } else { $job.Failure=$Reply.message }
        if ($job.Op -eq 'invoke') { $job.Op='query' } else { $job.Op='done' }
    }
    elseif ($Reply.kind -cne 'result') { throw '未知的 Unity 返回类型' }
    else {
        switch ($job.Op) {
            'describe' {
                [string[]]$catalog = $Reply.value
                $p.Catalog[$job.Group]=$catalog
                if ($job.Kind -eq 2) { $job.Op='query'; break }
                $job.Steps=$catalog
                if ($null -ne $job.Selected) { $job.Steps=$job.Selected }
                if (!$job.Steps.Count) { $job.Failure='该参数类型没有可执行函数' }
                foreach ($name in $job.Steps) {
                    if ($catalog -cnotcontains $name) { $job.Failure="未注册的函数 $name"; break }
                }
                $job.Op = if ($job.Failure) { 'done' } else { 'invoke' }
            }
            'invoke' {
                if ($null -ne $Reply.value) {
                    $result = $Reply.value
                    $message = if ($result -is [string]) { $result } else { ConvertTo-Json -InputObject $result -Depth 100 -Compress }
                    Publish-Event $p @{ requestId=$job.Id; code=3; method=$job.Steps[$job.Index]; result=$result; message=$message }
                }
                $job.Index++
                if ($job.Index -ge $job.Steps.Count) { $job.Op='query' }
            }
            'query' {
                Update-QueryCache $p $Reply.value
                $job.Op='done'
            }
        }
    }
    if ($job.Op -eq 'done') { Complete-Job $p $job.Failure } else { Publish-Progress $p }
}

function Update-Worker($p) {
    $worker = $p.Worker
    if (!$worker) { return }
    $job = $p.Job
    if ($worker.Process.HasExited) {
        $failure = if ($worker.Invitation) { '手动打开的 Unity 编辑器已关闭' } else { "Unity 已退出 ($($worker.Process.ExitCode))，日志 $($worker.Log)" }
        Stop-Worker $p
        if ($job) { Complete-Job $p ($job.Failure ?? $failure) }
        return
    }
    if ($job -and $job.Timer.ElapsedMilliseconds -ge $job.NextUpdate) { Publish-Progress $p }
    $clear = Join-Path $p.Dir "clear-$Port"
    if ([IO.File]::Exists($clear)) {
        [IO.File]::Delete($clear)
        if ($job) { $job.Cancel=$true; $job.Failure='任务状态已清理' }
        else { Stop-Worker $p; return }
    }
    if ($worker.Invitation) {
        if ($job.Cancel -and !$job.CallId) { Complete-Job $p $job.Failure }
        if (!$p.Job) { Stop-Worker $p; return }
        if (!$worker.Connected -and !$worker.Accept.IsCompleted -and $worker.Wait.Elapsed.TotalMinutes -ge 2) {
            throw '已打开的 Unity 编辑器未响应，请检查编译错误或模态窗口后重试。'
        }
    }
    if (!$worker.Connected) {
        if (!$worker.Accept.IsCompleted) { return }
        [void]$worker.Accept.GetAwaiter().GetResult()
        $worker.Connected=$true
        $worker.Reader=[IO.StreamReader]::new($worker.Pipe,$utf8,$false,4096,$true)
        $worker.Writer=[IO.StreamWriter]::new($worker.Pipe,$utf8,4096,$true)
        $worker.Writer.AutoFlush=$true
        $worker.Read=$worker.Reader.ReadLineAsync()
    }
    for ($n=0; $n -lt 64 -and $worker.Read.IsCompleted; $n++) {
        $line=$worker.Read.GetAwaiter().GetResult()
        if ($null -eq $line) {
            if ($job.CallId -and !$worker.Returned) {
                if ($job.Op -ne 'exit') { throw 'Unity 在返回本次调用结果前断开，任务已停止' }
                # The previous call can close just as cancellation is sent. Deliver exit on reconnect.
                $job.CallId=$null
            }
            Close-WorkerPipe $worker
            Open-WorkerPipe $worker
            return
        }
        Receive-WorkerReturn $p (Read-BuildObject $line)
        $worker.Read=$worker.Reader.ReadLineAsync()
    }
    if (!$p.Job -or $worker.Returned) { return }
    if ($worker.Write) {
        if (!$worker.Write.IsCompleted) { return }
        [void]$worker.Write.GetAwaiter().GetResult()
        $worker.Write=$null
    }
    if ($job.Cancel -and $worker.Invitation) { return }
    if ($job.Cancel -and $job.Op -ne 'exit') {
        $job.Op='exit'
        $job.CallId=$null
        Publish-Progress $p
    }
    if (!$job.CallId) { Send-WorkerCommand $worker $job }
}

$logDir = Get-RpcDataDirectory
$script:serverLog = $null
$listener = $null
try {
    while ($true) {
        $listener = [Net.Sockets.TcpListener]::new($ListenAddress,$Port)
        try {
            $listener.Start()
            break
        } catch [Net.Sockets.SocketException] {
            $reason = $_.Exception.GetBaseException().SocketErrorCode
            if ($reason -ne 'AddressAlreadyInUse' -and !($IsWindows -and $reason -eq 'AccessDenied' -and
                $Port -in [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port)) { throw }
            $listener.Stop()
            Write-ServerLog "端口 $Port 已被占用。" -IsError
            do {
                Write-Host '请输入其他端口（1–65535），或 Q 退出：' -NoNewline
                $answer = [Console]::ReadLine()
                if ($null -eq $answer) { throw '没有可读取的输入，请使用 -Port 指定其他端口。' }
                if ($answer.Trim() -eq 'Q') { return }
                $nextPort = 0
            } until ([int]::TryParse($answer,[ref]$nextPort) -and $nextPort -ge 1 -and $nextPort -le 65535)
            $Port = $nextPort
        }
    }
    $codeFile = Join-Path $logDir "server-$Port.code"
    $hostCode = if ([IO.File]::Exists($codeFile)) { [IO.File]::ReadAllText($codeFile).Trim() }
    if (!$hostCode) { $hostCode = Read-RpcCredential $codeFile "服务端 $Port" '' $true }
    $consoleCommands = ![Console]::IsInputRedirected
    $commandBuffer = [Text.StringBuilder]::new()
    [void][IO.Directory]::CreateDirectory($logDir)
    $logPath = Get-ServerLogPath $PID
    $script:serverLog = [IO.StreamWriter]::new($logPath,$true,[Text.UTF8Encoding]::new($false))
    $script:serverLog.AutoFlush = $true
    $accept = $listener.AcceptTcpClientAsync()
    Write-ServerLog "Listening on $($listener.LocalEndpoint). Log: $logPath"
    if ($consoleCommands) { Write-Host '输入 code=7777 并回车可重置校验码。' }
    while ($true) {
        if ($consoleCommands) {
            try {
                for ($k = 0; $k -lt 128 -and [Console]::KeyAvailable; $k++) {
                    $keyInfo = [Console]::ReadKey($true)
                    if ($keyInfo.Key -eq 'Enter') {
                        Write-Host
                        $command = $commandBuffer.ToString()
                        [void]$commandBuffer.Clear()
                        if (!$command.Trim()) { continue }
                        try { $newCode = ConvertFrom-RpcCodeCommand $command }
                        catch { Write-Host $_.Exception.Message -ForegroundColor Red; continue }
                        try {
                            Save-RpcCredential $codeFile $newCode
                            $hostCode = $newCode
                            foreach ($peer in $peers) { $peer.Routes.Clear() }
                            Write-ServerLog '校验码已更新。'
                        } catch { Write-ServerLog "保存校验码失败：$($_.Exception.Message)" -IsError }
                    } elseif ($keyInfo.Key -eq 'Backspace') {
                        if ($commandBuffer.Length) {
                            $commandBuffer.Length--
                            [Console]::Write("`b `b")
                        }
                    } elseif (![char]::IsControl($keyInfo.KeyChar)) {
                        [void]$commandBuffer.Append($keyInfo.KeyChar)
                        [Console]::Write($keyInfo.KeyChar)
                    }
                }
            } catch {
                $consoleCommands = $false
                Write-ServerLog "窗口命令输入不可用：$($_.Exception.Message)" -IsError
            }
        }
        if ($accept.IsCompleted) {
            $socket=$accept.GetAwaiter().GetResult()
            $accept=$listener.AcceptTcpClientAsync()
            try { $peers.Add((New-Client $socket)) } catch {
                Write-ServerLog "客户端连接初始化失败：$($_.Exception.GetBaseException().Message)" -IsError
                $socket.Dispose()
            }
        }
        for ($i=$peers.Count-1; $i -ge 0; $i--) {
            $peer=$peers[$i]
            try { Update-Client $peer } catch {
                $reason = $_.Exception.GetBaseException()
                if ($reason -isnot [IO.EndOfStreamException]) {
                    Write-ServerLog "客户端通信失败：$($reason.Message)" -IsError
                }
                $peer.Socket.Dispose()
                $peers.RemoveAt($i)
            }
        }
        foreach ($p in $projects.Values) {
            try { Update-Worker $p }
            catch {
                $failure=$_.Exception.GetBaseException().Message
                Write-ServerLog "[$($p.Root)] $failure" -IsError
                Stop-Worker $p
                if ($p.Job) { Complete-Job $p $failure }
            }
        }
        Start-Sleep -Milliseconds 20
    }
} finally {
    if ($script:serverLog) { $script:serverLog.Dispose() }
    if ($listener) { $listener.Stop() }
    foreach ($peer in $peers) { $peer.Socket.Dispose() }
    foreach ($p in $projects.Values) { Stop-Worker $p }
}
