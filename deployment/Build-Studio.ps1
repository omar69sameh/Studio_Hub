# Build the production payload only. No ClickOnce publication or machine configuration.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output,[Parameter(Mandatory)][string]$ServerZip)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..").Path
$target=[IO.Path]::GetFullPath($Output)
$zip=(Resolve-Path -LiteralPath $ServerZip).Path
if((Test-Path -LiteralPath $target) -or $target.StartsWith("$repo\StudioHub\",[StringComparison]::OrdinalIgnoreCase)){
    throw 'Choose a new directory outside StudioHub.'
}
$empty=[IO.Directory]::CreateTempSubdirectory('Briefcase-empty-')
try {
    $project="$repo\StudioHub\StudioHub.csproj"
    $options=@('-p:BriefcaseStudio=true','-p:BaseIntermediateOutputPath=obj\StudioRelease\','-p:BaseOutputPath=bin\StudioStaging\')
    dotnet restore $project -p:RuntimeIdentifier=win-x64 -p:SelfContained=false @options --source $empty.FullName -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'Offline restore failed. Prepare the approved local package cache first.'}
    dotnet publish $project -c Release --no-restore -r win-x64 --no-self-contained @options -p:PublishDir="$target/" -o $target
    if($LASTEXITCODE){throw 'Studio build failed.'}
    & "$PSScriptRoot\Test-Release.ps1" -Client $target -ServerZip $zip
} finally { $empty.Delete() }
