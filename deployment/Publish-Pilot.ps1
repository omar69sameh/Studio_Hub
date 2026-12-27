# Windows only. This unsigned, local-only channel is deliberately separate from Demo.
[CmdletBinding()]
param([Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'
if ($Version.Revision -lt 0 -or ($Version.ToString().Split('.') | Where-Object { [int]$_ -gt 65534 })) {
    throw 'Use four version numbers in the range 0–65534, for example 1.0.0.1.'
}
$root = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BriefcasePilot'
$feed = Join-Path $root 'Feed'
$stage = Join-Path $root "Staging\$Version"
$manifest = Join-Path $feed 'StudioHub.application'
$project = (Resolve-Path "$PSScriptRoot\..\StudioHub\StudioHub.csproj").Path
$vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$ms = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' | Select-Object -First 1
if (!$ms) { throw 'Visual Studio MSBuild with ClickOnce publishing tools is required.' }
if (!(dotnet --list-runtimes | Where-Object { $_ -like 'Microsoft.WindowsDesktop.App 8.*' })) {
    throw 'Install the x64 .NET 8 Windows Desktop Runtime before launching this pilot.'
}
New-Item -ItemType Directory -Force -Path $feed,"$root\empty",$stage | Out-Null
$lock = [IO.File]::Open("$root\publisher.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Test-Path -LiteralPath $manifest) {
        $current = [xml](Get-Content -LiteralPath $manifest -Raw)
        if ([version]$current.assembly.assemblyIdentity.version -ge $Version) {
            throw 'Publish a higher version. Existing releases are immutable.'
        }
    }
    $a = @($project, "/p:RestoreSources=$root\empty", '/p:NuGetAudit=false',
        '/p:Configuration=Release','/p:PublishProtocol=ClickOnce','/p:PublishProfile=BriefcasePilot',
        '/p:BriefcasePilotBuild=true',"/p:PublishDir=$stage/","/p:PublishUrl=$feed/","/p:UpdateUrl=$feed/",
        '/p:BaseIntermediateOutputPath=obj\ClickOnce\pilot\','/p:BaseOutputPath=bin\ClickOnce\',
        "/p:ApplicationVersion=$Version","/p:Version=$Version",'/p:RuntimeIdentifier=win-x64',
        '/p:SelfContained=false','/v:minimal','/nologo')
    # Compile with the SDK. Only the Windows MSBuild implementation provides GenerateLauncher.
    dotnet msbuild @a /restore /t:Build /p:GenerateManifests=false /p:GenerateClickOnceManifests=false
    if ($LASTEXITCODE) { throw 'Pilot compilation failed.' }
    & $ms @a '/t:ResolveReferences;_GetAppHostPaths;GenerateManifests;CopyFilesToOutputDirectory;ClickOncePublish' /p:NoBuild=true
    if ($LASTEXITCODE) { throw 'ClickOnce packaging failed.' }
    $entry = Join-Path $stage 'StudioHub.application'
    $xml = [xml](Get-Content -LiteralPath $entry -Raw)
    $deployment = $xml.assembly.deployment
    $provider = [uri]$deployment.deploymentProvider.codebase
    if (!$provider.IsFile -or $provider.LocalPath -ne $manifest -or
        $xml.assembly.assemblyIdentity.version -ne "$Version" -or
        $deployment.minimumRequiredVersion -ne "$Version" -or
        !$deployment.SelectSingleNode(".//*[local-name()='beforeApplicationStartup']")) {
        throw 'Unexpected version, update policy or location.'
    }
    $relative = "Application Files\StudioHub_$($Version.ToString().Replace('.','_'))"
    $package = Join-Path $stage $relative
    $release = Join-Path $feed $relative
    if (Test-Path -LiteralPath $release) { throw "Release folder already exists. Use a higher version." }
    foreach ($file in 'Launcher.exe','StudioHub.exe','StudioHub.dll','StudioHub.runtimeconfig.json',
        'StudioHub.deps.json','pdfium.dll','libSkiaSharp.dll','ThirdPartyNotices\PDFium.txt') {
        if (!(Test-Path -LiteralPath "$package\$file.deploy")) { throw "Missing $file" }
    }
    $info=(Get-Item "$package\StudioHub.exe.deploy").VersionInfo
    if ($info.FileVersion -ne "$Version" -or $info.ProductName -ne 'Briefcase') {
        throw 'Unexpected app version.'
    }
    & "$PSScriptRoot\Test-PilotPackage.ps1" -Manifest $entry
    # Expose the new version only when all versioned files have been copied.
    New-Item -ItemType Directory -Force -Path "$feed\Application Files" | Out-Null
    Copy-Item -LiteralPath $package -Destination $release -Recurse
    $next = Join-Path $feed "$Version.tmp"
    Copy-Item -LiteralPath $entry -Destination $next
    & "$PSScriptRoot\Test-PilotPackage.ps1" -Manifest $next
    if (Test-Path -LiteralPath $manifest) { [IO.File]::Replace($next,$manifest,"$root\previous.application") }
    else { [IO.File]::Move($next,$manifest) }
    Write-Output "Briefcase $Version ready at $manifest"
} finally {
    $lock.Dispose()
}
