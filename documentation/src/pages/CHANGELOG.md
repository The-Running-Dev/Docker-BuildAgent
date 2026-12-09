# Changelog

Every section below is generated from the Git history when the site is built: `## Unreleased` holds the commits since the last release, and each release lists the commits its tag added. The [release notes](https://build-agent.subzerodev.com/docs/release-notes/release-notes-2-0-0) and the [migration guide](https://build-agent.subzerodev.com/docs/migration) are the full account of 2.0.0.

<!-- forge:changelog:start -->

## Unreleased

- feat(forge): add a releases change log that rewrites one section per version tag
- ci: Bump the actions group across 2 directories with 4 updates (#144)
- feat(release): log each sink's push result (#147)

## v2.3.0 (2026.12.09)

- ci: fold release-tag.yml into release.yml (#146)
- build: Bump the nuget group with 4 updates (#145)
- build: Bump the nuget group with 5 updates (#140)
- build: Bump the nuget group with 4 updates (#139)
- ci: Bump the actions group across 2 directories with 2 updates (#138)

## v2.2.0 (2026.11.09)

- fix(ci): restore release config-digest metadata on hosted Docker (#137)
- ci: Bump the actions group across 2 directories with 3 updates (#135)
- feat(update): reproduce runner settings when replacing a container (#136)
- fix(forge): remove unused System.CommandLine dependency (#134)
- build: Bump the nuget group with 11 updates (#127)
- ci: bump the actions group across 3 directories with 12 updates (#118)

## v2.1.0 (2026.10.31)

- fix(release): treat a version the feed serves in place of the asked one as not published (#133)
- fix(dind): let the command stop on SIGINT and SIGQUIT (#132)
- fix(release): keep the version tag when editing and publishing the draft (#131)

## v2.0.0 (2026.10.30)

- fix(release): build forge into artifacts/ before the release builds the image (#130)
- fix: prompt for the release keys in-process with scripts/Start-ReleaseSetup.ps1 (#129)
- feat: run a Docker daemon inside the image on opt-in (Docker-in-Docker) (#128)
- feat: run builds from the host with build-agent build and wrap it in a GitHub Action (#123)
- docs(design): reconcile the design with Trusted Publishing (#124)
- feat: publish to nuget.org through Trusted Publishing and script the release setup (#121)
- feat: release through forge/Publish with own-tag releases and pre-releases (#116)
- Remove the Measure-Session UserPromptSubmit hook (#115)
- feat: name the global tool BuildAgent.Tool with command build-agent and make it packable (#113)
- chore: delete dead code and replace tautological build-type tests (#111)
- Sync AgentKit files to v2026.10.06.1 (#110)
- ci: pin actions to SHAs, scan the image, least-privilege tokens and dependabot (#109)
- fix: update tool pulls first, refuses unreproduced settings, and handles interruption (#108)
- fix: block undeprecated removals at any major and pick the baseline by version (#107)
- fix: honour -isProduction:$false and show local build errors (#106)
- fix: classify build failures and harden forge common services (#105)
- fix: case-sensitive kebab-case conversion and absolute workspace mount in the module (#104)
- fix: record each sink's artifact identity and resume only on a match (F4) (#103)
- fix: claim a version with an atomic ref before the draft (F5) (#102)
- feat: the updater sends its own webhook notification (F6) (#101)
- fix: move latest after the release is published (F8) (#100)
- design: adjudicate red-team F4, F5, F6 and F8 (align) (#99)
- fix: restore the docs-server EXPOSE 3000 and HEALTHCHECK removed in #97 (#98)
- fix: default ArtifactsDir to artifacts per the module spec, drop the image's docs-server EXPOSE and HEALTHCHECK (#97)
- docs: one canonical copy per fact, contract footer, terminology, pnpm-first detection (#95)
- docs: add the contributor surface, rewrite the templates without emoji, document the local flows (#94)
- ci: run the parameter tables check, gate the docs deploy on the docs checks, pin the toolchain (#93)
- docs: fix remaining factual errors in docs, scripts and site metadata (#92)
- ci: check out submodules in the release workflows (#91)
- docs: fix factual errors found in the documentation audit (#90)
- track: open #88 for the TemplateLocation fallback-directories question, refresh work mirror (#89)
- docs: onboarding tables in the README and Fast Track (#87)
- docs: fix fast-track anchors, drop the checklist, note the unwired release pipeline and surface gate (#86)
- docs: curate the changelog header and add an Unreleased (2.0.0) section (#85)
- ci: DocsCheck fails unclosed code fences and corrupted characters (#84)
- docs: design chain descriptive fixes (#82)
- docs: architecture and contributor docs match the code (#81)
- docs: build types, targets, parameters and exit codes match the code (#83)
- docs: comment-based help for the PowerShell module, with a Pester guard (#79)
- docs: README, site home page and ci-cd describe the real workflows (#80)
- fix: Release workflow rejects its unsupported version input; docs describe the four template directories (#78)
- docs: add pages for the project configuration file, the update tool and the PowerShell module (#77)
- docs: release docs describe what the workflows do and that 2.0.0 is unreleased (#76)
- fix: rename ChangeLogConfigService.cs, dropping a stray bullet from its filename (#75)
- ci: run every test project via forge/Forge.sln (#74)
- S13: test wrapper exit-2 passthrough and file bytes on success (S13.4, S13.9) (#73)
- track: refresh work mirror and projection (#69 closed) (#72)
- S13: the build reads the project's configuration file before it runs (#71)
- track: open S13 issue (#69) and refresh work mirror and projection (#70)
- plan: S13 — the build reads the project's configuration file before it runs (#11) (#68)
- align: #11 — the build path owes the call into Config; the contract stands (#67)
- track: refresh work mirror and projection (#1 closed) (#66)
- align: retire the tools/ kit copies and record documents and decisions in design state (#65)
- track: refresh work mirror and projection (S2-S4, S8, S9 closed) (#64)
- S12: Every document about a public surface has one owner (#63)
- S11: One page that states the promise, and a way to move to 2.0.0 (#62)
- S10: Documentation cannot name what the product does not have (#61)
- S9: The PowerShell module runs its own image version (#60)
- S8: A working example for every build type, in both formats (#59)
- S7: One predictable precedence across every source (#58)
- S6: One configuration file per project, validated completely (#57)
- S5: Clearing a lock left by an update that was killed (#56)
- track: refresh work mirror and projection (#55)
- ci: add Claude Code Review workflow (#54)
- S4: When the new image does not come up, the old one comes back (#53)
- S3: A version publishes exactly once (#52)
- S2: close residue-message and round-trip-probe gaps (S2.9, S2.22, S2.23) (#51)
- S2: Updater — update a running container, or refuse without touching it (#50)
- S1: Surface namespace — derive and compare the public surface (#49)
- sync: remove stale AgentKit command copies and retire their infra (#48)
- sync: update AgentKit to v2026.09.20 (#47)
- track: refresh work mirror and projection (#46)
- track: refresh work mirror and projection (#45)
- Author invariant records and replace the invariants tables with a projected region (#44)
- Make design/20-contract.md readable by the design-state checker (#43)
- Add missing invariants projected region to design/20-contract.md (#42)
- Add design/state-index.md so projections have a target (#41)
- Move ## Landed after ## Outstanding in 30-slices.md (#40)
- track: refresh work mirror (#39)
- Author the contract and slice set for 2.0.0 (#26)
- Write design/20-contract.md for v2.0.0 (#25)
- Reinstall AgentKit at fcf409f: collapse AGENTS.md to a pointer (#24)
- track: refresh work mirror (#23)
- Adjudicate red-team F3: fail the release gate on any manifest difference (#22)
- Officialize Docker-BuildAgent product brief (#21)
- Enable flexible Docker template discovery in user repositories (#15)
- Upgrade AgentKit to 9911712 (#20)
- chore: upgrade AgentKit to 9911712
- Install SubZeroDev AgentKit (#19)
- Fix docs workflow to build docs-template without build-agent image (#18)
- Feature/updating docs template (#17)
- Add environment variables for GitHub and Registry tokens, and Notifications WebHook URL.
- Add setup steps for environment and fetch latest changelog.
- Add latest changelog retrieval step in documentation workflow

## v1.1.0-2 (2025.08.04)

- Update workflow name to "Release" for clarity and consistency.
- Update workflow job names and step descriptions

## v1.0.0 (2025.08.04)

- The Final Countdown
- Update gitignore to include new directories and remove navbarLinks.ts. Refactor documentation links for consistency and fix typos in fast-track.md and parameters.md.
- Fixing Docs Build Workflow
- Fixing Markdown
- Feature/wip (#10)
- Add changelog generation and build orchestration options for Forge. Update examples in documentation to reflect new features and capabilities.
- Fixes for the change log generator
- Update build script to include 'forge' as a build type option. Refactor NodeService to handle different shell commands for package managers and shells.
- Update NodeService to include a force flag in package manager install, improve logging for warnings and errors. Update Docker, Node, and NodeInDocker classes to use 'Ok' log level for build completion message.
- Update documentation directory path and Docker build configuration for template build phase. Standardize parameter names in the script for consistency.
- Refactor build classes to use shared components for deduplication.
- Cleanup, Updated Docs Template
- Merge branch 'main' into feature/wip
- Refactor git clone to support branch specification (#9)
- Update branch handling in node template build script
- Addressed PR issues
- Refactor git clone to support branch specification
- WIP
- Clean up in favor of new template
- Work in Progress
- Build Fix and Docs Update
- Merge pull request #7 from The-Running-Dev/feature/code_coverage_in_ci
- Update CI and release workflows with enhanced testing, coverage reporting, and documentation integration.
- Delete unnecessary build log file and update logger warning message in NodeServiceTests.
- Update CI and release workflows to execute test steps. Refactor logger extensions for error and warning messages. Update GitService, NodeService, Docker, and NodeInDocker classes to log errors with exceptions.
- Add CI workflow for running tests with coverage and reporting
- Add write permissions for checks and pull requests, update job names. Improve readability by removing emojis from job names.
- Update test results directory and add actions for publishing test results, generating coverage report, adding coverage summary to PR, and uploading detailed coverage report as artifact.
- Add test coverage collection and report upload, validate build process.
- Merge pull request #6 from The-Running-Dev/hotfix/fixing_build_warnings
- Refactor Docker and NodeInDocker classes for GitHub release and Git tag creation
- Fixing Build Warnings
- Merge pull request #5 from The-Running-Dev/hotfix/tags_and_releases
- Add workflow action to skip duplicate runs
- Cleanup to Address PR Review
- Update CI, Docs, and Release workflows
- Update build script to handle dotnet installation and execution
- Refactor build scripts, remove redundant shell settings and emojis.
- Update workflows to set working directory for build and release jobs.
- Update CI and release workflows to use 'nuke' commands for Docker operations.
- - Automated testing for Docker Build Agent project, PRs & branches. - Optimized CI resource usage - Added duplicate action prevention - Enhanced build process validation - Implemented new services and DI usages - Added new NodeInDocker build type - Added more tests - Updated documentation - Cleanup
- Adding Missing Binaries
- Update gitignore, build schema, Updated Dockerfile setup, build script, and documentation scripts. Refactor DockerParams class for managing Docker images.
- Remove subproject from docs-ui
- Update repository_dispatch event type for documentation workflow
- Additional Docs, Better Styling, Logo
- Update default value for isProduction parameter
- Build and Docs Fixes
- Update CI and release workflows to ignore '.github/**' paths.
- Update workflow to set default shell to PowerShell.
- Merge pull request #4 from The-Running-Dev/feature/cleanup
- Merge remote-tracking branch 'origin/main' into feature/cleanup
- Update CI, Docs, and Release workflows triggers and conditions.
- Merge pull request #3 from The-Running-Dev/feature/cleanup
- Update condition to skip push events for open PRs on main branch
- Update CI workflow to skip job runs for specific paths and PRs
- Update .NET SDK version output and add label for pull request branches
- Update CI and Release workflows to ignore changes in 'documentation' directory.
- Update build command in workflow to include app directory for documentation.
- Update composite action setup and workflows for Docker/Nuke builds.
- Workflow Cleanup
- Refactor workflow to use common action setup - Renamed and updated workflow files to utilize common action setup in a shared directory.
- Update build process for documentation, add new scripts and modules.
- Refactor: Renamed documentation files and directories.
- Restructure and Cleanup
- Cleanup

## 0.4.0 (2025.07.18)

- Updated README
- Temporary Rename
- Update build script to use docker type for Forge.dll execution.
- Update path for artifact upload and streamline build script execution
- CI Fixes
- Update environment variables and secrets handling
- Update environment variables and workflow steps for GitHub actions
- Update cache setting to npm, add new build script
- Add pnpm installation, fixed failing build
- Merge pull request #2 from The-Running-Dev/feature/next_version
- Update Forge/Common/Utilities/Files.cs
- Update Forge/Forge.csproj.DotSettings
- Update Forge/Common/Utilities/Git.cs
- Update Forge/Common/Utilities/Node.cs
- Update Forge/Common/Base.cs
- Update Forge/Common/Entities/CommitInfo.cs
- Update Forge/Common/Entities/BuildConfig.cs
- Update Forge/Node/Properties/launchSettings.json
- Cleanup and Fixes
- Working Next Version

## v0.3.0 (2025.07.09)

- Added Build Notifications

## v0.2.0 (2025.06.04)

- Forces tag creation and push
- Fixes typo in workflow

## v0.1.0 (2025.06.02)

- Updates documentation and adds ContainerCI details

## v0.0.0 (2025.06.02)

- Ensures consistent Git tag creation and pushing
- Adds version prefix to git tags
- dummy commit
- Renames CI workflow for container builds
- Simplifies CI workflow and GitVersion config.
- Adds git safe directory configuration
- Improves Docker CI script robustness.
- Renames container CI command
- Renames GitHubPackagesToken to RepositoryToken
- Refactors build process to use Docker project
- Refactors build pipeline dependencies
- Removes Publish target from DockerPipeline
- Fixes target name in CI workflow
- Adds GitVersion target and force CI behavior
- Refactors CI pipeline for Docker builds
- Grants workflow write permissions
- Automates versioning and deployment process
- Removes unnecessary nuke plan execution.
- Adds GetVersion target to CI and requires version file
- Updates NUKE build verbosity
- Adds verbosity to the build process
- Improves build process and configuration
- Removes redundant GitVersion invocation
- Uses `dotnet-gitversion` instead of `gitversion`
- Adds debug output for tool installation
- Updates .NET tool installation path
- Streamlines .NET tool installation in CI
- Makes gitversion accessible in path
- Migrates to NUKE build system
- Adds .NET 8 SDK, Git, and GitVersion to build agent
- Simplifies build workflow description
- Removes trivy scan and unused dependency
- Adds deployment dependencies
- Removes unused npm packages
- Reorders npm install packages
- Updates workflow trigger path
- Adds gh-pages package
- Updates angular-cli-ghpages to the latest version
- Removes Dockerfile linting from CI
- Updates Trivy action version
- Updates Trivy action version
- Updates Trivy action to latest version
- Updates shellcheck action
- Enhances build process with linting, tagging, and security
- Adds build and push workflow for the agent
- First Commit

<!-- forge:changelog:end -->
