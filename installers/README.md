# Prerequisites for building the installer

These third-party installers are intentionally not committed to the repository,
because they are binary redistributions of external projects. The installer
script expects the following exact filenames in this directory:

| Local filename | Official release asset |
|---|---|
| `BthPS3-3.2.1.msi` | [Nefarius_BthPS3_Drivers_x64_arm64_v3.2.1.msi](https://github.com/nefarius/BthPS3/releases/download/setup-v3.2.1/Nefarius_BthPS3_Drivers_x64_arm64_v3.2.1.msi) |
| `ViGEmBus-1.22.0.exe` | [ViGEmBus_1.22.0_x64_x86_arm64.exe](https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe) |

From the repository root run:

```powershell
.\scripts\fetch-prerequisites.ps1
```

The script downloads the official assets and saves them under the local names
used by `installer/DS3Bridge.iss`.

License texts are in `installer/licenses`.
