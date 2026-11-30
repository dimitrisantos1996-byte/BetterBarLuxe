# BetterBarLuxe release pipeline

## Normal owner workflow
- Develop remains the test branch. The private local Windows runner delivers the existing portable build first, then packages a self-contained x64 Velopack Setup.exe in a separate Downloads folder, with the full update package, matching source ZIP, license/notices and checksums. A packaging failure does not remove the portable build.
- Local installer previews use version `0.8.<local build workflow run number>` and are never published to the stable feed. Stable main releases remain `0.9.x`, so a stable release can supersede a preview. Do not install a preview over a newer stable install. The installers are unsigned and require install/upgrade/uninstall testing; review the exact source and asset licenses before redistribution.
- A push to main triggers **BBL installer and releases** on GitHub-hosted Windows. Restore, build, tests and packaging must pass before publishing. It produces a self-contained Windows x64 installer and full Velopack update package, with GPL license/notices included.
- Version is `0.9.<GitHub release workflow run number>` (gaps are normal). Channel is `win`, package ID `BetterBarLuxe`. Do not change them after distribution. Full packages are intentionally used initially; no delta complexity.
- The publish job has write permission only for the release, tags the approved main SHA, uploads to a draft and publishes after all assets upload. Superseded main jobs skip publishing. No PAT, code-signing secret, separate hosting, or public visibility change is required to create private releases.
- Do not overwrite published versions. If a failed run leaves a draft, inspect/delete only that incomplete draft before retrying the same run, or make a new approved main push.

## While private
Download the installer from Releases while signed in to GitHub. Close the portable BBL first. Install once; user settings live in `%APPDATA%\BetterBarLuxe`. No token is shipped in the app. Anonymous update checks will report that no public release is accessible. Installed updates start working once releases are publicly readable. A private installer can be upgraded manually by installing a newer Setup.exe; test this first. Do not distribute GPL binaries outside the private testing context without providing corresponding source and required notices.

## Before making public — mandatory owner checks
1. **Remove the self-hosted runner registration from this repository and stop/remove the runner service on your PC.** Settings > Actions > Runners. The private workflow has an additional private/develop condition, but it is not a security boundary against public untrusted workflow code. GitHub-hosted releases do not depend on that runner.
2. Audit all Git history, branches, workflow logs, documentation, screenshots, assets, and credentials. Remove private material and inherited donation addresses; rotate exposed credentials. Check full third-party and asset licensing and corresponding source, including build scripts. A visibility switch does not itself perform this audit.
3. Test clean install, manual upgrade, configuration preservation, Explorer restoration, uninstall and startup paths on a disposable Windows profile/VM. Installer is unsigned; SmartScreen may warn. Current packaging targets x64 only.
4. Make repository public yourself when satisfied. Verify Releases assets and source archive are publicly available. Protect main and keep release publishing restricted to trusted changes. The public develop path uses hosted package/test builds; no personal PC runner.
5. Test a real installed version N -> N+1 via Advanced > Check for updates > Restart to update. Verify settings, taskbar recovery and installed version. Do not advertise automatic updates as verified until that succeeds.

## Local packaging
From repo root on Windows, run `pwsh ./pack.ps1 -Version 0.9.1 -OutputDir C:\Temp\BBL-test` (empty output directory). Do not use a manually packaged build with a higher version than the official feed for normal installation.

## References
- https://docs.velopack.io/distributing/github-actions
- https://docs.velopack.io/integrating/overview
- https://docs.github.com/en/actions/reference/security/secure-use
