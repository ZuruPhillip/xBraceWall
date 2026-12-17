# Provision the project client's per-user Development connection on a CNC development PC.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$local = [Environment]::GetFolderPath('LocalApplicationData')
$source = Join-Path $local 'CncWallStation/Development/appsettings.local.json'
$folder = Join-Path $local 'ProjectManagement/Development'
$target = Join-Path $folder 'appsettings.local.json'
if (Test-Path -LiteralPath $target) { throw 'ProjectManagement already has local settings. The existing file was left unchanged.' }
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'CNC Development local settings are missing. Provision ConnectionStrings__Default for ProjectManagement.' }
$value = (Get-Content -LiteralPath $source -Raw | ConvertFrom-Json).ConnectionStrings.Default
$connection = [System.Data.Common.DbConnectionStringBuilder]::new()
$connection.set_ConnectionString($value)
if ($connection['Database'] -cne 'Dcw_Dev' -or (-not $connection['Password'] -and -not $connection['Pwd'])) {
    throw 'Expected a password-protected Dcw_Dev connection. No file was created.'
}
$settings = @{ ConnectionStrings = @{ Default = $value } } | ConvertTo-Json
$null = [System.IO.Directory]::CreateDirectory($folder)
# Protect the new, empty file before writing any credentials.
$stream = [System.IO.File]::Open($target, 'CreateNew', 'Write', 'None')
$stream.Dispose()
try {
    $acl = Get-Acl -LiteralPath $source
    $acl.SetAccessRuleProtection($true, $true)
    Set-Acl -LiteralPath $target -AclObject $acl
    [System.IO.File]::WriteAllText($target, $settings, [System.Text.UTF8Encoding]::new($false))
} catch {
    Remove-Item -LiteralPath $target
    throw
}
Write-Output 'Provisioned the ProjectManagement Development connection. No database was contacted.'
