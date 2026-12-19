# `SevenZipGitBackup` (.NET 10 Windows 11 CLI)

Production-grade **.NET 10 (LTS) C# console application** on Windows 11 that orchestrates `7z.exe` with a 3-tier `.gitignore` inclusion engine, split-volume archiving (`-v`), AES-256 header encryption (`-mhe=on`), zero-CLI-exposure password injection, and dual-mode (CLI + interactive fallback) execution.

---

## 1. Mission & Non-Negotiable Architectural Invariants

1. **Single-Pass Inclusion Manifest Architecture (Mandatory):** Do **not** translate `.gitignore` rules into 7-Zip `-x@` / `-xr@` exclusion switches. Evaluate all 3 ignore tiers in C# during filesystem traversal, serialize the final surviving relative paths to a temporary UTF-8 (no BOM) inclusion listfile, and invoke `7z.exe` in a **single write pass** using `-i@<manifestPath>` and `-scsUTF-8`.
* *Rationale:* 7-Zip cannot run a secondary update pass (`7z u`) on multi-volume archives (`-v`) to restore `!` negated files, and 7-Zip's native wildcard engine treats `.gitignore` character classes (`[Dd]ebug/`) as literal brackets.


2. **Zero Plaintext Password Exposure on Command Lines (Mandatory):** Never pass `-p<secret>` in `ProcessStartInfo.Arguments` or `ProcessStartInfo.ArgumentList`. Doing so leaks credentials into Windows Security Event ID 4688, `Win32_Process` WMI queries, Process Explorer, and shell history. Pass `-p` with **no trailing value** and supply the secret exclusively via redirected `StandardInput` (with `-sccUTF-8`) or direct TTY passthrough.
3. **Strict Windows Native AOT & Trimming Compatibility:** Use source-generated `System.Text.Json` (`JsonSerializerContext`) and strongly typed APIs throughout. Avoid runtime reflection, dynamic code generation, or COM-dependent 7-Zip wrappers so `dotnet publish -c Release -r win-x64` succeeds with `<PublishAot>true</PublishAot>` and zero trim/AOT warnings.
4. **Dual-Mode Execution Contract:** Every operation must work both fully unattended (CLI arguments / JSON profile / environment or DPAPI credentials) and interactively (prompting only for missing minimum required parameters when attached to a TTY).
5. **Transactional Atomicity:** Any fatal failure, checksum mismatch, or `Ctrl+C` cancellation must terminate the `7z.exe` process tree, purge all partial `.7z` / `.7z.001..N` / `.tmp` fragments created during that run, zero sensitive memory buffers, and remove temporary manifest files.

---

## 2. Target Toolchain, Dependencies & Technology Matrix

