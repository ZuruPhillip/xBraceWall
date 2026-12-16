# Run on the Windows client under its interactive user. MYSQL_PWD supplies the deployment password.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DeploymentUser,[string]$Server='10.34.120.31')
$ErrorActionPreference='Stop'
function Invoke-DeploymentSql([string]$Sql) {
    $result=$Sql | mysql --no-defaults --host=$Server --port=3306 --user=$DeploymentUser --batch --skip-column-names 2>$null
    if ($LASTEXITCODE) { throw 'MySQL provisioning failed. Check deployment privileges and existing accounts.' }
    return $result
}
function Protect-DeploymentFile([string]$Path) {
    $me=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    icacls $Path /inheritance:r /grant:r ("*"+$me+":F") '*S-1-5-18:F' '*S-1-5-32-544:F' | Out-Null
    if ($LASTEXITCODE) { throw 'Could not restrict local credential file.' }
}
if (!(Get-Command mysql -ErrorAction SilentlyContinue) -or !$env:MYSQL_PWD) { throw 'mysql and MYSQL_PWD are required.' }
$partial=Invoke-DeploymentSql 'SELECT @@global.partial_revokes'
foreach ($row in 'Development,Dcw_Dev,dcw_dev','Test,Dcw_Test,dcw_test','Production,Dcw_Pro,dcw_pro') {
    $name,$db,$user=$row.Split(',')
    $files=@('CncWallStation','SpliceStation') | ForEach-Object { Join-Path $env:LOCALAPPDATA "$_\$name\appsettings.local.json" }
    if ((Invoke-DeploymentSql "SELECT COUNT(*) FROM mysql.user WHERE User='$user'") -ne '0') { throw "Account $user already exists. No password was changed." }
    foreach($path in $files) { if(Test-Path -LiteralPath $path){throw "Existing configuration at $path. No overwrite."} }
    $bytes=New-Object byte[] 32
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $secret=[Convert]::ToBase64String($bytes)+'a7A!'
    $conn="Server=$Server;Port=3306;Database=$db;User ID=$user;Password=$secret;"
    $config=@{ConnectionStrings=@{Default=$conn}} | ConvertTo-Json
    foreach($path in $files) {
        $null=[IO.Directory]::CreateDirectory((Split-Path -Parent $path))
        $file=[IO.File]::Open($path,[IO.FileMode]::CreateNew); $file.Dispose()
        Protect-DeploymentFile $path
        [IO.File]::WriteAllText($path,$config,[Text.UTF8Encoding]::new($false))
    }
    $scope=if($partial -eq '0'){$db.Replace('_','\_')}else{$db}
    $q=[char]96
    Invoke-DeploymentSql "CREATE USER '$user'@'%' IDENTIFIED BY '$secret'; GRANT SELECT,INSERT,UPDATE,DELETE,CREATE,ALTER,INDEX,REFERENCES ON $q$scope$q.* TO '$user'@'%';"
    Write-Output "Configured $name ($db) for this Windows user."
}
