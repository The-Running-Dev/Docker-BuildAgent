#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Update;

public interface IUpdateClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Waits out <paramref name="delay"/>. A production clock really waits; a fake one can advance its
    /// own virtual <see cref="UtcNow"/> by <paramref name="delay"/> instead, so a health-wait loop is testable
    /// without a real wall-clock delay.</summary>
    Task Delay(TimeSpan delay);
}

public sealed class SystemUpdateClock : IUpdateClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public Task Delay(TimeSpan delay) => Task.Delay(delay);
}

/// <summary>Who is running this update, recorded on the lock so a later refusal can name an owner (S2.5).</summary>
public sealed record UpdaterIdentity(string OwnerHost, int OwnerProcessId)
{
    public static UpdaterIdentity Current() => new(Environment.MachineName, Environment.ProcessId);
}

/// <summary>
/// Moves a running container to a new image, or refuses without touching it (design/30-slices.md § S2), and
/// waits for the replacement to report healthy before letting it stand — restoring the prior container when it
/// does not (design/30-slices.md § S4).
/// </summary>
public sealed class Updater
{
    // The design names the components of the deadline (contract § I32, 10-design.md line 92) but not their
    // values; the deadline is diagnostic only (I32), never an authorization, so the exact margin is not
    // load-bearing for correctness.
    private static readonly TimeSpan LockStopGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockDeadlineMargin = TimeSpan.FromSeconds(30);

    // Not enumerated by the design (10-design.md defers "which shapes" to a contract item it does not itself
    // supply for this check) or by the contract. This is this slice's own minimal, disclosed choice, distinct
    // from S2.8's two design-mandated shapes (anonymous volume, legacy link).
    private static readonly IReadOnlyList<string> OrchestratorLabelKeys = new[]
    {
        "com.docker.compose.project",
        "com.docker.swarm.service.id",
        "com.docker.stack.namespace",
        "io.kubernetes.pod.name",
    };

    private readonly IDockerRuntime _runtime;
    private readonly UpdateLogStore _log;
    private readonly IUpdateClock _clock;
    private readonly UpdaterIdentity _identity;
    private readonly IUpdateNotifier _notifier;

    public Updater(IDockerRuntime runtime, UpdateLogStore log, IUpdateClock clock, UpdaterIdentity identity,
        IUpdateNotifier? notifier = null)
    {
        _runtime = runtime;
        _log = log;
        _clock = clock;
        _identity = identity;
        _notifier = notifier ?? new WebhookUpdateNotifier();
    }

    /// <summary>Runs the update and, when <paramref name="notifyUrl"/> is given (<c>--notify</c>), sends the
    /// notification after the outcome is logged (design/10-design.md § Control flow 3, step 13). Notification is
    /// best effort: it never changes the returned outcome, and the URL never appears in any output (I44). A refusal
    /// throws before any outcome exists and is not notified.
    ///
    /// <paramref name="cancellationToken"/> is the interruption signal (design/10-design.md § Process interruption).
    /// Cancelled before the target's first change, the update releases its lock and pin and throws
    /// <see cref="OperationCanceledException"/>; cancelled after it, the update stops waiting for health and
    /// restores the prior container (whatever <see cref="UpdateOptions.RestoreOnFailure"/> says), recording
    /// <see cref="UpdateErrorCode.Interrupted"/>.</summary>
    public async Task<UpdateOutcome> RunAsync(string containerName, string? imageReference, UpdateOptions options,
        string? notifyUrl = null, CancellationToken cancellationToken = default)
    {
        var outcome = await RunUpdateAsync(containerName, imageReference, options, cancellationToken);

        if (notifyUrl != null)
        {
            await NotifyAsync(notifyUrl, new UpdateNotification(containerName, outcome));
        }

        return outcome;
    }

    /// <summary>Sends one notification and turns every way it can fail into a warning that carries no URL. Nothing
    /// here throws, so it cannot change the exit status (I44).</summary>
    private async Task NotifyAsync(string notifyUrl, UpdateNotification notification)
    {
        UpdateNotificationResult result;
        if (string.IsNullOrWhiteSpace(notifyUrl))
        {
            result = UpdateNotificationResult.NotConfigured();
        }
        else
        {
            try
            {
                result = await _notifier.SendAsync(notifyUrl, notification);
            }
            catch (Exception ex)
            {
                // Only the type: the message of a transport exception can carry the URL.
                result = UpdateNotificationResult.DeliveryFailed(
                    $"The webhook could not be reached ({ex.GetType().Name}).");
            }
        }

        if (result.Error is { } error)
        {
            await Console.Error.WriteLineAsync(
                $"Warning: the update notification was not sent. {error.Message} ({error.Code})");
        }
    }

