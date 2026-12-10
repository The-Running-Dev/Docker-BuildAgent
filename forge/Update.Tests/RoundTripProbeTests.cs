#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Update.Tests;

/// <summary>
/// S2.22: runs the round-trip probe `## Unresolved` U-10 requires against a real Docker daemon. Each shape
/// below is created directly (bypassing the Updater, to stand in for "a container someone already has
/// running"), inspected and recreated through the exact <see cref="CliDockerRuntime"/> mapping and
/// <see cref="Updater.BuildReplacementSpec"/> logic the Updater itself uses, and the recreated container is
/// inspected again to check the shape's defining property survived.
///
/// This closes the gap <see cref="CliDockerRuntime"/> disclosed at S2.22/S2.23 ("written against documented
/// `docker inspect` JSON shapes, not verified against a live daemon"): every shape here is exercised against a
/// real daemon in CI (ubuntu-latest, Docker set up by `.github/actions/common`), which is the Linux verification
/// S2.23 requires. A machine with no `docker` on PATH or no reachable daemon — including this repository's own
/// Windows dev checkouts — skips by returning early rather than failing; that is the stated, unverified gap
/// S2.23 names for Windows, not a defect here.
///
/// Per S2.22, a shape found not to round-trip is recorded here (as a failing assertion naming what differed).
/// Settings the mapping deliberately does not reproduce are refused by name instead (I34, decision
/// 2026-10-06-update-refuses-unreproduced-settings); the probes below confirm that a default container reports
/// none of them and that a run-only setting is detected as the live daemon reports it.
/// </summary>
public sealed class RoundTripProbeTests : IAsyncLifetime
{
    private const string Image = "alpine:3.20";
    private readonly string _prefix = "buildagent-probe-" + Guid.NewGuid().ToString("N")[..8];
    private readonly CliDockerRuntime _runtime = new();
    private static readonly Lazy<bool> DaemonAvailableLazy = new(ProbeDaemon);

    private static bool DaemonAvailable => DaemonAvailableLazy.Value;

    public async Task InitializeAsync()
    {
        if (!DaemonAvailable)
        {
            return;
        }

        await Run("pull", Image);
    }

    public async Task DisposeAsync()
    {
        if (!DaemonAvailable)
        {
            return;
        }

        // Best-effort: remove everything this run's prefix could have created, whether or not the test that
        // created it passed.
        await Run("rm", "--force", $"{_prefix}-src");
        await Run("rm", "--force", $"{_prefix}-dst");
        await Run("volume", "rm", "--force", $"{_prefix}-vol");
        await Run("network", "rm", $"{_prefix}-net");
        await Run("network", "rm", $"{_prefix}-net2");
        await Run("rm", "--force", $"{_prefix}-rec");
        await Run("rm", "--force", UpdateNaming.PriorContainerName($"{_prefix}-rec"));
        await Run("rm", "--force", UpdateNaming.LockContainerName($"{_prefix}-rec"));
    }

