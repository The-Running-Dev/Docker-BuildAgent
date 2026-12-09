# decision/2026-12-09-single-release-workflow
Date: 2026-12-09
Anchor: 2026-12-09 — One Release workflow takes both a dispatch and a pushed version tag, so nuget.org holds one trusted publishing policy
Status: accepted
StatedIn: unit/document/design-10-design § Control flow 2

## Claim
`.github/workflows/release.yml` is the only release workflow. It runs on `workflow_dispatch` (version from GitVersion plus the optional pre-release label) and on a push of a `v*` tag (version from the tag). `release-tag.yml` no longer exists, so nuget.org holds a single trusted publishing policy for `BuildAgent.Tool`: workflow file `release.yml`, environment `release`.
