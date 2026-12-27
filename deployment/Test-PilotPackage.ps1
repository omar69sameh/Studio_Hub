# Validate ClickOnce hashes without launching the application or touching a workspace.
[CmdletBinding()]
param([string]$Manifest = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BriefcasePilot\Feed\StudioHub.application'))
$ErrorActionPreference='Stop'
function Assert-PilotFile($node,[string]$path) {
    $file=Get-Item -LiteralPath $path
    if ($file.Length -ne [long]$node.size) { throw "Size mismatch for $path" }
    $expected=$node.SelectSingleNode(".//*[local-name()='DigestValue']").InnerText
    $hex=[BitConverter]::ToString([Convert]::FromBase64String($expected)).Replace('-','')
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hex) { throw "Hash mismatch for $path" }
}
$xml=[xml](Get-Content -LiteralPath $Manifest -Raw)
$version=$xml.assembly.assemblyIdentity.version
$dep=$xml.SelectSingleNode("//*[local-name()='dependentAssembly' and @dependencyType='install']")
$path=Join-Path (Split-Path -Parent $Manifest) $dep.codebase
Assert-PilotFile $dep $path
$app=[xml](Get-Content -LiteralPath $path -Raw)
if ($app.assembly.assemblyIdentity.version -ne $version -or
    $app.assembly.entryPoint.commandLine.file -ne 'Launcher.exe' -or
    $xml.assembly.deployment.minimumRequiredVersion -ne $version -or
    !$xml.SelectSingleNode("//*[local-name()='beforeApplicationStartup']")) {
    throw 'Invalid launcher, version or update settings.'
}
$files=$app.SelectNodes("//*[local-name()='file' or (local-name()='dependentAssembly' and @dependencyType='install')]")
foreach ($node in $files) {
    $name=if ($node.LocalName -eq 'file') { $node.GetAttribute('name') } else { $node.GetAttribute('codebase') }
    Assert-PilotFile $node (Join-Path (Split-Path -Parent $path) "$name.deploy")
}
Write-Output "Verified ClickOnce $version and $($files.Count) packaged files."
