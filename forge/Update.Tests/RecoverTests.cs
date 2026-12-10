#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Update;
using Xunit;

namespace Update.Tests;

/// <summary>S16: <c>update --recover &lt;container&gt;</c> finishes the restore of an interrupted update against the fake
/// runtime. S16.1 to S16.7 each have at least one test here; S16.8 to S16.10 are asserted alongside them, and S16.11
/// is in <see cref="UpdaterTests"/>. The live-daemon S16.1 probe is in <see cref="RoundTripProbeTests"/>.</summary>
[Collection("ConsoleOutput")]
public sealed class RecoverTests : IDisposable
{
    private const string Name = "web";

    private readonly string _logPath;
    private readonly UpdateLogStore _log;
    private readonly FakeDockerRuntime _runtime;
    private readonly FakeUpdateClock _clock;
    private readonly Updater _updater;
    private readonly List<(string Op, string Name, bool LockHeld)> _ops = new();

    private static readonly string PriorName = UpdateNaming.PriorContainerName(Name);
    private static readonly string LockName = UpdateNaming.LockContainerName(Name);

    public RecoverTests()
    {
        _logPath = Path.Combine(Path.GetTempPath(), $"updates-{Guid.NewGuid():N}.jsonl");
        _log = new UpdateLogStore(_logPath);
        _runtime = new FakeDockerRuntime();
        _clock = new FakeUpdateClock();
        _updater = new Updater(_runtime, _log, _clock, new UpdaterIdentity("test-host", 4321));

        // Every named operation is recorded with whether the lock existed at that moment (S16.6, S16.8).
        _runtime.Fault = (op, name) =>
        {
            _ops.Add((op, name, _runtime.Get(LockName) != null));
            return null;
        };
    }

    public void Dispose()
    {
        if (File.Exists(_logPath))
        {
            File.Delete(_logPath);
        }
    }

    private static ContainerInspection Container(string name, string imageId, string imageReference, bool running,
        IReadOnlyList<MountSpec>? mounts = null) => new(
        Id: Guid.NewGuid().ToString("N"),
        Name: name,
        ImageId: imageId,
        ImageReference: imageReference,
        Running: running,
        AutoRemove: false,
        Labels: new Dictionary<string, string> { ["com.example.owner"] = "team-a" },
        Env: new[] { "FOO=bar" },
        Command: Array.Empty<string>(),
        Entrypoint: Array.Empty<string>(),
        Mounts: mounts ?? Array.Empty<MountSpec>(),
        Ports: Array.Empty<PortSpec>(),
        RestartPolicy: "unless-stopped",
        Networks: new[] { "bridge" },
        Links: Array.Empty<string>());

    private ContainerInspection SeedPrior(IReadOnlyList<MountSpec>? mounts = null)
    {
        var prior = Container(PriorName, "sha256:old", "web:1.0", running: false, mounts);
        _runtime.SeedContainer(prior);
        _runtime.SeedImage("web:1.0", "sha256:old", local: true);
        return prior;
    }

    private ContainerInspection SeedReplacement()
    {
        var replacement = Container(Name, "sha256:new", "web:2.0", running: true);
        _runtime.SeedContainer(replacement);
        _runtime.SeedImage("web:2.0", "sha256:new", local: true);
        return replacement;
    }

    private Guid SeedOpenRecord()
    {
        var updateId = Guid.NewGuid();
        _log.Append(new UpdateRecord(1, updateId, Name, _clock.UtcNow.AddMinutes(-5), "sha256:old", "web:2.0",
            new UpdateOptions(TimeSpan.FromSeconds(30), true), null, null, null));
        return updateId;
    }

    private void SeedLock(DateTimeOffset deadline)
    {
        _runtime.SeedImage("web:1.0", "sha256:old", local: true);
        _runtime.CreateMarkerAsync(LockName, "sha256:old", new Dictionary<string, string>
        {
            [UpdateNaming.LabelRole] = UpdateNaming.RoleLock,
            [UpdateNaming.LabelContainer] = Name,
            [UpdateNaming.LabelUpdateId] = Guid.NewGuid().ToString(),
            [UpdateNaming.LabelOwnerHost] = "other-host",
            [UpdateNaming.LabelOwnerPid] = "999",
            [UpdateNaming.LabelCreatedAt] = _clock.UtcNow.AddMinutes(-20).ToString("O"),
            [UpdateNaming.LabelDeadline] = deadline.ToString("O"),
        }).GetAwaiter().GetResult();
        _ops.Clear();
    }

    private static readonly string[] Mutations = { "create-marker", "create", "start", "stop", "rename", "remove", "tag", "rmi" };

