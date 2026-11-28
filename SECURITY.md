# Security Policy

## Reporting a Vulnerability
Please report security issues privately via GitHub Security Advisories for `ZerroDevs/CryoTweaks`.

## Threat Model Controls
- Requires Administrator elevation (`requireAdministrator`) for system HKLM, SCM service, and Program Files installation paths.
- Update packages require HTTPS from `github.com` / `githubusercontent.com`, SHA-256 digest matching, and ZipSlip path-traversal rejection.
- Leftover uninstaller deletion includes Sibling Publisher Guards and reversible Quarantine staging by default.
