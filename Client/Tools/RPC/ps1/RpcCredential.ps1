# Console credentials are kept in the current user's application data, outside the project.
function Get-RpcDataDirectory {
    Join-Path ([Environment]::GetFolderPath('LocalApplicationData','DoNotVerify')) 'UnityRpcHost'
}

function ConvertFrom-RpcCodeCommand([string]$Command) {
    if ($Command -notmatch '^\s*code\s*=\s*(?:"(?<value>[^"]+)"|(?<value>[^\s"]+))\s*$' -or
        [string]::IsNullOrWhiteSpace($Matches.value)) {
        throw '请输入 code=7777；校验码含空格时使用 code="新校验码"。'
    }
    return $Matches.value.Trim()
}

function Read-RpcCredential([string]$File, [string]$Label, [string]$Default, [bool]$Prompt, [string]$DefaultFile) {
    $saved = if ([IO.File]::Exists($File)) { [IO.File]::ReadAllText($File).Trim() }
    if ($saved -and ($Prompt -or !($Default -or $DefaultFile))) { $Default = $saved }
    elseif ($DefaultFile -and (!$Prompt -or [IO.File]::Exists($DefaultFile))) {
        $Default = [IO.File]::ReadAllText($DefaultFile).Trim()
    }
    if (![string]::IsNullOrWhiteSpace($Default)) { return $Default }
    if (!$Prompt) { throw "[$Label] 缺少校验码。请从窗口启动并输入，或为自动化指定校验码。" }
    do {
        Write-Host "[$Label] 输入校验码：" -NoNewline
        $answer = [Console]::ReadLine()
        if ($null -eq $answer) { throw '输入已关闭。' }
        $value = $answer.Trim()
    } until ($value)
    if ($value -cne $saved) {
        Save-RpcCredential $File $value
    }
    return $value
}

function Save-RpcCredential([string]$File, [string]$value) {
        $dir = [IO.Path]::GetDirectoryName($File)
        [void][IO.Directory]::CreateDirectory($dir)
        if (!$IsWindows) {
            & chmod 700 $dir
            if ($LASTEXITCODE -ne 0) { throw "无法设置校验码目录权限：$dir" }
        }
        $temp = Join-Path $dir ([guid]::NewGuid().ToString('N') + '.tmp')
        try {
            [IO.File]::WriteAllText($temp,$value)
            [IO.File]::Move($temp,$File,$true)
        } finally { [IO.File]::Delete($temp) }
}