| Component | Package / Version | Purpose & Strict API Notes |
| --- | --- | --- |
| **Runtime & SDK** | `.NET 10.0` (`net10.0-windows10.0.19041.0` or `net10.0-windows`), C# 14 | Long-Term Support; `FileSystemEnumerable<T>`, `CryptographicOperations.ZeroMemory`, Native AOT. |
| **CLI Framework** | `System.CommandLine` `2.0.0` (GA) | **Critical:** Use the 2.0.0 GA API (`Option<T>(name, aliases)`, `rootCommand.Options.Add(...)`, `rootCommand.SetAction((parseResult, ct) => ...)`, `rootCommand.Parse(args).InvokeAsync()`). Do **not** use deprecated beta4 APIs (`SetHandler`, `InvocationContext`, `CommandLineBuilder`). |
| **`.gitignore` Engine** | `Ignore` `0.2.1` | Implements Git 2.29.2 `.gitignore` specification (globs, `**/`, `[Dd]ebug/` character classes, `!` negations, trailing `/` directory scoping). |
| **Windows Credential Encryption** | `System.Security.Cryptography.ProtectedData` `10.0.0` | Windows DPAPI (`DataProtectionScope.CurrentUser`) for optional encrypted password-file storage (`protect-password` subcommand). |
| **Unit & Integration Testing** | `xunit` `2.9.x`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` | Automated verification of 3-tier ignore precedence, CLI validation, stdin password piping, and rollback behavior. |
| **External Binary** | `7z.exe` (7-Zip 24.x–26.x, x64/arm64) | Auto-discovered via explicit `--sevenzip-path`, Registry (`HKLM\SOFTWARE\7-Zip`), `%ProgramFiles%\7-Zip\7z.exe`, or `PATH`. |

---

## 3. Solution & Directory Topology

Create the following repository layout using a modern `.NET 10` solution structure:

```text
SevenZipGitBackup/
├── SevenZipGitBackup.slnx                  # (or .sln)
├── Directory.Build.props                   # Nullable=enable, ImplicitUsings=enable, TreatWarningsAsErrors=true
├── README.md                               # Operator documentation & usage examples
├── config/
│   ├── backup-ignore-folders-root.gitignore
│   ├── backup-ignore-inside-subfolders.gitignore
│   └── backup-profile.sample.json
├── src/
│   └── SevenZipGitBackup/
│       ├── SevenZipGitBackup.csproj
│       ├── Program.cs                      # Entry point, System.CommandLine 2.0 wiring, exit code dispatch
│       ├── Cli/
│       │   ├── BackupCommandFactory.cs     # Root command + subcommands (backup, protect-password, verify)
│       │   ├── InteractivePrompter.cs      # TTY detection, missing-param prompts, masked password entry
│       │   └── ExitCodes.cs                # Standardized integer exit codes
│       ├── Configuration/
│       │   ├── BackupOptions.cs            # Immutable resolved run configuration
│       │   ├── BackupProfile.cs            # JSON profile DTO
│       │   ├── BackupJsonContext.cs        # [JsonSerializable] AOT source-generated context
│       │   ├── CompressionPreset.cs        # Preset enum & parameter matrix mapper
│       │   └── OptionsResolver.cs          # Precedence: CLI > Interactive > Profile > Defaults + validation
│       ├── IgnoreEngine/
│       │   ├── GitignoreLoader.cs          # Parses Tier 1, Tier 2, Tier 3 .gitignore files with Windows normalization
│       │   ├── ThreeTierIgnoreEvaluator.cs # Scoped evaluation stack & early-pruning safety checks
│       │   ├── FileSystemScanner.cs        # FileSystemEnumerable<T> traversal, long-path, reparse-point guard
│       │   └── ScanResult.cs               # Included relative paths, byte totals, pruning telemetry
│       ├── Security/
│       │   ├── SecretBuffer.cs             # IDisposable char[]/byte[] wrapper using CryptographicOperations.ZeroMemory
│       │   ├── PasswordProvider.cs         # Resolves secret from env var, DPAPI file, interactive prompt, or native TTY
│       │   └── DpapiSecretStore.cs         # ProtectedData.Protect / Unprotect with optional entropy
│       ├── Archiving/
│       │   ├── SevenZipLocator.cs          # Auto-locates 7z.exe and verifies version
│       │   ├── SevenZipArgumentBuilder.cs  # Deterministic, validated ArgumentList construction (zero secrets)
│       │   ├── SevenZipProcessRunner.cs    # Async process orchestrator, stdin password state machine, -bsp1 parser
│       │   └── MemoryGuard.cs              # Computes safe LZMA2 dictionary/thread ceilings from system RAM
│       └── PostProcessing/
│           ├── ArchiveVerifier.cs          # Post-backup `7z t` integrity check via secure stdin pipe
│           ├── ChecksumGenerator.cs        # Generates SHA-256 manifest covering single archive or all .001..N volumes
│           ├── RetentionManager.cs         # Atomic backup-set rotation (--keep-last N)
│           └── ArtifactCleaner.cs          # Transactional cleanup of partial volumes & temp manifests on abort/error
└── tests/
    └── SevenZipGitBackup.Tests/
        ├── SevenZipGitBackup.Tests.csproj
        ├── ThreeTierIgnoreEvaluatorTests.cs
        ├── FileSystemScannerTests.cs
        ├── SevenZipArgumentBuilderTests.cs
        ├── SevenZipProcessRunnerTests.cs   # Uses synthetic stub executable to verify stdin piping & zero CLI password
        ├── OptionsResolverTests.cs
        ├── RetentionManagerTests.cs
        └── EndToEndSevenZipTests.cs        # Live 7z.exe test (auto-skipped if 7z.exe unavailable)

