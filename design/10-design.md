# Design — Docker-BuildAgent

Input: [`00-brief.md`](00-brief.md). Decisions made here are logged in [`90-decisions.md`](90-decisions.md); this document gives the architecture they add up to. Parameter names, config keys, exit-code values and message texts belong to `20-contract.md`, not here. Anything the tree already declares (Params classes, workflow files, the module manifest) is pointed at, not copied.

## Data model

### Release version

- **Identity:** a SemVer 2 string, without the `v` prefix. The git tag and release tag add the prefix.
- **Derived from:** GitVersion over the commit being released, unless a CI dispatch supplies a version. A supplied version passes the same validation and the same existence check as a computed one. No step skips the check.
- **One value per release:** CI computes it once and stamps it into all three artifacts: the image's versioned tag, the global tool package, and the PowerShell module. A version already in the tree (for example the module manifest's) is overwritten at release and is never authoritative. The stamping is what makes "one shared version" true by construction, not by convention.
- **Constraint:** the major must not be lower than the highest released major. Fixes ship only in the current major, so a release against an older major is refused.
- **Persisted:** as the git tag, the GitHub release, and the version on each of the three sinks.

### Release claim

The record that settles whether a version exists. It exists so the check does not rest on any single sink enforcing it.

- **Identity:** the version.
- **Fields:** the version, the commit SHA it was claimed for, state (claimed or published), the assembled release notes, the surface manifest (below), and each versioned sink's artifact identity: the image digest, the global tool package's content hash and the PowerShell module package's content hash.
- **Artifact identity:** recorded for a sink immediately before every write to that sink, so a sink that holds the version always has the identity of the artifact this claim wrote there; a rebuild never replaces the identity of a sink that already holds the version (2026-10-04 decision). A package's content hash is the SHA-256 over its entries in ordinal path order, each taken as its path and content, excluding the repository signature file `.signature.p7s`, so a feed that signs a package on upload serves the same identity it was pushed with.
- **Persisted as:** a git ref `refs/release-claims/v<version>` pointing at the commit, and a GitHub release. The ref is created first, through the refs API, which refuses a ref that already exists, so of two runs claiming one version only one creates it. The release is a draft while claimed and becomes a normal release when published. Nothing else is persisted, and nothing is held in memory across runs.
- **Lifecycle:** claimed before any sink is written, then published after every versioned sink holds the version.
  - A ref at the same commit is a resumable claim; a draft for the same SHA, or no draft yet, resumes under it.
  - A ref at another commit, a draft for another SHA, or a published release means the version exists. A published release for the run's own commit admits only the completion re-run in Control flow 2, step 2, which moves `latest` and writes nothing else.
- **Derived:** "the version exists" is true when any of these holds:
  - a published release exists;
  - a claim ref or a draft exists for a different SHA;
  - any sink holds the version without a matching claim.

  Sinks are read, not trusted to refuse. A sink artifact matches the claim only when its identity equals the identity the claim records for that sink; a sink holding the version with no recorded identity does not match.

### Surface manifest

A machine-readable description of every protected surface that can be compared mechanically.

- **What it records, for each item:** a name, a comparable value, and a deprecated flag with the version it was deprecated in. For a parameter or a config key the value is its type and default; for every other item it is whatever that surface declares — an entrypoint, a mount point, a position in an ordered list. **An item whose value cannot be recorded is not in the manifest**, because the gate fails on any difference and cannot fail on what it does not hold.
- **What it covers:**
  - build types, and the parameters and defaults of each;
  - project configuration keys and supported schema versions;
  - global tool commands and their parameters;
  - PowerShell module exported commands and their parameters;
  - the ordered list of Docker-template discovery locations;
  - image invocation inputs: entrypoint, `build` command, mount points, and the environment variables it reads.
- **Derived from:** the declarations that define each surface: Params classes, the config schema, module exports, and the image definition. It is never hand-written. The module's existing generated parameter file is the precedent, and is one projection of this manifest.
- **Persisted as:** an asset of each release, so that the next release's baseline is whatever was actually shipped, not a copy that could have been edited.
- **What it cannot record:** behaviour. Documented-behaviour changes are not in it, and stay a release-notes duty.

### Project configuration file

- **Identity:** one file at the project root, with a fixed base name and a YAML or JSON extension.
- **Fields:**
  - a required schema version;
  - parameter values whose keys are the same parameter vocabulary the manifest records.

  A key exists if and only if a build parameter exists.
- **Schema version:** independent of the product version. It is bumped only when the file's own shape changes incompatibly. Each product release supports a declared set of schema versions, and that set is itself a manifest item.
- **Secrets not accepted:** parameters marked as secrets are rejected in the file. A project file is committed and copied into build contexts, and the brief forbids secrets reaching images or logs.
- **Persisted:** consumer-owned and read-only to the product.
- **Resolved configuration:** the in-memory result of merging every source, with each value's source recorded. It is never written to disk. Secret values stay redacted wherever it is displayed.