    // S16.12: S16.1 against a live daemon — a replacement holds the target's name, the prior container is stopped
    // under its prior name and the log has an open record; recovery returns the prior container, running, under
    // the target's name, and completes the record.
    [Fact]
    public async Task Recover_ReturnsThePriorContainer_AgainstALiveDaemon()
    {
        if (!DaemonAvailable) return;

        var name = $"{_prefix}-rec";
        var priorName = UpdateNaming.PriorContainerName(name);
        var created = await Run("create", "--name", priorName, Image, "sleep", "300");
        Assert.True(created.ExitCode == 0, created.Stderr);
        var priorId = created.Stdout.Trim();
        var replacement = await Run("run", "-d", "--name", name, Image, "sleep", "300");
        Assert.True(replacement.ExitCode == 0, replacement.Stderr);

        var logPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"updates-{Guid.NewGuid():N}.jsonl");
        try
        {
            var log = new UpdateLogStore(logPath);
            var updateId = Guid.NewGuid();
            log.Append(new UpdateRecord(1, updateId, name, DateTimeOffset.UtcNow, "sha256:unknown", Image,
                new UpdateOptions(TimeSpan.FromSeconds(30), true), null, null, null));
            var updater = new Updater(_runtime, log, new SystemUpdateClock(), UpdaterIdentity.Current());

            var result = await updater.RecoverAsync(name);

            Assert.True(result.Outcome == UpdateOutcome.Recovered, result.Report);
            var recovered = await _runtime.InspectAsync(name);
            Assert.NotNull(recovered);
            Assert.Equal(priorId, recovered!.Id);
            Assert.True(recovered.Running);
            Assert.Null(await _runtime.InspectAsync(priorName));
            Assert.Null(await _runtime.InspectAsync(UpdateNaming.LockContainerName(name)));
            Assert.Equal(UpdateOutcome.Recovered, log.ReadRecord(updateId)!.Outcome);
        }
        finally
        {
            if (System.IO.File.Exists(logPath))
            {
                System.IO.File.Delete(logPath);
            }
        }
    }

    [Fact]
    public async Task BindMount_RoundTrips()
    {
        if (!DaemonAvailable) return;

        var hostPath = System.IO.Path.GetTempPath().TrimEnd('\\', '/');
        await CreateSource("--mount", $"type=bind,source={hostPath},destination=/probe-bind,readonly");

        var replacement = await RoundTrip();

        var mount = Assert.Single(replacement.Mounts, m => m.Destination == "/probe-bind");
        Assert.Equal(MountKind.Bind, mount.Kind);
        Assert.True(mount.ReadOnly);
        Assert.False(mount.IsAnonymousVolume);
    }

    [Fact]
    public async Task NamedVolume_RoundTrips()
    {
        if (!DaemonAvailable) return;

        var volumeName = $"{_prefix}-vol";
        await Run("volume", "create", volumeName);
        await CreateSource("--mount", $"type=volume,source={volumeName},destination=/probe-vol");

        var replacement = await RoundTrip();

        var mount = Assert.Single(replacement.Mounts, m => m.Destination == "/probe-vol");
        Assert.Equal(MountKind.Volume, mount.Kind);
        Assert.Equal(volumeName, mount.Source);
        Assert.False(mount.IsAnonymousVolume);
    }

    [Fact]
    public async Task AnonymousVolume_IsDetectedAsAnonymous()
    {
        if (!DaemonAvailable) return;

        // The known-unsupported control case (S2.8): confirms the heuristic CliDockerRuntime uses to tell an
        // anonymous volume from a named one actually matches what a live daemon reports, rather than only the
        // documented shape it was written against.
        await CreateSource("--mount", "type=volume,destination=/probe-anon");

        var source = await _runtime.InspectAsync($"{_prefix}-src");
        var mount = Assert.Single(source!.Mounts, m => m.Destination == "/probe-anon");
        Assert.True(mount.IsAnonymousVolume);
    }

    [Fact]
    public async Task Tmpfs_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--mount", "type=tmpfs,destination=/probe-tmpfs");

        var replacement = await RoundTrip();

        var mount = Assert.Single(replacement.Mounts, m => m.Destination == "/probe-tmpfs");
        Assert.Equal(MountKind.Tmpfs, mount.Kind);
    }

    [Fact]
    public async Task PublishedPort_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--publish", "0.0.0.0:0:8080/tcp");

        var replacement = await RoundTrip();

        var port = Assert.Single(replacement.Ports, p => p.ContainerPort == 8080);
        Assert.Equal("tcp", port.Protocol);
        Assert.NotNull(port.HostPort);
    }

    [Fact]
    public async Task ExposedOnlyPort_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--expose", "9090/tcp");

        var replacement = await RoundTrip();

        var port = Assert.Single(replacement.Ports, p => p.ContainerPort == 9090);
        Assert.Null(port.HostPort);
    }

    [Fact]
    public async Task RestartPolicyWithRetryCount_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--restart", "on-failure:3");

        var replacement = await RoundTrip();

        Assert.Equal("on-failure:3", replacement.RestartPolicy);
    }

    [Fact]
    public async Task EnvCommandAndLabels_RoundTrip()
    {
        if (!DaemonAvailable) return;

        await CreateSource(
            "--env", "PROBE_VAR=probe-value",
            "--label", "com.example.probe=probe-label");

        var replacement = await RoundTrip("sh", "-c", "sleep 1");

        Assert.Contains("PROBE_VAR=probe-value", replacement.Env);
        Assert.Equal("probe-label", replacement.Labels["com.example.probe"]);
    }

    [Fact]
    public async Task SecondNetwork_RoundTrips()
    {
        if (!DaemonAvailable) return;

        var networkName = $"{_prefix}-net";
        await Run("network", "create", networkName);
        await CreateSource();
        await Run("network", "connect", networkName, $"{_prefix}-src");

        var replacement = await RoundTrip();

        Assert.Contains(networkName, replacement.Networks);
    }

    [Fact]
    public async Task DefaultContainer_HasNoUnreproducedSettings()
    {
        if (!DaemonAvailable) return;

        await CreateSource();

        var source = await _runtime.InspectAsync($"{_prefix}-src");
        Assert.Empty(source!.UnreproducedSettings!);
    }

    [Fact]
    public async Task RunOnlySettings_AreDetected()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--cpu-shares", "512", "--read-only", "--user", "1000", "--hostname", "probe-host");

        var source = await _runtime.InspectAsync($"{_prefix}-src");
        Assert.Contains("HostConfig.CpuShares", source!.UnreproducedSettings!);
        Assert.Contains("HostConfig.ReadonlyRootfs", source.UnreproducedSettings!);
        Assert.Contains("Config.Hostname", source.UnreproducedSettings!);
        Assert.Contains("Config.User", source.UnreproducedSettings!);
    }

    // The shape a runner's Docker sidecar is created with: privileged, CPU and memory limits, a user-defined
    // network with the alias the runner reaches it by, and a tmpfs /tmp.
    [Fact]
    public async Task SidecarShape_RoundTrips()
    {
        if (!DaemonAvailable) return;

        var networkName = $"{_prefix}-net";
        await Run("network", "create", networkName);
        await CreateSource(
            "--restart", "unless-stopped", "--privileged", "--cpus", "1.5", "--memory", "256m",
            "--network", networkName, "--network-alias", "docker", "--tmpfs", "/tmp", "--stop-timeout", "60");

        var source = await _runtime.InspectAsync($"{_prefix}-src");
        var replacement = await RoundTrip();

        Assert.True(replacement.Limits!.Privileged);
        Assert.Equal(1_500_000_000, replacement.Limits.NanoCpus);
        Assert.Equal(256L * 1024 * 1024, replacement.Limits.Memory);
        Assert.Equal(source!.Limits!.MemorySwap, replacement.Limits.MemorySwap);
        Assert.Equal("", Assert.Single(replacement.Tmpfs!, t => t.Key == "/tmp").Value);
        Assert.Equal(new[] { "docker" }, replacement.NetworkAliases![networkName]);
        Assert.Equal(60, replacement.StopTimeoutSeconds);
        Assert.Equal("unless-stopped", replacement.RestartPolicy);
        Assert.Equal(new[] { networkName }, replacement.Networks);
        // --tmpfs must come back as a tmpfs, not as an extra mount alongside it.
        Assert.Equal(source.Mounts.Count, replacement.Mounts.Count);
    }

    // The shape a Docker-in-Docker runner is created with: privileged, with a stop timeout long enough for the
    // daemon inside to shut down.
    [Fact]
    public async Task DindShape_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--privileged", "--stop-timeout", "60");

        var replacement = await RoundTrip();

        Assert.True(replacement.Limits!.Privileged);
        Assert.Equal(60, replacement.StopTimeoutSeconds);
        Assert.Equal(0, replacement.Limits.Memory);
        Assert.Equal(0, replacement.Limits.NanoCpus);
    }

    // Aliases are kept per network: one set on a second network survives the `network connect` that joins it.
    [Fact]
    public async Task AliasOnSecondNetwork_RoundTrips()
    {
        if (!DaemonAvailable) return;

        var networkName = $"{_prefix}-net";
        await Run("network", "create", networkName);
        await CreateSource();
        await Run("network", "connect", "--alias", "second-alias", networkName, $"{_prefix}-src");

        var replacement = await RoundTrip();

        Assert.Equal(new[] { "second-alias" }, replacement.NetworkAliases![networkName]);
    }

    // Aliases that start like the container's id are the user's: they must survive, each on its own network.
    [Fact]
    public async Task AliasesThatStartLikeTheId_RoundTripOnTheirNetworks()
    {
        if (!DaemonAvailable) return;

        var first = $"{_prefix}-net";
        var second = $"{_prefix}-net2";
        await Run("network", "create", first);
        await Run("network", "create", second);
        await CreateSource("--network", first, "--network-alias", "0", "--network-alias", "api");
        var id = (await Run("inspect", "--format", "{{.Id}}", $"{_prefix}-src")).Stdout.Trim();
        await Run("network", "connect", "--alias", id[..6], "--alias", id[..12] + "x", second, $"{_prefix}-src");

        var replacement = await RoundTrip();

        Assert.Equal(new[] { "0", "api" }, replacement.NetworkAliases![first].OrderBy(a => a, StringComparer.Ordinal));
        Assert.Equal(
            new[] { id[..6], id[..12] + "x" }.OrderBy(a => a, StringComparer.Ordinal),
            replacement.NetworkAliases[second].OrderBy(a => a, StringComparer.Ordinal));
    }

    [Fact]
    public async Task LogConfiguration_RoundTrips()
    {
        if (!DaemonAvailable) return;

        await CreateSource("--log-driver", "json-file", "--log-opt", "max-size=1m");

        var replacement = await RoundTrip();

        Assert.Equal("json-file", replacement.Log!.Driver);
        Assert.Equal("1m", replacement.Log.Options["max-size"]);
    }

    private async Task CreateSource(params string[] extraArgs)
    {
        var args = new[] { "create", "--name", $"{_prefix}-src" }
            .Concat(extraArgs)
            .Append(Image)
            .ToArray();
        await Run(args);
    }

    /// <summary>Inspects the source this test created, builds a replacement spec through the Updater's own
    /// logic, creates the replacement, and inspects it back — the exact sequence <c>Updater.RunAsync</c> runs
    /// between "stop the target" and "start the replacement".</summary>
    private async Task<ContainerInspection> RoundTrip(params string[] replacementCommand)
    {
        var source = await _runtime.InspectAsync($"{_prefix}-src")
            ?? throw new InvalidOperationException("Probe setup did not create the source container.");

        // Every shape that round-trips is one the Updater accepts: none of them may trip the I34 refusal.
        Assert.Empty(source.UnreproducedSettings!);

        var spec = Updater.BuildReplacementSpec($"{_prefix}-dst", source, source.ImageId);
        if (replacementCommand.Length > 0)
        {
            spec = spec with { Command = replacementCommand };
        }

        await _runtime.CreateReplacementAsync(spec);
        return await _runtime.InspectAsync($"{_prefix}-dst")
            ?? throw new InvalidOperationException("Round-trip create did not produce an inspectable container.");
    }

    private static bool ProbeDaemon()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "version --format {{.Server.Version}}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process == null)
            {
                return false;
            }

            return process.WaitForExit(5000) && process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args)
    {
        var startInfo = new ProcessStartInfo("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}
