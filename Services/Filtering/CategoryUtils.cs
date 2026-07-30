using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SelectionFilter.Services.Filtering
{
    /// <summary>
    /// Helpers for converting between Revit categories and the stable
    /// <c>BuiltInCategory</c> enum names persisted in filters.json.
    /// </summary>
    public static class CategoryUtils
    {
        /// <summary>
        /// Numeric value of an ElementId. Revit 2024 widened element ids to 64-bit and
        /// introduced <c>ElementId.Value</c>; this keeps the call site version-neutral.
        /// </summary>
        public static long IdValue(ElementId id) => id == null ? -1 : id.Value;

        /// <summary>
        /// Returns the BuiltInCategory enum name for a category, or null when the
        /// category is not a built-in one (custom subcategories, for example).
        /// </summary>
        public static string GetBuiltInName(Category category)
        {
            if (category?.Id == null) return null;
            return GetBuiltInName(IdValue(category.Id));
        }

        public static string GetBuiltInName(long categoryIdValue)
        {
            try
            {
                var bic = (BuiltInCategory)categoryIdValue;
                return Enum.IsDefined(typeof(BuiltInCategory), bic)
                    ? Enum.GetName(typeof(BuiltInCategory), bic)
                    : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Converts a stored enum name back to its numeric category id value.</summary>
        public static bool TryGetIdValue(string builtInName, out long idValue)
        {
            idValue = 0;
            if (string.IsNullOrWhiteSpace(builtInName)) return false;

            try
            {
                var bic = (BuiltInCategory)Enum.Parse(typeof(BuiltInCategory), builtInName, true);
                idValue = (long)(int)bic;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Turns a list of stored enum names into a fast lookup set of id values.</summary>
        public static HashSet<long> ToIdValueSet(IEnumerable<string> builtInNames)
        {
            var set = new HashSet<long>();
            if (builtInNames == null) return set;

            foreach (var name in builtInNames)
            {
                if (TryGetIdValue(name, out long value)) set.Add(value);
            }
            return set;
        }

        /// <summary>
        /// Model and annotation categories from the document that a user could reasonably
        /// select, ordered by name. Only built-in categories are returned because those are
        /// what the filter file can round-trip.
        /// </summary>
        public static List<CategoryEntry> GetSelectableCategories(Document doc)
        {
            var result = new List<CategoryEntry>();
            if (doc == null) return result;

            foreach (Category category in doc.Settings.Categories)
            {
                if (category == null) continue;
                if (string.IsNullOrWhiteSpace(category.Name)) continue;
                if (category.CategoryType != CategoryType.Model &&
                    category.CategoryType != CategoryType.Annotation) continue;

                var builtInName = GetBuiltInName(category);
                if (builtInName == null) continue;

                result.Add(new CategoryEntry
                {
                    BuiltInName = builtInName,
                    DisplayName = category.Name,
                    IdValue = IdValue(category.Id),
                    IsAnnotation = category.CategoryType == CategoryType.Annotation
                });
            }

            return result
                .GroupBy(c => c.BuiltInName)
                .Select(g => g.First())
                .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        /// <summary>Category id values that actually have placed instances in the document.</summary>
        public static HashSet<long> GetCategoriesUsedInModel(Document doc)
        {
            var used = new HashSet<long>();
            if (doc == null) return used;

            try
            {
                var collector = new FilteredElementCollector(doc)
                    .WhereElementIsNotElementType()
                    .WhereElementIsViewIndependent();

                foreach (var element in collector)
                {
                    var cat = element?.Category;
                    if (cat?.Id != null) used.Add(IdValue(cat.Id));
                }
            }
            catch (Exception ex)
            {
                App.Logger?.Error("Failed to scan categories used in model", ex);
            }

            return used;
        }
    }

    /// <summary>A category offered in the configuration UI.</summary>
    public class CategoryEntry
    {
        public string BuiltInName { get; set; }
        public string DisplayName { get; set; }
        public long IdValue { get; set; }
        public bool IsAnnotation { get; set; }
    }
}
