# CompactWSLDisks

A Windows tool (.NET Framework 4.8) that compacts the virtual disks
(`ext4.vhdx`) of **all of the user's WSL2 distributions**, giving disk space back
to Windows. WSL2 disks grow dynamically but never shrink on their own – even when
plenty of space has long been freed inside the Linux guest.

There are two front ends on top of the same core library:

| Program | Purpose |
|---|---|
| `CompactWSLDisks.UI.exe` | **WPF GUI**: options as checkboxes, a table of all disks with per-row progress, colored log, simulation/dry run/real run at the push of a button. |
| `CompactWSLDisks.exe` | **Console**: the same features via switches, for scripts and Task Scheduler (`--json`, exit codes). |

> Note: the program's user interface, help text and log output are currently in German.

## GUI

Start by double-clicking `CompactWSLDisks.UI.exe`, as the regular signed-in
user. The UAC prompt only appears when compacting, for the elevated helper
(see “Administrator rights”).

- **Simulation** analyzes all distributions and shows for each disk: size on
  disk, space used in the guest, estimated reclaimable space, expected size afterwards.
- **Dry run** additionally walks through every step of the real run and shows the
  commands in the log (highlighted in purple) without executing them.
- **Compact** asks for confirmation once, stops WSL, compacts each disk with a
  progress bar and restarts WSL. The result column shows the space reclaimed.
- **Cancel** stops the run between two steps (a compaction already in progress
  is finished, and WSL is restarted afterwards).
- Every run writes a log to `%LOCALAPPDATA%\CompactWSLDisks\logs\`;
  “Open log” shows it in Notepad.
- Options: Docker cleanup (optionally all unused images), fstrim, restart, keep-alive, all user profiles, verbose log,
  method (API/diskpart), timeout and a distribution filter.
- Auto-start via argument: `CompactWSLDisks.UI.exe --simulate` or `--dry-run`.

## Console

### What the program does

Real run (no mode switch):

1. **Check the environment** – wsl.exe, version, own account (the program
   deliberately stays in the user context, see “Administrator rights”).
2. **Discover distributions** – from the registry key
   `HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss\{GUID}`
   (`DistributionName`, `BasePath`, `Version`, `VhdFileName`). WSL 1 distros have
   no VHDX and are skipped.
3. **Save state** – which distributions are currently running (`wsl --list --running`).
4. **Analyze** – file size of the VHDX (logical and on disk), VHDX metadata via
   the Virtual Disk API, and space used in the guest via `df -k /`. From this it
   estimates how much space will be freed.
5. **Confirmation** (skipped with `-y`), then the elevated helper is started via
   UAC unless the program is already running elevated.
6. **Docker cleanup** – in every distribution that has Docker installed and a
   reachable daemon, as root: `docker image prune -f` (dangling images; with
   `--docker-prune-all` all unused images via `-a`) and `docker builder prune -a -f`
   (the entire build cache). Distributions without Docker are skipped; disable
   with `--no-docker-prune`.
7. **fstrim** – `fstrim -v /` as root in every distribution so that deleted
   blocks (including those just freed by Docker) are marked as free (disable with `--no-trim`).
8. **Stop WSL** – `wsl --shutdown`, then wait until every VHDX can be opened
   exclusively (at most `--timeout` seconds).
9. **Compact** – by default directly via the Windows Virtual Disk API
   (`virtdisk.dll`: `OpenVirtualDisk` → `AttachVirtualDisk` read-only →
   `CompactVirtualDisk` with progress reporting → `DetachVirtualDisk`), or
   alternatively with `--method diskpart` via a diskpart script
   (`select vdisk` / `attach vdisk readonly` / `compact vdisk` / `detach vdisk`).
10. **Restart WSL** – all previously running distributions are started again and,
   by default, kept alive by an invisible background process
   (`wsl -d <name> --exec sleep …`), because WSL otherwise shuts a distribution
   down a few seconds after its last client exits.
11. **Summary** – size before/after per disk, total, exit code.

### Modes

| Command | Behavior |
|---|---|
| `CompactWSLDisks.exe` | Real run (see above) |
| `CompactWSLDisks.exe --simulate` / `-s` | **Simulation**: discovers distributions, VHDX files and guest usage and shows the estimated savings. Changes nothing. |
| `CompactWSLDisks.exe --dry-run` / `-n` | **Dry run**: performs the analysis, then logs every step of the real run with the exact command as `[DRY-RUN] würde ausführen: …` without executing it. |

Note on both read-only modes: to measure guest usage, a stopped distribution is
briefly started and then stopped again (`wsl --terminate`). That is the only side effect.

### Options

```
-d, --distro NAME     only these distribution(s); repeatable or comma-separated
-x, --exclude NAME    exclude distribution(s)
    --all-users       also search HKEY_USERS\<SID>\...\Lxss of all loaded profiles
    --method api|diskpart   compaction method (default: api)
    --no-docker-prune no docker image/builder prune in the distributions
    --docker-prune-all  remove all unused images (docker image prune -a), not only dangling ones
    --no-trim         no fstrim before stopping
    --no-restart      do not restart WSL after compacting
    --no-keep-alive   only start distros, do not leave a keep-alive process
