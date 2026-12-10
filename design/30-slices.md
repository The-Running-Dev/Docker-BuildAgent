# Slices — Docker-BuildAgent 2.0.0

Input: [`10-design.md`](10-design.md) and [`20-contract.md`](20-contract.md). Every name, error
code, exit status and invariant id below comes from the contract; this document introduces none.
Each slice is vertical: it reaches from an entry point a person invokes to whatever it persists, and
it leaves the system runnable.

**Order.** The design makes two bets that everything else rests on, so both are exercised first.
S1 bets that the public surface can be derived mechanically from declarations and compared against
an immutable asset of an older release — if it cannot, the compatibility promise has no enforcement
and the gate is decoration. S2 bets that a created-but-never-started container, named from a hash of
the *target's name* and attributed by label, gives a mutual exclusion that holds across every client
of the daemon, including through the rename in the middle of the critical section. Neither is
provable on paper.

**Issue coverage.** #1 → S2, S4, S5, S16. #11 → S6, S13, S14, S15. #12 → S6, S7, S8. #14 → *Blocked*, below.

## How this document is kept

Slices move from `## Outstanding` to `## Landed` as they ship. A re-run appends to `## Outstanding`
only; `## Landed` is never rewritten. Criterion ids are permanent: they are what the tracker matches
on, so a withdrawn criterion leaves a gap and the next id continues past it. Ids are never reused
and never renumbered. Gaps in the numbering below are withdrawn criteria, listed with each slice.

## Outstanding

S1–S13 have landed. S14 and S15 land the 2026-12-10 decisions on U-5 and U-15; S16 lands the
decision on recovering residue. S14 goes first: it bets that a Forge build type can resolve the
project file and then hand the resolved values to the existing PowerShell steps unchanged, across
the language boundary U-5 was about. The three are independent of each other.

## S14 — The docs-site build reads the project's configuration file
Status: done
Delivers: A project that builds its documentation site from the template can keep the site's
settings — which folder, which package manager, which template — in its project configuration file
like every other build type, and a mistake in that file is reported in full before anything is
cloned or installed.
Touches: `NodeTemplateParams` in `forge/Common/Parameters/`; a `node-template` Forge build project;
`BuildTypeCatalog` in `forge/Config`; the `node-template` route of `scripts/nuke/build.ps1`;
`samples/node-template/`; `design/docs-check-recorded.txt`.
Depends on: none.
Acceptance:
  - S14.1 `NodeTemplateParams` declares `AppDir`, `PackageManager`, `SkipInstall`, `IsProduction`
    and `NodeTemplateRepositoryUrl` as public properties, defaulting to `documentation`, none,
    `false`, `true` and `https://github.com/The-Running-Dev/Docusaurus-Template.git`;
    `BuildTypeCatalog.TryGetParamsType("node-template")` returns `NodeTemplateParams`.
  - S14.2 The derived surface manifest carries a `BuildParameter` item for each of the five, and the
    surface gate against the highest published release reports additions only.
  - S14.3 `build node-template` resolves the project file through Config before any template step
    runs: a `buildagent.yml` with `buildType: node-template` and `parameters: { app-dirs: site }`
    fails with `UnknownKey` naming `app-dirs` and `app-dir`, exits `2`, runs no `git clone` and
    creates no template directory (I18, I23).
  - S14.4 With `parameters: { app-dir: site, package-manager: pnpm }` in the file and no flag, the
    steps build `site/` with pnpm; with `--app-dir docs` on the command line as well, they build
    `docs/` (precedence, S7).
  - S14.5 The PowerShell spellings `-AppDir`, `-PackageManager`, `-SkipInstall`,
    `-IsProduction:$false` and `-NodeTemplateRepositoryUrl` still work on
    `build.ps1 node-template`, and the wrapper passes on only those the caller gave, so a value the
    caller did not give never overrides the file.
  - S14.6 With no project file, a `node-template` build runs the same steps in the same order as
    before the slice: clone (honouring a `#branch` suffix), copy without overwriting, run and then
    delete `template-setup.ps1`, install unless `skip-install`, `build:prod` when `is-production`,
    then `template-build.ps1`. Verified against a local template repository fixture, not the network.
  - S14.7 No second validator exists: `scripts/nuke/build.ps1` parses no configuration file, and the
    `node-template` route reaches Config only through the Forge build type (I23). This is S6's
    withdrawn criterion, returned.
  - S14.8 Both `samples/node-template/` files carry at least one `NodeTemplateParams` key and pass
    `SampleConfigurationTests`.
  - S14.9 The `AppDir`, `PackageManager`, `SkipInstall`, `IsProduction` and
    `NodeTemplateRepositoryUrl` lines leave `design/docs-check-recorded.txt`, and the docs check
    reports no finding for those names.
  - S14.10 Automated tests cover, and report the count of: the catalog mapping, an invalid
    `node-template` file stopping before the clone, file-supplied values reaching the steps, and a
    flag overriding the file.
