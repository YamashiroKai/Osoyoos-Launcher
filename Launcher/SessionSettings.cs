using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ToolkitLauncher
{
    // Independent of the existing toolkit and application settings files.
    internal sealed class SessionSettings
    {
        private const int CurrentVersion = 1;
        private static string FilePath => Path.Combine(App.OsoyoosSavePath, "Session.JSON");
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        public SessionSettings() { }

        public int Version { get; set; } = CurrentVersion;
        public Guid? SelectedProfileId { get; set; }
        public Dictionary<Guid, ProfileSession> Profiles { get; set; } = new();

        internal sealed class ProfileSession
        {
            public ProfileSession() { }

            public Dictionary<string, JsonElement> Inputs { get; set; } = new();
            public List<string> ExtractTags { get; set; } = new();
            public List<string> RecentCommands { get; set; } = new();
            public Dictionary<string, JsonElement> LightmapDraft { get; set; } = new();
        }

        public static SessionSettings Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new();
                var settings = JsonSerializer.Deserialize<SessionSettings>(File.ReadAllText(FilePath), Options);
                if (settings == null || settings.Version != CurrentVersion || settings.Profiles == null)
                    throw new JsonException("Invalid session settings or unsupported version.");
                return settings;
            }
            catch (JsonException ex)
            {
                Trace.WriteLine($"Ignoring invalid session settings: {ex}");
                try
                {
                    File.Copy(FilePath, FilePath + ".invalid-" + Guid.NewGuid().ToString("N"));
                }
                catch (IOException backupError) { Trace.WriteLine(backupError); }
                catch (UnauthorizedAccessException backupError) { Trace.WriteLine(backupError); }
            }
            catch (IOException ex) { Trace.WriteLine(ex); }
            catch (UnauthorizedAccessException ex) { Trace.WriteLine(ex); }
            return new();
        }

        public void Save()
        {
            string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(App.OsoyoosSavePath);
                File.WriteAllText(temporary, JsonSerializer.Serialize(this, Options));
                File.Move(temporary, FilePath, overwrite: true);
            }
            catch (IOException ex) { Trace.WriteLine($"Unable to save session: {ex}"); }
            catch (UnauthorizedAccessException ex) { Trace.WriteLine($"Unable to save session: {ex}"); }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException ex) { Trace.WriteLine(ex); }
                catch (UnauthorizedAccessException ex) { Trace.WriteLine(ex); }
            }
        }
    }
}
