param(
    [string]$Destination = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Destination)) {
    $Destination = Join-Path $root 'installers'
}
New-Item -ItemType Directory -Force -Path $Destination | Out-Null

$files = @(
    @{
        Name = 'BthPS3-3.2.1.msi'
        Url  = 'https://github.com/nefarius/BthPS3/releases/download/setup-v3.2.1/Nefarius_BthPS3_Drivers_x64_arm64_v3.2.1.msi'
        Size = 12124160
    },
    @{
        Name = 'ViGEmBus-1.22.0.exe'
        Url  = 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe'
        Size = 6278576
    }
)

foreach ($file in $files) {
    $target = Join-Path $Destination $file.Name
    if (Test-Path -LiteralPath $target) {
        Write-Host "Already exists: $target"
        continue
    }

    Write-Host "Downloading $($file.Name)..."
    Invoke-WebRequest -Uri $file.Url -OutFile $target

    $actual = (Get-Item -LiteralPath $target).Length
    if ($actual -ne $file.Size) {
        Remove-Item -LiteralPath $target -Force
        throw "Unexpected size for $($file.Name): $actual, expected $($file.Size)."
    }
}

Write-Host 'Prerequisites are ready in:'
Write-Host "  $Destination"
