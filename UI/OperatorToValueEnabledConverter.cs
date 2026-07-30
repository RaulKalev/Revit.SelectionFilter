using SelectionFilter.Models;
using System;
using System.Globalization;
using System.Windows.Data;

namespace SelectionFilter.UI
{
    /// <summary>
    /// Greys out a rule's value box for the operators that do not use one
    /// ("has a value" / "is empty").
    /// </summary>
    public class OperatorToValueEnabledConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is RuleOperator op && OperatorOption.TakesValue(op);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
