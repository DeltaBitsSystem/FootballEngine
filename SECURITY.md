# Security policy

## Supported versions

During the `0.x` development series, security fixes are applied to `master` and included in the next `0.x` release.

| Version | Supported |
|---|---|
| Latest `0.x` release | Yes |
| Older `0.x` releases | No |

## Reporting a vulnerability

FootballEngine runs offline, loads local SQLite save databases, and imports user-created `.femod` packages. If you find a security issue (such as unsafe file extraction, path traversal in mod loading, or memory/native crash vulnerabilities), please do not open a public GitHub issue.

Report it privately through [GitHub Security Advisories](https://github.com/DeltaBitsSystem/FootballEngine/security/advisories/new) with:

* The affected release tag or commit hash.
* Steps to reproduce or a minimal sample file.
* The impact you observed.

We will acknowledge the report, confirm the reproduction, and coordinate a fix before public disclosure.
