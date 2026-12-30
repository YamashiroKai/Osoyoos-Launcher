using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ToolkitLauncher;

var folder = App.OsoyoosSavePath;
Directory.CreateDirectory(folder);
try
{
    string sessionPath = Path.Combine(folder, "Session.JSON");
    string profilesPath = Path.Combine(folder, "Settings.JSON");

    Check(SessionSettings.Load().Profiles.Count == 0, "Missing session defaults");
    File.WriteAllText(profilesPath, "[{\"profile_name\":\"Old profile\"},{\"profile_name\":\"Second profile\"}]");
    Check(ToolkitProfiles.Load(), "Legacy profiles load");
    Guid first = ToolkitProfiles.GetProfile(0).ProfileId;
    Guid second = ToolkitProfiles.GetProfile(1).ProfileId;
    Check(first != Guid.Empty && second != Guid.Empty && first != second, "Unique migrated IDs");
    Check(ToolkitProfiles.Load() && ToolkitProfiles.GetProfile(0).ProfileId == first, "Migration survives reload");
    ToolkitProfiles.SwitchProfileIndex(1, 0);
    Check(ToolkitProfiles.GetProfile(1).ProfileId == first, "ID survives reorder");
    int duplicate = ToolkitProfiles.AddProfile();
    ToolkitProfiles.SetProfile(1, duplicate);
    Check(ToolkitProfiles.GetProfile(duplicate).ProfileId != first, "Duplicate has separate ID");
    ToolkitProfiles.GetProfile(duplicate).ProfileName = "duplicate";
    Check(ToolkitProfiles.GetProfile(1).ProfileName != "duplicate", "Duplicate is independent");

    var settings = new SessionSettings { SelectedProfileId = first };
    settings.Profiles[first] = new();
    settings.Profiles[second] = new();
    settings.Profiles[first].Inputs["compile_level_path"] = JsonSerializer.SerializeToElement("levels\\first");
    settings.Profiles[second].Inputs["compile_level_path"] = JsonSerializer.SerializeToElement("levels\\second");
    settings.Profiles[first].Inputs["import_force"] = JsonSerializer.SerializeToElement(true);
    settings.Profiles[first].Inputs["light_quality_slider"] = JsonSerializer.SerializeToElement(0.5);
    settings.Profiles[first].RecentCommands.Add("help");
    settings.Profiles[first].ExtractTags.Add("example.bitmap");
    settings.Save();
    var restored = SessionSettings.Load();
    Check(restored.SelectedProfileId == first, "Selected profile restored");
    Check(restored.Profiles[first].Inputs["compile_level_path"].GetString() == "levels\\first", "First path");
    Check(restored.Profiles[second].Inputs["compile_level_path"].GetString() == "levels\\second", "Second path");
    Check(restored.Profiles[first].Inputs["import_force"].GetBoolean(), "Boolean restored");
    Check(restored.Profiles[first].Inputs["light_quality_slider"].GetDouble() == 0.5, "Slider restored");
    Check(restored.Profiles[first].RecentCommands.Single() == "help", "Command history restored");
    Check(restored.Profiles[first].ExtractTags.Single() == "example.bitmap", "Extract list restored");
    Check(!restored.Profiles.ContainsKey(Guid.NewGuid()), "Unknown profile has no saved data");

    string previousProfiles = File.ReadAllText(profilesPath);
    File.WriteAllText(sessionPath, "{malformed");
    Check(SessionSettings.Load().Profiles.Count == 0, "Malformed session defaults");
    Check(Directory.GetFiles(folder, "Session.JSON.invalid-*").Length == 1, "Invalid session backed up");
    Check(File.ReadAllText(profilesPath) == previousProfiles, "Toolkit profiles untouched");
    File.WriteAllText(sessionPath, "{\"Version\":999,\"Profiles\":{}}");
    Check(SessionSettings.Load().Profiles.Count == 0, "Unsupported session version defaults");
    File.WriteAllText(sessionPath, "null");
    Check(SessionSettings.Load().Profiles.Count == 0, "Null session defaults");
    Console.WriteLine("Session persistence tests passed.");
}
finally
{
    Directory.Delete(folder, recursive: true);
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception("Test failed: " + message);
}

namespace ToolkitLauncher
{
    // Isolate storage in a temporary directory instead of touching the user's real profiles.
    internal static class App
    {
        public static string OsoyoosSavePath { get; } = Path.Combine(
            Path.GetTempPath(), "Osoyoos-session-test-" + Guid.NewGuid().ToString("N"));
    }
}
