param(
    [string]$LogPath = ''
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($LogPath)) {
    $LogPath = Join-Path $env:LOCALAPPDATA 'DS3Bridge\logs\bthps3-config.log'
}

$logDir = Split-Path -Parent $LogPath
if (-not [string]::IsNullOrWhiteSpace($logDir)) {
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
}

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $LogPath -Encoding UTF8 -Value ("{0} {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message)
}

$subKey = 'SYSTEM\CurrentControlSet\Services\BthPS3\Parameters'
$baselineNames = @(
    'PLAYSTATION(R)3 Controller',
    'PLAYSTATION(R)3Conteroller-PANHAI',
    'PS(R) Ga`epad',
    'PS3 GamePad',
    'PS(R) Gamepad',
    'PLAYSTATION(3)Conteroller',
    'PLAYSTATION(R)3Conteroller-ghic',
    'PLAYSTATION(R)3Controller-ghic',
    'Sony PLAYSTATION(R)3 Controller',
    'PS3 Wireless Controller',
    'SHANWAN PS3 GamePad',
    'ShanWan PS3 GamePad',
    'ShanWan PS3 Gamepad',
    'Sony PS3 GamePad'
)

try {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($subKey, $true)
    if ($null -eq $key) {
        throw "BthPS3 parameters key not found: HKLM\$subKey"
    }

    try {
        # Raw PDO is the transport DS3Bridge uses for Bluetooth controllers.
        $key.SetValue('RawPDO', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue('AdminOnlyPDO', 0, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue('ExclusivePDO', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue('IsSIXAXISSupported', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue('AutoEnableFilter', 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        # Keep the profile filter enabled after the controller's Bluetooth link drops.
        $key.SetValue('AutoDisableFilter', 0, [Microsoft.Win32.RegistryValueKind]::DWord)

        $existing = $key.GetValue('SIXAXISSupportedNames')
        $currentNames = @()
        if ($null -ne $existing) {
            if ($existing -is [string[]]) {
                $currentNames = @($existing)
            }
            else {
                $currentNames = @([string]$existing)
            }
        }

        # REG_MULTI_SZ can contain an empty entry; BthPS3 then does not match some
        # controllers. Rebuild the list without empty or duplicate entries.
        $names = New-Object 'System.Collections.Generic.List[string]'
        foreach ($name in $currentNames) {
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $trimmed = $name.Trim()
            if (-not $names.Contains($trimmed)) { $names.Add($trimmed) }
        }
        foreach ($name in $baselineNames) {
            if (-not $names.Contains($name)) { $names.Add($name) }
        }

        $key.SetValue('SIXAXISSupportedNames', [string[]]$names.ToArray(),
            [Microsoft.Win32.RegistryValueKind]::MultiString)

        $verify = $key.GetValue('SIXAXISSupportedNames')
        $verifyNames = if ($verify -is [string[]]) { @($verify) } else { @([string]$verify) }
        $emptyCount = @($verifyNames | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count
        if ($emptyCount -ne 0) {
            throw "SIXAXISSupportedNames still contains $emptyCount empty entries"
        }

        Write-Log "BthPS3 parameters updated. Names: $($verifyNames.Count), empty: $emptyCount"
        foreach ($name in $verifyNames) {
            Write-Log "  name: $name"
        }
        Write-Log "AutoDisableFilter=$($key.GetValue('AutoDisableFilter')) AutoEnableFilter=$($key.GetValue('AutoEnableFilter')) RawPDO=$($key.GetValue('RawPDO'))"
    }
    finally {
        $key.Close()
    }
}
catch {
    try {
        Write-Log "ERROR: $($_.Exception.Message)"
    }
    catch { }
    exit 1
}
