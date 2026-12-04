using System;
using System.Globalization;

namespace Servy.Testing
{
    /// <summary>
    /// Switches <see cref="CultureInfo.CurrentUICulture"/> for the lifetime of the scope and restores the previous
    /// culture on disposal, so a test can read the display text in another language without leaking that culture
    /// into the next test on the same thread.
    /// </summary>
    /// <remarks>
    /// Only <see cref="CultureInfo.CurrentUICulture"/> is touched. A test that also changes
    /// <see cref="CultureInfo.DefaultThreadCurrentUICulture"/> must save and restore that itself.
    /// </remarks>
    public sealed class UiCultureScope : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentUICulture;

        /// <summary>
        /// Switches the current UI culture to <paramref name="culture"/>.
        /// </summary>
        /// <param name="culture">The culture name to switch to, for example <c>"fr"</c> or <c>"zh-CN"</c>.</param>
        public UiCultureScope(string culture)
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        }

        /// <summary>
        /// Restores the UI culture that was current when the scope was created.
        /// </summary>
        public void Dispose()
        {
            CultureInfo.CurrentUICulture = _previous;
        }
    }
}
