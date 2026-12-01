# CopyLightRay privacy policy

*Last updated: December 2026 · Refection Engineer · refection.engineer@gmail.com*

CopyLightRay is a desktop program that runs on your own computer. It has **no servers, no accounts, no telemetry and no ads**. The author never receives your files, your file names, your credentials or any information about how you use the program.

## What the program does on the network

- **Copies you start.** Files travel directly between the places you choose (your disks, your network shares, your phone, your NAS, your cloud storage, another PC with CopyLightRay). Nothing passes through the author.
- **Update check (optional).** Once a day, if you allow it, the program downloads a small signed file from the project's GitHub releases (`github.com/refection/CopyLightRay`) to see if there is a new version. GitHub may log that request as for any web download. No personal data is sent.
- **Discovery.** On your local network (or your private Tailscale network), the program announces the folder you choose to share and the PC name, so that your other PC can find it. Nothing is sent to the internet.

## Google Drive

When you connect Google Drive, CopyLightRay asks Google for permission through Google's own sign-in page; the program never sees your Google password.

- **Scope.** By default CopyLightRay requests `https://www.googleapis.com/auth/drive.file`: it can only see and manage the files and folders that CopyLightRay itself created or uploaded. If you choose *My whole Google Drive*, it requests `https://www.googleapis.com/auth/drive` to read and write the files you ask it to copy or sync.
- **Use of the data.** Google user data is used only to perform the copy, backup, sync, move or verify operations you start, on your own computer. It is not sent to the author or to anyone else, not sold, not used for advertising, and not used to train any model.
- **Storage.** The access token is stored only on your computer, in your rclone configuration file. File contents are transferred directly between your computer and Google.
- **Removing access.** Delete the connection in CopyLightRay, and/or remove CopyLightRay at <https://myaccount.google.com/connections>.

CopyLightRay's use and transfer of information received from Google APIs adheres to the [Google API Services User Data Policy](https://developers.google.com/terms/api-services-user-data-policy), including the Limited Use requirements.

## Data stored on your computer

Logs, reports, saved tasks (`Documents\CopyLightRay`), linked PCs (their public keys and folder names) and your connections (rclone configuration) stay on your computer. You can delete them at any time.

## Contact

Questions about this policy: **refection.engineer@gmail.com**.
