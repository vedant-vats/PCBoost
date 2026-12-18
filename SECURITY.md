# Security

## Reporting a problem

Please don't open a public issue. On GitHub, open the repository's **Security** tab and choose
**Report a vulnerability**. Include the PCBoost version, your Windows version and the steps to reproduce it.

Only the latest release gets fixes.

## How PCBoost stays safe

- It runs as administrator, because the settings and folders it works with need it.
- It makes no network calls. There is no telemetry, analytics or auto-updater.
- The change history is in `C:\ProgramData\PCBoost`. Only administrators can write there, and saved values
  are checked before they're restored.
- Cleaning never follows links, and checks where each file really is before deleting it.
- Windows tools are started by their full path in System32.
- Packages come from nuget.org only, with pinned versions.

The installer isn't code-signed, so Windows may show a SmartScreen warning. Each release lists the
installer's SHA-256 hash so you can check your download.