```

### Required `.csproj` Configuration (`src/SevenZipGitBackup/SevenZipGitBackup.csproj`)

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <LangVersion>14</LangVersion>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PublishAot>true</PublishAot>
    <InvariantGlobalization>false</InvariantGlobalization>
    <AssemblyName>szbackup</AssemblyName>
    <ApplicationManifest>app.manifest</ApplicationManifest> <!-- Enable longPathAware=true -->
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Ignore" Version="0.2.1" />
    <PackageReference Include="System.CommandLine" Version="2.0.0" />
    <PackageReference Include="System.Security.Cryptography.ProtectedData" Version="10.0.0" />
  </ItemGroup>

  <ItemGroup>
    <None Include="..\..\config\*.gitignore" CopyToOutputDirectory="PreserveNewest" Link="%(Filename)%(Extension)" />
  </ItemGroup>
</Project>

```

> **Windows Long Path Manifest (`app.manifest`):** Include `<longPathAware xmlns="[http://schemas.microsoft.com/SMI/2016/WindowsSettings](http://schemas.microsoft.com/SMI/2016/WindowsSettings)">true</longPathAware>` so deep `node_modules` or build paths exceeding 260 characters never throw `PathTooLongException`.

---

## 4. Core Subsystem 1: 3-Tier `.gitignore` Inclusion Engine

### 4.1 Ignore-Tier Semantics & Precedence Matrix

| Property | Tier 1: Root Ignore | Tier 2: Recursive Subfolder Ignore | Tier 3: Per-Subfolder `.gitignore` |
| --- | --- | --- | --- |
| **Default Filename & Location** | `<AppContext.BaseDirectory>\backup-ignore-folders-root.gitignore` (overridable via `--root-ignore-file`) | `<AppContext.BaseDirectory>\backup-ignore-inside-subfolders.gitignore` (overridable via `--subfolder-ignore-file`) | `<AnyNonIgnoredSubdir>\.gitignore` inside `$SourcePath` |
| **Default Matching Scope** | **Root-Anchored Mode (Default):** Patterns without leading `**/` are anchored to `$SourcePath` root (normalized with leading `/` before loading into `Ignore`). Patterns starting with `**/` match recursively. Overridable to standard Git semantics via `--root-gitignore-standard-mode`. | **Global Recursive Mode:** Every pattern applies across all subdirectory depths beneath `$SourcePath`. | **Subtree-Scoped Mode:** Rules are evaluated strictly against paths relative to the directory containing that `.gitignore`. Never leaks to sibling folders. |
| **Target Entities** | Directories and files | Directories and files | **Directories only by default** (lines ending with `/` or matching a directory). Toggleable to **all files + directories** via `--subfolder-gitignore-all-rules`, or disabled via `--no-subfolder-gitignores`. |
| **Precedence Order** | Base layer (evaluated first) | Middle layer (overrides Tier 1 if matched; negations in Tier 2 can un-ignore Tier 1 unless blocked by directory pruning) | Highest specificity (child `.gitignore` overrides parent `.gitignore`, Tier 2, and Tier 1 for paths within its subtree). |
| **Case Sensitivity** | Case-insensitive (Windows NTFS normalization: fold patterns & evaluated relative POSIX paths to lowercase using `ToLowerInvariant()` while preserving original casing for manifest emission). | Case-insensitive (same normalization). | Case-insensitive (same normalization). |

