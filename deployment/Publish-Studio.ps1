#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][string]$Channel,
    [Parameter(Mandatory)][string]$ServerZip,
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$Thumbprint,
    [switch]$Rehearsal
)
$ErrorActionPreference='Stop'
if($Version.Revision -lt 0 -or ($Version.ToString().Split('.') | Where-Object { [int]$_ -gt 65534 })){throw 'Use four version components between 0 and 65534.'}
if($Feed -cnotmatch '^https://[a-zA-Z0-9.-]+(:\d+)?/([a-zA-Z0-9_-]+/)*$' -or ![uri]::IsWellFormedUriString($Feed,'Absolute')){throw 'Use a simple absolute HTTPS folder URL ending in /.'}
$root=[IO.Path]::GetFullPath($Channel,$PWD.Path).TrimEnd('\')
if($root.StartsWith((Split-Path $PSScriptRoot)+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Keep release channels outside the source tree.'}
if($root -notmatch '^[A-Za-z]:\\' -or $root -match '(^|\\)(Demo|BriefcasePilot)(\\|$)|[;%,"]'){throw 'Use a dedicated local channel directory.'}
for($dir=[IO.DirectoryInfo]::new($root);$dir;$dir=$dir.Parent){
    if($dir.Exists -and ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Use a local directory without junctions.'}
}
$cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
if(!$cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date) -or
    '1.3.6.1.5.5.7.3.3' -notin ($cert.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.37' }).EnhancedKeyUsages.Value){throw 'A valid code signing key is required.'}
if($Rehearsal){
    if($Feed -cne 'https://briefcase.invalid/install/' -or !$root.StartsWith(([IO.Path]::GetTempPath()+'Briefcase-Rehearsal-'),[StringComparison]::OrdinalIgnoreCase) -or
        $cert.Subject -notmatch '^CN=Briefcase Rehearsal [a-f0-9]{32}$'){throw 'Only an isolated rehearsal can use a test identity.'}
}elseif(([uri]$Feed).Host.EndsWith('.invalid') -or !$cert.Verify()){throw 'Production needs a trusted signing certificate and real HTTPS provider.'}
if(!$Rehearsal -and !(Test-Path -LiteralPath "$PSScriptRoot\..\StudioHub\Templates\Invoice.xml" -PathType Leaf)){
    throw 'Restore the approved private invoice template before production signing.'
}
$vswhere=Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$ms=& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' | Select-Object -First 1
if(!$ms){throw 'Install Visual Studio MSBuild with ClickOnce tools.'}
$project=(Resolve-Path "$PSScriptRoot\..\StudioHub\StudioHub.csproj").Path
$public="$root\public"
$entry="$public\StudioHub.application"
if((Test-Path -LiteralPath $root) -and (Get-ChildItem -LiteralPath $root -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1)){throw 'Release channel contains a junction or link.'}
if((Test-Path -LiteralPath $root) -and !(Test-Path -LiteralPath "$root\publisher.lock")){throw 'Use a new channel path or an existing Briefcase channel.'}
[void][IO.Directory]::CreateDirectory($root)
$lock=[IO.File]::Open("$root\publisher.lock",'OpenOrCreate','ReadWrite','None')
try {
    $check=@{Feed=$Feed;Certificate=$cert}
    if(Test-Path -LiteralPath $entry){
        $current=[version]([xml](Get-Content -LiteralPath $entry -Raw)).assembly.assemblyIdentity.version
        if($Version -le $current){throw 'Publish a higher version.'}
        & "$PSScriptRoot\Test-StudioPackage.ps1" @check -Manifest $entry -Version $current
    }elseif(Test-Path -LiteralPath "$public\Application Files"){throw 'Restore the previous channel manifest before continuing.'}
    $stage="$root\build-$([guid]::NewGuid().ToString('N'))"
    [void][IO.Directory]::CreateDirectory("$stage\empty")
    $a=@($project,"/p:RestoreSources=$stage\empty",'/p:NuGetAudit=false','/p:Configuration=Release',
        '/p:PublishProtocol=ClickOnce','/p:PublishProfile=BriefcaseStudio','/p:BriefcaseStudio=true',
        "/p:StudioFeed=$Feed","/p:PublishDir=$stage/","/p:PublishUrl=$Feed","/p:UpdateUrl=$Feed",
        "/p:ManifestCertificateThumbprint=$Thumbprint","/p:BaseIntermediateOutputPath=$stage/obj/",
        "/p:BaseOutputPath=$stage/bin/","/p:ApplicationVersion=$Version","/p:Version=$Version",
        '/p:RuntimeIdentifier=win-x64','/p:SelfContained=false','/v:minimal','/nologo')
    dotnet msbuild @a /restore /t:Build /p:SignManifests=false /p:GenerateManifests=false /p:GenerateClickOnceManifests=false
    if($LASTEXITCODE){throw 'Studio build failed.'}
    & $ms @a '/t:ResolveKeySource;ResolveReferences;_GetAppHostPaths;GenerateManifests;CopyFilesToOutputDirectory;ClickOncePublish' /p:NoBuild=true /p:SignManifests=true
    if($LASTEXITCODE){throw 'ClickOnce signing or packaging failed.'}
    & "$PSScriptRoot\Test-StudioPackage.ps1" @check -Manifest "$stage\StudioHub.application" -Version $Version -ServerZip $ServerZip
    $relative="Application Files\StudioHub_$($Version.ToString().Replace('.','_'))"
    [void][IO.Directory]::CreateDirectory("$public\Application Files")
    Copy-Item -LiteralPath "$PSScriptRoot\install.html" -Destination "$public\index.html"
    Copy-Item -LiteralPath "$PSScriptRoot\..\StudioHub\Brand\Briefcase.png" -Destination "$public\Briefcase.png"
    [IO.Directory]::Move("$stage\$relative","$public\$relative")
    if(Test-Path -LiteralPath $entry){[IO.File]::Replace("$stage\StudioHub.application",$entry,"$root\previous.application")}
    else{[IO.File]::Move("$stage\StudioHub.application",$entry)}
    Write-Host "PASS: Briefcase $Version staged locally in $public"
}finally{$lock.Dispose()}