    private IEnumerable<(string Op, string Name, bool LockHeld)> Changes =>
        _ops.Where(o => Mutations.Contains(o.Op) && !(o.Name == LockName && o.Op is "create-marker" or "remove"));

    // S16.1, S16.6, S16.8, S16.10
    [Fact]
    public async Task S16_1_ReplacementPresent_RemovesIt_ReturnsThePriorContainer_WritesRecovered()
    {
        var prior = SeedPrior();
        var replacement = SeedReplacement();
        var updateId = SeedOpenRecord();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, result.Outcome);
        Assert.Equal(0, UpdateExitCode.ForOutcome(result.Outcome!.Value));
        var web = _runtime.Get(Name)!;
        Assert.Equal(prior.Id, web.Id);
        Assert.Equal("sha256:old", web.ImageId);
        Assert.True(web.Running);
        Assert.Null(_runtime.Get(PriorName));
        Assert.Null(_runtime.Get(LockName));
        Assert.Contains("Removed the replacement", result.Report);

        // S16.6: the lock existed at every change it made.
        Assert.NotEmpty(Changes);
        Assert.All(Changes, c => Assert.True(c.LockHeld, $"{c.Op} {c.Name} ran without the lock"));
        Assert.Contains(_ops, o => o.Op == "create-marker" && o.Name == LockName);
        Assert.Contains(_ops, o => o.Op == "remove" && o.Name == LockName);

        // S16.8: never forward — no pull, no replacement created or started, never Succeeded.
        Assert.DoesNotContain(_ops, o => o.Op is "resolve" or "create");
        Assert.Single(_ops, o => o.Op == "start");
        Assert.NotEqual(replacement.Id, web.Id);

        // S16.10: reads back as Recovered with CompletedAt, and a following update no longer refuses on residue.
        var record = _log.ReadRecord(updateId)!;
        Assert.Equal(UpdateOutcome.Recovered, record.Outcome);
        Assert.Equal(_clock.UtcNow, record.CompletedAt);
        Assert.Null(record.FailureCode);
        Assert.Equal("web:2.0", record.TargetImageReference);
        Assert.Empty(_log.ReadState().OpenRecords);

