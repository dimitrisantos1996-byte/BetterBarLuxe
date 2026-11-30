# BetterBarLuxe release pipeline

## Two repositories, one public update feed

- **Private development repository** (owner creates it): normal development on `develop`, self-hosted Windows runner, portable builds and local `0.8.x` preview installers in Downloads. Do not publish previews to the stable feed. Copy the tested source and private workflow to the new repository before removing the runner from this repository.
- **Public distribution repository**: `dimitrisantos1996-byte/BetterBarLuxe`. Its owner-approved `main` is the only source for public stable releases. Do not attach personal self-hosted runners to this repository. The app's existing anonymous update URL stays unchanged.
- The public release workflow is restricted to that exact public repository and main; a copy in the private development repository cannot publish there. The private build and probe workflows are additionally guarded by the private-repository condition. The distribution main branch omits those workflows; develop retains them for migration. After migrating, remove the old develop branch or its private workflows before publishing. Never merge the private runner workflows back to public main.
- Only promote the reviewed source you actually intend to disclose, including GPL corresponding source and build scripts. Do not publish private config, test data, tokens, or private-only commit history accidentally.

## Before switching visibility — owner checklist

1. Create the private development repository and migrate the intended development history/code there. Register the Windows runner on the private repository only. Stop/remove the old runner registration and service from the distribution repository **before** switching visibility. Check Settings > Actions > Runners for zero self-hosted runners. Workflow conditions are not a security boundary against untrusted workflow code.
2. Audit all reachable Git history, branches, tags, PRs/issues, screenshots/assets, workflow logs and artifacts, account identifiers, credentials and licensing. Remove or rewrite private material as needed; rotate exposed credentials. The current README no longer advertises unverified inherited donation addresses, but old commits may still contain them. Review the new logo and all third-party/dependency notices before redistribution.
3. Test clean installation, manual upgrade, settings preservation, Explorer restoration, uninstall and startup on a separate Windows profile/VM. The current package is unsigned Windows x64; SmartScreen may warn.
4. Protect public main (reviewed owner-approved changes only), review Actions permissions, enable GitHub-hosted Actions, and make the distribution repository public yourself.

## First public release

Visibility changes do not trigger a workflow. In the public repository open **Actions > BBL installer and releases > Run workflow**, select **main**, and run it. A later push to public main automatically runs the same workflow.
- GitHub-hosted Windows restores, builds, tests, and calls the same pinned Velopack packaging script as local development; it includes a self-contained x64 installer, full package, `releases.win.json`, exact source ZIP, licence/notices and SHA-256 checksums.
- Stable version is `0.9.<release workflow run number>`, above local `0.8.x` previews. Keep pack ID `BetterBarLuxe` and channel `win` unchanged. Gaps are normal.
- A separate GitHub-hosted publish job checks hashes and feed, verifies main has not advanced, creates a draft tagged at the approved commit, uploads assets, then publishes it as latest. It alone has contents write permission. No PAT or private runner is needed. Never overwrite an existing version. If a run leaves a draft, inspect it before deleting/retrying, or create a new approved release run.
- If hosted jobs fail before checkout, inspect GitHub Actions availability, account billing/limits and repository Actions policy; code cannot resolve an account-level runner denial. Do not reconnect a personal runner to the public repository. The local preview build's successful packaging is not proof that hosted release publishing works.

## Verify the real updater

1. Open the release page signed out and confirm the Setup.exe, full nupkg and releases.win.json can be downloaded.
2. Back up `%APPDATA%\BetterBarLuxe`, then start a previously installed local preview (0.8.x) or older stable copy. Settings > Advanced should display its installed version. Click Check for updates; it should download the latest 0.9.x stable package. Click Restart to update, then verify installed version, taskbar/Explorer recovery, settings, and sign-in startup. Test a second stable-to-stable release as well.
3. Repeat from another Windows x64 PC without a GitHub account. Test an offline check and an already-up-to-date check. Do not claim the update path is verified until these tests pass.

The application only reads the public GitHub release feed; it never needs the private development repository or a token. While the distribution repo is private, use a newer local Setup.exe manually. Installed updates are versioned: do not downgrade a newer stable installation to an older preview.

## Local packaging

Private local builds deliver portable builds first, then an installer folder with matching source ZIP, license/notices and hashes; packaging failure does not remove the portable build. For isolated testing, run `pwsh ./pack.ps1 -Version 0.8.1 -OutputDir C:\Temp\BBL-test` (empty output directory). Never publish a manually built preview to the stable feed.

## References
- https://docs.velopack.io/distributing/github-actions
- https://docs.velopack.io/integrating/overview
- https://docs.github.com/en/actions/reference/security/secure-use
