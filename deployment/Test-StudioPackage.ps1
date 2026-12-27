#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Manifest,
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][Security.Cryptography.X509Certificates.X509Certificate2]$Certificate,
    [string]$ServerZip
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security.Cryptography.Xml
# VS ClickOnce uses the legacy xmldsig namespace for its SHA256 algorithm IDs.
if(!('BriefcaseRsaSha256' -as [type])){
    Add-Type -TypeDefinition @"
using System.Security.Cryptography;
public sealed class BriefcaseRsaSha256 : SignatureDescription {
    public BriefcaseRsaSha256() { KeyAlgorithm = typeof(RSA).AssemblyQualifiedName; }
    public override HashAlgorithm CreateDigest() => SHA256.Create();
    public override AsymmetricSignatureDeformatter CreateDeformatter(AsymmetricAlgorithm key) {
        var verifier = new RSAPKCS1SignatureDeformatter(key);
        verifier.SetHashAlgorithm("SHA256");
        return verifier;
    }
}
public sealed class BriefcaseSha256 : SHA256 {
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    public override void Initialize() => hash.GetHashAndReset();
    protected override void HashCore(byte[] b,int offset,int count) => hash.AppendData(b,offset,count);
    protected override byte[] HashFinal() => hash.GetHashAndReset();
    protected override void Dispose(bool disposing) { if(disposing) hash.Dispose(); base.Dispose(disposing); }
}
"@
    [Security.Cryptography.CryptoConfig]::AddAlgorithm([BriefcaseRsaSha256],'http://www.w3.org/2000/09/xmldsig#rsa-sha256')
    [Security.Cryptography.CryptoConfig]::AddAlgorithm([BriefcaseSha256],'http://www.w3.org/2000/09/xmldsig#sha256')
}
function Read-SignedManifest([string]$path){
    $doc=[xml]::new()
    $doc.PreserveWhitespace=$true
    $doc.XmlResolver=$null
    $doc.Load($path)
    $signature=$doc.SelectSingleNode("/*/*[local-name()='Signature']")
    if(!$signature){throw 'Unsigned ClickOnce manifest.'}
    $signed=[Security.Cryptography.Xml.SignedXml]::new($doc)
    $signed.LoadXml($signature)
    if($signed.SignedInfo.References.Count -ne 1 -or $signed.SignedInfo.References[0].Uri -ne '' -or
        !$signed.CheckSignature($Certificate,$true)){throw 'Invalid ClickOnce signature.'}
    $license=[xml]::new()
    $license.PreserveWhitespace=$true
    $license.XmlResolver=$null
    $license.LoadXml($signature.KeyInfo.RelData.license.OuterXml)
    $auth=[Security.Cryptography.Xml.SignedXml]::new($license)
    $auth.LoadXml($license.license.issuer.Signature)
    $hash=$signed.SignedInfo.References[0].DigestValue.Clone()
    [array]::Reverse($hash)
    if(!$auth.CheckSignature($Certificate,$true) -or [Convert]::ToHexString($hash) -ne $license.license.grant.ManifestInformation.Hash){throw 'Invalid publisher signature.'}
    $leaf=$signature.SelectSingleNode(".//*[local-name()='X509Certificate']")
    if(!$leaf -or [Convert]::ToBase64String($Certificate.RawData) -cne ($leaf.InnerText -replace '\s','')){throw 'Unexpected publisher.'}
    if($doc.assembly.assemblyIdentity.version -ne "$Version"){throw 'Unexpected release version.'}
    return $doc
}
$xml=Read-SignedManifest $Manifest
$d=$xml.assembly.deployment
if($d.deploymentProvider.codebase -cne ($Feed+'StudioHub.application') -or $d.install -ne 'true' -or
    $d.mapFileExtensions -ne 'true' -or !$d.SelectSingleNode("@*[local-name()='createDesktopShortcut' and .='true']") -or
    $xml.assembly.description.product -ne 'Briefcase'){throw 'Unexpected provider, shortcut or product.'}
$ref=$xml.SelectSingleNode("//*[local-name()='dependentAssembly' and @dependencyType='install']")
$folder="Application Files\StudioHub_$($Version.ToString().Replace('.','_'))"
if($ref.codebase -cne "$folder\StudioHub.dll.manifest"){throw "Unexpected target $($ref.codebase)"}
$appPath=Join-Path (Split-Path $Manifest) $ref.codebase
$app=Read-SignedManifest $appPath
$dir=Split-Path $appPath
$expected=@{}
foreach($node in $app.SelectNodes("//*[local-name()='file' or (local-name()='dependentAssembly' and @dependencyType='install')]")){
    $name=if($node.LocalName -eq 'file'){$node.GetAttribute('name')}else{$node.GetAttribute('codebase')}
    if($name -match '(^[\\/]|:|(^|[\\/])\.\.?([\\/]|$))' -or !$name){throw 'Invalid payload path.'}
    $expected.Add("$name.deploy".Replace('/','\'),$true)
}
foreach($item in Get-ChildItem -LiteralPath $dir -Recurse -File -Force){
    if($item.FullName -ne $appPath -and !$expected.ContainsKey([IO.Path]::GetRelativePath($dir,$item.FullName))){throw "Unlisted file $($item.Name)"}
}
& "$PSScriptRoot\Test-PilotPackage.ps1" -Manifest $Manifest
foreach($name in 'Launcher.exe','StudioHub.exe','StudioHub.dll','StudioHub.runtimeconfig.json','StudioHub.deps.json','pdfium.dll','libSkiaSharp.dll','ThirdPartyNotices\PDFium.txt'){
    if(!$expected.ContainsKey("$name.deploy")){throw "Missing $name"}
}
foreach($exe in 'Launcher.exe','StudioHub.exe'){
    $signature=Get-AuthenticodeSignature -LiteralPath "$dir\$exe.deploy"
    if($signature.SignerCertificate.Thumbprint -ne $Certificate.Thumbprint -or
        ($signature.Status -ne 'Valid' -and $Feed -cne 'https://briefcase.invalid/install/')){throw "Invalid signature on $exe"}
}
$info=(Get-Item -LiteralPath "$dir\StudioHub.exe.deploy").VersionInfo
if($info.FileVersion -ne "$Version" -or $info.ProductName -ne 'Briefcase'){throw 'Wrong desktop version.'}
if($ServerZip){
    $raw=Join-Path (Split-Path $Manifest) 'validation'
    foreach($file in $expected.Keys){
        $dest=Join-Path $raw ([IO.Path]::ChangeExtension($file,$null))
        [void][IO.Directory]::CreateDirectory((Split-Path $dest))
        [IO.File]::Copy("$dir\$file",$dest)
    }
    & "$PSScriptRoot\Test-Release.ps1" -Client $raw -ServerZip $ServerZip
}
