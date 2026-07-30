using Autodesk.Revit.DB;
using SelectionFilter.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SelectionFilter.Services.Filtering
{
    /// <summary>
    /// Evaluates a <see cref="SelectionFilterDefinition"/> against elements.
    ///
    /// A matcher is built once per filter activation and reused for every element, so the
    /// category / family / type lookups are pre-computed into hash sets. Type lookups are
    /// memoised per element type id because a selection typically contains many instances
    /// of the same few types.
    /// </summary>
    public sealed class ElementMatcher
    {
        private readonly SelectionFilterDefinition _definition;
        private readonly HashSet<long> _categoryIds;
        private readonly HashSet<string> _families;
        private readonly HashSet<string> _types;
        private readonly List<ParameterRule> _rules;
        private readonly Dictionary<long, TypeInfo> _typeCache = new Dictionary<long, TypeInfo>();
        private Document _cacheDocument;

        public ElementMatcher(SelectionFilterDefinition definition)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));

            _categoryIds = CategoryUtils.ToIdValueSet(definition.Categories);
            _families = new HashSet<string>(definition.Families ?? new List<string>(),
                                            StringComparer.CurrentCultureIgnoreCase);
            _types = new HashSet<string>(definition.Types ?? new List<string>(),
                                         StringComparer.CurrentCultureIgnoreCase);
            _rules = definition.UsableRules.ToList();
        }

        public SelectionFilterDefinition Definition => _definition;

        /// <summary>True when the element satisfies every configured criterion.</summary>
        public bool Matches(Element element)
        {
            if (element == null) return false;

            try
            {
                if (_categoryIds.Count > 0)
                {
                    var cat = element.Category;
                    if (cat?.Id == null) return false;
                    if (!_categoryIds.Contains(CategoryUtils.IdValue(cat.Id))) return false;
                }

                if (_families.Count > 0 || _types.Count > 0)
                {
                    var info = GetTypeInfo(element);

                    if (_families.Count > 0 &&
                        (info.FamilyName == null || !_families.Contains(info.FamilyName)))
                        return false;

                    if (_types.Count > 0 &&
                        (info.TypeName == null || !_types.Contains(info.TypeName)))
                        return false;
                }

                if (_rules.Count > 0 && !EvaluateRules(element))
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                App.Logger?.Error($"Matcher failed on element {element.Id}", ex);
                return false;
            }
        }

        #region Family / Type resolution

        private struct TypeInfo
        {
            public string FamilyName;
            public string TypeName;
        }

        private TypeInfo GetTypeInfo(Element element)
        {
            // Type ids are only unique within a document, so the cache is dropped whenever the
            // matcher is asked about a different model.
            if (!ReferenceEquals(_cacheDocument, element.Document))
            {
                _typeCache.Clear();
                _cacheDocument = element.Document;
            }

            var typeId = element.GetTypeId();
            bool hasType = typeId != null && typeId != ElementId.InvalidElementId;
            long key = CategoryUtils.IdValue(typeId);

            if (hasType && _typeCache.TryGetValue(key, out var cached)) return cached;

            var info = new TypeInfo();

            // ElementType.FamilyName covers loadable families ("Data Outlet") as well as
            // system families ("Basic Wall"), so one path handles both.
            if (hasType && element.Document.GetElement(typeId) is ElementType elementType)
            {
                info.FamilyName = elementType.FamilyName;
                info.TypeName = elementType.Name;
            }

            // Elements without a resolvable type still expose a name worth matching.
            if (info.TypeName == null && element is FamilyInstance fi)
            {
                info.FamilyName = fi.Symbol?.Family?.Name;
                info.TypeName = fi.Symbol?.Name;
            }

            // Untyped elements all share the invalid id, so caching them would leak one
            // element's names onto unrelated ones.
            if (hasType) _typeCache[key] = info;

            return info;
        }

        #endregion

        #region Parameter rules

        private bool EvaluateRules(Element element)
        {
            if (_definition.MatchAllRules)
            {
                foreach (var rule in _rules)
                    if (!EvaluateRule(element, rule)) return false;
                return true;
            }

            foreach (var rule in _rules)
                if (EvaluateRule(element, rule)) return true;
            return false;
        }

        private bool EvaluateRule(Element element, ParameterRule rule)
        {
            var parameter = ResolveParameter(element, rule.ParameterName);
            string actual = ReadParameterValue(parameter);

            switch (rule.Operator)
            {
                case RuleOperator.HasValue:
                    return !string.IsNullOrWhiteSpace(actual);
                case RuleOperator.IsEmpty:
                    return string.IsNullOrWhiteSpace(actual);
            }

            // Any other operator needs a value to compare against; a missing parameter never matches.
            if (parameter == null) return false;
            actual = actual ?? string.Empty;
            string expected = rule.Value ?? string.Empty;

            switch (rule.Operator)
            {
                case RuleOperator.Equals:
                    return string.Equals(actual, expected, StringComparison.CurrentCultureIgnoreCase);
                case RuleOperator.NotEquals:
                    return !string.Equals(actual, expected, StringComparison.CurrentCultureIgnoreCase);
                case RuleOperator.Contains:
                    return actual.IndexOf(expected, StringComparison.CurrentCultureIgnoreCase) >= 0;
                case RuleOperator.DoesNotContain:
                    return actual.IndexOf(expected, StringComparison.CurrentCultureIgnoreCase) < 0;
                case RuleOperator.StartsWith:
                    return actual.StartsWith(expected, StringComparison.CurrentCultureIgnoreCase);
                case RuleOperator.EndsWith:
                    return actual.EndsWith(expected, StringComparison.CurrentCultureIgnoreCase);
                case RuleOperator.GreaterThan:
                case RuleOperator.LessThan:
                    return CompareNumeric(parameter, actual, expected, rule.Operator);
                default:
                    return false;
            }
        }

        /// <summary>Looks the parameter up on the instance, then on its type.</summary>
        private Parameter ResolveParameter(Element element, string name)
        {
            var parameter = element.LookupParameter(name);
            if (parameter != null) return parameter;

            var typeId = element.GetTypeId();
            if (typeId != null && typeId != ElementId.InvalidElementId)
            {
                var elementType = element.Document.GetElement(typeId);
                parameter = elementType?.LookupParameter(name);
            }

            return parameter;
        }

        private static string ReadParameterValue(Parameter parameter)
        {
            if (parameter == null || !parameter.HasValue) return null;

            switch (parameter.StorageType)
            {
                case StorageType.String:
                    return parameter.AsString();
                case StorageType.Integer:
                    // AsValueString renders Yes/No and enum-backed integers the way the UI shows them.
                    return parameter.AsValueString() ?? parameter.AsInteger().ToString(CultureInfo.InvariantCulture);
                case StorageType.Double:
                    return parameter.AsValueString() ??
                           parameter.AsDouble().ToString(CultureInfo.InvariantCulture);
                case StorageType.ElementId:
                    var id = parameter.AsElementId();
                    if (id == null || id == ElementId.InvalidElementId) return null;
                    return parameter.AsValueString() ?? parameter.Element?.Document?.GetElement(id)?.Name;
                default:
                    return parameter.AsValueString();
            }
        }

        /// <summary>
        /// Numeric comparison for &gt; and &lt;. Doubles are compared in Revit's internal
        /// units against the expected value converted from the parameter's display units,
        /// so "Length &gt; 5" means 5 in whatever unit the user sees.
        /// </summary>
        private static bool CompareNumeric(Parameter parameter, string actualText, string expectedText, RuleOperator op)
        {
            if (!TryParseNumber(expectedText, out double expected)) return false;

            double actual;

            if (parameter.StorageType == StorageType.Double)
            {
                // AsValueString is formatted in display units, which is what the user typed against.
                if (!TryParseNumber(actualText, out actual))
                    actual = parameter.AsDouble();
            }
            else if (parameter.StorageType == StorageType.Integer)
            {
                actual = parameter.AsInteger();
            }
            else if (!TryParseNumber(actualText, out actual))
            {
                return false;
            }

            return op == RuleOperator.GreaterThan ? actual > expected : actual < expected;
        }

        /// <summary>
        /// Parses the leading number out of a string, tolerating unit suffixes ("2400 mm"),
        /// thousands separators and either decimal separator.
        /// </summary>
        private static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var chars = new List<char>();
            foreach (char c in text.Trim())
            {
                if (char.IsDigit(c) || c == '-' || c == '+' || c == '.' || c == ',')
                    chars.Add(c);
                else if (chars.Count > 0)
                    break; // stop at the unit suffix
            }

            if (chars.Count == 0) return false;
            string cleaned = new string(chars.ToArray());

            if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return true;

            // Fall back to the current culture, then to treating ',' as the decimal separator.
            if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
                return true;

            return double.TryParse(cleaned.Replace(',', '.'), NumberStyles.Float,
                                   CultureInfo.InvariantCulture, out value);
        }

        #endregion
    }
}