### Configuration precedence

Highest first. Each tier shadows everything below it.

1. **Invocation arguments**, including arguments the global tool or module passes through on behalf of their caller.
2. **Module configuration** (`Set-BuildAgentConfig` parameters). It arrives as arguments at the container boundary, but ranks below the caller's explicit arguments, which is the module's existing merge rule.
3. **Process environment**, including values `set-environment.ps1` sets.
4. **Map-derived environment:** values generated from the build map file. Today this file is loaded over the process environment. From 2.0.0 it no longer overwrites an already-set variable, and the migration guide records that change.
5. **Project configuration file.**
6. **Declared defaults.**

The app env map file is not a configuration source. It generates an output of the build (the built app's environment) and draws its values from the resolved configuration and environment. It is therefore outside the precedence order.

### Container update record

- **Identity:** a generated update id.
- **Fields:**
  - the container name and container id;
  - the prior image id and the requested image reference;
  - the new image id;
  - the prior container's retained name;
  - the options in effect: health timeout and restore on or off;
  - start and end times;
  - the outcome.
- **Excluded:** container environment, commands and mounts. Inspect output carries consumer secrets.
- **Persisted:** as append-only log entries in a per-user state location on the machine running the command. The start entry is written and flushed before the first change, and the outcome entry after the last. A start without an outcome is the durable evidence that an update was interrupted.

### Update lock

- **Identity:** a created-but-never-started container whose name is derived deterministically from the **target container's name**, hashed so that any name an operator may pass yields a valid container name. The Docker daemon enforces name uniqueness atomically, so the lock is a mutex at the daemon. It holds across every client of that daemon, not only one machine's processes.
  - The key is the name, not the container id, because the id under that name **changes inside the critical section**: the update renames the original away and creates the replacement under the same name (*Control flow* → *An operator updates a named container*, step 8). A lock keyed on the id would stop naming the same thing part-way through the operation it guards, and a second update resolving the name during the health wait would derive a different lock and acquire it. The brief's invariant is written over the name an operator passes, so the lock is too.
- **Fields:** carried as labels: owner machine, process, update id, acquisition time, and a deadline (acquisition time plus the stop grace period, the health timeout, and a fixed margin — the phases that remain inside the section once the pull is outside it).
  - The deadline is **diagnostic, not an authorization**. It is how a refusal words itself, never a licence to act. A clock skew therefore changes only how a message reads, never whether two processes can mutate one container.
- **Image:** the target's current image, which is always present locally. Taking the lock therefore never pulls.
- **Lifecycle:** created at step 4 and removed at update end on every path.
  - **A lock is never taken over automatically.** A lock past its deadline is reported — owner machine, process, age, and how far past — and the update refuses. Removing a lock does not stop the process that holds it, so a takeover would put two owners inside a section designed for one; the owner re-reading its own lock cannot close that gap either, because Docker offers no fencing token to make the check and the next container operation one act.
  - Refusing costs nothing that was previously recovered automatically. A crash from step 6 onward strands a pin, an outcome-less start entry, or a prior container, and *Failure modes* → *Process interruption* already recovers those through the residue refusal rather than through the lock. The only window a takeover ever covered was a crash during the pull, and the pull is now outside the lock.
  - Clearing the lock of a dead update is an operator action, reported by the refusal and specified as a contract item — the same posture this design already takes for completing a restore from residue.
- **Persisted:** in the daemon.

### Prior image pin and prior container

- **Prior image pin:** a product-owned tag per target container, pointing at the prior image id. Exactly one pin per container is kept; the next successful update replaces it. The pin keeps the prior image from being pruned after the prior container is removed.
- **Prior container:** the target container itself, stopped and renamed to a product-owned name for the duration of an update.
  - Restore renames it back and starts it. Restore is therefore exact: nothing is recreated from inspect output.
  - It is removed when an update ends in success, or ends unhealthy with restore disabled.
  - A labelled prior container is **residue** of an interrupted update when the lock for the name it was renamed from is absent, or is present and past its deadline. That test is sound only because the lock is keyed on the name: the lock outlives the rename, so its presence is what separates an update still running from one that died. The update log cannot make that distinction — it is per-user and per-machine, so another client of the same daemon cannot read it, and a start without an outcome reads identically in both cases.

## Module boundaries

| Module | Owns | Depends on | Exposes |
|---|---|---|---|
| **Surface model** | Derivation of the surface manifest from declarations; manifest comparison rules (removal, rename, changed default, removal of a non-deprecated item) | Declarations in Build types, Config | The manifest and a comparison result |
| **Config** | Schema per schema version, discovery of the project file, validation, precedence merge, and source attribution | — (reads declarations it is given) | A resolved configuration, or a validation failure listing every error found |
| **Build types** | The five build types (Forge/NUKE and the node-template script flow), Docker-template discovery, image build and push, and notifications | Config, Docker CLI, registry, GitHub API, external template repository | `build <type>` inside the image |
| **Image** | The runtime environment and bundled tools, and the `build` entry that dispatches to Build types | Build types | The image invocation surface |
| **Launchers:** global tool and PowerShell module | Translating a host invocation into one image invocation (mounts, environment passthrough, Docker host, arguments), and pinning the image version | Image (by version, as a black box), Docker on the host | `build <type>` on the host. The module also keeps its own contract in `PSModule.requirements.md` |
| **Updater** (inside the global tool) | Container update, lock, prior pin, restore, update log, outcome status, and its own webhook notification | Docker daemon API | The update command |
| **Release pipeline** | Version computation, claim, stamping, release-notes assembly and section gate, surface comparison gate, and publishing to all sinks | Surface model, Build types (to build the image), GitHub API, registry, .NET tool feed, PowerShell Gallery | CI workflows; no consumer surface |
| **Docs check** | Checking published docs, README and module help against the surface manifest and the tree on every change | Surface model | A pass/fail gate in PR CI |

The dependencies run one way:

```
Docs check ───────► Surface model ──► Config
Release pipeline ─► Surface model
Release pipeline ─► Build types ────► Config
Image ────────────► Build types
Launchers ········► Image            (by published version, not by code)
```

- **Acyclic:** Config depends on nothing in the product. The Surface model reads declarations without executing builds. Nothing depends on the Release pipeline, the Docs check, the Launchers or the Updater.
- **Launchers:** the launch path depends on the Image only through its published invocation surface and shares no code with Build types.
- **Updater:** depends on no other product module. It notifies through its own small webhook sender, which shares only the webhook setting's name with the notifications in Build types and no code, so the global tool takes no reference into Build types (2026-10-03 decision).
- **node-template:** runs as a Forge build type with a `NodeTemplateParams` class, so Config resolves its configuration in-process before the PowerShell steps run, and there is exactly one validation contract (2026-12-10 decision on U-5).

## Control flow

### 1. A consumer runs `build <type>` (in the image, or on the host through the global tool or module)

1. **On the host (launchers only):**
   - The launcher resolves the image reference: its own version, unless overridden (the module's `DockerImage` setting, the tool's `BUILD_AGENT_IMAGE` variable). Both launchers pin to their own version (2026-09-20 decision; 2026-10-25 decision on the host build launcher).
   - It resolves the Docker host and forwards the explicit arguments. For the module, it also forwards module configuration at its own precedence tier. The tool forwards, by name only, the environment the build reads: the parameter environment names, the names the `.build/` map files read, and the CI variables (2026-10-25 decision on the host build launcher).
   - In a GitHub workflow, the root `action.yml` installs the tool at the version of the tag it is used at and runs it, so the workflow inherits the same pinning.
   - It runs one container with the workspace mounted, and returns the container's exit status unchanged.
2. **In the image:** `build` validates the type against the accepted set, and Build types starts the requested type.
3. **Config:**
   - locates the project file (both formats present is an error);
   - parses it, checks its schema version against the supported set, and rejects unknown keys and secret keys;
   - merges all sources in precedence order.

   Every error is reported together, before any build step runs.
4. **Deprecation warnings:** using a deprecated item (parameter, key, command or build type) emits a warning naming the item and the version it will be removed in. The build continues.
5. **The build runs:**
   - For image-producing types, template discovery walks the manifest's ordered locations when no Dockerfile exists.
   - Push and GitHub publishing happen only under the existing conditions (forced, or non-local and not a dry run).
6. **Notification** is attempted when configured. Generated environment files are removed on every exit path.

### 2. A maintainer releases a version (CI dispatch or a version tag push)

A push to `main` is not a release: it moves `latest` only, and writes no version to any sink (2026-09-20 decision).

The Release workflow, dispatched by hand or started by a pushed `v*` tag, runs the steps below through one entry point, `forge/Publish` (2026-10-06 decision on the release entry point; one workflow for both triggers, 2026-12-09 decision).

Steps 1–5 write nothing. The first write is step 6.

1. Run tests. Take the version from the pushed tag, or from GitVersion's `MajorMinorPatch` with the dispatch's pre-release label. **Fail** on a label that is not one identifier of letters and digits.
2. **Refuse** if the version exists (derived rule in *Release claim*), if its major is below the current major, or if a version tag already points at a different commit.
   - **Release from its own tag:** a version tag at this run's commit, with no claim and no versioned sink holding the version, is the release being made from that tag, not an existing version (I5).
   - **Completion re-run:** when the version's release is already published for this commit, the run does not refuse and does not publish. It checks that the git tag points at this commit and that every versioned sink holds the version with the identity the claim records, then performs step 9 alone and stops (2026-10-04 decision). A sink that does not match fails with `SinkArtifactMismatch`; a version that is not the highest published release is refused as `VersionAlreadyExists`, so a re-run never moves `latest` back to an older release. This writes no versioned sink, so I5 holds.
3. Derive the surface manifest. Load the baseline, which is the manifest asset of the highest published release below this version.
   - **Fail** on *any* difference from the baseline unless the major increases, except the compatible set: adding an item, marking an existing item deprecated, and adding a supported schema version.
   - **Fail** on removal of an item the baseline did not already mark deprecated, at any major.
   - The baseline is a stable release; a pre-release is never one (I8).
   - 2.0.0 and its pre-releases have no baseline and are judged only by the migration guide. For every other release a missing baseline fails.

   The rule is a whitelist so that it cannot fall behind the manifest: a list of forbidden differences leaves each field later added to the manifest unchecked, and reports nothing when it does.
4. Assemble release notes. The body is the version's authored page under `documentation/docs/release-notes/` when one exists, without its front matter, title and not-yet-released notice and with its relative links made absolute at the commit; otherwise it lists the commit subjects since the previous release tag, leaving out each commit whose pull request (named by the squash merge's trailing `(#N)`) ticks "Skip release notes" without ticking "Include in release notes"; a pull request that cannot be read keeps its commit, with a warning. Mechanically detected breaking changes and deprecations are inserted into their sections. **Fail** if either section heading is missing from the final body. An empty section carries an explicit "none".
5. Build every artifact with the version stamped in, and compute each artifact's identity: the image digest and the two packages' content hashes. Nothing is pushed or recorded yet. Builds are not byte-reproducible, so a resume computes new identities here; step 7 uses them only for sinks that do not yet hold the version.
6. **Claim:** create the ref `refs/release-claims/v<version>` at the commit through the refs API, then the draft release bound to the commit SHA, with notes and manifest attached.
   - **The ref exists at this commit:** this is a resume; continue under it, creating the draft if it is absent.
   - **The ref exists at another commit:** refuse. Another run holds the version.
