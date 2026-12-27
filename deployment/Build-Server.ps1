[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot\..").Path
$dir=[IO.Path]::GetFullPath($Output)
if((Test-Path -LiteralPath $dir) -or (Test-Path -LiteralPath "$dir.zip") -or
    $dir.StartsWith("$root\StudioHub\",[StringComparison]::OrdinalIgnoreCase)){throw 'Choose a new output directory outside StudioHub.'}
$null=New-Item -ItemType Directory -Path $dir
dotnet publish "$root\Briefcase.Server\Briefcase.Server.csproj" -c Release --no-restore --no-self-contained -p:BriefcaseStudio=true '-p:BaseOutputPath=bin/StudioStaging/' '-p:IntermediateOutputPath=obj/StudioStaging/Release/net10.0/' -p:UseAppHost=false -p:IsTransformWebConfigDisabled=true -p:DebugType=None -p:DebugSymbols=false -o "$dir\app"
if($LASTEXITCODE){throw 'Restore server dependencies first.'}
foreach($item in Get-ChildItem -LiteralPath "$dir\app" -File -Recurse -Force){
    if($item.DirectoryName -ne "$dir\app" -or $item.Name -notmatch '\.dll$|^Briefcase\.Server\.(deps|runtimeconfig|staticwebassets\.endpoints)\.json$'){throw "Review unexpected output $($item.Name)"}
}
foreach($name in 'compose.yaml','initialize.yaml','restore.yaml','backup.sh','create-user.sql','prepare.sh','README.md'){
    $source=Join-Path "$PSScriptRoot\server" $name
    [IO.File]::WriteAllText((Join-Path $dir $name),[IO.File]::ReadAllText($source).Replace([string][char]13,''))
}
$manifest=foreach($item in Get-ChildItem $dir -File -Recurse){
    $relative=$item.FullName.Substring($dir.Length+1).Replace('\','/')
    "$((Get-FileHash -LiteralPath $item.FullName).Hash.ToLowerInvariant())  $relative"
}
[IO.File]::WriteAllLines("$dir\SHA256SUMS",$manifest)
[IO.Compression.ZipFile]::CreateFromDirectory($dir,"$dir.zip")
Write-Host "Packaged $dir.zip"
