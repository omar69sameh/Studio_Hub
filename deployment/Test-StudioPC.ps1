# Read-only checks, Windows PowerShell 5.1 or later. Run in the intended employee profile.
[CmdletBinding()]
param([ValidatePattern('^[a-fA-F0-9]{40}$')][string]$Thumbprint)
$ErrorActionPreference='Stop'
if(![Environment]::Is64BitProcess){throw 'Open 64-bit PowerShell.'}
$runtime=Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App'
$desktop=Get-ChildItem -LiteralPath $runtime -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^8\.0\.\d+$' -and (Test-Path -LiteralPath "$($_.FullName)\PresentationFramework.dll") }
$webview=foreach($key in 'HKLM:\Software\WOW6432Node\Microsoft\EdgeUpdate\Clients','HKCU:\Software\Microsoft\EdgeUpdate\Clients'){
    Get-ChildItem -LiteralPath $key -ErrorAction SilentlyContinue | Get-ItemProperty |
        Where-Object { $_.name -eq 'Microsoft Edge WebView2 Runtime' -and $_.pv -and $_.pv -ne '0.0.0.0' }
}
$address=[Microsoft.Win32.Registry]::GetValue('HKEY_LOCAL_MACHINE\SOFTWARE\Briefcase','SharedService',$null)
$uri=$null
$configured=$address -is [string] -and [uri]::TryCreate($address,[UriKind]::Absolute,[ref]$uri) -and
    $uri.Scheme -eq 'https' -and !$uri.UserInfo -and !$uri.Query -and !$uri.Fragment -and
    $uri.AbsolutePath -eq '/' -and $uri.Host -and !$uri.IsLoopback
$publisher=$false
if($Thumbprint){
    foreach($store in 'LocalMachine','CurrentUser'){
        $cert=Get-Item -LiteralPath "Cert:\$store\TrustedPublisher\$Thumbprint" -ErrorAction SilentlyContinue
        if($cert -and $cert.NotBefore -le (Get-Date) -and $cert.NotAfter -gt (Get-Date) -and
            ($cert.Extensions | Where-Object {$_.Oid.Value -eq '2.5.29.37'}).EnhancedKeyUsages.Value -contains '1.3.6.1.5.5.7.3.3'){$publisher=$true}
    }
}
$checks=[ordered]@{
    'Windows x64'=($env:PROCESSOR_ARCHITECTURE -eq 'AMD64')
    '.NET 8 Desktop x64'=[bool]$desktop
    'WebView2 Runtime'=[bool]$webview
    'ClickOnce handler library'=(Test-Path -LiteralPath "$env:windir\System32\dfshim.dll")
    'Managed HTTPS service address'=$configured
    'Expected publisher in Trusted Publishers'=$publisher
}
foreach($name in $checks.Keys){
    if($checks[$name]){Write-Output "OK    $name"}
    elseif(!$Thumbprint -and $name -like 'Expected*'){Write-Output 'CHECK Supply the approved publisher thumbprint to verify enrollment.'}
    else{Write-Output "CHECK $name"}
}
if($checks.Values -contains $false){throw 'Studio prerequisites incomplete. Ask IT to review CHECK items.'}
