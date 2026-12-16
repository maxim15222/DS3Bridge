$ErrorActionPreference = 'SilentlyContinue'

# Stop the tray application so it releases the WinUSB interface before the
# driver package is removed.
Get-Process -Name DS3Bridge -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# Restore BthPS3's default mode (DsHidMini and other consumers expect RawPDO=0).
$bthParams = 'HKLM:\SYSTEM\CurrentControlSet\Services\BthPS3\Parameters'
if (Test-Path $bthParams) {
    Set-ItemProperty -Path $bthParams -Name RawPDO -Value 0 -Type DWord
}

# Remove the WinUSB driver package(s) installed for the DS3 controller.
$pnputilOutput = (& pnputil.exe /enum-drivers 2>&1 | Out-String)
$blocks = $pnputilOutput -split "(\r?\n){2,}"
foreach ($block in $blocks) {
    if ($block -match 'DS3Bridge' -and $block -match 'oem\d+\.inf') {
        & pnputil.exe /delete-driver $Matches[0] /uninstall /force | Out-Null
    }
}

# Remove the locally generated signing certificate from the machine stores.
$cerPath = Join-Path $PSScriptRoot 'ds3bridge.cer'
if (Test-Path $cerPath) {
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
    & certutil.exe -delstore Root $cert.Thumbprint | Out-Null
    & certutil.exe -delstore TrustedPublisher $cert.Thumbprint | Out-Null
}

# Let Windows re-bind the controller back to its inbox HID driver.
& pnputil.exe /scan-devices | Out-Null
