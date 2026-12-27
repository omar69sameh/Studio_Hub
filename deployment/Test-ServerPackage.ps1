# PowerShell 7. Runs only with the local Docker Desktop Linux engine.
[CmdletBinding()]
param([string]$Package)
$ErrorActionPreference='Stop'
$root=[IO.Directory]::CreateTempSubdirectory('briefcase-container-').FullName
$dir=Join-Path $root 'release'
if($Package){ [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Package).Path,$dir) }
else { & "$PSScriptRoot\Build-Server.ps1" -Output $dir }
$id='bc'+[guid]::NewGuid().ToString('N').Substring(0,12)
$project=$id
$oldPort=$env:BRIEFCASE_PORT
function Invoke-Stack {
    & docker --context desktop-linux compose --project-name $project -f compose.yaml @args
    if($LASTEXITCODE){throw "Compose failed in $project"}
}
function Select-TestPort {
    $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $listener.Start()
    try{$env:BRIEFCASE_PORT=[string]$listener.LocalEndpoint.Port}finally{$listener.Stop()}
}
function Invoke-LocalApi($Path,$Payload=$null) {
    $request=@{Uri="http://127.0.0.1:$env:BRIEFCASE_PORT/$Path";Headers=$headers;NoProxy=$true;TimeoutSec=10}
    if($null -ne $Payload){
        $request.Method='POST'
        $request.Body=ConvertTo-Json -InputObject $Payload -Depth 12 -Compress
        $request.ContentType='application/json'
    }
    Invoke-RestMethod @request
}
function Connect-Fictional($Name) {
    $headers.Remove('Authorization')
    $session=Invoke-LocalApi 'login' @{name="$Name@example.test";password=$pass}
    if(!$session.token){throw 'No session'}
    $headers.Authorization="Bearer $($session.token)"
}
function Confirm-Project {
    Connect-Fictional 'artist'
    $content=(Invoke-WebRequest -NoProxy -Headers $headers -Uri "http://127.0.0.1:$env:BRIEFCASE_PORT/desktop/files/$($ticket.id)").Content
    if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$content)) -ne $digest){throw 'File mismatch'}
    $rows=(Invoke-LocalApi 'desktop?after=-1').rows
    if($rows.Count -ne 1 -or ($rows[0].data|ConvertFrom-Json).Title -ne 'Fictional expo'){throw 'Project missing'}
}
function New-LocalSecret { [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)) }
Push-Location $dir
try {
    Select-TestPort
    foreach($line in Get-Content SHA256SUMS){
        $hash,$name=$line -split '  ',2
        if((Get-FileHash -LiteralPath $name).Hash -ne $hash){throw "Invalid checksum $name"}
    }
    $null=New-Item -ItemType Directory -Path private,backups,files,channel
    Set-Content channel/StudioHub.application '<assembly xmlns="urn:schemas-microsoft-com:asm.v1"><assemblyIdentity name="StudioHub.application" version="1.0.0.12"/></assembly>'
    foreach($file in 'pg_admin','db_password'){[IO.File]::WriteAllText("$dir\private\$file",(New-LocalSecret))}
    $pass=New-LocalSecret
    $members=foreach($user in 'app-developer','manager','artist'){
        $role=@{'app-developer'=5;manager=0;artist=1}[$user]
        $salt=[Security.Cryptography.RandomNumberGenerator]::GetBytes(16)
        $digest=[Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2($pass,$salt,600000,[Security.Cryptography.HashAlgorithmName]::SHA256,32)
        @{Account=@{Email="$user@example.test";Name=$user;PersonId=$user;Role=$role};Salt=[Convert]::ToBase64String($salt);PasswordHash=[Convert]::ToBase64String($digest)}
    }
    @{Members=$members;Leaders=@()}|ConvertTo-Json -Depth 6|Set-Content private/accounts -Encoding utf8NoBOM
    $headers=@{'X-Briefcase-Network'='studio';'X-Forwarded-Proto'='https';'X-Device-Key'=New-LocalSecret;'X-Device-Name'='Local-rehearsal'}
    Invoke-Stack config -q
    Invoke-Stack up -d --wait --wait-timeout 100 db
    & docker --context desktop-linux compose --project-name $project -f compose.yaml run --rm --no-deps api dotnet Briefcase.Server.dll --serve
    if($LASTEXITCODE -ne 1){throw 'Expected uninitialized startup refusal'}
    Invoke-Stack -f initialize.yaml run --rm --no-deps api dotnet Briefcase.Server.dll --initialize
    & docker --context desktop-linux compose --project-name $project -f compose.yaml -f initialize.yaml run --rm --no-deps api dotnet Briefcase.Server.dll --initialize
    if($LASTEXITCODE -ne 1){throw 'Expected duplicate initialization refusal'}
    Remove-Item -LiteralPath "$dir\private\accounts"
    Invoke-Stack up -d --wait --wait-timeout 105 api
    $plain=Invoke-WebRequest -Uri "http://127.0.0.1:$env:BRIEFCASE_PORT/session" -NoProxy -SkipHttpErrorCheck
    if($plain.StatusCode -ne 403){throw 'Unproxied requests must fail'}
    Connect-Fictional 'app-developer'
    $initial=Invoke-LocalApi 'access/health'
    if($initial.lastBackup -or $initial.publishedVersion -ne '1.0.0.12' -or $initial.latest.total -le 0){throw 'Invalid initial production metrics'}
    Set-Content channel/StudioHub.application '<invalid'
    if((Invoke-LocalApi 'access/health').publishedVersion){throw 'Invalid release metadata accepted'}
    $device=(Invoke-LocalApi 'access').devices[0]
    $null=Invoke-LocalApi 'access/device' @{id=$device.id;mode='Studio';revision=$device.revision}
    Connect-Fictional 'manager'
    $headers['X-Briefcase-Network']='remote'
    $remote=Invoke-WebRequest -Uri "http://127.0.0.1:$env:BRIEFCASE_PORT/session" -Headers $headers -NoProxy -SkipHttpErrorCheck
    if($remote.StatusCode -ne 401){throw 'Studio session accepted remotely'}
    $headers['X-Briefcase-Network']='studio'
    $bytes=[Text.Encoding]::UTF8.GetBytes('Fictional verified project file')
    $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $spec=@{project='SH-001';digest=$digest;size=$bytes.Length}
    $ticket=Invoke-LocalApi 'desktop/files' $spec
    $url="http://127.0.0.1:$env:BRIEFCASE_PORT/desktop/files/$($ticket.id)"
    $null=Invoke-RestMethod -Uri "${url}?offset=0&hash=$digest" -Headers $headers -Method Put -NoProxy -Body $bytes -ContentType 'application/octet-stream'
    $null=Invoke-LocalApi "desktop/files/$($ticket.id)/finish" @{}
    $attachment=@{Name='brief.txt';FileRef=$ticket.id;Digest=$digest;Size=$bytes.Length}
    $data=@{Id='SH-001';Title='Fictional expo';Lead='artist';Attachments=@($attachment);Brief='Practice project'}|ConvertTo-Json -Compress
    $null=Invoke-LocalApi 'desktop' @(@{key='project:SH-001';version=0;data=$data})
    Confirm-Project
    Invoke-Stack up -d backup
    for($i=0;$i -lt 40;$i++){
        $check=Get-ChildItem backups -Filter '*.sha256'|Select-Object -First 1
        if($check){break}
        Start-Sleep -Seconds 1
    }
    if(!$check){Invoke-Stack logs --tail 10 backup; throw 'Scheduled backup missing'}
    Connect-Fictional 'app-developer'
    for($i=0;$i -lt 10;$i++){
        $health=Invoke-LocalApi 'access/health'
        if($health.lastBackup){break}
        Start-Sleep -Milliseconds 500
    }
    if(!$health.lastBackup -or $health.alerts -contains 'No verified backup recorded'){throw 'Missing backup status'}
    Write-Host 'PASS: developer storage, release and verified backup status'
    Invoke-Stack stop db
    # Hold the outage over a full 15-second health sampling interval.
    foreach($delay in 0,8,8){
        Start-Sleep -Seconds $delay
        $status=Invoke-WebRequest -NoProxy -DisableKeepAlive -SkipHttpErrorCheck -TimeoutSec 15 -Uri "http://127.0.0.1:$env:BRIEFCASE_PORT/ready"
        if($status.StatusCode -ne 503){throw "Expected 503 while database was down, received $($status.StatusCode)"}
    }
    Write-Host 'PASS: API stayed up and reported 503 throughout the database outage'
    Invoke-Stack up -d --wait --wait-timeout 100 db
    # PostgreSQL may be ready while the API is still recovering its pooled connections.
    # Poll only the read-only readiness endpoint. Never retry a user write here.
    $apiReady=$false
    for($probe=0;$probe -lt 15;$probe++){
        try{
            $response=Invoke-WebRequest -NoProxy -DisableKeepAlive -SkipHttpErrorCheck -TimeoutSec 5 -Uri "http://127.0.0.1:$env:BRIEFCASE_PORT/ready"
            if($response.StatusCode -eq 204){$apiReady=$true; break}
            if($response.StatusCode -ne 503){throw "Unexpected API readiness status $($response.StatusCode)"}
        }catch [System.Net.Http.HttpRequestException], [System.Threading.Tasks.TaskCanceledException], [System.IO.IOException] {}
        Start-Sleep -Seconds 1
    }
    if(!$apiReady){throw 'API did not recover after PostgreSQL restart'}
    Confirm-Project
    Write-Host 'Database interruption detected and connection recovered.'
    Invoke-Stack down
    Invoke-Stack up -d --wait --wait-timeout 100 api
    Confirm-Project
    Write-Host 'Recreated database and API containers, preserved project and user access.'
    & docker --context desktop-linux compose --project-name $project -f compose.yaml -f restore.yaml run --rm --no-deps backup restore $check.BaseName
    if($LASTEXITCODE -ne 1){throw 'Restore must refuse existing data'}
    Rename-Item -LiteralPath "$dir\files" -NewName 'original-files'
    $null=New-Item -ItemType Directory -Path "$dir\files"
    $project=$id+'restore'
    Select-TestPort
    Invoke-Stack up -d --wait --wait-timeout 100 db
    $checksum=[IO.File]::ReadAllText($check.FullName)
    try {
        [IO.File]::WriteAllText($check.FullName,'invalid checksum')
        & docker --context desktop-linux compose --project-name $project -f compose.yaml -f restore.yaml run --rm --no-deps backup restore $check.BaseName
        if($LASTEXITCODE -ne 1){throw 'Invalid checksum was not rejected'}
    } finally { [IO.File]::WriteAllText($check.FullName,$checksum) }
    Write-Host 'Refused an invalid restore checksum.'
    $object=Get-ChildItem -File -Recurse 'backups/objects' | Select-Object -First 1
    if(!$object){throw 'Missing backup object'}
    try {
        [IO.File]::WriteAllText($object.FullName,'corrupt')
        & docker --context desktop-linux compose --project-name $project -f compose.yaml -f restore.yaml run --rm --no-deps backup restore $check.BaseName
        if($LASTEXITCODE -ne 1){throw 'Corrupt file was not rejected'}
    } finally { [IO.File]::WriteAllBytes($object.FullName,$bytes) }
    Write-Host 'Refused a corrupted file.'
    Invoke-Stack -f restore.yaml run --rm --no-deps backup restore $check.BaseName
    Invoke-Stack up -d --wait --wait-timeout 100 api
    Confirm-Project
    Connect-Fictional 'app-developer'
    if((Invoke-LocalApi 'access/health').lastBackup){throw 'Restored database inherited stale backup status'}
    Write-Host 'PASS: new-volume restore, sign-in and project verification'
} finally {
    foreach($project in @($id,($id+'restore'))){
        & docker --context desktop-linux compose --project-name $project -f compose.yaml down --volumes --timeout 15
        if($LASTEXITCODE){Write-Warning "Check isolated project $project for leftover resources."}
    }
    $env:BRIEFCASE_PORT=$oldPort
    Pop-Location
    Write-Host "Isolated rehearsal $root"
}
