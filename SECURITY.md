# Security policy

## Reporting a vulnerability

Please report security problems privately to **refection.engineer@gmail.com** with the subject `CopyLightRay security`. Include the version (shown in **About**), what you found and, if possible, how to reproduce it. Please don't open a public issue for security problems.

You'll get an answer as soon as possible; fixes are published as a new signed release and announced through the in-app update notice.

## How releases are protected

- Each release has `SHA256SUMS.txt` and `SHA256SUMS.txt.sig`, and the in-app update manifest `copylightray-update.json` with `copylightray-update.json.sig`.
- Signatures are RSA-3072 (PKCS#1 v1.5, SHA-256) made with the Refection Engineer release key. The private key is kept offline and is never stored in GitHub or any cloud drive.
- Public key: [`docs/release-signing-key.pub.pem`](docs/release-signing-key.pub.pem) — SHA-256 fingerprint of the DER-encoded key: `902811fa9589b66c3eca51a90a5e498c866a9c1467b1901c86fb6060efbf34e5`.
- The Windows app and the Mac script verify the manifest signature before showing any update notice, and only link to `https://github.com/refection/CopyLightRay/`.

## Supported versions

Only the latest release receives fixes.
