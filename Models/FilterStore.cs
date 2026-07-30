using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SelectionFilter.Models
{
    /// <summary>
    /// Loads and saves the global filter list.
    ///
    /// The list is shared across every project and lives next to the other RK Tools
    /// configuration under ProgramData. Reads are cached in memory; <see cref="Reload"/>
    /// forces a re-read so a config edited by another Revit session is picked up.
    /// </summary>
    public static class FilterStore
    {
        public const int MaxRibbonSlots = 20;

        private static readonly string StoreDirectory =
            Path.Combine(@"C:\ProgramData\RK Tools", "SelectionFilter");

        public static readonly string FilePath = Path.Combine(StoreDirectory, "filters.json");

        private static List<SelectionFilterDefinition> _cache;
        private static readonly object Lock = new object();

        /// <summary>Raised after the stored list changes, so the ribbon can refresh itself.</summary>
        public static event Action FiltersChanged;

        /// <summary>Returns the cached filter list, loading it from disk on first access.</summary>
        public static List<SelectionFilterDefinition> GetAll()
        {
            lock (Lock)
            {
                if (_cache == null) _cache = ReadFromDisk();
                return _cache;
            }
        }

        /// <summary>Re-reads the file from disk, discarding the cache.</summary>
        public static List<SelectionFilterDefinition> Reload()
        {
            lock (Lock)
            {
                _cache = ReadFromDisk();
                return _cache;
            }
        }

        /// <summary>The filters offered in the ribbon dropdown, capped at the available slot count.</summary>
        public static List<SelectionFilterDefinition> GetRibbonFilters() =>
            GetAll().Where(f => f.ShowInRibbon).Take(MaxRibbonSlots).ToList();

        public static SelectionFilterDefinition GetById(string id) =>
            string.IsNullOrEmpty(id) ? null : GetAll().FirstOrDefault(f => f.Id == id);

        /// <summary>Replaces the stored list and writes it to disk.</summary>
        public static void Save(IEnumerable<SelectionFilterDefinition> filters)
        {
            var list = (filters ?? Enumerable.Empty<SelectionFilterDefinition>()).ToList();

            lock (Lock)
            {
                Directory.CreateDirectory(StoreDirectory);
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(list, Formatting.Indented));
                _cache = list;
            }

            FiltersChanged?.Invoke();
        }

        private static List<SelectionFilterDefinition> ReadFromDisk()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var list = JsonConvert.DeserializeObject<List<SelectionFilterDefinition>>(json);
                    if (list != null)
                    {
                        // Guard against hand-edited files missing collections or ids.
                        foreach (var f in list)
                        {
                            if (string.IsNullOrEmpty(f.Id)) f.Id = Guid.NewGuid().ToString("N");
                            if (f.Categories == null) f.Categories = new List<string>();
                            if (f.Families == null) f.Families = new List<string>();
                            if (f.Types == null) f.Types = new List<string>();
                            if (f.Rules == null) f.Rules = new System.Collections.ObjectModel.ObservableCollection<ParameterRule>();
                        }
                        return list;
                    }
                }
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Failed to read filters.json", ex);
            }

            return new List<SelectionFilterDefinition>();
        }
    }
}
