# decision/2026-12-09-changelog-releases-mode
Date: 2026-12-09
Anchor: 2026-12-09 — `build forge --change-log-source releases` rewrites one section per version tag between markers, and the file is a `[Parameter]` field on `Forge`
Status: accepted
StatedIn: unit/document/design-20-contract § Unresolved

## Claim
`build forge --change-log-source releases` writes `## Unreleased` and one `## <tag> (<date>)` section per version tag between `<!-- forge:changelog:start -->` and `<!-- forge:changelog:end -->`, rewriting only that block, so the same history always gives the same file. `--change-log-file` (default `CHANGELOG.md`, relative to the root) is a `[Parameter]` field on `Forge` read directly, like `ChangeLogSource`, and stays outside the surface manifest until U-15 is decided. The other sources keep their prepend behaviour.