        _runtime.Fault = null;
        _runtime.SeedImage("web:3.0", "sha256:newer", local: true);
        var next = await _updater.RunAsync(Name, "web:3.0", new UpdateOptions(TimeSpan.FromSeconds(30), true));
        Assert.Equal(UpdateOutcome.Succeeded, next);
    }

    // S16.2
    [Fact]
    public async Task S16_2_NoContainerUnderTheName_RenamesAndStartsThePriorContainer()
    {
        var prior = SeedPrior();
        var updateId = SeedOpenRecord();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, result.Outcome);
        var web = _runtime.Get(Name)!;
        Assert.Equal(prior.Id, web.Id);
        Assert.True(web.Running);
        Assert.Null(_runtime.Get(PriorName));
        Assert.DoesNotContain(_ops, o => o.Op == "remove" && o.Name == Name);
        Assert.Equal(UpdateOutcome.Recovered, _log.ReadRecord(updateId)!.Outcome);
        Assert.Null(_runtime.Get(LockName));
    }

    // S16.3
    [Fact]
    public async Task S16_3_OpenRecordNoPrior_StartsTheTargetAsItStands()
    {
        var target = Container(Name, "sha256:old", "web:1.0", running: false);
        _runtime.SeedContainer(target);
        var updateId = SeedOpenRecord();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, result.Outcome);
        var web = _runtime.Get(Name)!;
        Assert.Equal(target.Id, web.Id);
        Assert.Equal("sha256:old", web.ImageId);
        Assert.True(web.Running);
        Assert.DoesNotContain(_ops, o => o.Op is "remove" or "rename" && o.Name == Name);
        var record = _log.ReadRecord(updateId)!;
        Assert.Equal(UpdateOutcome.Recovered, record.Outcome);
        Assert.NotNull(record.CompletedAt);
        Assert.Null(_runtime.Get(LockName));
    }

    // S16.4
    [Fact]
    public async Task S16_4_NothingToRecover_ChangesNothingAndTakesNoLock()
    {
        var target = Container(Name, "sha256:old", "web:1.0", running: true);
        _runtime.SeedContainer(target);

        var result = await _updater.RecoverAsync(Name);

        Assert.Null(result.Outcome);
        Assert.Contains("Nothing to recover", result.Report);
        Assert.DoesNotContain(_ops, o => Mutations.Contains(o.Op));
        Assert.False(File.Exists(_logPath));
        Assert.Equal(target, _runtime.Get(Name));
    }

    // An open record for another container is not this target's to recover.
    [Fact]
    public async Task S16_4_OpenRecordForAnotherContainer_IsNotRecovered()
    {
        _log.Append(new UpdateRecord(1, Guid.NewGuid(), "db", _clock.UtcNow, "sha256:x", "db:2.0",
            new UpdateOptions(TimeSpan.FromSeconds(30), true), null, null, null));

        var result = await _updater.RecoverAsync(Name);

        Assert.Null(result.Outcome);
        Assert.Single(_log.ReadState().OpenRecords);
        Assert.DoesNotContain(_ops, o => Mutations.Contains(o.Op));
    }

    // S16.5
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task S16_5_AnyLock_RefusesWith21AndChangesNothing(bool pastDeadline)
    {
        var prior = SeedPrior();
        var replacement = SeedReplacement();
        var updateId = SeedOpenRecord();
        SeedLock(pastDeadline ? _clock.UtcNow.AddMinutes(-1) : _clock.UtcNow.AddMinutes(10));

        var ex = await Assert.ThrowsAsync<UpdateException>(() => _updater.RecoverAsync(Name));

        Assert.Equal(UpdateErrorCode.LockHeld, ex.Code);
        Assert.Equal(21, UpdateExitCode.ForError(ex.Code));
        Assert.Contains("other-host", ex.Message);
        Assert.Contains("999", ex.Message);
        Assert.Contains("20m", ex.Message);
        Assert.Contains("update --clear-lock", ex.Message);
        Assert.DoesNotContain(_ops, o => Mutations.Contains(o.Op));
        Assert.Equal(prior, _runtime.Get(PriorName));
        Assert.Equal(replacement, _runtime.Get(Name));
        Assert.NotNull(_runtime.Get(LockName));
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
    }

    // S16.7 (and S16.6 on the failure path): the rename back fails.
    [Fact]
    public async Task S16_7_RenameFails_RestoreFailed12_NamesWhatItFound_ReleasesTheLock()
    {
        SeedPrior();
        var updateId = SeedOpenRecord();
        _runtime.FailRename = (from, to) => from == PriorName && to == Name;

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.RestoreFailed, result.Outcome);
        Assert.Equal(12, UpdateExitCode.ForOutcome(result.Outcome!.Value));
        Assert.Contains(PriorName, result.Report);
        Assert.Contains($"no '{Name}'", result.Report);
        Assert.Contains(updateId.ToString(), result.Report);
        Assert.NotNull(_runtime.Get(PriorName));
        Assert.Null(_runtime.Get(Name));
        Assert.Null(_runtime.Get(LockName));
        // Nothing is written, so the residue stays visible and recovery can be run again.
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
        Assert.Single(_log.ReadState().OpenRecords);
    }

    // S16.7: the start fails; the prior container is put back under its prior name.
    [Fact]
    public async Task S16_7_StartFails_RestoreFailed_PriorContainerLeftUnderItsPriorName()
    {
        var prior = SeedPrior();
        var updateId = SeedOpenRecord();
        _runtime.FailStart = name => name == Name;

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.RestoreFailed, result.Outcome);
        Assert.Equal(prior.Id, _runtime.Get(PriorName)!.Id);
        Assert.Null(_runtime.Get(LockName));
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
    }

    // S16.7: the target cannot be started as it stands.
    [Fact]
    public async Task S16_7_TargetStartFails_RestoreFailed_TargetLeftStanding()
    {
        var target = Container(Name, "sha256:old", "web:1.0", running: false);
        _runtime.SeedContainer(target);
        var updateId = SeedOpenRecord();
        _runtime.FailStart = name => name == Name;

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.RestoreFailed, result.Outcome);
        Assert.Contains($"'{Name}' (stopped", result.Report);
        Assert.Equal(target, _runtime.Get(Name));
        Assert.Null(_runtime.Get(LockName));
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
    }

    // S16.7: an open record with no container left to start.
    [Fact]
    public async Task S16_7_NoContainerLeft_RestoreFailed_ChangesNothing()
    {
        var updateId = SeedOpenRecord();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.RestoreFailed, result.Outcome);
        Assert.Contains(updateId.ToString(), result.Report);
        Assert.Contains(PriorName, result.Report);
        Assert.DoesNotContain(_ops, o => Mutations.Contains(o.Op));
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
    }

    // S16.6: a fault outside Docker's own error reporting still releases the lock.
    [Fact]
    public async Task S16_6_UnexpectedFault_StillReleasesTheLock()
    {
        SeedPrior();
        SeedOpenRecord();
        _runtime.Fault = (op, name) => op == "rename" ? new InvalidOperationException("boom") : null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _updater.RecoverAsync(Name));

        Assert.Null(_runtime.Get(LockName));
        Assert.NotNull(_runtime.Get(PriorName));
    }

    // S16.9: the returned container carries the prior container's mounts as they were; nothing touches a volume.
    [Fact]
    public async Task S16_9_MountsAreLeftAsTheyAre()
    {
        var mounts = new[]
        {
            new MountSpec(MountKind.Volume, "web-data", "/data", false, false),
        };
        var prior = SeedPrior(mounts);
        SeedReplacement();
        SeedOpenRecord();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, result.Outcome);
        Assert.Equal(prior.Mounts, _runtime.Get(Name)!.Mounts);
    }

    // A prior container with no open record is still recovered; there is no record to complete.
    [Fact]
    public async Task PriorWithoutOpenRecord_IsRecovered_AndWritesNoLog()
    {
        var prior = SeedPrior();

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, result.Outcome);
        Assert.Equal(prior.Id, _runtime.Get(Name)!.Id);
        Assert.False(File.Exists(_logPath));
    }

    // Every open record for the target is completed, not only the latest.
    [Fact]
    public async Task EveryOpenRecordForTheTarget_IsCompleted()
    {
        SeedPrior();
        var first = SeedOpenRecord();
        var second = SeedOpenRecord();

        await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, _log.ReadRecord(first)!.Outcome);
        Assert.Equal(UpdateOutcome.Recovered, _log.ReadRecord(second)!.Outcome);
        Assert.Empty(_log.ReadState().OpenRecords);
    }

    // The corrupt-log refusal is unchanged (out of scope): recovery refuses before touching anything.
    [Fact]
    public async Task CorruptLog_Refuses_BeforeAnyChange()
    {
        SeedPrior();
        File.WriteAllText(_logPath, "not json\n");

        var ex = await Assert.ThrowsAsync<UpdateException>(() => _updater.RecoverAsync(Name));

        Assert.Equal(UpdateErrorCode.ResiduePresent, ex.Code);
        Assert.DoesNotContain(_ops, o => Mutations.Contains(o.Op));
    }

    // S16.5: any lock refuses with 21, even when the log is corrupt too.
    [Fact]
    public async Task LockAndCorruptLog_TheLockRefusalWins()
    {
        SeedPrior();
        SeedLock(_clock.UtcNow.AddMinutes(5));
        File.WriteAllText(_logPath, "not json\n");

        var ex = await Assert.ThrowsAsync<UpdateException>(() => _updater.RecoverAsync(Name));

        Assert.Equal(UpdateErrorCode.LockHeld, ex.Code);
        Assert.DoesNotContain(Changes, _ => true);
    }

    // S16.7: the replacement cannot be removed; the prior container is left as it is.
    [Fact]
    public async Task S16_7_ReplacementRemoveFails_RestoreFailed_BothLeftStanding()
    {
        var prior = SeedPrior();
        var replacement = SeedReplacement();
        var updateId = SeedOpenRecord();
        _runtime.Fault = (op, name) => op == "remove" && name == Name ? new DockerRuntimeException("in use") : null;

        var result = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.RestoreFailed, result.Outcome);
        Assert.Contains("in use", result.Report);
        Assert.Equal(replacement, _runtime.Get(Name));
        Assert.Equal(prior.Id, _runtime.Get(PriorName)!.Id);
        Assert.Null(_runtime.Get(LockName));
        Assert.Null(_log.ReadRecord(updateId)!.Outcome);
    }

    // The container is back but its outcome cannot be written: the result says so (the tool exits 1), and a
    // second recovery, with no prior container left, starts the target as it stands and writes the outcome.
    [Fact]
    public async Task LogWriteFails_ResultIsIncomplete_AndASecondRecoveryCompletesIt()
    {
        var prior = SeedPrior();
        var updateId = SeedOpenRecord();
        var original = File.ReadAllText(_logPath);
        _runtime.Fault = (op, name) =>
        {
            if (op == "start" && name == Name)
            {
                File.Delete(_logPath);
            }

            return null;
        };

        var first = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, first.Outcome);
        Assert.False(first.LogComplete);
        Assert.Contains("could not be written", first.Report);
        Assert.Equal(prior.Id, _runtime.Get(Name)!.Id);
        Assert.Null(_runtime.Get(LockName));

        _runtime.Fault = null;
        File.WriteAllText(_logPath, original);
        var second = await _updater.RecoverAsync(Name);

        Assert.Equal(UpdateOutcome.Recovered, second.Outcome);
        Assert.True(second.LogComplete);
        Assert.Equal(UpdateOutcome.Recovered, _log.ReadRecord(updateId)!.Outcome);
        Assert.Equal(prior.Id, _runtime.Get(Name)!.Id);
    }
}