7. Publish to the versioned sinks in a fixed order: image versioned tag, global tool, PowerShell module. A sink that already holds this version is skipped, not rebuilt, **only when its artifact's identity matches the one the claim records**; this is what makes a retry resume. Every sink that already holds the version is compared before any sink is written, and a mismatch fails with `SinkArtifactMismatch` naming the sink, with nothing written by this run. For each sink that does not hold the version, the run records this build's identity for it in the claim, then writes it.
8. Create the git tag if absent, then publish the release, marked as a pre-release for a pre-release version. The docs-site build dispatch follows.
9. Move `latest` to this version when it is stable and at or above the highest published stable release; a pre-release never moves it. It moves last, so a release that is not yet published never moves it (I4). A failure here leaves a complete, published release and a stale `latest`, which is fixed by re-running the release for the same commit: the completion re-run in step 2 performs this step alone.

### 3. An operator updates a named container (global tool)

Steps 1–3 change nothing and take no lock. Step 4 creates the lock and step 5 checks; the first change to the target happens at step 6.

1. Resolve the name to a container id and inspect it.
2. **Refuse** on either of two distinct grounds. They fail for different reasons and are two rules, not one list.
   - The prior configuration cannot be **restored** exactly: the container is auto-removed on stop, or it is managed by an orchestrator.
   - The replacement cannot be **created faithfully** from the target's inspected configuration, because the target uses configuration that inspect output does not round-trip — anonymous volumes, links, and some network and runtime options. Which shapes are supported and which refuse is a contract item; this document states the rule, not the list.
