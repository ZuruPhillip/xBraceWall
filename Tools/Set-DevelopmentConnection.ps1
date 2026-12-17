#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$stage = '加载开发环境配置'
$failureCode = 11
trap {
    $cause = $_.Exception.GetBaseException()
    if ($cause -is [MySqlConnector.MySqlException]) { $failureCode = 10000 + $cause.Number }
    Write-Host "配置未完成。阶段：$stage，错误类型：$($cause.GetType().Name)，代码：$failureCode。"
    exit $failureCode
}
$Host.UI.RawUI.WindowTitle = 'xBraceWall - Development MySQL'
$debugOutput = Join-Path $PSScriptRoot '../Application/CncStation/bin/Debug/net8.0-windows'
foreach ($dll in 'Microsoft.Extensions.Logging.Abstractions.dll', 'MySqlConnector.dll') {
    [void][Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath (Join-Path $debugOutput $dll)).Path)
}

$localRoot = [Environment]::GetFolderPath('LocalApplicationData')
$targets = foreach ($app in 'CncWallStation', 'SpliceStation', 'ProjectManagement') {
    $path = Join-Path $localRoot "$app/Development/appsettings.local.json"
    if (Test-Path -LiteralPath $path) { Write-Host "已有本机配置，跳过 $app" } else { $path }
}
if (-not $targets) { return }

$configPath = Join-Path $PSScriptRoot '../Application/CncStation/appsettings.Development.json'
$defaults = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$settings = [MySqlConnector.MySqlConnectionStringBuilder]::new($defaults.ConnectionStrings.Default)
if ($settings.Server -ne '10.34.120.31' -or $settings.Port -ne 3306 -or
    $settings.Database -cne 'Dcw_Dev' -or $settings.UserID -cne 'dcw_dev') {
    throw '开发库配置不匹配，请检查 CNC 的 appsettings.Development.json。'
}

$stage = '读取本机密码'
$failureCode = 12
$password = Read-Host '请输入 10.34.120.31 / Dcw_Dev 的 MySQL 用户 dcw_dev 密码，按 Enter 确认' -AsSecureString
try {
    if ($password.Length -eq 0) { Write-Host '输入为空。'; exit 13 }
    $settings.set_Password([Net.NetworkCredential]::new('', $password).Password)
} finally { $password.Dispose() }

$stage = '验证数据库连接'
$failureCode = 14
$db = [MySqlConnector.MySqlConnection]::new($settings.get_ConnectionString())
try {
    $db.Open()
    $cmd = $db.CreateCommand()
    try {
        $cmd.CommandText = 'SELECT DATABASE()'
        if ($cmd.ExecuteScalar() -cne 'Dcw_Dev') { throw '连接到的数据库名称不匹配。' }
    } finally { $cmd.Dispose() }
} finally { $db.Dispose() }
Write-Host 'Dcw_Dev 连接验证成功。'

$stage = '保存用户配置'
$failureCode = 15
$acl = [Security.AccessControl.FileSecurity]::new()
$acl.SetAccessRuleProtection($true, $false)
$userSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($userSid, 'FullControl', 'Allow'))
$json = @{ ConnectionStrings = @{ Default = $settings.get_ConnectionString() } } | ConvertTo-Json
foreach ($target in $targets) {
    $dir = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    $temp = [IO.FileInfo]::new((Join-Path $dir.FullName ([IO.Path]::GetRandomFileName())))
    $stream = [IO.FileSystemAclExtensions]::Create($temp, 'CreateNew', 'Write', 'None', 4096, 'None', $acl)
    try {
        try { $stream.Write([Text.Encoding]::UTF8.GetBytes($json)) } finally { $stream.Dispose() }
        [IO.File]::Move($temp.FullName, $target)
    } finally { if ($temp.Exists) { $temp.Delete() } }
    Write-Host "已保存 $target"
}