    private async Task<UpdateOutcome> RunUpdateAsync(string containerName, string? imageReference, UpdateOptions options,
        CancellationToken cancellationToken)
    {
        // Refuses every update on the host until corrected (S2.19) — checked first and unconditionally.
        var initialLogState = _log.ReadState();
        if (initialLogState.IsCorrupt)
        {
            throw CorruptLogException(containerName, initialLogState.CorruptLineNumber!.Value);
        }

        // Checked by name alone, before inspecting the target: the lock survives the target's id moving to a
        // different name mid-update (S2.2), and a stale lock refuses even if the target already looks idle (S2.5).
        var lockName = UpdateNaming.LockContainerName(containerName);
        var existingLock = await _runtime.InspectAsync(lockName);
        if (existingLock != null)
        {
            throw BuildLockHeldException(containerName, existingLock);
        }

        var target = await _runtime.InspectAsync(containerName)
            ?? throw new UpdateException(UpdateErrorCode.TargetNotFound, containerName,
                $"No container named '{containerName}' was found.");

        RefuseUnsupportedShape(containerName, target);

        var requestedReference = imageReference ?? target.ImageReference
            ?? throw new UpdateException(UpdateErrorCode.ImageUnavailable, containerName,
                $"Container '{containerName}' has no known image reference to resolve.");

        string resolvedImageId;
        try
        {
            resolvedImageId = await _runtime.ResolveImageIdAsync(requestedReference);
        }
        catch (DockerRuntimeException ex)
        {
            throw new UpdateException(UpdateErrorCode.ImageUnavailable, containerName,
                $"Image '{requestedReference}' could not be obtained: {ex.Message}", ex);
        }

        if (string.Equals(resolvedImageId, target.ImageId, StringComparison.Ordinal))
        {
            return UpdateOutcome.AlreadyCurrent;
        }

        // The pull above is the slow step; an interruption during it has nothing to release.
        cancellationToken.ThrowIfCancellationRequested();

        var updateId = Guid.NewGuid();
        var now = _clock.UtcNow;
        var deadline = now + LockStopGrace + options.HealthTimeout + LockDeadlineMargin;
        var lockLabels = new Dictionary<string, string>
        {
            [UpdateNaming.LabelRole] = UpdateNaming.RoleLock,
            [UpdateNaming.LabelContainer] = containerName,
            [UpdateNaming.LabelUpdateId] = updateId.ToString(),
            [UpdateNaming.LabelOwnerHost] = _identity.OwnerHost,
            [UpdateNaming.LabelOwnerPid] = _identity.OwnerProcessId.ToString(CultureInfo.InvariantCulture),
            [UpdateNaming.LabelCreatedAt] = now.ToString("O", CultureInfo.InvariantCulture),
            [UpdateNaming.LabelDeadline] = deadline.ToString("O", CultureInfo.InvariantCulture),
        };

        try
        {
            // The lock's own image is the target's current one — already local, so acquiring it pulls nothing (I33, S2.3).
            await _runtime.CreateMarkerAsync(lockName, target.ImageId, lockLabels);
        }
        catch (DockerRuntimeException)
        {
            // Only a lock that now exists means another updater won the race; any other create failure is the
            // daemon's own and propagates as it is, rather than being reported as LockHeld.
            var raced = await _runtime.InspectAsync(lockName);
            if (raced != null)
            {
                throw BuildLockHeldException(containerName, raced);
            }

            throw;
        }

        // Everything from here through the log write is before the target's first change (I41): whatever ends
        // the attempt here — a refusal, a daemon error, an interruption, a fault of any other kind — the lock
        // and the pin this attempt created must not survive it.
        var pinTag = UpdateNaming.PriorImageTag(containerName);
        var pinned = false;
        UpdateRecord startRecord;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The target was inspected before the lock existed; another process could have changed it since.
            // Only a reading taken under the lock is the one this update may act on.
            target = await _runtime.InspectAsync(containerName)
                ?? throw new UpdateException(UpdateErrorCode.TargetNotFound, containerName,
                    $"No container named '{containerName}' was found.");
            RefuseUnsupportedShape(containerName, target);
            if (string.Equals(resolvedImageId, target.ImageId, StringComparison.Ordinal))
            {
                await TryRemoveContainerAsync(lockName);
                return UpdateOutcome.AlreadyCurrent;
            }

            await CheckResidueAsync(containerName);
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await _runtime.TagImageAsync(target.ImageId, pinTag);
                pinned = true;
            }
            catch (DockerRuntimeException ex)
            {
                throw new UpdateException(UpdateErrorCode.PinFailed, containerName,
                    $"The prior image for '{containerName}' could not be pinned as '{pinTag}': {ex.Message}", ex);
            }

