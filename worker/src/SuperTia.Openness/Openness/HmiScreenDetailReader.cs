using System;
using System.Collections.Generic;
using System.IO;
using Siemens.Engineering;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Reads HMI screens and enriches every screen with the parsed export XML
/// (HmiScreenXmlParser), which works on ALL TIA versions — the Openness API alone
/// returns minimal data and fails entirely on V16. Bounds the work: at most
/// MaxEnrichedScreens XML exports per call; remaining screens keep their API items.
/// </summary>
public static class HmiScreenDetailReader
{
    internal const int MaxEnrichedScreens = 150;

    public static List<HmiDeviceInfo> Read(Project project, string? deviceName, string? screenName)
    {
        var devices = HmiScreenReader.Read(project, deviceName, "detail", screenName);
        Enrich(project, devices);
        return devices;
    }

    /// <summary>Enriches ALREADY-READ devices in place (BrowseHmiScreens reuses its own read).</summary>
    public static void Enrich(Project project, List<HmiDeviceInfo> devices)
    {
        var exported = 0;
        foreach (var device in devices)
        {
            foreach (var screen in device.Screens)
            {
                if (exported >= MaxEnrichedScreens)
                {
                    return;
                }
                try
                {
                    var xml = HmiScreenExporter.Export(project, device.DeviceName, screen.ScreenName);
                    exported++;
                    var parsed = HmiScreenXmlParser.Parse(xml);
                    if (parsed.Count > 0)
                    {
                        screen.Items = parsed;
                        screen.ItemCount = parsed.Count;
                    }
                    else if (screen.Items.Count == 0)
                    {
                        var tempPath = Path.Combine(
                            Path.GetTempPath(),
                            $"hmi_screen_{device.DeviceName}_{screen.ScreenName}.xml");
                        File.WriteAllText(tempPath, xml);
                        screen.RawXml = $"Full XML saved to: {tempPath} ({xml.Length:N0} chars). Parser returned no items.";
                    }
                }
                catch (Exception ex)
                {
                    // XML export failed — keep whatever the API returned for this screen.
                    Console.Error.WriteLine($"XML export/parse for '{screen.ScreenName}' failed: {ex.Message}");
                }
            }
        }
    }
}