3. Pull the requested image. This happens **before** the lock is taken, so the one unbounded phase of the update is outside the critical section and a slow pull can never be mistaken for a dead owner.
   - A pull failure ends the update with nothing changed and no lock taken.
   - A new image id equal to the prior one ends with a logged no-op success.
   - Two updates of the same container may both reach this step. The pull mutates no shared state, so the loser of the race has wasted work and nothing more.
4. Acquire the lock. **Refuse** if a lock exists. A lock past its deadline is reported as a probable dead update, not taken over.
5. **Refuse** if there is residue of an interrupted update, reporting the residue and its log entry.
6. Pin the prior image. **Refuse** if the pin cannot be created ("the prior image cannot be kept").
7. Write and flush the start entry. **Refuse**, and remove the new pin, if it cannot be written.
8. Stop the target and rename it to its prior-container name. Create a new container with the original name, the new image and the inspected configuration, then start it.
   - **The replacement differs from the target in image only.** Inspect output is the only available source for the rest, and it is lossy (*Alternatives considered* → *Preserving and restoring the prior version*), so this invariant is held by the creation refusal at step 2 — not by anything observed here or at step 9.
9. Wait for the new container's own health status until the timeout:
   - `healthy` → **success**;
   - the container is not running and will not be restarted → **fail**;
   - no declared health check → **fail**;
   - deadline reached → **fail**.

   An `unhealthy` status does not end the wait early, because a check may recover within its own retry window.
