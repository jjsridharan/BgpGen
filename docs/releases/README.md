# Preparing a BgpGen release

1. Add `docs/releases/vX.Y.Z.md` and link it at the top of `CHANGELOG.md`
   as `- [vX.Y.Z](docs/releases/vX.Y.Z.md)` in a PR.
   Include user-visible changes, compatibility, deprecations, fixes and examples.
   Supported prerelease suffixes are `-alpha.N`, `-beta.N` and `-rc.N`.
2. Review the notes and merge through the normal Windows/Linux checks.
   In **Actions → Release packages → Run workflow**, select `main` and
   enter the version **without** `v`. This is a preview only. PRs touching
   release tooling or notes also build a preview.
3. Download the combined Actions artifact. Extract its outer ZIP to get three
   archives and `SHA256SUMS`. Check the digests and try the packaged
   `--help examples` walkthrough on both platforms.
4. Before tagging, verify that an active repository tag ruleset covers `v*`
   and limits creation, updates and deletion to release maintainers.
   From an up-to-date local `main`, tag the reviewed commit and push just
   that tag. For example, for the first candidate:

   ```sh
   git tag -a v1.0.0-rc.1 -m "BgpGen v1.0.0-rc.1"
   git push origin refs/tags/v1.0.0-rc.1
   ```

5. A protected tag push repeats validation, checks that the commit is on
   `main`, and creates a **draft** GitHub Release using the reviewed notes.
   Only the draft job has write permission. Check all four assets, the tag
   and the prerelease flag before publishing manually. Never move a published
   tag; use a new version for corrections.

For a local packaging check, run PowerShell 7.3+ from the repository root
with the .NET 10 SDK and a new output directory:

```powershell
./.github/scripts/package.ps1 -Version 1.0.0-rc.1 -OutputDirectory ./bin/packages
```

Windows produces the self-contained ZIP. Linux x64 produces the self-contained
tarball and the framework-dependent portable ZIP. Both jobs extract their
archives and verify the executable version, example help and required files.
