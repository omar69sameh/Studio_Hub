# PowerShell 7. Offline verification only. Never publish or modify an installed copy.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Client,[Parameter(Mandatory)][string]$ServerZip)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$clientPath=(Resolve-Path -LiteralPath $Client).Path
$serverPath=(Resolve-Path -LiteralPath $ServerZip).Path
function Assert-Clean([string]$name) {
    if($name -match '(?i)(^|[/\\])(\.env.*|private|backups|\.git|accounts|appsettings.*\.json|secrets?\.json|device\.bin|projects\.json.*|testhost.*)($|[/\\])|\.(pdb|key|pem|pfx|sqlitedb|dmp|log|dump|user|bak|cs|csproj)(\.deploy)?$'){
        throw "Unexpected release content $name"
    }
}
function Read-AssemblyStrings([byte[]]$bytes){
    [Text.Encoding]::Unicode.GetString($bytes)+' '+[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1)
}
foreach($required in 'StudioHub.exe','StudioHub.dll','StudioHub.deps.json','StudioHub.runtimeconfig.json'){
    if(!(Test-Path -LiteralPath (Join-Path $clientPath $required) -PathType Leaf)){throw "Missing desktop component $required"}
}
$desktop=Read-AssemblyStrings ([IO.File]::ReadAllBytes((Join-Path $clientPath 'StudioHub.dll')))
if($desktop.Contains('--central-local') -or $desktop.Contains('--practice') -or !$desktop.Contains('SharedService')){throw 'Expected the studio-only Windows build'}
$assemblyMetadata=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $clientPath 'StudioHub.dll')))
if($assemblyMetadata.Contains("LocalSeed") -or $assemblyMetadata.Contains("CreatedLocalAccounts")){
    throw 'Standalone sample account setup in production binary'
}
foreach($file in Get-ChildItem -LiteralPath $clientPath -Recurse -File -Force){Assert-Clean $file.FullName.Substring($clientPath.Length+1)}
$archive=[IO.Compression.ZipFile]::OpenRead($serverPath)
try{
    $items=@{}
    foreach($entry in $archive.Entries){
        $name=$entry.FullName
        Assert-Clean $name
        if($items.ContainsKey($name) -or $name -notmatch '^(app/[\w.-]+\.(dll|json)|compose.yaml|initialize.yaml|restore.yaml|backup.sh|prepare.sh|create-user.sql|README.md|SHA256SUMS)$'){throw "Unexpected package entry $name"}
        $stream=$entry.Open()
        try{$items[$name]=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}
        finally{$stream.Dispose()}
    }
    foreach($required in 'app/Briefcase.Server.dll','app/Briefcase.Server.deps.json','app/Briefcase.Server.runtimeconfig.json','compose.yaml','initialize.yaml','restore.yaml','prepare.sh','backup.sh','create-user.sql','README.md','SHA256SUMS'){
        if(!$items.ContainsKey($required)){throw "Missing server component $required"}
    }
    $reader=[IO.StreamReader]::new($archive.GetEntry('SHA256SUMS').Open())
    try{
        $items.Remove('SHA256SUMS')
        while($null -ne ($line=$reader.ReadLine())){
            $hash,$name=$line -split '  ',2
            if($items[$name] -ne $hash){throw "Checksum mismatch $name"}
            $items.Remove($name)
        }
        if($items.Count){throw 'Unlisted files in server ZIP'}
    }finally{$reader.Dispose()}
    $depReader=[IO.StreamReader]::new($archive.GetEntry('app/Briefcase.Server.deps.json').Open())
    try{$serverDeps=$depReader.ReadToEnd()|ConvertFrom-Json -AsHashtable}finally{$depReader.Dispose()}
    $dll=$archive.GetEntry('app/Briefcase.Server.dll').Open()
    $buffer=[IO.MemoryStream]::new()
    try{
        $dll.CopyTo($buffer)
        $server=Read-AssemblyStrings $buffer.ToArray()
        if($server.Contains('Local test login') -or $server.Contains('BRIEFCASE_LOCAL_PASSWORD')){throw 'Lab startup in permanent server'}
    }finally{$dll.Dispose();$buffer.Dispose()}
}finally{$archive.Dispose()}
Write-Host "PASS: release contents and server checksums"
$sdk=Join-Path (Split-Path (Get-Command dotnet).Source) "sdk\$(dotnet --version)"
Add-Type -Path "$sdk\NuGet.Versioning.dll"
$cache=Get-ChildItem "$env:LOCALAPPDATA\NuGet\v3-cache" -Recurse -Filter 'vuln_index.dat' |
    Where-Object { (Get-Content $_.FullName -Raw) -match 'https://api.nuget.org/' } |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if(!$cache -or $cache.LastWriteTimeUtc -lt [datetime]::UtcNow.AddDays(-7)){throw 'Refresh the NuGet advisory cache before release'}
$packages=@{}
$clientDeps=Get-Content -LiteralPath "$clientPath\StudioHub.deps.json" -Raw|ConvertFrom-Json -AsHashtable
foreach($deps in $clientDeps,$serverDeps){
    foreach($pair in $deps.libraries.GetEnumerator()){if($pair.Value.type -eq 'package'){$packages[$pair.Key]=$true}}
}
if(!$packages.Count){throw 'Missing dependency metadata'}
$issues=0
foreach($part in (Get-Content $cache.FullName -Raw | ConvertFrom-Json)){
    $key=$part.'@name'
    if($key -notmatch '^[\w-]+$'){throw 'Unexpected advisory cache key'}
    $source=Get-Item -LiteralPath (Join-Path $cache.DirectoryName "vuln_data_$key.dat")
    if($source.LastWriteTimeUtc -lt ([DateTimeOffset]$part.'@updated').UtcDateTime.AddMinutes(-5)){throw 'Cached advisory data predates the index'}
    $data=Get-Content -LiteralPath $source.FullName -Raw|ConvertFrom-Json -AsHashtable
    foreach($package in $packages.Keys){
        $name,$version=$package.Split('/')
        foreach($issue in $data[$name.ToLowerInvariant()]){
            if([NuGet.Versioning.VersionRange]::Parse($issue.versions).Satisfies([NuGet.Versioning.NuGetVersion]::Parse($version))){
                Write-Warning "$package $($issue.url)"
                $issues++
            }
        }
    }
}
if($issues){throw "$issues advisory matches. Review before release."}
Write-Host "PASS: $($packages.Count) resolved NuGet packages checked offline against cache from $($cache.LastWriteTimeUtc.ToString('u'))"
