COPYLIGHTRAY 2.34 FOR MAC
=====================
Copy, back up and sync at the speed of your network · USB · LAN · FTP · Cloud
Created by: Nicolas el Grande (Refection Engineer)
Contact: refection.engineer@gmail.com

The same menu as the console menu of CopyLightRay.exe for Windows: choose the
operation, then the settings (default or guided) and finally the source and
destination. Includes two-way Sync. (Discovery, to connect two PCs on the same
network with a code, is in the Windows version.)

OPENING IT
----------
1. Unzip the file (double-click). You get the CopyLightRay-mac folder.
2. Double-click CopyLightRay.command. Terminal opens and asks for your Mac
   password (administrator mode; it is not shown while you type).
   CopyLightRay-es.command is the Spanish version (menu option 16 switches language).

If macOS says it "can't be opened because it is from an unidentified developer":
   System Settings > Privacy & Security > scroll down to the CopyLightRay.command
   notice > "Open Anyway".
Or, from Terminal:
   bash ~/Downloads/CopyLightRay-mac/CopyLightRay.command

FIRST TIME
----------
- You will be asked to accept the legal notice (LEGAL-NOTICE.txt).
- If the Mac has no rclone, the menu offers to download the official one
  (version 1.75.2, about 25 MB, from downloads.rclone.org) and verifies it with
  the published checksum. It is stored in ~/Library/Application Support/CopyLightRay/.
  Offline: put an "rclone" binary for Mac next to CopyLightRay.command.

TWO-WAY SYNC
------------
Keeps both folders identical: changes on each side go to the other.
The first time with a pair of folders both sides are merged without deleting
anything (it asks which version stays if a file differs on both sides).
If a file changed on both sides, the newest wins and the other is kept as
file.conflict1. It never deletes more than half of the files at once (safety).

FILE PERMISSIONS
----------------
If rclone says "Operation not permitted" when reading Desktop, Documents,
Downloads or an external disk: System Settings > Privacy & Security >
Full Disk Access > enable Terminal. Being administrator is not enough for that.

LICENSES AND LEGAL NOTICE
-------------------------
CopyLightRay: MIT license (c) 2026 Refection Engineer (LICENSE file).
Provided "as is", without warranty. No liability for misuse or data loss:
see LEGAL-NOTICE.txt. Uses rclone (https://rclone.org), MIT license
(rclone-COPYING.txt). Menu option 14, or: bash CopyLightRay.command --licencias