            startRecord = new UpdateRecord(
                RecordSchemaVersion: 1,
                UpdateId: updateId,
                ContainerName: containerName,
                StartedAt: now,
                PriorImageId: target.ImageId,
                TargetImageReference: requestedReference,
                Options: options,
                CompletedAt: null,
                Outcome: null,
                FailureCode: null);

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _log.Append(startRecord);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                throw new UpdateException(UpdateErrorCode.LogUnwritable, containerName,
                    $"The start entry for '{containerName}' could not be written to the update log: {ex.Message}", ex);
            }
        }
        catch (Exception)
        {
            if (pinned)
            {
                await TryRemoveImageTagAsync(pinTag);
            }

            await TryRemoveContainerAsync(lockName);
            throw;
        }

        // The first change to the target happens here. A failure past this point is not covered by I41: it is
        // S4's job, from here on, to bring the target back rather than leave residue for the next update to
        // refuse on — so no exception of any type may leave this method without the restore path having run.
        var priorName = UpdateNaming.PriorContainerName(containerName);
        try
        {
            await _runtime.StopAsync(containerName);
            await _runtime.RenameAsync(containerName, priorName);
            var spec = BuildReplacementSpec(containerName, target, resolvedImageId);
            await _runtime.CreateReplacementAsync(spec);
            await _runtime.StartAsync(containerName);
        }
        catch (Exception ex)
        {
            // S4.10: no updated container exists to keep, so restore is unconditional here regardless of
            // --no-restore — there is nothing "unhealthy" to leave in place, only a failed creation attempt.
            await Console.Error.WriteLineAsync(
                $"The replacement for '{containerName}' could not be created: {ex.Message}");
            return await RestoreAndFinalizeAsync(startRecord, lockName, containerName, priorName, target.Id,
                UpdateErrorCode.ReplacementCreateFailed);
        }

        var healthOutcome = await WaitForHealthAsync(containerName, options.HealthTimeout, cancellationToken);
        if (healthOutcome == HealthWaitOutcome.Healthy)
        {
            // Design step 10: the prior container is removed before the outcome is written and the lock
            // released. A removal the daemon refuses does not undo a healthy update, but it is reported,
            // since the next update of this container refuses on the prior container as residue (S2.9).
            try
            {
                await _runtime.RemoveAsync(priorName, force: true);
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync(
                    $"'{containerName}' was updated, but its prior container '{priorName}' could not be removed: " +
                    $"{ex.Message}. The next update of '{containerName}' refuses until it is removed.");
            }

            return await FinalizeAsync(startRecord, lockName, UpdateOutcome.Succeeded, null);
        }

        var (failureCode, failureMessage) = healthOutcome switch
        {
            HealthWaitOutcome.TimedOut => (UpdateErrorCode.HealthTimedOut,
                $"The replacement '{containerName}' did not report healthy within {options.HealthTimeout}."),
            HealthWaitOutcome.Absent => (UpdateErrorCode.HealthCheckAbsent,
                $"The replacement '{containerName}' declares no health check, so it cannot be verified."),
            HealthWaitOutcome.Exited => (UpdateErrorCode.ReplacementExited,
                $"The replacement '{containerName}' stopped running before it reported healthy."),
            HealthWaitOutcome.Interrupted => (UpdateErrorCode.Interrupted,
                $"The update of '{containerName}' was interrupted before the replacement reported healthy."),
            _ => throw new InvalidOperationException("unreachable"),
        };
        await Console.Error.WriteLineAsync($"{failureMessage} ({failureCode})");

        // An interrupted update restores whatever --no-restore says: the operator stopped it, and a replacement
        // never verified must not be left standing as if it were the outcome they chose (design § Process
        // interruption).
        if (!options.RestoreOnFailure && healthOutcome != HealthWaitOutcome.Interrupted)
        {
            // S4.5: left in place for manual recovery — the replacement, the prior container and its pin
            // are none of them touched.
            return await FinalizeAsync(startRecord, lockName, UpdateOutcome.UnhealthyNotRestored, failureCode);
        }

        return await RestoreAndFinalizeAsync(startRecord, lockName, containerName, priorName, target.Id, failureCode);
    }

    /// <summary>Removes exactly the named target's lock, if one exists, and reports what it held (design/30-slices.md
    /// § S5). Touches nothing else: not the target container, the prior container, the prior image pin, nor the
    /// update log (S5.2) — this is the only operator action that removes a lock it does not own (S5.3).</summary>
    public async Task<UpdateLock?> ClearLockAsync(string containerName)
    {
        var lockName = UpdateNaming.LockContainerName(containerName);
        var lockInspection = await _runtime.InspectAsync(lockName);
        if (lockInspection == null)
        {
            return null;
        }

        var updateLock = ParseLock(containerName, lockInspection);
        await _runtime.RemoveAsync(lockName, force: true);
        return updateLock;
    }

    /// <summary>Finishes the restore of an interrupted update (design/30-slices.md § S16; contract § Global tool,
    /// <c>--recover</c>). Refuses while any lock exists for the target, past its deadline or not (I31, I32). With
    /// no prior container and no open record it changes nothing and takes no lock. Otherwise it takes the lock,
    /// returns the prior container to the target's name by rename and starts it — removing a replacement that
    /// holds the name first — or, when there is no prior container, starts the target as it stands; then writes
    /// <see cref="UpdateOutcome.Recovered"/> as every open record's outcome for the target and releases the lock.
    /// It always rolls back: it pulls no image, never starts a replacement, never writes
    /// <see cref="UpdateOutcome.Succeeded"/>, and touches no volume or mount (I43). When the prior container cannot
    /// be returned it leaves standing what stands, writes nothing, and reports
    /// <see cref="UpdateOutcome.RestoreFailed"/>, so the residue stays visible for another attempt.</summary>
    public async Task<RecoveryResult> RecoverAsync(string containerName)
    {
        // S16.5: any lock refuses with 21, so the lock is checked before anything else, the log included.
        var lockName = UpdateNaming.LockContainerName(containerName);
        var existingLock = await _runtime.InspectAsync(lockName);
        if (existingLock != null)
        {
            throw BuildLockHeldException(containerName, existingLock);
        }

        var logState = _log.ReadState();
        if (logState.IsCorrupt)
        {
            throw CorruptLogException(containerName, logState.CorruptLineNumber!.Value);
        }

        var priorName = UpdateNaming.PriorContainerName(containerName);
        var prior = await _runtime.InspectAsync(priorName);
        var openRecords = OpenRecordsFor(logState, containerName);
        if (prior == null && openRecords.Count == 0)
        {
            return new RecoveryResult(null,
                $"Nothing to recover for '{containerName}': no prior container '{priorName}' and no open update in the update log.");
        }

        var target = await _runtime.InspectAsync(containerName);

        // The lock's image must already be local so taking it pulls nothing (I33): the prior container's, else
        // the target's. With neither there is no container to start, and nothing this command could change.
        var lockImageId = prior?.ImageId ?? target?.ImageId;
        if (lockImageId == null)
        {
            return new RecoveryResult(UpdateOutcome.RestoreFailed,
                $"The update log has an open update of '{containerName}' ({DescribeRecords(openRecords)}), but neither " +
                $"'{containerName}' nor its prior container '{priorName}' exists; there is no container to start.");
        }

        var now = _clock.UtcNow;
        var updateId = Guid.NewGuid();
        var lockLabels = new Dictionary<string, string>
        {
            [UpdateNaming.LabelRole] = UpdateNaming.RoleLock,
            [UpdateNaming.LabelContainer] = containerName,
            [UpdateNaming.LabelUpdateId] = updateId.ToString(),
            [UpdateNaming.LabelOwnerHost] = _identity.OwnerHost,
            [UpdateNaming.LabelOwnerPid] = _identity.OwnerProcessId.ToString(CultureInfo.InvariantCulture),
            [UpdateNaming.LabelCreatedAt] = now.ToString("O", CultureInfo.InvariantCulture),
            [UpdateNaming.LabelDeadline] = (now + LockStopGrace + LockDeadlineMargin).ToString("O", CultureInfo.InvariantCulture),
        };

        try
        {
            await _runtime.CreateMarkerAsync(lockName, lockImageId, lockLabels);
        }
        catch (DockerRuntimeException)
        {
            var raced = await _runtime.InspectAsync(lockName);
            if (raced != null)
            {
                throw BuildLockHeldException(containerName, raced);
            }

            throw;
        }

        try
        {
            return await RecoverUnderLockAsync(containerName, priorName);
        }
        finally
        {
            await TryRemoveContainerAsync(lockName);
        }
    }

    private async Task<RecoveryResult> RecoverUnderLockAsync(string containerName, string priorName)
    {
        // What was read before the lock existed may have changed since; only a reading under the lock counts.
        var logState = _log.ReadState();
        if (logState.IsCorrupt)
        {
            throw CorruptLogException(containerName, logState.CorruptLineNumber!.Value);
        }

        var openRecords = OpenRecordsFor(logState, containerName);
        var prior = await _runtime.InspectAsync(priorName);
        var target = await _runtime.InspectAsync(containerName);

        string done;
        if (prior != null)
        {
            var replaced = target != null;

            // originalId is empty: the container under the target's name, if any, is the replacement — the prior
            // container is the original — so it is removed, never restarted.
            var failure = await AttemptRestoreAsync(containerName, priorName, originalId: string.Empty);
            if (failure != null)
            {
                return new RecoveryResult(UpdateOutcome.RestoreFailed,
                    $"{failure}. Found: {DescribeFound(containerName, priorName, prior, target, openRecords)}.");
            }

            done = replaced
                ? $"Removed the replacement '{containerName}' (image {target!.ImageId}), renamed the prior container '{priorName}' to '{containerName}' and started it."
                : $"Renamed the prior container '{priorName}' to '{containerName}' and started it.";
        }
        else if (openRecords.Count == 0)
        {
            // The prior container was there before the lock and is gone under it: whoever removed it finished the
            // recovery, and there is nothing left to complete.
            return new RecoveryResult(null,
                $"Nothing to recover for '{containerName}': no prior container '{priorName}' and no open update in the update log.");
        }
        else if (target != null)
        {
            // Interrupted before the rename: the target still holds its own name and is started as it stands.
            try
            {
                await _runtime.StartAsync(containerName);
            }
            catch (DockerRuntimeException ex)
            {
                return new RecoveryResult(UpdateOutcome.RestoreFailed,
                    $"'{containerName}' could not be started: {ex.Message}. " +
                    $"Found: {DescribeFound(containerName, priorName, prior, target, openRecords)}.");
            }

            done = $"Started '{containerName}' as it stands; the interrupted update had not renamed it.";
        }
        else
        {
            return new RecoveryResult(UpdateOutcome.RestoreFailed,
                $"There is no container to start. Found: {DescribeFound(containerName, priorName, prior, target, openRecords)}.");
        }

        var completedAt = _clock.UtcNow;
        var unwritten = new List<string>();
        foreach (var record in openRecords)
        {
            try
            {
                _log.AppendOutcome(record.UpdateId, UpdateOutcome.Recovered, completedAt, null);
            }
            catch (Exception ex)
            {
                unwritten.Add($"update {record.UpdateId}: {ex.Message}");
            }
        }

        var report = $"Recovered '{containerName}'. {done}";
        if (openRecords.Count > 0 && unwritten.Count == 0)
        {
            report += $" Wrote Recovered as the outcome of {DescribeRecords(openRecords)} in the update log.";
        }

        if (unwritten.Count > 0)
        {
            report += $" The outcome could not be written to the update log at '{_log.Path}' ({string.Join("; ", unwritten)}); " +
                $"the next update of '{containerName}' refuses on the open record until 'update --recover {containerName}' is run again.";
        }

        return new RecoveryResult(UpdateOutcome.Recovered, report, LogComplete: unwritten.Count == 0);
    }

    private static IReadOnlyList<LogRecordSummary> OpenRecordsFor(UpdateLogState state, string containerName) =>
        state.OpenRecords.Where(r => r.ContainerName == containerName).ToList();

    private static string DescribeRecords(IReadOnlyList<LogRecordSummary> records) =>
        string.Join(", ", records.Select(r => $"update {r.UpdateId}"));

    private static string DescribeFound(string containerName, string priorName, ContainerInspection? prior,
        ContainerInspection? target, IReadOnlyList<LogRecordSummary> openRecords)
    {
        string Describe(string name, ContainerInspection? c) =>
            c == null ? $"no '{name}'" : $"'{name}' ({(c.Running ? "running" : "stopped")}, image {c.ImageId})";

        var records = openRecords.Count == 0 ? "no open update in the log" : $"open {DescribeRecords(openRecords)}";
        return $"{Describe(containerName, target)}, {Describe(priorName, prior)}, {records}";
    }

    private enum HealthWaitOutcome
    {
        Healthy,
        Absent,
        TimedOut,
        Exited,
        Interrupted,
    }

    // Not specified by the contract beyond "the timeout" (S4.7); this slice's own disclosed poll cadence.
    private static readonly TimeSpan HealthPollInterval = TimeSpan.FromSeconds(1);

    private async Task<HealthWaitOutcome> WaitForHealthAsync(string containerName, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = _clock.UtcNow + timeout;

        while (true)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return HealthWaitOutcome.Interrupted;
            }

            var verdict = await PollHealthAsync(containerName);
            if (verdict.HasValue)
            {
                return verdict.Value;
            }

            if (_clock.UtcNow >= deadline)
            {
                return HealthWaitOutcome.TimedOut;
            }

            await _clock.Delay(HealthPollInterval);
        }
    }

    /// <summary>One health poll; null means "not healthy yet, keep waiting".</summary>
    private async Task<HealthWaitOutcome?> PollHealthAsync(string containerName)
    {
        ContainerInspection? inspection;
        try
        {
            inspection = await _runtime.InspectAsync(containerName);
        }
        catch (Exception)
        {
            // A failed poll is no verdict on the replacement. Letting it escape would skip restore, the outcome
            // record and the lock release, so it counts as "not healthy yet".
            return null;
        }

        if (inspection == null || !inspection.Running)
        {
            return HealthWaitOutcome.Exited;
        }

        if (inspection.HealthStatus == null)
        {
            return HealthWaitOutcome.Absent;
        }

        return inspection.HealthStatus == "healthy" ? HealthWaitOutcome.Healthy : null;
    }

    /// <summary>Restores, then writes the outcome and releases the lock: <see cref="UpdateOutcome.RestoredAfterUnhealthy"/>
    /// carrying <paramref name="failureCode"/>, or <see cref="UpdateOutcome.RestoreFailed"/> with the reason on stderr.</summary>
    private async Task<UpdateOutcome> RestoreAndFinalizeAsync(UpdateRecord startRecord, string lockName, string containerName,
        string priorName, string originalId, UpdateErrorCode failureCode)
    {
        string? restoreFailure;
        try
        {
            restoreFailure = await AttemptRestoreAsync(containerName, priorName, originalId);
        }
        catch (Exception ex)
        {
            restoreFailure = $"Restoring '{containerName}' from its prior container '{priorName}' could not proceed: {ex.Message}";
        }

        if (restoreFailure == null)
        {
            return await FinalizeAsync(startRecord, lockName, UpdateOutcome.RestoredAfterUnhealthy, failureCode);
        }

        await Console.Error.WriteLineAsync(restoreFailure);
        return await FinalizeAsync(startRecord, lockName, UpdateOutcome.RestoreFailed, UpdateErrorCode.RestoreFailed);
    }

    /// <summary>Returns the prior container to <paramref name="containerName"/> and starts it (S4.2, S4.8), or
    /// returns why it could not (null on success). Removes whatever replacement occupies that name first — but
    /// only once the prior container is known to exist, so a restore that cannot succeed never takes down the
    /// one container still standing. Never reconstructs the prior container from stored inspection data
    /// (S4.8) — only an actual rename of the retained container counts, so a prior container removed out from
    /// under this update fails with <see cref="UpdateOutcome.RestoreFailed"/> rather than approximating one.</summary>
    private async Task<string?> AttemptRestoreAsync(string containerName, string priorName, string originalId)
    {
        var current = await _runtime.InspectAsync(containerName);
        if (current != null && current.Id == originalId)
        {
            // The swap failed before the target was renamed (stop or rename rejected): the original still holds
            // its own name, so restoring it is starting it again — never removing it.
            try
            {
                await _runtime.StartAsync(containerName);
                return null;
            }
            catch (DockerRuntimeException ex)
            {
                return $"The original container '{containerName}' could not be started again: {ex.Message}";
            }
        }

        var prior = await _runtime.InspectAsync(priorName);
        if (prior == null)
        {
            return current == null
                ? $"The prior container '{priorName}' is no longer present; restore cannot proceed."
                : $"The prior container '{priorName}' is no longer present; restore cannot proceed, and the " +
                  $"replacement '{containerName}' is left in place.";
        }

        var priorDescription = $"The prior container '{priorName}' (labels: {FormatLabels(prior.Labels)})";
        if (current != null)
        {
            try
            {
                await _runtime.RemoveAsync(containerName, force: true);
            }
            catch (DockerRuntimeException ex)
            {
                return $"{priorDescription} could not be restored: the replacement '{containerName}' could not be removed to make way for it: {ex.Message}";
            }
        }

        try
        {
            await _runtime.RenameAsync(priorName, containerName);
        }
        catch (DockerRuntimeException ex)
        {
            return $"{priorDescription} could not be renamed back to '{containerName}': {ex.Message}";
        }

        try
        {
            await _runtime.StartAsync(containerName);
        }
        catch (DockerRuntimeException ex)
        {
            // S4.9: put it back under its prior name, so the next update refuses on it rather than updating over
            // a stopped prior container it would take for an ordinary target.
            try
            {
                await _runtime.RenameAsync(containerName, priorName);
            }
            catch (DockerRuntimeException)
            {
            }

            return $"{priorDescription} could not be started as '{containerName}': {ex.Message}";
        }

        return null;
    }

    private static string FormatLabels(IReadOnlyDictionary<string, string> labels) =>
        labels.Count == 0 ? "(none)" : string.Join(", ", labels.Select(kv => $"{kv.Key}={kv.Value}"));

    /// <summary>Writes the outcome record and releases the lock. A log-append failure here does not change the
    /// returned outcome (S4.11): it is reported on stderr, and the stranded start record this leaves behind is
    /// what the next update's residue check (S2.9) detects and refuses on.</summary>
    private async Task<UpdateOutcome> FinalizeAsync(UpdateRecord startRecord, string lockName, UpdateOutcome outcome, UpdateErrorCode? failureCode)
    {
        var completedRecord = startRecord with
        {
            CompletedAt = _clock.UtcNow,
            Outcome = outcome,
            FailureCode = failureCode?.ToString(),
        };

        try
        {
            _log.Append(completedRecord);
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync(
                $"The outcome ({outcome}) for update {startRecord.UpdateId} of '{startRecord.ContainerName}' " +
                $"could not be written to the update log at '{_log.Path}': {ex.Message}. The stranded start " +
                "record will be detected as residue by the next update.");
        }

        await TryRemoveContainerAsync(lockName);
        return outcome;
    }

    private void RefuseUnsupportedShape(string containerName, ContainerInspection target)
    {
        if (target.AutoRemove)
        {
            throw new UpdateException(UpdateErrorCode.TargetAutoRemove, containerName,
                $"Container '{containerName}' runs with --rm; nothing of it could be preserved.");
        }

        var orchestratorLabel = OrchestratorLabelKeys.FirstOrDefault(k => target.Labels.ContainsKey(k));
        if (orchestratorLabel != null)
        {
            throw new UpdateException(UpdateErrorCode.TargetOrchestratorManaged, containerName,
                $"Container '{containerName}' carries orchestrator ownership label '{orchestratorLabel}'; the orchestrator owns its updates.");
        }

        if (target.Links.Count > 0)
        {
            throw new UpdateException(UpdateErrorCode.TargetShapeUnsupported, containerName,
                $"Container '{containerName}' uses a legacy container link ('{target.Links[0]}'), which cannot be reproduced exactly.");
        }

        var anonymousVolume = target.Mounts.FirstOrDefault(m => m.IsAnonymousVolume);
        if (anonymousVolume != null)
        {
            throw new UpdateException(UpdateErrorCode.TargetShapeUnsupported, containerName,
                $"Container '{containerName}' has an anonymous volume mounted at '{anonymousVolume.Destination}', which cannot be reproduced exactly.");
        }

        // I34: the replacement differs from the target in image only. A setting the replacement would not carry
        // is refused by name rather than dropped.
        if (target.UnreproducedSettings is { Count: > 0 } unreproduced)
        {
            throw new UpdateException(UpdateErrorCode.TargetShapeUnsupported, containerName,
                $"Container '{containerName}' has settings the replacement cannot reproduce: {string.Join(", ", unreproduced)}.");
        }
    }

    private async Task CheckResidueAsync(string containerName)
    {
        var priorName = UpdateNaming.PriorContainerName(containerName);
        var priorInspection = await _runtime.InspectAsync(priorName);
        if (priorInspection != null)
        {
            throw new UpdateException(UpdateErrorCode.ResiduePresent, containerName,
                $"A prior container '{priorName}' from an earlier, interrupted update of '{containerName}' is still present. " +
                $"Run 'update --recover {containerName}' to clear it: it returns the prior container to '{containerName}'.");
        }

        var logState = _log.ReadState();
        if (logState.IsCorrupt)
        {
            throw CorruptLogException(containerName, logState.CorruptLineNumber!.Value);
        }

        var open = logState.OpenRecords.FirstOrDefault(r => r.ContainerName == containerName);
        if (open != null)
        {
            throw new UpdateException(UpdateErrorCode.ResiduePresent, containerName,
                $"An update of '{containerName}' (update {open.UpdateId}) has a start entry in the update log " +
                $"at '{_log.Path}' with no outcome. Run 'update --recover {containerName}' to clear it: it starts " +
                $"'{containerName}' as it stands and records the update as recovered.");
        }
    }

    private UpdateException CorruptLogException(string containerName, int lineNumber) =>
        new(UpdateErrorCode.ResiduePresent, containerName,
            $"The update log at '{_log.Path}' has a line (line {lineNumber}) that cannot be parsed; " +
            "every update on this host is refused until an operator corrects or removes it.");

    private UpdateException BuildLockHeldException(string containerName, ContainerInspection lockInspection)
    {
        var updateLock = ParseLock(containerName, lockInspection);
        var now = _clock.UtcNow;
        var ageText = updateLock.CreatedAt == DateTimeOffset.MinValue ? "an unknown age" : FormatAge(now - updateLock.CreatedAt);
        var ownerHost = updateLock.OwnerHost;
        var ownerPid = updateLock.OwnerProcessId == 0 ? "an unknown process" : updateLock.OwnerProcessId.ToString(CultureInfo.InvariantCulture);

        var message = $"Container '{containerName}' is locked by host '{ownerHost}', process {ownerPid}, held for {ageText}. " +
            $"Run 'update --clear-lock {containerName}' to clear it.";
        if (updateLock.Deadline != DateTimeOffset.MinValue && now > updateLock.Deadline)
        {
            message += " The lock's deadline has passed; a passed deadline does not authorise taking it over.";
        }

        return new UpdateException(UpdateErrorCode.LockHeld, containerName, message);
    }

    /// <summary>Reads a lock container's labels back into the typed <see cref="UpdateLock"/> the contract declares
    /// (design/20-contract.md § Prior image pin and prior container). Shared by the refusal message (S2.5) and by
    /// <see cref="ClearLockAsync"/>'s report (S5.1), so both read the same fields the same way.</summary>
    private static UpdateLock ParseLock(string containerName, ContainerInspection lockInspection)
    {
        var labels = lockInspection.Labels;

        var updateId = labels.TryGetValue(UpdateNaming.LabelUpdateId, out var updateIdText) &&
            Guid.TryParse(updateIdText, out var parsedUpdateId)
                ? parsedUpdateId
                : Guid.Empty;

        var ownerHost = labels.GetValueOrDefault(UpdateNaming.LabelOwnerHost, "an unknown host");

        var ownerPid = labels.TryGetValue(UpdateNaming.LabelOwnerPid, out var ownerPidText) &&
            int.TryParse(ownerPidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPid)
                ? parsedPid
                : 0;

        var createdAt = labels.TryGetValue(UpdateNaming.LabelCreatedAt, out var createdAtText) &&
            DateTimeOffset.TryParse(createdAtText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedCreatedAt)
                ? parsedCreatedAt
                : DateTimeOffset.MinValue;

        var deadline = labels.TryGetValue(UpdateNaming.LabelDeadline, out var deadlineText) &&
            DateTimeOffset.TryParse(deadlineText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedDeadline)
                ? parsedDeadline
                : DateTimeOffset.MinValue;

        return new UpdateLock(updateId, containerName, createdAt, deadline, ownerHost, ownerPid);
    }

    public static string FormatAge(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        return age.TotalHours >= 1
            ? $"{(int)age.TotalHours}h{age.Minutes}m"
            : age.TotalMinutes >= 1
                ? $"{(int)age.TotalMinutes}m{age.Seconds}s"
                : $"{age.Seconds}s";
    }

    /// <summary>Internal rather than private so <c>RoundTripProbeTests</c> (S2.22) can build a replacement spec
    /// from a live inspection through the exact path the Updater itself uses, rather than a re-implementation
    /// that could drift from it.</summary>
    internal static ContainerCreateSpec BuildReplacementSpec(string containerName, ContainerInspection target, string newImageId)
    {
        var labels = target.Labels
            .Where(kv => !kv.Key.StartsWith("com.buildagent.", StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        return new ContainerCreateSpec(
            Name: containerName,
            ImageId: newImageId,
            Labels: labels,
            Env: target.Env,
            Command: target.Command,
            Entrypoint: target.Entrypoint,
            Mounts: target.Mounts,
            Ports: target.Ports,
            RestartPolicy: target.RestartPolicy,
            Networks: target.Networks,
            Log: target.Log,
            Limits: target.Limits,
            Tmpfs: target.Tmpfs,
            NetworkAliases: target.NetworkAliases,
            StopTimeoutSeconds: target.StopTimeoutSeconds);
    }

    // Best-effort cleanup on the way out of a failure: a second failure here must not replace the first.
    private async Task TryRemoveContainerAsync(string name)
    {
        try
        {
            await _runtime.RemoveAsync(name, force: true);
        }
        catch (Exception)
        {
        }
    }

    private async Task TryRemoveImageTagAsync(string tag)
    {
        try
        {
            await _runtime.RemoveImageTagAsync(tag);
        }
        catch (Exception)
        {
        }
    }
}
