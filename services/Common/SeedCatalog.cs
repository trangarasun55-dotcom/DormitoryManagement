using System.Reflection;
using System.Text.Json;

namespace Dormitory.Common;

// The submitted seed data is embedded so fresh runs and isolated API tests use
// the same catalog, even when a service is launched from a different directory.
public static class SeedCatalog
{
    public static List<T> Read<T>(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException($"Missing embedded seed catalog {resourceName}");
        return JsonSerializer.Deserialize<List<T>>(stream, JsonOpts.Options)
            ?? throw new InvalidDataException($"Seed catalog {resourceName} must contain an array");
    }
}
