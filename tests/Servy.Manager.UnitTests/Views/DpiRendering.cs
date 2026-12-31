using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Renders visuals for the pixel tests at their real DPI, because layout rounding aligns them to device pixels of that
    /// DPI, not to those of 96 DPI (issue #8919).
    /// </summary>
    internal static class DpiRendering
    {
        /// <summary>
        /// Renders a visual to a bitmap at the DPI of the visual.
        /// </summary>
        /// <param name="visual">The visual.</param>
        /// <param name="size">The size of the area to render, in device-independent pixels.</param>
        /// <returns>The bitmap, one pixel per device pixel, in <see cref="PixelFormats.Pbgra32"/>.</returns>
        internal static RenderTargetBitmap Render(Visual visual, Size size)
        {
            var dpi = VisualTreeHelper.GetDpi(visual);
            var bitmap = new RenderTargetBitmap(
                ToPixel(size.Width, dpi.DpiScaleX), ToPixel(size.Height, dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }

        /// <summary>
        /// Converts a position or length from device-independent pixels to the device pixel that contains it. A value within
        /// floating-point error below a pixel boundary counts as on the boundary.
        /// </summary>
        /// <param name="value">The position or length in device-independent pixels, not negative.</param>
        /// <param name="scale">The DPI scale of the axis, 1 at 96 DPI.</param>
        /// <returns>The position or length in device pixels.</returns>
        internal static int ToPixel(double value, double scale)
        {
            return (int)(value * scale + 0.001);
        }
    }
}