10. **On success:** remove the prior container, replace the pin, write the outcome entry, release the lock, and exit with success.
11. **On failure with restore on:**
    - remove the new container, rename the prior container back, and start it;
    - write the outcome entry and release the lock;
    - exit with the "restored" status.

    The restored container's health is reported, not re-gated.
12. **On failure with restore off:** leave the new container running, remove the prior container, keep the pin, write the outcome entry, release the lock, and exit with the "unhealthy, not restored" status.
13. **Notification:** optional, sent after the outcome is logged. Its failure never changes the exit status.

## Failure modes

### Build path

**Project configuration**

- **What fails:** a malformed file, both formats present, a missing or unsupported schema version, an unknown key, or a secret key.
- **Detection:** Config validation before any build step.
- **System response:** abort with every error listed. Nothing is built, and no environment file is generated.
- **User sees:** a non-zero exit, with each error naming the file, the key and the rule.
- **State left behind:** none.

**Environment and map files**

- **What fails:** a map-file entry has an empty value.
- **Detection:** env file generation.
- **System response:** abort, as today.
- **User sees:** the name of the unresolved key.
- **State left behind:** the partially generated env file is removed on exit.

**Deprecated input**

- **Detection:** at config resolution.
- **System response:** warn and continue.
- **User sees:** the item and the version it will be removed in.

**Docker CLI or daemon, including the socket**

- **What fails:** the daemon is unreachable or permission is denied.
- **Detection:** the first Docker call.
- **System response:** abort the build.
- **User sees:** the Docker error, plus the Docker host in use. Credentials in the host URL are stripped.
- **State left behind:** local images may be partially built.
- **Retry:** re-running is safe, because builds are isolated.

**Registry**

- **What fails:** pull rate limits (anonymous), push authentication, or a network or proxy failure.
- **Detection:** the Docker exit status.
- **System response:** abort. The build path never retries automatically.
- **User sees:** the registry error with tokens redacted.
- **State left behind:**
  - **Build path:** `latest` and the versioned tag may diverge on a push-order failure. This is acceptable only because the build path is not a release; the release path's ordering and claim govern published versions.

**External template repository (node-template)**

- **What fails:** the clone fails, or the branch is missing.
- **Detection:** the git exit status.
- **System response:** abort before copying anything.
- **User sees:** the repository and branch.
- **State left behind:** the workspace is unchanged. Copies never overwrite.
- **Compatibility:** the fetched template content is not a protected surface. It is external, and is not named by the contract.

**Docker-template discovery**

- **What fails:** no Dockerfile, and no template for the detected app type in any location.
- **Detection:** discovery.
- **System response:** abort.
- **User sees:** every location searched, in order.

**Secrets**

- **What fails:** a secret reaches a log or an image.
- **Detection:**
  - **Logs:** the redaction pass on all display output, extended to every parameter marked secret, not only token-shaped patterns.
  - **Images:** secrets are rejected in the project file, and generated env files are removed before a build context is sent.
- **Residual risk:** a consumer's own Dockerfile copying secrets it was handed is consumer code. The documentation says so.

**Launchers (global tool, module)**

- **What fails:** Docker is missing on the host, the image version cannot be pulled, or the workspace path cannot be mounted (Docker Desktop file sharing).
- **Detection:** the docker exit status before the build starts.
- **System response:** the launcher reports and exits non-zero. It never falls back to `latest` or to any other version.
- **User sees:** the image reference, and whether the failure was the pull or the mount. When `docker run` itself refuses (status 125), the tool says the mount was most likely refused and passes 125 through unchanged (2026-10-25 decision on the host build launcher).

### Release path

**Version already exists**

- **Detection:** the claim check reads the claim ref, the GitHub releases and every sink before any write.
- **System response:** refuse. This applies equally to computed, dispatched and tag-triggered versions.
- **User sees:** which record shows the version exists.
- **State left behind:** none.

**Surface comparison gate**

- **What fails:** a manifest difference step 3 does not place in the compatible set, or a removal without prior deprecation.
- **Detection:** manifest diff.
- **System response:** fail before the claim.
- **User sees:** each differing item, what changed about it, and the rule it broke or the absence of one that admits it.

**Release notes gate**

- **What fails:** a required section is missing.
- **Detection:** the notes check.
- **System response:** fail before the claim.

**Partial publish**

- **What fails:** one sink fails after earlier sinks succeeded.
- **Detection:** the sink step's exit status.
- **System response:** stop. The claim stays a draft.
- **State left behind:** the claim ref, a draft release, and some sinks holding the version. Nothing is deleted, because tags are immutable and published packages cannot be withdrawn cleanly.
- **Retry semantics:** a re-run for the **same commit** resumes: sinks whose artifact identity matches the claim are skipped, and the rest are published. A re-run from a different commit is refused. `latest` moves only after the release is published, so a partial release never moves `latest`.

**Sink artifact does not match the claim**

