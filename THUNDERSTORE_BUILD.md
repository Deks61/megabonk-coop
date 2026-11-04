# Building for Thunderstore

The Thunderstore package uses the same Release build as the GitHub release; there is no separate
build flag. OmniBonk has no in-mod updater, so players update through Thunderstore/r2modman or by
installing a new release by hand.

`.github/workflows/build-plugin-thunderstore.yml` runs on every pushed tag. It builds Release, copies
the DLLs, PDBs and `CHANGELOG.toml` into the package with the 256x256 `images/icon.png`, and publishes
with `tcli` using the `THUNDERSTORE_TOKEN` repository secret. The job fails if either is missing.

To build the same output locally:

```powershell
dotnet build src/plugin/OmniBonk.Plugin.csproj -c Release
```
