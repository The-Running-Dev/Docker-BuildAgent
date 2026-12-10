using System;
using System.Collections.Generic;

using Parameters;

namespace Config;

/// <summary>
/// The closed five-value `buildType` set (I29, declared at scripts/nuke/build.ps1's `$type`
/// ValidateSet) and each type's backing `*Params` class for key/value validation. `node-template`
/// is backed by <see cref="NodeTemplateParams"/> (design/30-slices.md § S14).
/// </summary>
internal static class BuildTypeCatalog
{
    public static readonly IReadOnlyList<string> AcceptedBuildTypes = new[]
    {
        "docker", "node", "node-in-docker", "node-template", "forge",
    };

    public static bool TryGetParamsType(string buildType, out Type? paramsType)
    {
        switch (buildType)
        {
            case "docker":
                paramsType = typeof(DockerParams);
                return true;
            case "node":
                paramsType = typeof(NodeParams);
                return true;
            case "node-in-docker":
                paramsType = typeof(NodeInDockerParams);
                return true;
            case "node-template":
                paramsType = typeof(NodeTemplateParams);
                return true;
            case "forge":
                paramsType = typeof(ForgeParams);
                return true;
            default:
                paramsType = null;
                return false;
        }
    }
}
