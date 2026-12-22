using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace UstAchaeCollection;

// Pack DLLs are rewritten so their ISptLogger.Info(...) calls land here instead of the console.
public static class PackLog
{
    internal static readonly ConcurrentQueue<string> Lines = new();

    public static void Info(object logger, string data, Exception? ex)
    {
        Lines.Enqueue(data);
        // Keep the original line available at debug level.
        logger.GetType().GetMethod("Debug", [typeof(string), typeof(Exception)])?.Invoke(logger, [data, ex]);
    }
}

// Runs after every pack (they load between Preload and PostLoad) and prints the one console line.
[Injectable(InjectionType.Transient, TypePriority = OnLoadOrder.PostLoad + 100000)]
public class CollectionSummary(ISptLogger<CollectionSummary> logger) : IOnLoad
{
    static readonly string[] ClipOns = ["AN/PVS-27", "AN/PVS-27 FDE", "AN/PVS-30", "UTC XII", "UTC XII FDE"];
    // never released (withdrawn): named only where a local install still has it
    const string Pvs22 = "AN/PVS-22";
    static readonly string[] Devices = ["ECOTI", "ENVG-B", "F-PANO"];

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        List<string> lines = PackLog.Lines.ToList();
        var loaded = new List<string>();
        var missing = new List<string>();
        foreach (string name in ClipOns)
            (lines.Any(l => l.StartsWith(name + " loaded,")) ? loaded : missing).Add(name.Replace("AN/", ""));
        if (lines.Any(l => l.StartsWith(Pvs22 + " loaded,"))) loaded.Add("PVS-22");
        foreach (string name in Devices)
            (lines.Any(l => l.StartsWith(name + " loaded")) ? loaded : missing).Add(name);
        Match offers = lines.Select(l => Regex.Match(l, @"^Justachae loaded: (\d+) offers")).FirstOrDefault(m => m.Success) ?? Match.Empty;
        if (offers.Success) loaded.Add($"Justachae trader ({offers.Groups[1].Value} offers)");
        else missing.Add("Justachae trader");

        logger.Info("Justachae: " + string.Join(", ", loaded));
        if (missing.Count > 0)
            logger.Warning("Justachae: did not report loading: " + string.Join(", ", missing));
        return Task.CompletedTask;
    }
}
