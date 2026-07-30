using SelectionFilter.Models;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace SelectionFilter.UI
{
    /// <summary>
    /// One checkable row in the category / family / type lists.
    /// <see cref="Key"/> is the value written to the filter definition; <see cref="Display"/>
    /// is what the user reads, which differs for categories (enum name vs localised name).
    /// </summary>
    public class CheckItem : INotifyPropertyChanged
    {
        private bool _isChecked;

        public CheckItem(string key, string display, string group = null)
        {
            Key = key;
            Display = display;
            Group = group;
        }

        public string Key { get; }

        public string Display { get; }

        /// <summary>Optional grouping label, used to show which category a family belongs to.</summary>
        public string Group { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                OnPropertyChanged(nameof(IsChecked));
                CheckedChanged?.Invoke(this);
            }
        }

        /// <summary>Raised on user or programmatic toggle. Suppress with <see cref="SetCheckedSilently"/>.</summary>
        public event Action<CheckItem> CheckedChanged;

        /// <summary>Sets the state without notifying listeners, for loading a filter into the editor.</summary>
        public void SetCheckedSilently(bool value)
        {
            if (_isChecked == value) return;
            _isChecked = value;
            OnPropertyChanged(nameof(IsChecked));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>
    /// Row in the saved-filter list. Wraps the definition so renaming updates the list
    /// and the summary line without rebuilding the collection.
    /// </summary>
    public class FilterListItem : INotifyPropertyChanged
    {
        public FilterListItem(SelectionFilterDefinition definition)
        {
            Definition = definition;
        }

        public SelectionFilterDefinition Definition { get; }

        public string Name
        {
            get => Definition.Name;
            set
            {
                if (Definition.Name == value) return;
                Definition.Name = value;
                OnPropertyChanged(nameof(Name));
            }
        }

        public bool ShowInRibbon
        {
            get => Definition.ShowInRibbon;
            set
            {
                if (Definition.ShowInRibbon == value) return;
                Definition.ShowInRibbon = value;
                OnPropertyChanged(nameof(ShowInRibbon));
            }
        }

        public string Summary => Definition.Describe();

        /// <summary>Call after editing the definition so the list row redraws.</summary>
        public void Refresh()
        {
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(ShowInRibbon));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Display wrapper so the operator dropdown reads as prose.</summary>
    public class OperatorOption
    {
        public OperatorOption(RuleOperator value, string display)
        {
            Value = value;
            Display = display;
        }

        public RuleOperator Value { get; }

        public string Display { get; }

        public static IReadOnlyList<OperatorOption> All { get; } = new List<OperatorOption>
        {
            new OperatorOption(RuleOperator.Equals,         "equals"),
            new OperatorOption(RuleOperator.NotEquals,      "does not equal"),
            new OperatorOption(RuleOperator.Contains,       "contains"),
            new OperatorOption(RuleOperator.DoesNotContain, "does not contain"),
            new OperatorOption(RuleOperator.StartsWith,     "begins with"),
            new OperatorOption(RuleOperator.EndsWith,       "ends with"),
            new OperatorOption(RuleOperator.GreaterThan,    "is greater than"),
            new OperatorOption(RuleOperator.LessThan,       "is less than"),
            new OperatorOption(RuleOperator.HasValue,       "has a value"),
            new OperatorOption(RuleOperator.IsEmpty,        "is empty")
        };

        /// <summary>Operators that ignore the value column.</summary>
        public static bool TakesValue(RuleOperator op) =>
            op != RuleOperator.HasValue && op != RuleOperator.IsEmpty;

        public override string ToString() => Display;
    }
}
