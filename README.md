<p align="center">
  <img src="docs/img/logo.png" width="96" alt="CopyLightRay logo">
</p>

<h1 align="center">CopyLightRay</h1>

<p align="center">
  <b>Copy, back up and sync at the speed of your network</b><br>
  USB · LAN · FTP · Cloud — a clear, safe Windows app powered by <a href="https://rclone.org">rclone</a>
</p>

<p align="center">
  <a href="https://github.com/refection/CopyLightRay/releases/latest"><b>⬇ Download the latest version</b></a> ·
  <a href="https://github.com/refection/CopyLightRay/releases/latest/download/CopyLightRay-User-Guide.pdf">User guide (PDF)</a> ·
  <a href="#verify-your-download">Verify your download</a>
</p>

<p align="center"><img src="docs/img/01-main-window.png" width="900" alt="CopyLightRay main window"></p>

## Why

CopyLightRay was born from a real need: backing up a whole phone (≈128 GB) to a PC over 5 GHz Wi-Fi in about an hour, without a cable. It puts the proven open-source copy engine **rclone** behind a window with safety checks, live progress, pause and resume — so anyone can use it.

## Features

- **Six operations** — Copy, Backup with history (old versions kept in `_versiones`), Clone (mirror), **two-way Sync**, Move and Verify.
- **Anywhere to anywhere** — disks, USB drives, network shares, FTP/SFTP (including phones), NAS (SMB), WebDAV and 60+ cloud services (S3, Google Drive, OneDrive, Dropbox…). A form is generated for every rclone backend.
- **Google Drive with one button** — sign in in the browser, no console. With *only what CopyLightRay uploads* access it can't see the rest of your Drive.
- **My tasks** — save a task with a name and repeat it with one click; the last 8 runs stay under *Recent*.
- **Discovery** — connect two PCs on the same network with an 8-character code. No shared folders, accounts or setup. Encrypted (SFTP), verified against impostors. With **Remember this PC** the code is typed only once, and saved tasks reconnect by themselves.
- **Over the internet** — with [Tailscale](https://tailscale.com) (free) two PCs in different homes connect as if they were on the same network, encrypted end to end.
- **Safe by default** — read/write/free-space checks before starting, dry run, confirmation before anything that deletes, safety stop when a sync would delete more than half of one side.
- **Pause, cancel and resume after a power cut** — what was already copied is never copied again.
- **Save any task as a `.bat`** to repeat it with a double-click.
- **English and Spanish**, tooltips on every control, PDF user guide.
- **Signed update notices** — once a day (if you allow it) the app checks GitHub for a new version. Nothing is installed automatically.
- **Mac** — the same operations in a Terminal menu (`CopyLightRay-mac.zip`).

| | |
|---|---|
| <img src="docs/img/02-copy-in-progress.png" alt="Copy in progress"> | <img src="docs/img/04-two-way-sync-finished.png" alt="Two-way sync"> |
| <img src="docs/img/10-discovery-share.png" alt="Discovery: sharing a folder"> | <img src="docs/img/11-discovery-connect.png" alt="Discovery: connecting"> |

## Install

**Windows 10/11 (64-bit).** Download `CopyLightRay.exe` from [Releases](https://github.com/refection/CopyLightRay/releases/latest) and run it — there is no installer and nothing else to install (rclone is inside). It asks for administrator rights. Because the executable is not code-signed yet, Windows SmartScreen may show *"Windows protected your PC"*: click **More info → Run anyway** after [verifying the download](#verify-your-download).

**macOS.** Download `CopyLightRay-mac.zip`, unzip it and double-click `CopyLightRay.command`. See the README inside the zip.

The [user guide](https://github.com/refection/CopyLightRay/releases/latest/download/CopyLightRay-User-Guide.pdf) explains every screen and option.

## Verify your download

Every release includes `SHA256SUMS.txt` and a signature `SHA256SUMS.txt.sig` made with the Refection Engineer release key. The public key is in this repository: [`docs/release-signing-key.pub.pem`](docs/release-signing-key.pub.pem) (RSA-3072, SHA-256 fingerprint of the DER key: `902811fa9589b66c3eca51a90a5e498c866a9c1467b1901c86fb6060efbf34e5`).

```powershell
# 1. The file you downloaded matches the published hash
Get-FileHash .\CopyLightRay.exe -Algorithm SHA256
Get-Content .\SHA256SUMS.txt

# 2. The list of hashes was signed by Refection Engineer (needs OpenSSL, included with Git for Windows)
openssl dgst -sha256 -verify release-signing-key.pub.pem -signature SHA256SUMS.txt.sig SHA256SUMS.txt
# -> Verified OK
```

## Security

- **Updates.** The app downloads `copylightray-update.json` and its signature from the latest release and only trusts it if the RSA signature is valid for the public key built into the program. The private key is kept offline, outside GitHub, so even someone with access to this account could not announce a fake version. The app only opens the official release page; it never downloads or runs anything by itself.
- **Discovery.** Each PC has its own SFTP server key. The LAN announcement carries that key and a proof derived from the one-time code (PBKDF2-SHA1, 200,000 iterations + HMAC-SHA256), so a PC that does not know the code cannot pass itself off as another. The client checks the proof before connecting and then pins the exact key (`host_keys`), so the password is never sent to an impostor. **Linked PCs** get in with their own RSA key (like SSH), only to the folder they were linked to and only while it is shared; the link request is signed with the code, and a linked PC is recognized by its server key, never by its name. Read-only shares refuse writes and deletes; sharing stops after 10 failed attempts. Windows Firewall rules are limited to the app's own programs, ports 47100–47120 and the local subnet (plus the private Tailscale range 100.64.0.0/10 when Tailscale is installed), require confirmation on public networks, and are removed when the window or the program closes (leftovers from a crash are removed at the next start).
- **Google Drive.** CopyLightRay uses its own Google OAuth client and, by default, the `drive.file` scope: it can only see files it created. The token stays in your rclone configuration on your PC; files go directly between your PC and Google.
- **Privacy.** No telemetry, no accounts, no ads. The only network request the app makes on its own is the optional daily update check. See [PRIVACY.md](PRIVACY.md).

Found a security problem? Please write to **refection.engineer@gmail.com** — see [SECURITY.md](SECURITY.md).

## Build from source

Requirements: Windows with .NET Framework 4.x (the C# compiler `csc.exe` ships with it), Python 3 (only for the Mac zip) and rclone.

1. Download **rclone v1.75.2 for Windows amd64** from <https://downloads.rclone.org/v1.75.2/rclone-v1.75.2-windows-amd64.zip> and put `rclone.exe` in `vendor\` (expected SHA-256: `41eab3e118d264920b62c3327966c5ece0dc4dd715ee617d9e30450d8ead95a4`).
2. `.\build.ps1` → `dist\CopyLightRay.exe` (`.\build.ps1 -Test` builds a test version that doesn't ask for administrator rights).
3. `python -I build-mac.py` → `dist\CopyLightRay-mac.zip`.
4. `.\docs\build-guide.ps1` → `dist\CopyLightRay-User-Guide.pdf` and a self-contained `dist\CopyLightRay-User-Guide.html` (images embedded) from `docs\CopyLightRay-User-Guide.html`.

`release.ps1` builds a signed release; it needs the private release key, which is not in this repository.

## License and credits

CopyLightRay is free software under the [MIT License](LICENSE) — © 2026 Refection Engineer. Created by **Nicolas el Grande** (Refection Engineer) · refection.engineer@gmail.com.

It includes [rclone](https://rclone.org) v1.75.2 by Nick Craig-Wood and contributors, MIT License ([licencias/rclone-COPYING.txt](licencias/rclone-COPYING.txt)). CopyLightRay is not affiliated with or endorsed by the rclone project.

**Disclaimer.** The software is provided "as is", without warranty of any kind. Clone, Move, Sync and Backup can modify or delete files: keep backups and try *Dry run* first. See [LEGAL-NOTICE.txt](licencias/LEGAL-NOTICE.txt).

If CopyLightRay saved you time, you can support the project from the **Support ☕** button inside the app. It is free and will stay free.
