#nullable enable

using System;

namespace Update;

public enum UpdateOutcome
{
    Succeeded,
    AlreadyCurrent,
    RestoredAfterUnhealthy,
    UnhealthyNotRestored,
    RestoreFailed,
    Refused,

    /// <summary>An interrupted update's prior container was put back under the target's name by
    /// <c>update --recover</c> (design/30-slices.md § S16).</summary>
    Recovered,
}

/// <summary>What <c>update --recover</c> did. <see cref="Outcome"/> is null when there was nothing to recover,
/// <see cref="UpdateOutcome.Recovered"/> when the prior container (or the untouched target) runs under the
/// target's name again, and <see cref="UpdateOutcome.RestoreFailed"/> when it could not be returned.
/// <see cref="Report"/> names what was found and what was done.</summary>
public sealed record RecoveryResult(UpdateOutcome? Outcome, string Report, bool LogComplete = true);

public sealed record UpdateOptions(
    TimeSpan HealthTimeout,
    bool RestoreOnFailure);

public sealed record UpdateRecord(
    int RecordSchemaVersion,
    Guid UpdateId,
    string ContainerName,
    DateTimeOffset StartedAt,
    string PriorImageId,
    string TargetImageReference,
    UpdateOptions Options,
    DateTimeOffset? CompletedAt,
    UpdateOutcome? Outcome,
    string? FailureCode);

public sealed record UpdateLock(
    Guid UpdateId,
    string ContainerName,
    DateTimeOffset CreatedAt,
    DateTimeOffset Deadline,
    string OwnerHost,
    int OwnerProcessId);