-y, --yes             no confirmation prompt
    --timeout SEC     time to wait for the VHDX files to be released (default 120)
    --log FILE        additionally write the log to a file (UTF-8)
    --json            print a JSON result report at the end of the output
-v, --verbose         verbose, including all invoked commands and their output
-h, --help / --version
```

Exit codes: `0` success, `1` error, `2` invalid arguments, `3` UAC for the
helper declined, `4` partially failed.

### Examples

```bash
CompactWSLDisks.exe --simulate
```

```bash
CompactWSLDisks.exe --dry-run --verbose
```

```bash
CompactWSLDisks.exe -y --log C:\Temp\wsl-compact.log
```

```bash
CompactWSLDisks.exe -d Ubuntu-22.04 --method diskpart
```

Sample simulation output:

```
ANALYSE
  Debian  (WSL 2, Standard, läuft)
      VHDX:            C:\Users\...\LocalState\ext4.vhdx
      Auf Datenträger: 164.57 GiB, maximal 1.00 TiB
      Belegt im Gast:  24.12 GiB von 1006.85 GiB (2.4 %)
      Freigebbar ca.:  139.66 GiB (84.9 %) → danach ca. 24.91 GiB
```

## Download

Ready-to-use builds are available on the
[Releases](https://github.com/cpfaffinger/CompactWSLDisks/releases) page: unzip `CompactWSLDisks-vX.Y.Z.zip` and start
`CompactWSLDisks.UI.exe` or `CompactWSLDisks.exe`. The only requirement is
.NET Framework 4.8 (included in Windows 10/11).

## Building

Requirements: .NET SDK (tested with 9.0) or Visual Studio 2022 with the
.NET Framework 4.8 targeting pack. The projects are SDK-style targeting `net48`.

```bash
dotnet build CompactWSLDisks.sln -c Release
```

```bash
dotnet test CompactWSLDisks.sln -c Release
```

Or use the `build.ps1` script, which builds, runs the tests and copies both
programs together with `CompactWSLDisks.Core.dll` to `dist\`. To distribute, the
contents of `dist\` are all you need. `./build.ps1 -Version 1.2.3` stamps a
specific version into all assemblies.

## Releases

Every push to `master` builds and tests the project with GitHub Actions
(`.github/workflows/release.yml`), bumps the version, creates the tag `vX.Y.Z`
and publishes a release containing `CompactWSLDisks-vX.Y.Z.zip` (the contents of
`dist\`) plus a SHA-256 checksum. Pull requests are only built and tested.

The commit message controls which part of the version is bumped:

| Commit message contains | Result |
|---|---|
| `#major` or `BREAKING CHANGE` | 1.4.2 → 2.0.0 |
| `#minor` or starts with `feat:` | 1.4.2 → 1.5.0 |
| anything else | 1.4.2 → 1.4.3 |
| `[skip release]` | built, but no release |
| `[skip ci]` | no workflow run |

