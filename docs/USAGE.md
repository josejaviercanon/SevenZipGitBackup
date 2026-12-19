# Operator guide

`szbackup` creates encrypted, split-volume 7-Zip backups on Windows while applying three tiers of ignore rules. This guide is for running the tool; see [ARCHITECTURE.md](ARCHITECTURE.md) for internals and the root [README](../README.md) for the full design specification.

## Requirements

- Windows 10/11 (x64 or arm64)
- 7-Zip 24.x or newer (`7z.exe`)
- .NET 10 SDK only when building from source

`7z.exe` is discovered from `--sevenzip-path`, the registry (`HKLM\SOFTWARE\7-Zip`), `%ProgramFiles%\7-Zip\7z.exe`, then `PATH`. The version is checked before any backup starts.

## Quick start

```powershell
# Unencrypted dry run (prints counts and the redacted 7z command)
szbackup --source D:\Projects --destination E:\Backups --prefix Projects --dry-run

# Encrypted, verified, split into 4 GB volumes
$env:BACKUP_7Z_PASS = 'correct horse battery staple'
szbackup --source D:\Projects --destination E:\Backups --prefix Projects `
  --preset balanced --volume-size 4g --encrypt --password-env BACKUP_7Z_PASS

# Guided setup: launch with no arguments in a terminal
szbackup
```

The default command is `backup`; `szbackup backup ...` is equivalent.

## Path quoting for source and destination

Windows treats a backslash before a closing quote as an escaped quote. A quoted path ending in a single `\` merges later arguments into the path.

- Paths with spaces: use forward slashes (`"C:/My Data/My Project/"`) or omit the trailing backslash (`"C:\My Data\My Project"`).
- Drive roots: use `F:\` without quotes or `F:/` inside quotes.

This applies to both `--source` and `--destination`.

## Interactive progress

During interactive runs, long phases show a single status line refreshed once per second. The line shows elapsed time, and the scan phase also shows files and bytes processed. It is cleared before normal output, errors, and any 7-Zip handoff or password prompt. Non-interactive and redirected runs print no status line.

## Archive naming and overwrite behaviour

By default the archive is `<destination>\<prefix>.7z` and an existing set with that name is overwritten. A warning is printed before the scan when a set already exists.

Add `--suffix` to make names unique instead:

| Value | Example |
| --- | --- |
| `none` (default) | `Projects.7z` (overwrites) |
| `compact` | `Projects_20261212_143055.7z` |
| `iso` | `Projects-2026-12-12.7z` |

Split volumes are written as `.7z.001`, `.7z.002`, ....

## Ignore engine

Three tiers are evaluated in C#, then the surviving paths are passed to 7-Zip in one write pass.

| Tier | File | Scope |
| --- | --- | --- |
| 1 | `backup-ignore-folders-root.gitignore` | Root-anchored unless the pattern starts with `**/` |
| 2 | `backup-ignore-inside-subfolders.gitignore` | Global recursive (`**/` is added automatically) |
| 3 | Any `.gitignore` found below the source, including the source root | Relative to that directory |

Default files are next to `szbackup.exe`; override with `--root-ignore-file` and `--subfolder-ignore-file`.

- Matching is case-insensitive; paths written to the archive keep their on-disk casing.
- Negations (`!`) are honoured, including `.vscode/*` + `!.vscode/settings.json`.
- `--root-gitignore-standard-mode` stops Tier 1 from anchoring patterns to the source root.
- `--no-subfolder-gitignores` disables Tier 3.
- `--subfolder-gitignore-all-rules` applies Tier 3 file patterns as well as directory patterns.
- The destination and temp directories are excluded automatically when they live inside the source.

## Passwords

Never put the password on the command line. Supported sources:

```powershell
# Environment variable
$env:BACKUP_7Z_PASS = 'secret'
szbackup ... --password-env BACKUP_7Z_PASS

# DPAPI file for the current Windows user
szbackup protect-password --output $HOME\.szbackup\projects.dpapi
szbackup ... --password-dpapi-file $HOME\.szbackup\projects.dpapi

# 7-Zip's own console prompt (interactive terminal only)
szbackup ... --native-password-prompt

# Interactive C# prompt with confirmation
szbackup ...
```

`protect-password` tightens the file ACL to the current user. DPAPI blobs are not portable between users or machines.

## Verification and checksums

- `--verify` (default) runs `7z t` through the same stdin password pipe.
- `--no-verify` skips it.
- `--checksum` (default) writes `<archive base>.sha256` in `sha256sum` format covering every split volume.
- `verify --archive <path>` re-tests an existing archive and checks its `.sha256` when present.

If verification or the checksum check fails, the newly created archive set is removed and the process exits with code `6`.

## Retention

`--keep-last N` deletes older sets for the same prefix after a successful backup. A set is the archive plus its split volumes, `.sha256`, and `.manifest.txt`. Sets are ordered by the suffix (compact/iso sort correctly) and then by write time.

## Profiles

```json
{
  "sourcePath": "D:\\Projects",
  "destinationDir": "E:\\Backups\\Projects",
  "archivePrefix": "Projects",
  "compressionPreset": "max",
  "volumeSizes": ["4g"],
  "encrypt": true,
  "passwordEnv": "BACKUP_7Z_PASS",
  "archiveSuffix": "Compact",
  "keepLast": 5
}
```

```powershell
szbackup --profile config\backup-profile.sample.json --non-interactive
```

CLI values override profile values. Relative ignore-file paths are resolved next to `szbackup.exe` first, then relative to the working directory.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Success |
| `1` | Completed with warnings |
| `2` | Invalid configuration |
| `3` | `7z.exe` missing or too old |
| `4` | The ignore engine produced no files |
| `5` | Archive creation failed; partial artifacts removed |
| `6` | Verification or checksum failed; artifacts removed |
| `130` | Cancelled with Ctrl+C; artifacts removed |

## Troubleshooting

- **"Wrong password" during verification with a bare `-p`**: 7-Zip 26.x treats bare `-p` on `t` as an empty password. `szbackup` omits `-p` for verification so 7-Zip prompts and the password is supplied over stdin.
- **Backup is slow on a repository with `**/` negations**: the scanner descends into ignored directories when a recursive negation could re-include a descendant. This is intentional; correctness wins over pruning.
- **Long paths**: the executable manifest sets `longPathAware=true`. Windows still needs long-path support enabled for the machine.
- **Skipped junction/symlink**: reparse points are skipped unless `--follow-symlinks` is set.
- **Source or destination path swallowed later flags**: a quoted path ended in a single backslash. Use forward slashes (`"C:/My Data/My Project/"`) or omit the trailing backslash (`"C:\My Data\My Project"`). For drive roots, use `F:\` without quotes or `F:/` inside quotes.
