# Docker-BuildAgent

[![CI](https://github.com/the-running-dev/Docker-BuildAgent/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/the-running-dev/Docker-BuildAgent/actions/workflows/ci.yml)
[![Build](https://github.com/the-running-dev/Docker-BuildAgent/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/the-running-dev/Docker-BuildAgent/actions/workflows/build.yml)
[![Version](https://img.shields.io/github/v/release/the-running-dev/Docker-BuildAgent?logo=semver&logoColor=white&label=Version)](https://github.com/the-running-dev/Docker-BuildAgent/releases/latest)
[![License](https://img.shields.io/badge/License-MIT-blue?logo=opensourceinitiative&logoColor=white)](https://github.com/the-running-dev/Docker-BuildAgent/blob/main/LICENSE)
[![Docs](https://img.shields.io/badge/Docs-Live-blue?logo=gitbook&logoColor=white)](https://build-agent.subzerodev.com)

Docker-BuildAgent is a container image that carries the tooling for building JavaScript/TypeScript, Node.js, Angular, .NET and PowerShell projects, plus a build command (`build`) that runs a standard build for your project. Use it in GitHub Actions or any other CI system that can run a container, or run it from your own machine with the `build-agent` .NET global tool.

Canonical contract (image, build command, Docker-template discovery): [design/20-contract.md](design/20-contract.md)

## Documentation

The documentation site at [build-agent.subzerodev.com](https://build-agent.subzerodev.com) is the reference for everything below. This page only gets you started.

- [Fast Track](https://build-agent.subzerodev.com/docs/fast-track): the common builds, copy and run
- [Build Types](https://build-agent.subzerodev.com/docs/build-types), [Targets](https://build-agent.subzerodev.com/docs/targets) and [Parameters](https://build-agent.subzerodev.com/docs/parameters)
- [Project Configuration File](https://build-agent.subzerodev.com/docs/project-configuration) and [Customization](https://build-agent.subzerodev.com/docs/customization)
- [Docker Templates](https://build-agent.subzerodev.com/docs/docker-templates)
- [GitHub Actions](https://build-agent.subzerodev.com/docs/ci-cd): example workflows and this repository's own
- [Release Management](https://build-agent.subzerodev.com/docs/releases) and [Compatibility and Support](https://build-agent.subzerodev.com/docs/compatibility)
- [Security Model](https://build-agent.subzerodev.com/docs/security)
- [PowerShell Module](https://build-agent.subzerodev.com/docs/powershell-module) and [Global Tool](https://build-agent.subzerodev.com/docs/update-tool) (`build-agent build` from the host, and container update and rollback)
- [Development Guide](https://build-agent.subzerodev.com/docs/architecture/development-guide)
- [Troubleshooting & FAQ](https://build-agent.subzerodev.com/docs/troubleshooting) and [Project Status](https://build-agent.subzerodev.com/docs/status)

## What the image contains

- Base image `mcr.microsoft.com/devcontainers/javascript-node:22-bookworm` (Node.js 22 and npm), overridable with the `BASE_IMAGE` build argument
- TypeScript, tsx, the Angular CLI and `angular-cli-ghpages`
- PowerShell, which is the default shell
- The Docker CLI with the Buildx and Compose plugins, and the Docker Engine for opt-in [Docker-in-Docker](https://build-agent.subzerodev.com/docs/docker-in-docker) (`--privileged -e BUILD_AGENT_DOCKERD=1 -v <volume>:/var/lib/docker`)
- .NET SDKs 8, 9 and 10, Git, GitVersion and the NUKE global tool
- The QNAP QDK (`qbuild`), for building QNAP packages
- The `build` command, which takes one of five build types: `docker`, `node`, `node-in-docker`, `node-template` and `forge`

The working directory is `/workspace`. The image is published as `ghcr.io/the-running-dev/build-agent`. `latest` moves on every push to `main` and on every release; a versioned tag is written only by a release.

## Choose a build

The `build` command has five types: `docker`, `node`, `node-in-docker`, `node-template` and `forge`. Which one suits your project, and what each needs (the Docker host, project files, CI tokens), is in [Build Types](https://build-agent.subzerodev.com/docs/build-types#choose-a-build).

## Prerequisites

- **Docker**, running. Every build runs in the image. [What each build needs](https://build-agent.subzerodev.com/docs/build-types#what-each-build-needs) says which builds also need the Docker host.
- To work on this repository you also need the .NET 8 SDK, PowerShell and the `docs-template/` submodule (`git clone --recurse-submodules`). The first check there needs no Docker host: `dotnet run --project forge/DocsCheck -c Release -- .`

## Quick start

Mount your project at `/workspace` and run a build type. This builds a Docker image from your project (mount the Docker socket so the container can reach the Docker host):

```bash
docker run --rm -it \
    -v "${PWD}:/workspace" \
    -v /var/run/docker.sock:/var/run/docker.sock \
    ghcr.io/the-running-dev/build-agent:latest \
    build docker
```

The other build types work the same way:

```bash
# Build a Node.js application
docker run --rm -it \
    -v "${PWD}:/workspace" \
    ghcr.io/the-running-dev/build-agent:latest \
    build node

# Build a Node.js application and package it as a Docker image
docker run --rm -it \
    -v "${PWD}:/workspace" \
    -v /var/run/docker.sock:/var/run/docker.sock \
    ghcr.io/the-running-dev/build-agent:latest \
    build node-in-docker

# Generate a changelog from Git history
docker run --rm -it \
    -v "${PWD}:/workspace" \
    ghcr.io/the-running-dev/build-agent:latest \
    build forge --change-log-source all
```

If your project has no `Dockerfile`, the agent looks for a matching template; see [Docker Templates](https://build-agent.subzerodev.com/docs/docker-templates).

### From the host, with the global tool

The .NET global tool `BuildAgent.Tool` (command `build-agent`) runs the same build without the `docker run` line. It runs the image of its own version, mounts the current directory at `/workspace`, connects the container to your Docker host, and forwards the environment variables the build reads by name only, so secret values never reach the command line:

```bash
dotnet tool install --global BuildAgent.Tool
build-agent build docker --image-tag my-app
```

Run `dotnet tool update --global BuildAgent.Tool` to move to a newer release; the tool and the image it runs move together. Set `BUILD_AGENT_IMAGE` to run another image, such as one you built locally. See [Global Tool](https://build-agent.subzerodev.com/docs/update-tool).

## Use it in GitHub Actions

The repository is also a GitHub Action. Used at a release tag, it installs the global tool of that version and runs `build-agent build`, so the build is pinned to the image of the same version:

```yaml
      - name: Docker CI
        uses: The-Running-Dev/Docker-BuildAgent@v2.6.0
        with:
          type: docker
          args: --image-tag my-app
        env:
          GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
          RegistryToken: ${{ secrets.REGISTRY_TOKEN }}
```

Its inputs are in [GitHub Actions](https://build-agent.subzerodev.com/docs/ci-cd#build-agent-action). To run the job inside the image instead:

```yaml
name: Container-CI

on:
  workflow_dispatch:
  push:
    branches:
      - main

permissions:
  packages: write
  contents: write

jobs:
  Container-CI:
    runs-on: ubuntu-latest
    container:
      image: ghcr.io/the-running-dev/build-agent:latest

    steps:
      - name: Checkout Repository
        uses: actions/checkout@v4
        with:
          fetch-depth: 0

      - name: Container CI
        run: build docker
        env:
          GITHUB_TOKEN: ${{ secrets.GITHUB_TOKEN }}
          RegistryToken: ${{ secrets.REGISTRY_TOKEN }}
```

`RegistryToken` is the token the build uses to push the image to your registry (for GHCR, a token with the `write:packages` scope). The push runs only on a CI server and not in a dry run (the `ForcePush` parameter overrides both). See [Parameters](https://build-agent.subzerodev.com/docs/parameters) for every setting.

## Build the image from this repository

You need Docker and a .NET SDK that can build .NET 8 projects. The `Dockerfile` copies the compiled Forge build system from `artifacts/`, which is not in the repository, and the `docs-template/` submodule, so clone with submodules and build the image through one of the scripts, which compile Forge into `artifacts/` first and then run the `docker` build type:

```pwsh
git clone --recurse-submodules https://github.com/the-running-dev/Docker-BuildAgent
cd Docker-BuildAgent

# Windows, or anywhere PowerShell runs
./build.ps1
```

```sh
# Linux, macOS, CI
./build.sh
```

Run locally, neither script pushes anything: the registry push is skipped on a developer machine unless `ForcePush` is set. `build.ps1` accepts `-type` to run another build type (for example `./build.ps1 -type node`) and forwards any other argument to the build, such as `--image-tag myapp:v1.0.0`. `build.sh` always runs the `docker` build type and passes its arguments to it.

## Repository layout

```text
Dockerfile                 the image definition
build.ps1, build.sh        local build scripts: compile Forge, then run a build type
GitVersion.yml             GitVersion configuration
forge/                     the Forge build system (.NET, NUKE), one project per concern
  Common/                    shared services, components and parameters
  Config/                    the project configuration file
  Docker/  Node/  NodeInDocker/  Forge/
                             the build types (Forge is the changelog build)
  Surface/                   the public-surface manifest and compatibility gate
  Release/                   the release pipeline
  Update/  Tool/             the container update and rollback library and its command
  DocsCheck/                 checks the documentation against the code
  *.Tests/                   the test projects
scripts/
  nuke/                      the `build` command inside the image, including node-template
  powershell-module/         the Docker-BuildAgent PowerShell module
templates/                 built-in Dockerfile templates (Angular, Node)
samples/                   sample project configuration files, one per build type
documentation/             the documentation site sources
docs-template/             the pinned Docusaurus-Template submodule that builds the site
design/                    the design chain and the contract (design/20-contract.md)
PSModule.requirements.md   the PowerShell module contract
.github/                   workflows and shared actions
changelog.ps1              regenerates the site changelog page from the Git history (the Docs workflow does this too)
scripts/build-docs-local.ps1   previews the documentation site with hot reload
```

## Contributing

For questions, issues or support, open an [issue](https://github.com/the-running-dev/Docker-BuildAgent/issues). [CONTRIBUTING.md](https://github.com/The-Running-Dev/Docker-BuildAgent/blob/main/CONTRIBUTING.md) is the short version and the [Development Guide](https://build-agent.subzerodev.com/docs/architecture/development-guide) covers setup and the workflow.
