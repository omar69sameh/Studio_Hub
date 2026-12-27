# Fresh local-only PostgreSQL cluster. Run in its own PowerShell window.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PostgresBin, [switch]$Test, [switch]$UiTest, [switch]$AccountTest, [switch]$LauncherAccounts,
      [Guid]$Resume = [Guid]::Empty)
if ($AccountTest) { $Test=$true }
if ($LauncherAccounts -and ($Test -or $UiTest)) {throw 'Tests require fictional accounts.'}
if ($Test -and $UiTest) { throw 'Run each test with its own cluster.' }
$existing = $Resume -ne [Guid]::Empty
if ($existing -and ($Test -or $UiTest)) { throw 'Automated tests always use fresh data.' }
$ErrorActionPreference = 'Stop'
$bin = (Resolve-Path -LiteralPath $PostgresBin).Path
$root = Split-Path $PSScriptRoot
$id = if ($existing) { $Resume } else { [Guid]::NewGuid() }
$parent = if ($Test -or $UiTest) { [IO.Path]::GetTempPath() } else { Join-Path $env:LOCALAPPDATA 'BriefcaseCentralLab' }
$lab = Join-Path $parent ("briefcase-2a-" + $id.ToString('N'))
$data = Join-Path $lab 'data'
$key = Join-Path $lab 'init.txt'
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = $listener.LocalEndpoint.Port
$listener.Stop()
$started = $false
if ($env:BRIEFCASE_LOCAL_PASSWORD -or $env:BRIEFCASE_LOCAL_PORT) { throw 'Open a new PowerShell session.' }
Push-Location $root
try {
    $target = if ($Test) { 'Briefcase.Server.Tests' } else { 'Briefcase.Server' }
    dotnet build $target -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Build failed. Restore the project first.' }
    if (!$Test) {
        $client = if ($UiTest) { 'StudioHub.UiTests' } else { 'StudioHub' }
        dotnet build $client -c Release --no-restore
        if ($LASTEXITCODE) { throw 'Client build failed.' }
    }
    $credential = Join-Path $lab 'local.xml'
    if ($existing) {
        $secret = (Import-Clixml -LiteralPath $credential).GetNetworkCredential().Password
    } else {
        New-Item -ItemType Directory -Path $lab | Out-Null
        $secret = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
        try {
            [IO.File]::WriteAllText($key,$secret)
            & "$bin\initdb.exe" -D $data -U briefcase_lab --pwfile=$key -A scram-sha-256 --locale=C -E UTF8
            if ($LASTEXITCODE) { throw 'Database initialization failed.' }
        } finally { [IO.File]::WriteAllText($key,'') }
        if (!$Test -and !$UiTest) {
            $secure = ConvertTo-SecureString $secret -AsPlainText -Force
            [PSCredential]::new('briefcase_lab',$secure) | Export-Clixml -LiteralPath $credential
        }
    }
    & "$bin\pg_ctl.exe" -D $data -l "$lab\server.log" -o "-h 127.0.0.1 -p $port" -w start
    if ($LASTEXITCODE) { throw "See $lab\server.log" }
    $started = $true
    $env:BRIEFCASE_LOCAL_PORT = "$port"
    $env:BRIEFCASE_LOCAL_PASSWORD = $secret
    if ($Test) {
        $suite=if ($AccountTest) {'FullyQualifiedName~LauncherImport'} else {'FullyQualifiedName~Workflow'}
        dotnet test Briefcase.Server.Tests -c Release --no-build --filter $suite
    } elseif ($UiTest) {
        $env:BRIEFCASE_SMOKE_SERVER = Join-Path $root 'Briefcase.Server\bin\Release\net10.0\Briefcase.Server.dll'
        dotnet test StudioHub.UiTests -c Release --no-build --filter FullyQualifiedName~CentralWindowTests
    } else {
        Write-Host "To reuse this workspace, save the temporary test logins and add -Resume $id next time."
        Write-Host 'Use the isolated desktop sign-in instructions in deployment/Central.md. Keep this window open.'
        $extra=if ($LauncherAccounts) { @('--launcher-accounts') } else { @() }
        dotnet .\Briefcase.Server\bin\Release\net10.0\Briefcase.Server.dll --interactive @extra
    }
    if ($LASTEXITCODE) { throw 'Local run failed.' }
} finally {
    if ($UiTest) { $env:BRIEFCASE_SMOKE_SERVER = $null }
    $env:BRIEFCASE_LOCAL_PASSWORD = $null
    $env:BRIEFCASE_LOCAL_PORT = $null
    if ($started) { & "$bin\pg_ctl.exe" -D $data -m fast -w stop }
    Pop-Location
    Write-Host "Isolated data folder  $lab"
}