The base version lives in `Directory.Build.props`. If the value there is higher
than the latest tag, it is used as-is (for a deliberate jump).

## Administrator rights

WSL is per user: the distribution registrations live in `HKCU`, and `wsl.exe`
(measuring, fstrim, `--shutdown`, starting) only affects the WSL instance of the
calling account. A process elevated via UAC, however, runs under *that* account
when separate admin accounts are used (e.g. `ca_user`) and sees no distributions
there. Therefore:

- The program (console and GUI) runs **in the context of the signed-in user**
  and controls WSL from there. It does not elevate itself.
- Only compaction requires administrator rights. Right after confirmation, the
  real run starts an **elevated helper** via UAC
  (`CompactWSLDisks.exe --compact-helper <job directory>`; for the GUI, the GUI
  EXE itself, without a window). The helper may run under a different
  administrator account; it waits until the main program has stopped WSL,
  compacts the files handed to it and reports progress and results back via
  files in `%ProgramData%\CompactWSLDisks\jobs\`.
- If the UAC prompt is declined, the real run aborts before WSL is stopped
  (exit code 3).
- If the program is already running elevated (admin console of the **same**
  user), it compacts directly without a helper. An admin console of a different
  account is not suitable because your own distributions are not visible there.

Simulation and dry run do not require administrator rights.

## Notes and limitations

- **Docker Desktop** with the WSL backend may restart its distributions
  (`docker-desktop`, `docker-desktop-data`) on its own after `wsl --shutdown`.
  The program warns if Docker Desktop is running; if compaction fails because of
  locked files, quit Docker Desktop first.
- **Docker cleanup** runs in every distribution where the `docker` CLI can reach
  a daemon. With Docker Desktop's WSL integration, that daemon lives in Docker
  Desktop's own disk, so pruning from an integrated distribution frees space
  there (Docker Desktop must be running for this). The `docker-desktop*`
  distributions themselves are not entered. Removed images have to be pulled
  again when needed, and the next `docker build` starts without cache. The
  simulation estimate does not include what Docker cleanup will free.
- The **estimate** is “used in guest × 1.03 + 64 MiB”. Without a successful
  `fstrim` (e.g. a distribution without `fstrim` or without discard support) the
  actual result can be considerably smaller.
- Attaching (read-only, without a drive letter) is not strictly required for ext4
  disks; if it fails, compaction proceeds anyway (warning in the log).
- With `--all-users`, other profiles are only read; `wsl.exe` can only measure,
  trim and start the distributions of the signed-in user.
- WSL distributions with sparse VHD enabled (`wsl --manage <name> --set-sparse true`)
  already release space automatically; compacting is then usually unnecessary,
  but harmless.

## Project structure

```
CompactWSLDisks.sln
Directory.Build.props           central version number
src/CompactWSLDisks.Core/       core library (net48), used by console, GUI and tests
  Cli/                          options and parser
  Core/                         logger with sinks, process calls (UTF-16/UTF-8 detection), UAC, file sizes
  Wsl/                          registry discovery, wsl.exe wrapper, df parser
  VirtualDisk/                  P/Invoke virtdisk.dll, API and diskpart compactors
  Engine/                       orchestration (events, cancellation, progress), estimation, JSON report
src/CompactWSLDisks/            console application (Program, help text)
src/CompactWSLDisks.UI/         WPF GUI (MVVM: MainViewModel, DiskRow, LogEntry)
tests/CompactWSLDisks.Tests/    xUnit tests incl. an integration test against a test VHDX
build.ps1                       build + tests + dist\
.github/workflows/release.yml   CI: build, test, version, release
```
