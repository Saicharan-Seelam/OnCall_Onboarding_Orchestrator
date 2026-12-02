$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$payload = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::In.ReadToEnd().Trim())) | ConvertFrom-Json
$body = [ScriptBlock]::Create($payload.Body)
try {
    if ($payload.Local) {
        & $body $payload.Params *>&1 | Out-String -Stream -Width 300
    } else {
        $opt = @{ ComputerName = $payload.Computer; ErrorAction = 'Stop' }
        if ($payload.User) { $opt.Credential = New-Object System.Management.Automation.PSCredential($payload.User, (ConvertTo-SecureString ([string]$payload.Password) -AsPlainText -Force)) }
        # HTTPS (5986) works with non-domain machines without TrustedHosts; VM certificates are typically self-signed.
        if ($payload.UseSsl) { $opt.UseSSL = $true; $opt.SessionOption = New-PSSessionOption -SkipCACheck -SkipCNCheck -SkipRevocationCheck }
        # Over HTTP, a client that is not domain-joined (e.g. Entra ID-joined) can still use Kerberos with explicit credentials.
        elseif ($payload.User) { $opt.Authentication = 'Kerberos' }
        if ($payload.Port) { $opt.Port = [int]$payload.Port }
        Invoke-Command @opt -ScriptBlock $body -ArgumentList $payload.Params *>&1 | Out-String -Stream -Width 300
    }
} catch {
    Write-Output "__STEP_FAILED__ $($_.Exception.Message)"
    exit 1
}