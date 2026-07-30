using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SelectionFilter.Models
{
    /// <summary>
    /// A named, user-configured selection filter.
    ///
    /// Criteria are applied as a conjunction, and an empty collection means
    /// "do not narrow on this criterion":
    ///
    ///   Categories  -> element's category must be one of these (empty = any category)
    ///   Families    -> element type's family name must be one of these (empty = any family)
    ///   Types       -> element type's name must be one of these (empty = any type)
    ///   Rules       -> parameter conditions, combined per <see cref="MatchAllRules"/>
    ///
    /// Categories are persisted as <c>BuiltInCategory</c> enum names rather than ids so the
    /// file stays valid across Revit versions and UI languages.
    /// </summary>
    public class SelectionFilterDefinition
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        public string Name { get; set; } = "New Filter";

        /// <summary>When false the filter is kept in the config but not offered in the ribbon dropdown.</summary>
        public bool ShowInRibbon { get; set; } = true;

        /// <summary>BuiltInCategory enum names, e.g. "OST_DataDevices".</summary>
        public List<string> Categories { get; set; } = new List<string>();

        public List<string> Families { get; set; } = new List<string>();

        public List<string> Types { get; set; } = new List<string>();

        /// <summary>True = all rules must pass (AND). False = any rule passing is enough (OR).</summary>
        public bool MatchAllRules { get; set; } = true;

        /// <summary>
        /// Observable so the editor's rule list can bind straight to the definition and
        /// additions or removals land in the saved object immediately.
        /// </summary>
        public ObservableCollection<ParameterRule> Rules { get; set; } = new ObservableCollection<ParameterRule>();

        /// <summary>True when the filter would match everything, i.e. it narrows nothing.</summary>
        [JsonIgnore]
        public bool IsEmpty =>
            (Categories == null || Categories.Count == 0) &&
            (Families == null || Families.Count == 0) &&
            (Types == null || Types.Count == 0) &&
            (Rules == null || !Rules.Any(r => r.IsUsable));

        /// <summary>Rules that are complete enough to evaluate.</summary>
        [JsonIgnore]
        public IEnumerable<ParameterRule> UsableRules =>
            (Rules ?? new ObservableCollection<ParameterRule>()).Where(r => r.IsUsable);

        /// <summary>Short human readable summary used in the ribbon tooltip and the editor.</summary>
        public string Describe()
        {
            var parts = new List<string>();

            int catCount = Categories?.Count ?? 0;
            parts.Add(catCount == 0 ? "All categories" : $"{catCount} categor{(catCount == 1 ? "y" : "ies")}");

            int famCount = Families?.Count ?? 0;
            if (famCount > 0) parts.Add($"{famCount} famil{(famCount == 1 ? "y" : "ies")}");

            int typeCount = Types?.Count ?? 0;
            if (typeCount > 0) parts.Add($"{typeCount} type{(typeCount == 1 ? "" : "s")}");

            int ruleCount = Rules?.Count(r => r.IsUsable) ?? 0;
            if (ruleCount > 0) parts.Add($"{ruleCount} rule{(ruleCount == 1 ? "" : "s")} ({(MatchAllRules ? "all" : "any")})");

            return string.Join(" · ", parts);
        }

        public SelectionFilterDefinition Clone() => new SelectionFilterDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = Name,
            ShowInRibbon = ShowInRibbon,
            Categories = new List<string>(Categories ?? new List<string>()),
            Families = new List<string>(Families ?? new List<string>()),
            Types = new List<string>(Types ?? new List<string>()),
            MatchAllRules = MatchAllRules,
            Rules = new ObservableCollection<ParameterRule>(
                (Rules ?? new ObservableCollection<ParameterRule>()).Select(r => r.Clone()))
        };

        public override string ToString() => Name;
    }
}
