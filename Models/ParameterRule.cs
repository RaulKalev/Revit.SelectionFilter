using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.ComponentModel;

namespace SelectionFilter.Models
{
    /// <summary>
    /// Comparison performed by a <see cref="ParameterRule"/>.
    /// </summary>
    public enum RuleOperator
    {
        Equals,
        NotEquals,
        Contains,
        DoesNotContain,
        StartsWith,
        EndsWith,
        GreaterThan,
        LessThan,
        HasValue,
        IsEmpty
    }

    /// <summary>
    /// A single parameter condition applied on top of the category / family / type
    /// criteria of a <see cref="SelectionFilterDefinition"/>.
    ///
    /// The parameter is resolved on the element instance first and falls back to the
    /// element's type, so both instance and type parameters can be targeted by name.
    /// </summary>
    public class ParameterRule : INotifyPropertyChanged
    {
        private string _parameterName = string.Empty;
        private RuleOperator _operator = RuleOperator.Equals;
        private string _value = string.Empty;

        public string ParameterName
        {
            get => _parameterName;
            set { _parameterName = value; OnPropertyChanged(nameof(ParameterName)); }
        }

        [JsonConverter(typeof(StringEnumConverter))]
        public RuleOperator Operator
        {
            get => _operator;
            set { _operator = value; OnPropertyChanged(nameof(Operator)); }
        }

        public string Value
        {
            get => _value;
            set { _value = value; OnPropertyChanged(nameof(Value)); }
        }

        /// <summary>True when the rule has enough information to be evaluated.</summary>
        [JsonIgnore]
        public bool IsUsable => !string.IsNullOrWhiteSpace(ParameterName);

        public ParameterRule Clone() => new ParameterRule
        {
            ParameterName = ParameterName,
            Operator = Operator,
            Value = Value
        };

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