- **What fails:** on a resume, a sink holds the version with an artifact whose identity differs from the one the claim records: an orphaned or externally published artifact under this version.
- **Detection:** the identity comparison at step 7, which runs for every sink holding the version before any sink is written.
- **System response:** fail with `SinkArtifactMismatch` naming the sink. This run writes nothing. A human resolves it.
- **State left behind:** what the earlier run left, unchanged.

**Claim race**

- **What fails:** two runs for the same version both pass the existence check, which the concurrency group should have prevented.
- **Detection:** the refs API refuses the second run's claim ref, because the first run's already exists.
- **System response:** the second run reads the ref. At another commit, it refuses; at its own commit, it is a resume of the same release.
- **State left behind:** none from the refused run.

**`latest` move**

- **What fails:** moving `latest` fails after the release is published.
- **Detection:** the move's exit status.
- **System response:** fail, naming `latest` as the one sink not moved.
- **State left behind:** a complete, published release; `latest` still names the previous version.
- **Retry semantics:** re-run the release workflow for the same commit. It finds the release published, checks the git tag and every versioned sink against the claim, and moves `latest` alone (Control flow 2, step 2, completion re-run). It writes no versioned sink, and it refuses when a newer release has been published since.

**GitHub API**

- **What fails:** the API is unavailable or permission is insufficient.
- **Detection:** the API response.
- **System response:** before the claim, fail with nothing written. After the claim, same as partial publish.

**.NET tool feed and PowerShell Gallery**

- **What fails:** the Trusted Publishing login to nuget.org fails, the PowerShell Gallery key is missing, the feed rejects a duplicate, or indexing is delayed (2026-10-17 decision on Trusted Publishing).
- **Detection:** the login step, then the push response. A version-visibility check runs as part of the existence check.
- **Consequence:** a feed rejecting a duplicate is a second line of defence, not the check. An indexing delay can make a just-published package invisible to a re-run's existence check; the claim, not feed visibility, is what the resume logic keys on.

**Git tag**

- **What fails:** the tag exists on a different commit, or tag creation fails.
- **Detection:** check before the claim; tag creation after the sinks.
- **System response:** refuse before the claim. A failure after the sinks leaves the draft, and a re-run resumes at tag creation.

### Update path

**Target container**

- **What fails:** it does not exist, is auto-remove, is orchestrator-managed, or carries configuration the replacement cannot be created faithfully from.
- **Detection:** inspect.
- **System response:** refuse.
- **State left behind:** none.
- **Why this is a refusal and not a check after the fact:** step 9 gates on the new container's own health, and a container that lost an anonymous volume can be entirely healthy. Health is not evidence of configuration fidelity. Success then removes the prior container, so the loss would be both undetected and unrecoverable — which is why the only place to catch it is before anything changes.

**Lock**

- **What fails:** a lock is held, whether by a running update or by one that died holding it.
- **Detection:** lock creation fails on the name conflict; the deadline label is read to word the message.
- **System response:** refuse, in both cases. The design cannot distinguish a dead owner from a slow one and does not guess.
- **User sees:** the lock's owner machine, process and age; past its deadline, that it is probably a dead update, and the operator command that clears it.
- **State left behind:** none.

**Residue**

- **What fails:** a labelled prior container exists, or a log start entry has no outcome.
- **Detection:** inspection at start.
- **System response:** refuse before changing anything.
- **User sees:** the residue and the interrupted update's id. The operator completes the restore with `build-agent update --recover <container>`, after clearing a dead update's lock with `--clear-lock` (2026-12-10 decision on recovering residue).

**Registry pull**

- **What fails:** auth, rate limit, network, or an unknown reference.
- **Detection:** pull status.
- **System response:** end the update with nothing changed, and log the outcome.
- **State left behind:** none, and no lock — the pull runs at step 3, before the lock is taken. This is why the update's slowest and least predictable step cannot strand one.

**Prior image pin**

- **What fails:** the tag operation fails.
- **Detection:** the Docker API.
- **System response:** refuse ("prior image cannot be kept").
- **State left behind:** none.

**Update log**

- **What fails:** the state location is unwritable or the disk is full.
- **Detection:** write and flush.
- **System response:**
  - at the start entry → refuse, and remove the pin;
  - at the outcome entry → the outcome still decides the exit status, and stderr says that the log write failed. The stranded start entry is then treated as residue on the next run.

**Stop, rename or create**

- **What fails:** the Docker API fails between the stop and the new container starting.
- **Detection:** API status.
- **System response:** treat as a failed update and take the restore path. Restore runs even when restore is disabled, because no updated container exists to keep.
- **User sees:** the failing step and the restore outcome.

**Health wait**

- **What fails:** unhealthy until the deadline, the container exits, or no health check is declared.
- **Detection:** polling health status and state.
- **System response:** as in the *Control flow* update path, steps 9–12.

**Restore**