### 4.2 Mandatory Edge-Case Handling & Early Pruning Safety

1. **Case-Insensitive Matching on NTFS:** Because the `Ignore` library follows POSIX case-sensitive semantics by default, instantiate each evaluator over lowercased patterns and query with lowercased forward-slash relative paths (e.g., `src/app/debug/app.dll`), while writing the **exact on-disk casing** (e.g., `src\App\Debug\App.dll`) to the 7-Zip inclusion manifest.
2. **Negation-Safe Directory Pruning (Critical):**
* Real-world Visual Studio `.gitignore` files frequently combine wildcard directory ignores with child negations—for example:
* `.vscode/*` + `!.vscode/settings.json`
* `.axoCover/*` + `!.axoCover/settings.json`
* `**/[Pp]ackages/*` + `!**/[Pp]ackages/build/`


* **Rule:** When deciding whether to skip descending into directory `D` (relative path `relDir/`):
* Only prune `D` immediately if `relDir/` itself is ignored **AND** no active negation rule (`!`) in Tier 1, Tier 2, or an ancestor Tier 3 `.gitignore` can match a descendant of `D`.
* When a rule is `dir/*` (not `dir/`), `relDir/` evaluates as **not ignored**, so the scanner naturally descends into `D`, excludes non-negated children, and retains negated files (`settings.json`).




