using Siemens.Engineering;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

public static class OpenProjectFinder
{

    /// <summary>
    /// The TIA Portal instances that are running and the project each has open. Nothing is connected to an
    /// instance, so TIA Portal asks for nothing: finding is not connecting.
    /// </summary>
    public static IReadOnlyList<OpenProject> Find()
    {
        var result = new List<OpenProject>();
        foreach (var process in TiaPortal.GetProcesses())
        {
            int id;
            try { id = process.Id; }
            catch (Exception) { continue; }
            result.Add(new OpenProject(id, Read(() => process.Path?.FullName ?? ""), Read(() => process.Mode == TiaPortalMode.WithUserInterface),
                Read(() => process.ProjectPath?.FullName ?? "")));
        }
        return result;
    }

    /// <summary>An instance that does not tell something is still listed; the missing fact counts as unknown.</summary>
    private static T Read<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception) { return typeof(T) == typeof(string) ? (T)(object)"" : default!; }
    }
}
