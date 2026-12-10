#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Launcher;
using Update;

var arguments = args;
if (arguments.Length > 0 && arguments[0] == "build")
{
    if (arguments.Length < 2 || !BuildInvocation.AcceptedBuildTypes.Contains(arguments[1]))
    {
        Console.Error.WriteLine($"build-agent build needs a build type, one of: {string.Join(", ", BuildInvocation.AcceptedBuildTypes)}.");
        WriteUsage();
        return 1;
    }

    return await RunBuildAsync(arguments[1], arguments.Skip(2).ToList());
}

if (arguments.Length == 0 || arguments[0] != "update")
{
    WriteUsage();
    return 1;
}

UpdateCommand command;
try
{
    command = UpdateCommandLine.Parse(arguments.Skip(1).ToList());
}
catch (UpdateCommandLineException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var runtime = new CliDockerRuntime();
var log = new UpdateLogStore();

switch (command)
{
    case UpdateCommand.ClearLock clearLock:
        return await RunClearLockAsync(runtime, clearLock.ContainerName);

    case UpdateCommand.Recover recover:
        return await RunRecoverAsync(runtime, log, recover.ContainerName);

    case UpdateCommand.Run run:
        return await RunUpdateAsync(runtime, log, run);

    default:
        throw new InvalidOperationException("unreachable");
}

static void WriteUsage()
{
    Console.Error.WriteLine("Usage: build-agent build <type> [--<parameter> <value>]...");
    Console.Error.WriteLine("       build-agent update <container> [--image <reference>] [--health-timeout <duration>] [--no-restore] [--notify <url>]");
    Console.Error.WriteLine("       build-agent update --clear-lock <container>");
    Console.Error.WriteLine("       build-agent update --recover <container>");
}

// design/20-contract.md § Global tool: runs the versioned image matching this tool's own version (I27) and exits
// with the container's status unchanged (I28).
static async Task<int> RunBuildAsync(string type, IReadOnlyList<string> buildArguments)
{
    var launcher = new BuildLauncher(new DockerCli(), Console.WriteLine, Console.Error.WriteLine);
    string image;
    try
    {
        image = BuildInvocation.ResolveImage(
            BuildInvocation.ToolReleaseVersion(typeof(BuildInvocation).Assembly),
            Environment.GetEnvironmentVariable);
    }
    catch (LauncherException ex)
    {
        Console.Error.WriteLine($"{ex.Error.Code}: {ex.Message}");
        return ex.ExitStatus;
    }

    var workspace = Environment.CurrentDirectory;
    var hostEnvironment = Environment.GetEnvironmentVariables()
        .Cast<System.Collections.DictionaryEntry>()
        .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? string.Empty, StringComparer.Ordinal);

    return await launcher.RunAsync(
        image,
        workspace,
        type,
        buildArguments,
        BuildInvocation.ResolveDockerHost(Environment.GetEnvironmentVariable("DOCKER_HOST")),
        BuildInvocation.ForwardedEnvironment(workspace, hostEnvironment));
}