Out of scope: porting the template steps to C#; the template clone path (`nodeTemplateDirPath`),
which stays an internal path of the wrapper; the changelog parameters (S15); changing the
`docs-template/` submodule or the site it builds.

## S15 — Changelog settings in the configuration file
Status: todo
Delivers: A project that writes its changelog with the forge build can set where the changelog
comes from and which file it writes in its project configuration file, instead of only on the
command line.
Touches: `ForgeParams` in `forge/Common/Parameters/`; `forge/Forge/Forge.cs`;
`design/docs-check-recorded.txt`.
Depends on: none.
Acceptance:
  - S15.1 `ChangeLogSource` and `ChangeLogFile` are public properties of `ForgeParams`,
    `ChangeLogFile` defaulting to `CHANGELOG.md`; the `Forge` build class declares neither as a
    field of its own.
  - S15.2 `--change-log-source` and `--change-log-file` keep their names and behaviour: with no file
    and no flag the changelog is written to `CHANGELOG.md` under the root directory, and
    `--change-log-file docs/CHANGES.md` writes it there instead.
  - S15.3 A `buildagent.yml` with `buildType: forge` and `parameters: { change-log-file: HISTORY.md }`
    writes `HISTORY.md` under the root directory; `change-log-files` in its place fails with
    `UnknownKey` naming `change-log-file`, exits `2`, and writes no changelog.
  - S15.4 The derived surface manifest gains a `BuildParameter` item for each of the two, and the
    surface gate against the highest published release reports additions only.
  - S15.5 The six `change-log-source` and `change-log-file` lines leave
    `design/docs-check-recorded.txt`, and the docs check reports no finding for those names.
  - S15.6 Automated tests cover, and report the count of: the default file, a flag-supplied file, a
    file-supplied file, and the misspelled key.
Out of scope: how the changelog is generated or what its sources mean; `NodeTemplateParams` (S14);
any other `[Parameter]` field of the `Forge` build class that is not a build setting.

## S16 — Finishing the restore of an interrupted update
Status: todo
Delivers: When an update was interrupted after it took the old container down — a dropped
connection, a rebooted host — an operator can put the old container back under its name with one
command, instead of renaming and starting containers by hand and editing the update log. This
returns S5's withdrawn S5.5, S5.6 and S5.7.
Touches: the tool's `update --recover` command; `UpdateOutcome`; the Updater's restore path; the
update log; the `ResiduePresent` refusal message.
Depends on: none.
Acceptance:
  - S16.1 With the prior container present, a replacement holding the target's name and an open
    record, `update --recover <container>` removes the replacement, renames the prior container to
    the target's name, starts it, writes `Recovered` as the open record's outcome and exits `0`.
  - S16.2 With the prior container present and no container holding the target's name, it renames
    and starts the prior container, writes `Recovered` and exits `0`.
  - S16.3 With an open record, no prior container and the target present under its own name — an
    interruption before the rename — it starts the target as it stands, writes `Recovered` and
    exits `0`.
  - S16.4 With no prior container and no open record for the target, it creates, removes, renames,
    starts and writes nothing, takes no lock, says there was nothing to recover, and exits `0`.
  - S16.5 With any lock for the target, before or past its deadline, it refuses with `21`, names the
    lock's owning host, process and age and `update --clear-lock` as the action that clears it, and
    changes nothing (I31, I32).
  - S16.6 It holds the target's lock from before its first change until it exits, and releases it
    on every exit path, including a failure.
  - S16.7 When the prior container cannot be returned — the rename or the start fails, or no
    container is left to start — it exits `12` (`RestoreFailed`), leaves standing whatever stands,
    names what it found, and releases the lock.
  - S16.8 It never completes the update forward: it pulls no image, never starts the replacement,
    and never writes `Succeeded`.
  - S16.9 It changes no volume, mount or the data they hold (I43).
  - S16.10 `UpdateOutcome` has `Recovered`; a record completed by S16.1 reads back from the update
    log with `Outcome` `Recovered` and `CompletedAt` set, and a following `update <container>` no
    longer refuses on residue.
  - S16.11 The `ResiduePresent` refusal of `update` names `update --recover <container>` as the
    action that clears it, both for a prior container and for an open record; it no longer tells the
    operator to remove containers or edit the update log by hand.
  - S16.12 Automated tests against the fake runtime cover, and report the count of, S16.1 to S16.7;
    the round-trip probe tests exercise S16.1 against a live Linux daemon where that suite runs. The
    Windows gap stays as the contract states it.
Out of scope: completing an interrupted update forward; any automatic reclaim of a lock; recovering
volume or mount data; changing what happens to the prior image pin; the corrupt-log refusal.

## Landed

A heading and one line per slice, from the git history and the tracker as of `93dbe28`. The full
criteria for each slice are the checklist in its tracker issue and this file at that commit
(`git show 93dbe28:design/30-slices.md`); criterion ids stay permanent, and the withdrawn ones are
named in the lines below. Where a slice landed with a stated gap, the gap is in its line.

