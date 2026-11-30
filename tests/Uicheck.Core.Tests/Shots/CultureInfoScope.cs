using System.Globalization;

namespace Uicheck.Core.Tests.Shots;

// Runs an action with a current culture that writes a comma as the decimal separator (a clone of the invariant
// culture, so it also works in the globalization-invariant mode) and puts the old culture back.
internal static class CultureInfoScope
{
    internal static void RunWithCommaDecimals(Action action)
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        CultureInfo comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        comma.NumberFormat.NumberDecimalSeparator = ",";
        try
        {
            CultureInfo.CurrentCulture = comma;
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