- **What fails:** removing the new container, renaming back, or starting the prior container fails.
- **Detection:** API status.
- **System response:** stop. Write an outcome entry of "restore failed" and release the lock. The prior container remains as residue, so the next update refuses rather than acting on broken state.
- **User sees:** a distinct "restore failed" exit status, and the name the prior container is left under.

**Process interruption**

- **What fails:** a signal or crash.
- **Detection:**
  - **Signal:** a handler. Before step 8 it releases the lock and removes the pin. After step 8 it runs the restore path.
  - **Crash:** no in-process detection. A crash before step 4 leaves nothing at all, because the pull is outside the lock. From step 4 the lock remains, and from step 6 a pin, an outcome-less start entry, or a prior container remains with it.
- **Outcome:** the next update refuses — on the lock, reporting it as past its deadline, and on whatever residue accompanies it. Both are cleared by the operator; neither is reclaimed automatically.

**Notification**

- **What fails:** the webhook is unreachable.
- **Detection:** HTTP status.
- **System response:** a warning. The exit status is unchanged, and the webhook URL never appears in output.

### Docs check

- **What fails:** a doc names a command, parameter, build type, discovery location, repository path or linked tree file that the manifest or tree lacks.
- **Detection:** extraction against the manifest and the tree, in PR CI.
- **System response:** the PR check fails, listing the document, line and unknown name.
- **Coverage:** behavioural claims are not mechanically checkable and remain review scope. The check does not claim to cover them. Every run prints the claim classes it does not cover.
- **Canonical markers:** a document names its canonical source with a `Canonical contract: <source>` line, optionally `Canonical contract (<surface>, ...): <source>`; a canonical document declares `Canonical for: <surface>, ...`. Two documents declaring the same surface fail as `CanonicalSourceConflict`. The canonical documents are `design/20-contract.md` (image, build command, global tool, project configuration, Docker-template discovery) and `PSModule.requirements.md` (PowerShell module); `design/docs-classification.txt` classifies every document that covers a surface as canonical, reference, non-overlapping or removed.
- **Recorded findings:** a finding that is not fixed in the slice that finds it is recorded in `design/docs-check-recorded.txt` (Code, Document, Name, Reason, tab-separated). A recorded finding is listed with its reason and does not fail the check; a line with no reason suppresses nothing, and a line matching no finding is reported as stale.

## Concurrency and ordering

- **Build invocations:** these may run concurrently without limit. Isolation is the enforcement: each invocation reads its own workspace and environment, and generated env files live in the workspace. Two builds of the **same** workspace at once are unsupported. The brief places shared mutable build state out of scope, and nothing detects this case.
- **Releases** must not run concurrently with each other, whatever the trigger. Two mechanisms enforce this:
  1. **Primary:** a single CI concurrency group spanning every workflow that publishes, queued rather than cancelled, so a started release is never killed mid-publish.
  2. **Backstop:** the claim ref, which catches any concurrent claimant that bypassed the group, such as a mistakenly added workflow.
- **Claim race:** the existence check and the claim are separate API calls, so two runs can both pass the check. The claim's first write closes the window: the refs API creates `refs/release-claims/v<version>` only when it does not exist, so exactly one run holds the claim, and the other refuses before writing anything (2026-10-03 decision).
- **Release ordering:** the order is fixed and every step before the claim is read-only:
  1. existence check;
  2. surface gate;
  3. notes gate;
  4. build, computing artifact identities;
  5. claim: the ref, then the draft;
  6. versioned sinks, each recorded in the claim just before it is written;
  7. git tag;
  8. publish the release;
  9. move `latest`.

  This order means a failure before the claim leaves nothing behind, a failure after it is resumable, and a failure moving `latest` leaves a complete release that a completion re-run finishes.
- **Container updates:** updates of **different** containers may run concurrently; each takes its own lock. Updates of the **same** container must not — same meaning the same container *name*, which is the identity the operator supplies and the identity the lock is keyed on, so the lock holds for the whole update even across step 8's rename and re-create. The daemon-side lock enforces this across processes and across machines using the same daemon. The section the lock covers is bounded, because the registry pull sits outside it. A lock is never taken over while it exists, so there is no path by which two processes both believe they hold it; a past-deadline lock is evidence for an operator, not permission for the next update.
- **Update steps:** strictly sequential within one update. The start entry is flushed before the first change, and the lock is released only after the outcome entry is written.
- **Launchers and image version:** a launcher pins one image version per invocation. Concurrent invocations with different launcher versions run different images, which is safe because image versions are immutable.

## Alternatives considered

1. **How the global tool reaches the build types.**
   - **Chosen:** a launcher that runs the versioned image. This is the same model as the PowerShell module.
   - **Rejected:** running Forge in-process on the host, as issue #14 proposed. Every build type would need the image's full toolchain on Windows and Linux hosts (SDKs, node and pnpm, GitVersion, PowerShell). The container-internal template fallback and the script-only node-template flow would need host equivalents. The supported environment matrix would double for no user-visible gain, and the brief explicitly leaves internal reach unspecified.
   - **Also rejected:** the module invoking the tool. The module would then require a .NET tool install, which its PowerShell 5.1-only requirement does not state.
