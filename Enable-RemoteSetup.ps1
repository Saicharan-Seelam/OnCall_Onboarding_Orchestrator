# Run on the target server (Application / RabbitMQ VM) in an elevated PowerShell prompt.
# Enables PowerShell remoting over HTTPS with a self-signed certificate,
# so the OnCall Onboarding Orchestrator can connect from a machine outside the server's domain.
# Use -Port when the client's network blocks the default 5986, e.g. .\Enable-RemoteSetup.ps1 -Port 10443
param([int]$Port = 5986)
$ErrorActionPreference = "Stop"

Enable-PSRemoting -Force -SkipNetworkProfileCheck

$dnsNames = @($env:COMPUTERNAME) + @(Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -ne "127.0.0.1" } | ForEach-Object IPAddress)
$cert = New-SelfSignedCertificate -DnsName $dnsNames -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(2)

Get-ChildItem WSMan:\localhost\Listener | Where-Object { $_.Keys -contains "Transport=HTTPS" } | Remove-Item -Recurse -Force
New-Item -Path WSMan:\localhost\Listener -Transport HTTPS -Address * -CertificateThumbPrint $cert.Thumbprint -Port $Port -Force | Out-Null

$ruleName = "WinRM-HTTPS-In-$Port"
if (-not (Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -Name $ruleName -DisplayName "Windows Remote Management (HTTPS-In, port $Port)" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
}

# Lets local administrator accounts (e.g. VMNAME\adminuser) get full admin rights over remoting.
New-ItemProperty -Path HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System -Name LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null

Write-Host "HTTPS remoting enabled on port $Port (certificate $($cert.Thumbprint))." -ForegroundColor Green
Write-Host "For an Azure VM, also allow inbound TCP $Port from your IP in the VM's network security group."
