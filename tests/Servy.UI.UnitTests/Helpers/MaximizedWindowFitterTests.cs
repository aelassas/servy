using Servy.UI.Helpers;
using Xunit;

namespace Servy.UI.UnitTests.Helpers
{
    public class MaximizedWindowFitterTests
    {
        [Theory]
        [InlineData(1.0, 850)]
        [InlineData(1.25, 1063)]
        [InlineData(1.5, 1275)]
        public void GetMaximizedBounds_TaskbarAtBottom_FillsWorkAreaHeightAndCapsWidthAtMaxWidthInPhysicalPixels(double dpiScale, int expectedWidth)
        {
            // Arrange
            // 1920x1080 monitor with a 48-pixel taskbar at the bottom; 850 DIPs = 850, 1062.5 (rounded up) and 1275 pixels
            const double maxWidth = 850;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 0, 1920, 1032, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, expectedWidth, 1032), bounds);
        }

        [Fact]
        public void GetMaximizedBounds_TaskbarAtTop_PlacesTheWindowBelowTheTaskbar()
        {
            // Arrange
            const double maxWidth = 850;
            const double dpiScale = 1.25;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 48, 1920, 1080, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 48, 1063, 1032), bounds);
        }

        [Fact]
        public void GetMaximizedBounds_TaskbarAtLeft_PlacesTheWindowRightOfTheTaskbar()
        {
            // Arrange
            const double maxWidth = 850;
            const double dpiScale = 1.25;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 60, 0, 1920, 1080, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((60, 0, 1063, 1080), bounds);
        }

        [Theory]
        [InlineData(850, 1063)]
        [InlineData(double.PositiveInfinity, 1860)]
        public void GetMaximizedBounds_TaskbarAtRight_FitsWithinWorkAreaWidth(double maxWidth, int expectedWidth)
        {
            // Arrange
            // 1920x1080 monitor with a 60-pixel taskbar at the right edge
            const double dpiScale = 1.25;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 0, 1860, 1080, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, expectedWidth, 1080), bounds);
        }

        [Fact]
        public void GetMaximizedBounds_SecondaryMonitorWithNegativeCoordinates_ReturnsPositionRelativeToThatMonitor()
        {
            // Arrange
            // A 1280x1024 monitor left of and above the primary one, with a 40-pixel taskbar at its bottom
            const double maxWidth = 850;
            const double dpiScale = 1.0;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(-1280, -200, -1280, -200, 0, 784, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, 850, 984), bounds);
        }

        [Fact]
        public void GetMaximizedBounds_SecondaryMonitorWithNegativeCoordinatesAndTaskbarAtLeft_ReturnsTheWorkAreaOffset()
        {
            // Arrange
            const double maxWidth = 850;
            const double dpiScale = 1.5;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(-2560, -360, -2500, -360, 0, 1080, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((60, 0, 1275, 1440), bounds);
        }

        [Fact]
        public void GetMaximizedBounds_WorkAreaNarrowerThanMaxWidth_UsesTheWorkAreaWidth()
        {
            // Arrange
            // 1024x768 monitor at 125%: 850 DIPs are 1063 pixels, wider than the 1024-pixel work area
            const double maxWidth = 850;
            const double dpiScale = 1.25;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 0, 1024, 728, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, 1024, 728), bounds);
        }

        [Theory]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(double.NaN)]
        [InlineData(0)]
        [InlineData(-1)]
        public void GetMaximizedBounds_MaxWidthNotAFinitePositiveNumber_UsesTheWorkAreaWidth(double maxWidth)
        {
            // Arrange
            const double dpiScale = 1.25;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 0, 1920, 1032, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, 1920, 1032), bounds);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1.25)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void GetMaximizedBounds_DpiScaleNotAFinitePositiveNumber_TreatsItAsOne(double dpiScale)
        {
            // Arrange
            const double maxWidth = 850;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, 0, 0, 1920, 1032, maxWidth, dpiScale);

            // Assert
            Assert.Equal<(int X, int Y, int Width, int Height)?>((0, 0, 850, 1032), bounds);
        }

        [Theory]
        [InlineData(100, 0, 100, 1040)]
        [InlineData(0, 100, 1920, 100)]
        [InlineData(200, 0, 100, 1040)]
        [InlineData(0, 200, 1920, 100)]
        public void GetMaximizedBounds_EmptyWorkArea_ReturnsNull(int workLeft, int workTop, int workRight, int workBottom)
        {
            // Arrange
            const double maxWidth = 850;
            const double dpiScale = 1.0;

            // Act
            var bounds = MaximizedWindowFitter.GetMaximizedBounds(0, 0, workLeft, workTop, workRight, workBottom, maxWidth, dpiScale);

            // Assert
            Assert.Null(bounds);
        }
    }
}
