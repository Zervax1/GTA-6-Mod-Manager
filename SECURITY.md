# Security policy

GTA 6 Mod Manager downloads files from the internet, unpacks archives and can run mod installers, so
security problems are taken seriously.

## Supported versions

Only the latest release gets security fixes. The app can update itself (Settings, at the top).

## Reporting a vulnerability

Please **don't open a public issue** for a security problem. Report it privately instead:

1. Go to the repository's **Security** tab.
2. Choose **Report a vulnerability**.

Include what's affected, how to reproduce it, and what an attacker could do with it. A proof of
concept helps, but please don't test against other people's computers or repositories.

You'll get a reply within a week. Once a fix is released, the report is published as a security
advisory, with credit to you unless you'd rather stay anonymous.

## In scope

- Writing, reading or deleting files outside the folders the manager is meant to use (path
  traversal through archives, file names, renames, config files or catalogue data).
- Running a program without the user agreeing to it.
- Installing an app update that wasn't published in this repository's releases, or whose checksum
  doesn't match.
- Opening local files or programs through links from the catalogue or a README.
- Leaking data between user accounts on the same machine.

## Out of scope

- Mods, mod installers and the VISE install script. They're other people's programs and run with
  your permissions once you agree to run them. Report problems in a mod to its author.
- Windows SmartScreen warnings: the builds aren't code-signed.
- Problems that need an attacker who already controls your user account.
