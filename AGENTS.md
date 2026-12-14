# AGENTS.md

## Repo

`szbackup` — .NET 10 Windows CLI that scans a tree in C# (3-tier `.gitignore` engine), writes a UTF-8 manifest, and runs `7z.exe` once to create encrypted, split-volume archives. Spec: `README.md`. Operator docs: `docs/USAGE.md`. Internals: `docs/ARCHITECTURE.md`.

Projects: `src/SevenZipGitBackup` (AOT exe), `tests/SevenZipGitBackup.Tests`, `tests/SevenZipGitBackup.TestStub` (fake 7-Zip prompt helper). Default ignore files live in `config/` and are copied beside the exe.

## Commands

```powershell
dotnet build SevenZipGitBackup.slnx
dotnet test SevenZipGitBackup.slnx
dotnet test SevenZipGitBackup.slnx --filter "FullyQualifiedName~RetentionManager"
dotnet publish src/SevenZipGitBackup/SevenZipGitBackup.csproj -c Release -r win-x64 -o artifacts/win-x64
```

`TreatWarningsAsErrors=true`; a warning fails the build. `global.json` pins SDK 10.0.302. Live e2e tests need `C:\Program Files\7-Zip\7z.exe` and return early when absent.

## Non-negotiable invariants

- **Ignore logic is C#, not 7-Zip switches.** Never emit `-x@`/`-xr@`. Write surviving paths to a temp UTF-8 (no BOM) manifest and pass `-i@<manifest> -scsUTF-8` in one write pass.
- **Password never appears in `ArgumentList`.** Pass bare `-p`, write the secret to redirected stdin. `SecretBuffer` zeroes memory on dispose.
- **Native AOT**: source-generated JSON (`BackupJsonContext`), no reflection serialization. Keep `dotnet publish` free of IL2xxx/IL3xxx warnings.
- **System.CommandLine 2.0.0 GA API only**: `Option<T>`, `command.Options.Add`, `SetAction`, `parseResult.InvokeAsync(config, ct)`. No beta4 `SetHandler`.
- **Case-insensitive matching, original casing output**: lowercase patterns and query paths, emit exact on-disk casing.
- **Negation-safe pruning**: do not prune an ignored directory if a negated rule could re-include a descendant. Recursive `**/` negations make the scan conservative on purpose.
- **Atomic failures**: on 7-Zip failure, verify/checksum failure, or Ctrl+C, delete only artifacts created by this run, delete the temp manifest, zero secrets, map the exit code from `ExitCodes`.

## Gotchas

- **7-Zip 26.x quirk**: bare `-p` on `7z t` means an empty password and suppresses the prompt. Verification omits `-p`; 7-Zip prompts and the runner answers over stdin. Do not "fix" this by adding `-p` back.
- Prompt text does not end in `\n`. `SevenZipProcessRunner` reads chunks, detects `Enter password:` / `Reenter password:`, and keeps stdin open for the second prompt. It must not close stdin on "Creating archive" (that text appears before the prompts).
- Archive naming defaults to overwriting `<prefix>.7z` (warn first). `--suffix compact|iso` adds a timestamp. Retention groups `.7z`, `.7z.NNN`, `.sha256`, `.manifest.txt` as one set.
- Tier 1 is root-anchored (unless `--root-gitignore-standard-mode`); Tier 2 is forced recursive; Tier 3 is scoped per `.gitignore` directory. Root `.gitignore` is loaded as a Tier 3 scope.
- Locator requires 7-Zip >= 24. `--verify` defaults true; `--checksum` defaults true.
- SDK 10.0.302 bundles vulnerable ILCompiler 10.0.10, so `RuntimeFrameworkVersion` is pinned to 10.0.16. SourceLink is disabled because this repo uses SHA-256 commit ids that SDK 10.0.302 rejects.
- Tests locate the stub apphost with a glob under `tests/SevenZipGitBackup.TestStub/bin`; do not hardcode a configuration.
