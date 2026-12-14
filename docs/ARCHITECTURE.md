# Architecture

`szbackup` is a .NET 10 Windows console application that scans a directory tree in C#, writes an inclusion manifest, and runs `7z.exe` exactly once to create the archive.

## Pipeline

```
CLI / profile / prompts
        |
        v
 BackupOptions (immutable)
        |
        v
 PasswordProvider --> SecretBuffer (zeroed on dispose)
        |
        v
 MemoryGuard (LZMA2 estimate vs available RAM)
        |
        v
 FileSystemScanner --> ScanResult + temporary UTF-8 (no BOM) manifest
        |
        v
 ArtifactCleaner (overwrite detection / rollback snapshot)
        |
        v
 SevenZipProcessRunner (stdin password state machine)
        |
        v
 ArchiveVerifier -> ChecksumGenerator -> RetentionManager
```

## Projects

| Path | Purpose |
| --- | --- |
| `src/SevenZipGitBackup` | Application (`szbackup.exe`), Native AOT |
| `tests/SevenZipGitBackup.Tests` | xUnit unit and live end-to-end tests |
| `tests/SevenZipGitBackup.TestStub` | Console helper that emulates 7-Zip password prompts |
| `config` | Default Tier 1/Tier 2 ignore files and a sample profile |
| `docs` | Operator and architecture documentation |

## Ignore evaluation

`GitignoreLoader` parses each tier and wraps patterns in the `Ignore` library's `IgnoreRule`. Tier-specific transforms:

- Tier 1: patterns without `**/` or `/` are prefixed with `/` (root anchored).
- Tier 2: patterns are prefixed with `**/` unless already recursive.
- Tier 3: patterns stay relative to the directory containing the `.gitignore`.

`ThreeTierIgnoreEvaluator` keeps a stack of scoped Tier 3 rule sets. Evaluation order is scoped rules (deepest last) → Tier 2 → Tier 1, with the last matching rule inside a tier deciding. Paths are lowercased for matching only; the exact on-disk casing is written to the manifest.

Directory pruning is negation-safe: an ignored directory is skipped only when no negated rule could match a descendant. The check is deliberately conservative, especially for `**/` negations.

`FileSystemScanner` uses `FileSystemEnumerable<T>`, skips reparse points by default, tolerates access-denied entries, excludes the destination/temp subtree, and records drive-root system artifacts unless `--include-system-files` is set.

## 7-Zip invocation

The manifest contains one relative Windows path per line. 7-Zip receives `-i@<manifest>`, `-scsUTF-8`, `-sccUTF-8`, progress switches, and the compression/split/encryption switches.

The password is never placed in `ArgumentList`. For archive creation, a bare `-p` makes 7-Zip prompt; `SevenZipProcessRunner` detects `Enter password:` / `Reenter password:` in the output stream (prompts do not end with a newline), writes the secret to redirected stdin, and closes stdin when appropriate.

7-Zip 26.x has one quirk: bare `-p` on `7z t` means an empty password and suppresses the prompt. Verification therefore omits `-p` and lets 7-Zip prompt naturally. The same stdin pipe answers it.

A 750 ms fallback covers builds that block-buffer the prompt when stdout is redirected.

## Failure handling

`ArtifactCleaner` snapshots files belonging to the archive set before work starts. Any fatal 7-Zip exit (`2`, `7`, `8`, `255`), verification/checksum failure, cancellation, or unexpected I/O failure deletes only files created by this run, removes the temporary manifest, and returns the mapped exit code. Secret buffers are zeroed in `finally`.

## Build and test

```powershell
dotnet build SevenZipGitBackup.slnx
dotnet test SevenZipGitBackup.slnx -c Release
dotnet publish src/SevenZipGitBackup/SevenZipGitBackup.csproj -c Release -r win-x64 -o artifacts/win-x64
```

The live end-to-end test uses the installed `7z.exe` and returns early when it is absent. Unit tests never need 7-Zip; they use `SevenZipGitBackup.TestStub`.

## Toolchain notes

- `global.json` pins SDK `10.0.302`.
- `RuntimeFrameworkVersion` is pinned to `10.0.16` because SDK `10.0.302` bundles `Microsoft.DotNet.ILCompiler` `10.0.10`, which has a known vulnerability.
- SourceLink is disabled in `Directory.Build.props` because this repository uses SHA-256 commit ids that SDK `10.0.302` SourceLink rejects.
- JSON uses a source-generated `JsonSerializerContext`; there is no reflection-based serialization.