3. **Automatic Safety Exclusions (Always Active):**
* **Self-Exclusion:** If `DestinationDir` or `TempDir` resides inside `SourcePath`, automatically exclude that relative subtree to prevent recursive self-archiving.
* **Drive-Root System Artifacts:** When `SourcePath` resolves to a drive root (e.g., `D:\`), automatically exclude `$RECYCLE.BIN/`, `System Volume Information/`, `Recovery/`, `pagefile.sys`, `hiberfil.sys`, `swapfile.sys`, and `DumpStack.log.tmp` (unless `--include-system-files` is explicitly passed).
* **Reparse Points / Symlinks / Junctions:** Skip directories with `FileAttributes.ReparsePoint` by default (`--follow-symlinks` optional, with cycle detection via file index / canonical target tracking).
* **Access Denied Resilience:** Catch `UnauthorizedAccessException` per directory/file, log a structured warning, increment `ScanResult.SkippedAccessDeniedCount`, and continue traversal instead of crashing the backup.


4. **Empty Directory Handling:** Optionally include non-ignored empty directories (`--include-empty-dirs`, default `false`) by appending `relDir\` to the manifest only if it contains zero files and is not ignored.
5. **Manifest Serialization:** Write one root-relative Windows path per line (`\` separators, no leading `.\` or `\`) to `%TEMP%\szbackup_manifest_<guid>.txt` encoded as `UTF8Encoding(encoderShouldEmitUTF8Identifier: false)`.

---

## 5. Core Subsystem 2: `7z.exe` Orchestration & Zero-CLI-Exposure Password Pipeline

### 5.1 Password Mechanism Comparison Matrix

| Mode | Trigger | How Secret Enters `7z.exe` | Exposure Surface | Ideal Use Case |
| --- | --- | --- | --- | --- |
| **A. Redirected Stdin Pipe (Default Managed Mode)** | `--encrypt` with `--password-env`, `--password-dpapi-file`, or C# interactive masked prompt | Pass `-p` (empty value) + `-sccUTF-8`; write password to redirected `StandardInput` via prompt-aware state machine, then close stdin. | **Zero CLI args / Event 4688 exposure.** Secret lives briefly in pinned/zeroable `SecretBuffer` + anonymous OS pipe. | Automated backups, DPAPI/env secrets, and C# interactive prompt with password confirmation + `--verify` reuse. |
| **B. Native 7-Zip TTY Passthrough** | `--encrypt --native-password-prompt` (interactive TTY only) | Pass `-p` (empty value) with `RedirectStandardInput = false`; `7z.exe` reads directly via Win32 `ReadConsoleW` with echo off. | **Zero C# memory exposure; zero CLI exposure.** Cannot auto-reuse password for post-backup `7z t` (user must re-enter if `--verify` is enabled). | Maximum paranoia interactive runs where secret must never enter the .NET heap. |
| **C. Prohibited (`-p<secret>` on CLI)** | **FORBIDDEN** | *Never implemented.* | Leaks plaintext to Process Explorer, Event ID 4688, WMI, and logs. | **Banned by spec.** |

### 5.2 Managed Stdin Password State Machine (`SevenZipProcessRunner.cs`)

Because 7-Zip's password prompt behavior can prompt once (`Enter password (will not be echoed):`) or twice (`Reenter password:`) depending on command (`a` vs `t`), version, and TTY state, **never blindly sleep or hardcode a static write count**. Implement an event-driven stream reader:

1. Start `7z.exe` with:
* `UseShellExecute = false`, `CreateNoWindow = true`
* `WorkingDirectory = resolvedSourcePath`
* `RedirectStandardInput = true`, `RedirectStandardOutput = true`, `RedirectStandardError = true`
* `StandardInputEncoding = new UTF8Encoding(false)`, `StandardOutputEncoding = Encoding.UTF8`, `StandardErrorEncoding = Encoding.UTF8`
* Arguments include `-sccUTF-8`, `-scsUTF-8`, `-bsp1` (route progress to stdout), `-bso1`, `-bse2`, `-mhe=on` (for `.7z`), and `-p` (with **no value attached**).


2. Read `StandardOutput` and `StandardError` asynchronously character-by-character / chunk-by-chunk (not `ReadLineAsync`, because password prompts do **not** end in `\n`!).
3. Maintain a state machine watching accumulated buffer text (case-insensitive):
* When `"Enter password"` followed by `":"` is detected → write password bytes + `\r\n` to `StandardInput`, `FlushAsync()`, increment `promptsAnswered`.
* When `"Reenter password"` followed by `":"` is detected → write password bytes + `\r\n` again, `FlushAsync()`, increment `promptsAnswered`.
* **EOF Guard:** If the process emits `"Creating archive"` / `"Scanning the drive"` / `"Testing archive"` (or after answering 2 prompts, or if running `7z t` after answering 1 prompt), immediately call `StandardInput.Close()` so `7z.exe` receives clean EOF.
* **Fallback Timeout Guard:** If stdin is redirected and `7z.exe` buffers its prompt without flushing stdout on a given build (classic C stdio block-buffering when stdout is a pipe), provide a configurable fallback (e.g., if no output arrives within 750 ms while `promptsAnswered == 0`, write the password + `\r\n` + close stdin cleanly on `7z t` or write once and monitor for `Reenter` on `7z a`). Log diagnostic trace only when `--verbose` is active, **never logging the secret itself**.


4. **Exit Code Mapping (`7z.exe`)**:
* `0`: Clean success
* `1`: Non-fatal warning (e.g., locked files skipped even with `-ssw`) → configurable via `--fail-on-warning`
* `2`: Fatal error (e.g., I/O error, wrong password during verify, disk full) → trigger rollback cleanup
* `7`: Command-line switch error → fatal bug/validation failure
* `8`: Not enough memory for operation → advise lower `--dict-size` or `--threads`
* `255`: User stopped process → trigger rollback cleanup



---

## 6. Core Subsystem 3: Compression, Split-Volume, Encryption & Versatility Options

### 6.1 Compression Preset Comparison Matrix

The `--preset` option maps to scientifically balanced LZMA2 parameter tuples, while allowing explicit overrides (`--level`, `--dict-size`, `--word-size`, `--solid-size`, `--threads`):

| Preset | 7-Zip Switches (`-t7z`) | Est. RAM (16 Threads) | Compression Ratio | Speed | Recommended Scenario |
| --- | --- | --- | --- | --- | --- |
| `store` | `-mx=0 -ms=off` | < 64 MB | 1.0× (None) | Disk-bound | Already-compressed media (video, encrypted containers) needing split+AES-256 packaging. |
| `fast` | `-m0=lzma2 -mx=3 -md=16m -mfb=32 -ms=1g -mhc=on` | ~1.5 GB | Good | Very Fast | Daily automated incremental/full workstation snapshots. |
| `balanced` *(default)* | `-m0=lzma2 -mx=5 -md=32m -mfb=64 -ms=2g -mhc=on` | ~2.8 GB | Very Good | Moderate | General-purpose code, documents, and drive backups. |
| `max` | `-m0=lzma2 -mx=7 -md=64m -mfb=128 -ms=4g -myx=7 -mhc=on` | ~5.5 GB | High | Slow | Weekly archival backups where storage/upload bandwidth matters. |
| `ultra` | `-m0=lzma2 -mx=9 -md=128m -mfb=273 -ms=4g -myx=9 -mhc=on` | ~10.5 GB | Maximum | Very Slow | Cold archival storage (bounded solid block `4g` preserves partial-recovery resilience). |

> **Automatic RAM Guardrail (`MemoryGuard.cs`):** LZMA2 memory consumption scales roughly as $\text{RAM} \approx 11.5 \times \text{DictSize} \times \lceil \text{Threads} / 2 \rceil$. Before invoking `7z.exe`, inspect `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes`. If estimated peak RAM exceeds **75%** of available system memory (unless `--allow-high-memory` is set), automatically cap `-mmt` (preferred over shrinking dictionary when maximizing ratio) or step down `-md`, and log a clear notice to stderr.

### 6.2 Encryption & Split-Volume Switches

* **Container & Encryption (`--encrypt`, default `true` when any password source is supplied):**
* Format locked to `-t7z` (native AES-256 + SHA-256 key derivation with $2^{19}$ iterations).
* Header encryption `-mhe=on` enabled by default whenever `--encrypt` is active (encrypts filenames, directory trees, sizes, and timestamps); disableable only via `--no-header-encryption`.
* Reject conflicting flags at validation time (e.g., `--encrypt` with `--format zip` + `--header-encryption` must fail cleanly with an actionable message explaining that `-mhe=on` requires `.7z`, and `.zip` encryption requires `-mem=AES256`).


* **Split Volumes (`--volume-size` / `-v`):**
* Accepts one or more size tokens validated against `^(?<num>[1-9]\d*)(?<unit>[bkmgBKMG])$` (e.g., `700m`, `4g`, `4480m`, `25g`).
* Emits `-v<size>` (repeated in order if multiple volume sizes are specified, matching 7-Zip's native syntax).
* Enforces minimum volume size ≥ `1m` (unless `--allow-tiny-volumes`) to prevent accidental generation of 100,000 tiny chunks from a typo like `-v4k`.



### 6.3 Additional Versatility & Reliability Features

| Feature | CLI Flag(s) | Behavior |
| --- | --- | --- |
| **Post-Backup Verification** | `--verify` (default: `true`) | Executes `7z.exe t` on the produced `.7z` (or `.7z.001`) using the same secure stdin password pipe to verify cryptographic decryption and CRC integrity before completing. |
| **SHA-256 Checksum Manifest** | `--checksum` (default: `true`) | Computes streaming SHA-256 hashes of the archive or every split volume (`.7z.001..N`) and writes `<ArchiveBase>.sha256` in standard `sha256sum` format (`<hash> *<filename>`). |
| **Retention / Rotation** | `--keep-last <N>` | After backup + verification succeed, groups historical backups by `ArchivePrefix` (treating `.7z.001..N`, `.sha256`, and `.manifest.txt` as a single atomic backup set) and deletes sets beyond the newest `N`. |
| **Locked Files Support** | `--locked-files` (default: `true`) | Passes `-ssw` so files currently open for writing (IDE caches, logs) are archived cleanly. |
| **NTFS Metadata Preservation** | `--preserve-timestamps` (default: `true`) | Passes `-mtc=on -mta=on -mtm=on` (stores Creation, Access, and Modified timestamps). |
| **Process CPU Priority** | `--priority <Idle|BelowNormal|Normal>` | Default `BelowNormal` so heavy LZMA2 multi-threaded backups keep Windows 11 desktop responsive. |
| **Working Directory** | `--temp-dir <Path>` | Passes `-w<Path>` so 7-Zip stages temporary work files on fast NVMe storage rather than slow external targets. |
| **Manifest Audit Log** | `--save-manifest` | Copies the exact list of archived files to `<DestinationDir>\<ArchiveBase>.manifest.txt` for effortless searchability without decrypting the archive. |
| **Dry Run** | `--dry-run` | Runs the complete 3-tier `.gitignore` engine, prints file/size totals, top excluded directories, RAM estimate, and exact redacted `7z.exe` command line without creating any archive. |
| **JSON Profiles** | `--profile <Path>` | Loads reusable backup definitions (source, destination, preset, volume size, retention, DPAPI password path). |

---

## 7. Core Subsystem 4: Dual-Mode CLI & Interactive Prompt Fallback

### 7.1 Subcommands & Complete CLI Surface

1. **Default / `backup` command:** Runs the backup pipeline.
* Minimum required parameters: `--source` (`-s`), `--destination` (`-d`), and (when `--encrypt` is enabled) a password from `--password-env`, `--password-dpapi-file`, `--native-password-prompt`, or interactive prompt.
* Path quoting for `--source` and `--destination`: Windows treats a backslash before a closing quote as an escaped quote. For paths with spaces, use forward slashes (`"C:/My Data/My Project/"`) or omit the trailing backslash (`"C:\My Data\My Project"`). For drive roots, use `F:\` without quotes or `F:/` inside quotes.
* Additional flags: `--prefix`, `--preset`, `--level`, `--dict-size`, `--word-size`, `--solid-size`, `--threads`, `--volume-size` (`-v`), `--encrypt` / `--no-encrypt`, `--no-header-encryption`, `--password-env`, `--password-dpapi-file`, `--native-password-prompt`, `--root-ignore-file`, `--subfolder-ignore-file`, `--root-gitignore-standard-mode`, `--no-subfolder-gitignores`, `--subfolder-gitignore-all-rules`, `--verify` / `--no-verify`, `--checksum` / `--no-checksum`, `--keep-last`, `--save-manifest`, `--priority`, `--temp-dir`, `--profile`, `--sevenzip-path`, `--dry-run`, `--fail-on-warning`, `--non-interactive`, `--verbose`.


2. **`protect-password` subcommand:** Prompts interactively (masked + confirmed) for a password and writes a Windows DPAPI-encrypted `.dpapi` blob scoped to `DataProtectionScope.CurrentUser` (`--output <path>`), setting restrictive NTFS ACLs (current user read/write only).
3. **`verify` subcommand:** Standalone verification of an existing archive + optional `.sha256` manifest (`--archive <path>`) using the same secure password provider.

### 7.2 Configuration Precedence & Interactive Fallback Algorithm

Resolution order (highest to lowest):


$$\text{CLI Arguments} > \text{Interactive Prompt Inputs} > \text{JSON Profile (`--profile`)} > \text{Built-in Defaults}$$

**Interactive Fallback Logic (`InteractivePrompter.cs`):**

1. After merging `Defaults ← Profile ← CLI Arguments`, check if any **minimum required parameter** is missing (`SourcePath`, `DestinationDir`, or password when encryption is requested/unresolved).
2. If `--non-interactive` is set OR `Console.IsInputRedirected` is `true`:
* Fail fast with exit code `2` (`InvalidConfiguration`) and print the exact missing flag(s).


3. Otherwise (interactive Windows Terminal / PowerShell / CMD session):
* Prompt only for missing required values (plus optional quick-setup prompts if launched with **zero** CLI arguments):
1. `Source folder or drive root (e.g., D:\ or C:\Projects):` — strip surrounding quotes, validate `Directory.Exists`.
2. `Destination backup folder:` — strip quotes, confirm creation if it does not yet exist.
3. `Encrypt archive with AES-256 + encrypted filenames (-mhe=on)? [Y/n]:`
4. If Yes: prompt `Enter encryption password:` (masked `*` using `Console.ReadKey(intercept: true)` supporting Backspace and Esc/Ctrl+C) and `Confirm encryption password:` — loop on mismatch; reject empty password.
5. If launched with zero args, also offer quick prompts with sensible defaults for **Compression Preset** (`balanced`), **Split Volume Size** (blank = single archive, or e.g. `4g`), and **Post-Backup Verification** (`Y`).


* Before executing, prints the **equivalent non-interactive CLI command** (with password omitted and replaced by `--password-env BACKUP_7Z_PASS` hint) so the user can automate the exact same configuration in Task Scheduler.



### 7.3 Standardized Exit Codes (`ExitCodes.cs`)

| Exit Code | Constant Name | Meaning |
| --- | --- | --- |
| `0` | `Success` | Backup (and optional verification, checksum, retention) completed cleanly. |
| `1` | `CompletedWithWarnings` | Backup created, but `7z.exe` returned warning `1` (e.g., locked files) or access-denied dirs were skipped and `--fail-on-warning` was enabled. |
| `2` | `InvalidConfiguration` | Missing required arguments in non-interactive mode, invalid volume format, or conflicting flags. |
| `3` | `DependencyNotFound` | `7z.exe` not found or unsupported version. |
| `4` | `EmptyBackupSet` | 3-tier `.gitignore` scan yielded 0 files to archive. |
| `5` | `ArchiveCreationFailed` | `7z.exe` failed (`exit >= 2`); partial artifacts rolled back. |
| `6` | `VerificationFailed` | Post-backup `7z t` or SHA-256 check failed; archive flagged/rolled back. |
| `130` | `CancelledByUser` | Terminated via `Ctrl+C` / `SIGINT`; partial artifacts rolled back. |

---

## 8. AOT-Safe JSON Profile Schema (`backup-profile.sample.json`)

```json
{
  "sourcePath": "D:\\Projects",
  "destinationDir": "E:\\Backups\\Projects",
  "archivePrefix": "Projects",
  "compressionPreset": "max",
  "volumeSizes": ["4g"],
  "encrypt": true,
  "headerEncryption": true,
  "passwordDpapiFile": "C:\\Users\\Me\\.szbackup\\projects.dpapi",
  "rootIgnoreFile": "backup-ignore-folders-root.gitignore",
  "subfolderIgnoreFile": "backup-ignore-inside-subfolders.gitignore",
  "rootGitignoreStandardMode": false,
  "scanSubfolderGitignores": true,
  "subfolderGitignoreAllRules": false,
  "verify": true,
  "generateChecksum": true,
  "keepLast": 5,
  "saveManifest": true,
  "processPriority": "BelowNormal",
  "preserveTimestamps": true,
  "lockedFiles": true
}

```

so profiles are human-friendly and 100% Native AOT compatible.

---

## 11. Implementation

The implemented source tree, operator guide, and architecture notes live in `src/`, `tests/`, and `docs/`:

- `docs/USAGE.md` — operator guide (flags, profiles, passwords, retention, troubleshooting).
- `docs/ARCHITECTURE.md` — pipeline, ignore engine, 7-Zip orchestration, build commands.
- `AGENTS.md` — short context for automated contributors.

---


---
