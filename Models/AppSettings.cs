using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace SelectionFilter.Models
{
    /// <summary>
    /// Small settings that are read at startup, before any window exists.
    /// Shares config.json with the configuration window so there is a single settings file.
    /// </summary>
    public static class AppSettings
    {
        public static readonly string ConfigFilePath =
            Path.Combine(@"C:\ProgramData\RK Tools", "SelectionFilter", "config.json");

        private const string PlaceOnModifyTabKey = "PlaceOnModifyTab";

        /// <summary>
        /// When true the ribbon pulldown is moved onto Revit's Modify tab, where it stays
        /// reachable while elements are selected. Set to false in config.json to keep it on
        /// the RK Tools tab instead.
        /// </summary>
        public static bool PlaceOnModifyTab => ReadBool(PlaceOnModifyTabKey, defaultValue: true);

        private static bool ReadBool(string key, bool defaultValue)
        {
            try
            {
                if (!File.Exists(ConfigFilePath)) return defaultValue;

                var config = JsonConvert.DeserializeObject<Dictionary<string, object>>(
                    File.ReadAllText(ConfigFilePath));

                if (config == null || !config.TryGetValue(key, out var raw) || raw == null)
                    return defaultValue;

                if (raw is bool b) return b;
                if (raw is Newtonsoft.Json.Linq.JToken t &&
                    t.Type == Newtonsoft.Json.Linq.JTokenType.Boolean) return (bool)t;
                if (raw is string s && bool.TryParse(s, out var parsed)) return parsed;
            }
            catch (Exception ex)
            {
                App.Logger?.Error($"Failed to read setting {key}", ex);
            }

            return defaultValue;
        }
    }
}
