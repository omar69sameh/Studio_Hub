#requires -Version 7.2
param([Parameter(Mandatory)][string]$ServerZip)
$ErrorActionPreference='Stop'
$id=[guid]::NewGuid().ToString('N')
$root=Join-Path ([IO.Path]::GetTempPath()) "Briefcase-Rehearsal-$id"
Write-Host $root
$subject="CN=Briefcase Rehearsal $id"
$cert=New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -Provider 'Microsoft Enhanced RSA and AES Cryptographic Provider' -KeySpec Signature -KeyAlgorithm RSA -HashAlgorithm SHA256 -KeyLength 2048 -NotAfter (Get-Date).AddDays(2)
try{
    $publish=@{Channel=$root;Feed='https://briefcase.invalid/install/';ServerZip=$ServerZip;Thumbprint=$cert.Thumbprint;Rehearsal=$true}
    & "$PSScriptRoot\Publish-Studio.ps1" @publish -Version 1.0.0.1
    $entry="$root\public\StudioHub.application"
    $old=(Get-FileHash -LiteralPath $entry).Hash
    & "$PSScriptRoot\Publish-Studio.ps1" @publish -Version 1.0.0.2
    if($old -ne (Get-FileHash "$root\previous.application").Hash){throw 'Lost previous manifest'}
    $check=@{Feed=$publish.Feed;Certificate=$cert}
    & "$PSScriptRoot\Test-StudioPackage.ps1" @check -Manifest $entry -Version 1.0.0.2
    Copy-Item "$root\previous.application" "$root\public\previous.tmp"
    & "$PSScriptRoot\Test-StudioPackage.ps1" @check -Manifest "$root\public\previous.tmp" -Version 1.0.0.1
    if((Select-String -LiteralPath "$root\public\index.html" -SimpleMatch './StudioHub.application').Count -ne 1){throw 'Invalid install link'}
    $hash=(Get-FileHash -LiteralPath $entry).Hash
    function Expect-Rejection([scriptblock]$test,[string]$message){
        try{& $test}catch{
            if($_.Exception.Message -notlike "*$message*"){throw}
            Write-Host "PASS: blocked $message"
            return
        }
        throw "Expected rejection for $message"
    }
    $production=$publish.Clone()
    $production.Remove('Rehearsal')
    Expect-Rejection {& "$PSScriptRoot\Publish-Studio.ps1" @production -Version 1.0.0.3} 'Production needs'
    $http=$publish.Clone()
    $http.Feed='http://briefcase.invalid/install/'
    Expect-Rejection {& "$PSScriptRoot\Publish-Studio.ps1" @http -Version 1.0.0.3} 'HTTPS folder'
    foreach($version in '1.0.0.1','1.0.0.2'){
        Expect-Rejection {& "$PSScriptRoot\Publish-Studio.ps1" @publish -Version $version} 'higher version'
    }
    Expect-Rejection {& "$PSScriptRoot\Test-StudioPackage.ps1" -Feed 'https://other.invalid/' -Certificate $cert -Manifest $entry -Version 1.0.0.2} 'Unexpected provider'
    $bad="$root\public\changed.tmp"
    [IO.File]::WriteAllText($bad,[IO.File]::ReadAllText($entry).Replace('briefcase.invalid','other.invalid'))
    Expect-Rejection {& "$PSScriptRoot\Test-StudioPackage.ps1" @check -Manifest $bad -Version 1.0.0.2} 'Invalid ClickOnce signature'
    $file="$root\public\Application Files\StudioHub_1_0_0_2\StudioHub.dll.deploy"
    $bytes=[IO.File]::ReadAllBytes($file)
    $bytes[0]=$bytes[0] -bxor 1
    [IO.File]::WriteAllBytes($file,$bytes)
    try{
        Expect-Rejection {& "$PSScriptRoot\Publish-Studio.ps1" @publish -Version 1.0.0.3} 'Hash mismatch'
    }finally{
        $bytes[0]=$bytes[0] -bxor 1
        [IO.File]::WriteAllBytes($file,$bytes)
    }
    if($hash -ne (Get-FileHash -LiteralPath $entry).Hash){throw 'Rejected release changed the active manifest'}
    Write-Host 'PASS: isolated initial release, mandatory upgrade and retained version'
}finally{
    if($cert -and $cert.Subject -eq $subject){Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey}
}