### S1 — The public surface, derived and compared
#27, PR #49, merged 2026-09-21. The surface model, manifest derivation and comparison are in `forge/Surface`. The issue closed with S1.11 unticked: nothing outside `forge/Surface` uses `SurfaceGate`, and no workflow attaches the manifest asset or runs the gate, so no release is yet stopped by it.

*Correction, 2026-12-10 (#125):* S1.11 has since been delivered by the release entry point (2026-10-06 decision). `forge/Publish` runs `SurfaceGate` against the highest published release's `surface-manifest.json` before any sink is written, and every release from v2.0.0 carries that asset. The line above is kept as it was written.

### S2 — Update a running container, or refuse without touching it
#28, PRs #50 and #51, merged 2026-09-24. The Updater is in `forge/Update`. S2.14 and S2.15 could not be honored as worded (2026-09-21 entry in `90-decisions.md`). Live-daemon behaviour on Windows is the stated gap of S2.23.

### S3 — A version publishes exactly once
#29, PR #52, merged 2026-09-25. The `Release` namespace is in `forge/Release`, proved against fakes; the release workflows call `ReleasePipeline` through `forge/Publish` (2026-10-06 decision on the release entry point, which closes the 2026-09-25 gap); the `PublishToGitHub` target remains for consuming repositories' own releases. `concurrency: group: buildagent-publish` is on all three publishing workflows. S3.8 and S3.9 are withdrawn.

### S4 — When the new image does not come up, the old one comes back
#30, PR #53, merged 2026-09-25. Health wait, restore and exit statuses `10` to `12` are in `forge/Update`. S4.13 is withdrawn.

### S5 — Clearing a lock left by an update that was killed
#31, PR #56, merged 2026-09-26. `update --clear-lock` is in `forge/Update`. S5.5, S5.6 and S5.7 are withdrawn.

### S6 — One configuration file per project, validated completely
#32, PR #57, merged 2026-09-27. Discovery, parsing and validation are in `forge/Config`. The issue closed with S6.14 unticked; S13 delivered it for the four build types. The criterion that `node-template` call the validator is withdrawn (U-5).

### S7 — One predictable precedence across every source
#33, PR #58, merged 2026-09-27. The precedence merge is in `forge/Config`.

### S8 — A working example for every build type, in both formats
#34, PR #59, merged 2026-09-28. The ten samples are under `samples/`, validated by `forge/Config.Tests/SampleConfigurationTests.cs`.

### S9 — The PowerShell module runs its own image version
#35, PR #60, merged 2026-09-28.

### S10 — Documentation cannot name what the product does not have
#36, PR #61, merged 2026-09-28. The docs check is `forge/DocsCheck`.

### S11 — One page that states the promise, and a way to move to 2.0.0
#37, PR #62, merged 2026-09-28.

### S12 — Every document about a public surface has one owner
#38, PR #63, merged 2026-09-28.

### S13 — The build reads the project's configuration file before it runs
#69, PRs #71 and #73, merged 2026-09-30 and 2026-10-01. `Base.Build` resolves the project file before generating any environment file. The `node-template` flow is not covered (U-5).

## Blocked

Each item names a contract `## Unresolved` entry. None may be answered by an implementing slice.

**The global tool's published entry point — issue #14 (U-1).** Resolved by the 2026-10-06 decision
on the tool's identity: the package is `BuildAgent.Tool` on nuget.org, the command is `build-agent`,
and the module goes to the PowerShell Gallery. The tool's `ToolCommand` manifest items are no longer
blocked; no slice derives them yet.

**The `node-template` flow's route to Config and the parameters outside the manifest (U-5,
U-15).** Resolved by the 2026-12-10 decisions: `node-template` becomes a Forge build type with a
`NodeTemplateParams` class, and `ChangeLogSource` and `ChangeLogFile` move to `ForgeParams`, so no
build setting is declared outside a `*Params` class. Unblocked; S14 and S15 land them, and S14
returns S6's withdrawn single-validator criterion.

**Resume safety, claim atomicity, the `latest` move and the Updater's notifier (U-6, U-7, U-9,
U-8).** Resolved by the 2026-10-03 decisions: the claim records each artifact's identity and a
resume skips a sink only on a match, the claim starts with an atomic git ref, `latest` moves last,
and the Updater owns its webhook notifier and depends on no Build-types code. The code holds all
four: `SinkArtifactMismatch` in `forge/Release`, the `refs/release-claims/` ref in
`GitHubReleaseClaimStore`, `ImageLatestTagPublisher` run after the release is published, and
`forge/Update/UpdateNotifier.cs`.

**The unsupported container shape list (U-10).** Resolved by the 2026-10-06 decision on
unreproduced settings: beyond anonymous volumes and legacy container links, the update refuses
every setting the replacement does not carry over, and carries the logging configuration over.


**Recovering prior-container residue.** Resolved by the 2026-12-10 decision on recovering residue: the contract adds
`build-agent update --recover <container>`, which always rolls back to the prior container and refuses
while any lock exists. Unblocked; S16 lands it and returns S5's withdrawn criteria.

---

Run `/track` next to open issues from these slices. This document opens none.