static async Task<int> RunClearLockAsync(IDockerRuntime runtime, string containerName)
{
    var updater = new Updater(runtime, new UpdateLogStore(), new SystemUpdateClock(), UpdaterIdentity.Current());

    try
    {
        // Nothing to clear is not a failure (contract § Global tool: "--clear-lock ... never touches the target").
        var cleared = await updater.ClearLockAsync(containerName);
        if (cleared == null)
        {
            Console.WriteLine($"No lock was held for '{containerName}'.");
            return 0;
        }

        var age = Updater.FormatAge(DateTimeOffset.UtcNow - cleared.CreatedAt);
        Console.WriteLine(
            $"Cleared the lock on '{containerName}': update {cleared.UpdateId}, held by host '{cleared.OwnerHost}', " +
            $"process {cleared.OwnerProcessId}, acquired at {cleared.CreatedAt:O}, held for {age}.");
        return 0;
    }
    catch (Exception ex) when (ex is DockerRuntimeException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

// design/20-contract.md § Global tool, --recover: 0 when the prior container runs under the target's name again or
// there was nothing to recover, 21 while a lock is held, 12 when the prior container cannot be returned, 1 otherwise
// (a recovery whose outcome could not be written to the log included).
static async Task<int> RunRecoverAsync(IDockerRuntime runtime, UpdateLogStore log, string containerName)
{
    var updater = new Updater(runtime, log, new SystemUpdateClock(), UpdaterIdentity.Current());

    // S16.6: the lock is released on every exit path. A recovery is a few daemon calls with no wait, so the first
    // SIGINT/SIGTERM is held until it finishes and its finally removes the lock; a second one terminates as the
    // platform default does, for an operator who will not wait.
    var signalled = false;
    var registrations = new List<PosixSignalRegistration>();
    foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM })
    {
        try
        {
            registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                if (signalled)
                {
                    return;
                }

                signalled = true;
                context.Cancel = true;
                Console.Error.WriteLine($"Interrupted ({context.Signal}); the recovery finishes first so it can release its lock. Signal again to terminate now.");
            }));
        }
        catch (PlatformNotSupportedException)
        {
        }
    }

    try
    {
        var result = await updater.RecoverAsync(containerName);
        if (result.Outcome == UpdateOutcome.RestoreFailed || !result.LogComplete)
        {
            Console.Error.WriteLine(result.Report);
        }
        else
        {
            Console.WriteLine(result.Report);
        }

        if (!result.LogComplete)
        {
            return 1;
        }

        return result.Outcome is { } outcome ? UpdateExitCode.ForOutcome(outcome) : 0;
    }
    catch (UpdateException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return ex.Code == UpdateErrorCode.LockHeld ? UpdateExitCode.ForError(ex.Code) : 1;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    finally
    {
        foreach (var registration in registrations)
        {
            registration.Dispose();
        }
    }
}

static async Task<int> RunUpdateAsync(IDockerRuntime runtime, UpdateLogStore log, UpdateCommand.Run run)
{
    var updater = new Updater(runtime, log, new SystemUpdateClock(), UpdaterIdentity.Current());
    var options = new UpdateOptions(run.HealthTimeout, run.RestoreOnFailure);

    // design/10-design.md § Process interruption: the first SIGINT/SIGTERM is turned into cancellation so the
    // Updater can release its lock (before the target changes) or restore (after); a second one terminates as
    // the platform default does, for an operator who will not wait.
    using var interrupted = new CancellationTokenSource();
    var registrations = new List<PosixSignalRegistration>();
    foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM })
    {
        try
        {
            registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                if (interrupted.IsCancellationRequested)
                {
                    return;
                }

                context.Cancel = true;
                Console.Error.WriteLine($"Interrupted ({context.Signal}); stopping the update safely. Signal again to terminate now.");
                interrupted.Cancel();
            }));
        }
        catch (PlatformNotSupportedException)
        {
        }
    }

    try
    {
        var outcome = await updater.RunAsync(run.ContainerName, run.ImageReference, options, run.NotifyUrl, interrupted.Token);
        return UpdateExitCode.ForOutcome(outcome);
    }
    catch (OperationCanceledException)
    {
        Console.Error.WriteLine($"The update of '{run.ContainerName}' was interrupted before it changed anything; the lock it took was released.");
        return 1;
    }
    catch (UpdateException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return UpdateExitCode.ForError(ex.Code);
    }
    catch (Exception ex)
    {
        // "Any other failure" (contract § Global tool, Exit statuses): a daemon error outside a mapped step, an
        // update log that cannot be read, no `docker` on PATH, or a fault of any other kind — all exit 1, never
        // the runtime's own crash status.
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    finally
    {
        foreach (var registration in registrations)
        {
            registration.Dispose();
        }
    }
}
