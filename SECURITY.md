# Security Policy

## Reporting a vulnerability

Do not open a public GitHub issue or pull request for a security vulnerability.

Report vulnerabilities privately through GitHub private vulnerability reporting
for this repository: [Report a vulnerability](https://github.com/alastairlundy/ReleaseGen/security/advisories/new).

Include the following information in the report:

- the affected ReleaseGen version
- the operating system and .NET SDK version
- steps to reproduce the issue, or a proof of concept
- the impact of the issue

Remove API keys and other secrets from any logs before you send them.

## Supported versions

Security fixes are released only for the last two minor releases.

| Version   | Supported |
|-----------|-----------|
| 0.5.x     | Yes       |
| 0.4.x     | Yes       |
| < 0.4.x   | No        |

Versions before 0.4.x are unsupported and receive no security fixes.

## How reports are handled

The maintainer will acknowledge a report within 2–3 business days and
will send status updates while the report remains open.

No specific fix timeline is promised. Fixes are released on a best-effort basis.
Reports are triaged by severity and in submission order.

## Disclosure

Please keep report details private until a fix is published. Then the maintainer
will publish a GitHub Security Advisory that describes the fix and credits the
reporter, unless the reporter asks to remain anonymous. A CVE identifier will be
requested for the advisory.

## Scope

### In scope

Report vulnerabilities in the following areas:

- Manifest parsing or validation failures that lead to unexpected command
  execution
- Archive paths that write outside the `release/` directory
- `releasegen` output, including `--verbose` and `--dry-run` output, that exposes
  NuGet API keys
- Test gate bypasses that allow publish to proceed after a declared test stage
  fails
- The workflows that build and publish ReleaseGen

### Out of scope

Do not report the following issues as vulnerabilities in ReleaseGen:

- issues that require an already-compromised build machine
- issues that require write access to the affected user's own Manifest
- NuGet API keys that a user has leaked in their own repository or logs
- denial-of-service and social-engineering reports
- vulnerabilities in third-party dependencies

Report a vulnerability in a third-party dependency to that dependency's
maintainer. ReleaseGen will update any affected dependency it ships.