2. **Where "version exists" is decided.**
   - **Chosen:** a draft-release claim bound to a commit, checked against every sink before any write.
   - **Rejected:** git tag existence alone. The tag-triggered workflow starts from an already-existing tag, and a tag says nothing about which sinks hold the version.
   - **Rejected:** relying on registry and feed duplicate rejection. The brief forbids depending on the registry, and GHCR overwrites tags freely.
   - **Rejected:** writing the tag or release first with no draft state. A partial publish would then look exactly like a complete release and could never be resumed.
3. **Update lock location.**
   - **Chosen:** a named, never-started container at the daemon.
   - **Rejected:** a lock file on the client machine. It does not exclude a second machine driving the same daemon, and Windows and Linux lock semantics differ.
   - **Rejected:** a named volume. Volume creation with an existing name succeeds, so it is not a mutex.
   - **Rejected:** a label on the target container. Labels cannot change after creation.
   - **Rejected:** deriving the lock name from the target's container id. The id under the target name changes at step 8, so the lock would stop identifying the update's own target half-way through the section it protects.
   - **Rejected:** taking over a lock past its deadline. It excludes other takers but not the owner, which no removal can stop; and once the pull moves outside the lock, every crash it would have recovered is already recovered by the residue refusal.
4. **Preserving and restoring the prior version.**
   - **Chosen:** stop and rename the original container, pin its image, and restore by renaming it back.
   - **Rejected:** removing the original and re-creating it from inspect output on restore. Faithful re-creation from inspect output is lossy (anonymous volumes, links, some network and runtime options), so restore would be approximate on exactly the path that has to work.
   - The **forward** path has no such alternative: creating the replacement can only read the target's inspected configuration. The same lossiness therefore applies to it, and is handled by **refusing** at step 2 rather than by tolerating an approximation. Restore stays exact because it renames rather than re-creates; creation is made safe by never being attempted on a shape it cannot reproduce.
   - **Rejected:** tagging only (issue #1's `:previous`). A single shared tag name collides across containers using one repository, and it keeps the image but not the container configuration.
   - **Rejected:** comparing the new container's inspect output against the original's before removing the prior container. The comparison set is large and moves with every Docker version, and a new image legitimately changes image-derived fields, so separating loss in translation from a change the image caused is guesswork; a false positive turns a good update into a spurious rollback. Refusing a known-unsupported shape is checkable, diffing two inspect outputs across Docker versions is not.
   - **Rejected:** retaining the prior container after success as a rollback window. It needs a third product-owned name and a rename on the success path to stay distinguishable from residue, because labels are immutable after creation and an in-flight marker cannot be flipped to retained. More decisively, rollback after a *successful* update is a capability the brief does not carry: it ties restore to a health check that did not pass.
5. **One validation contract across C# and PowerShell build types.**
   - **Chosen:** node-template runs as a Forge build type with a `NodeTemplateParams` class. Forge resolves its configuration through Config in-process, then runs the existing PowerShell steps with the resolved values (2026-12-10 decision on U-5).
   - **Rejected:** a parallel PowerShell validator. Two implementations of one contract diverge.
   - **Rejected:** PowerShell reading the resolved configuration as JSON from a Forge target or a tool subcommand. The JSON becomes a new public format to version and protect.
   - **Rejected:** porting node-template's steps into C#. It rewrites a working flow to obtain one capability, which is close to the replacement the brief rules out.
   - **Rejected:** NUKE's built-in parameters file. It is JSON-only, has no schema version, handles unknown keys by NUKE's rules not ours, and does not reach node-template.
6. **Configuration precedence placement.**
   - **Chosen:** module configuration at the argument level below explicit arguments, and map-derived environment below process environment.
   - **Rejected:** module configuration passed as environment. That would silently invert its current precedence over environment variables, a behaviour change with no requirement behind it.
   - **Rejected:** leaving map-file values overwriting the process environment. A generated file would then outrank a live environment variable, contradicting the brief's "arguments over environment variables" as a user reads it.
7. **Surface baseline source.**
   - **Chosen:** the manifest attached to the previous published release.
   - **Rejected:** regenerating the baseline from the previous tag's source. That depends on old code still building with today's toolchain for years.
   - **Rejected:** a manifest committed to the tree. It can be edited to make a break pass.

## Open questions

None is open. Question 1 of this revision, who owns the package identities and publishing keys on the .NET tool feed and the PowerShell Gallery, is closed by the 2026-10-06 decision on the tool's identity in [`90-decisions.md`](90-decisions.md).

Questions 1–4 of the previous revision are closed and recorded in [`90-decisions.md`](90-decisions.md) under 2026-09-20: main pushes move `latest` only; the module's default image pins to its own version; "direct invocation" means a packaged host-invokable launcher; and automated update-path verification is Linux-only.
