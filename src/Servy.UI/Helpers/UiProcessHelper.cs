using Servy.Core.Helpers;
using System;
using System.Globalization;

namespace Servy.UI.Helpers
{
    /// <summary>
    /// The <see cref="ProcessHelper"/> a user interface registers: it writes the CPU and RAM usage numbers
    /// with the decimal separator of the display language (<see cref="CultureInfo.CurrentUICulture"/>),
    /// for example <c>1,5 MB</c> in German, where the CLI keeps <c>1.5 MB</c>.
    /// </summary>
    /// <remarks>
    /// Only the number changes: the units (<c>%</c>, <c>B</c>, <c>KB</c>, <c>MB</c>, <c>GB</c>, <c>TB</c>), the
    /// rounding and every other member are those of <see cref="ProcessHelper"/>, unchanged.
    /// </remarks>
    public class UiProcessHelper : ProcessHelper
    {
        /// <summary>
        /// Gets the format provider for the CPU and RAM usage numbers.
        /// </summary>
        /// <value>The current <see cref="CultureInfo.CurrentUICulture"/>, read on every call.</value>
        protected override IFormatProvider MetricFormatProvider => CultureInfo.CurrentUICulture;
    }
}
