using Servy.Helpers;
using Xunit;

namespace Servy.UnitTests.Helpers
{
    public class WindowHeightFitterTests
    {
        [Theory]
        [InlineData(1080)]
        [InlineData(1440)]
        [InlineData(2160)]
        public void GetPreferredHeight_MonitorAtLeastFullHd_ReturnsFullHdPreferredHeight(double monitorHeight)
        {
            // Arrange
            const double currentHeight = 680;

            // Act
            var preferred = WindowHeightFitter.GetPreferredHeight(monitorHeight, currentHeight);

            // Assert
            Assert.Equal(WindowHeightFitter.FullHdPreferredWindowHeight, preferred);
        }

        [Theory]
        [InlineData(1079)]
        [InlineData(864)]
        [InlineData(720)]
        public void GetPreferredHeight_MonitorBelowFullHd_KeepsCurrentHeight(double monitorHeight)
        {
            // Arrange
            const double currentHeight = 680;

            // Act
            var preferred = WindowHeightFitter.GetPreferredHeight(monitorHeight, currentHeight);

            // Assert
            Assert.Equal(currentHeight, preferred);
        }

        [Fact]
        public void FitHeight_PreferredFitsWorkArea_KeepsPreferredHeight()
        {
            // Arrange
            const double preferredHeight = 810;
            const double workAreaHeight = 1040;

            // Act
            var height = WindowHeightFitter.FitHeight(preferredHeight, workAreaHeight);

            // Assert
            Assert.Equal(810, height);
        }

        [Theory]
        [InlineData(810, 693, 677)]
        [InlineData(1200, 1040, 1024)]
        public void FitHeight_PreferredTallerThanWorkArea_ShrinksToWorkAreaMinusMargin(double preferredHeight, double workAreaHeight, double expected)
        {
            // Arrange
            // expected = workAreaHeight - WorkAreaVerticalMargin (16)

            // Act
            var height = WindowHeightFitter.FitHeight(preferredHeight, workAreaHeight);

            // Assert
            Assert.Equal(expected, height);
        }

        [Fact]
        public void FitHeight_WorkAreaBelowFallbackFloor_ReturnsFallbackHeight()
        {
            // Arrange
            const double preferredHeight = 680;
            const double workAreaHeight = 200;

            // Act
            var height = WindowHeightFitter.FitHeight(preferredHeight, workAreaHeight);

            // Assert
            Assert.Equal(WindowHeightFitter.MinimumFallbackWindowHeight, height);
        }

        [Theory]
        [InlineData(810)]
        [InlineData(680)]
        public void FitMinHeight_FittedHeightAboveDefault_ReturnsDefaultMinHeight(double fittedHeight)
        {
            // Arrange
            var expected = WindowHeightFitter.DefaultMinWindowHeight;

            // Act
            var minHeight = WindowHeightFitter.FitMinHeight(fittedHeight);

            // Assert
            Assert.Equal(expected, minHeight);
        }

        [Theory]
        [InlineData(400)]
        [InlineData(320)]
        public void FitMinHeight_FittedHeightBelowDefault_ReturnsFittedHeight(double fittedHeight)
        {
            // Arrange
            var expected = fittedHeight;

            // Act
            var minHeight = WindowHeightFitter.FitMinHeight(fittedHeight);

            // Assert
            Assert.Equal(expected, minHeight);
        }

        [Theory]
        [InlineData(500, 810, 0, 1040, 230)]
        [InlineData(-200, 810, -1080, 1040, -850)]
        public void FitTop_WindowOverflowsWorkAreaBottom_MovesUpToFit(double top, double height, double workAreaTop, double workAreaHeight, double expected)
        {
            // Arrange
            // The second case is a secondary monitor above the primary one (negative virtual-screen coordinates).

            // Act
            var fittedTop = WindowHeightFitter.FitTop(top, height, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(expected, fittedTop);
        }

        [Theory]
        [InlineData(0, 600, 40, 1040, 40)]
        [InlineData(-1200, 600, -1080, 1040, -1080)]
        public void FitTop_WindowAboveWorkAreaTop_MovesDownToWorkAreaTop(double top, double height, double workAreaTop, double workAreaHeight, double expected)
        {
            // Arrange
            // The first case is a taskbar docked at the top of the monitor.

            // Act
            var fittedTop = WindowHeightFitter.FitTop(top, height, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(expected, fittedTop);
        }

        [Theory]
        [InlineData(100, 600, 0, 1040, 100)]
        [InlineData(230, 810, 0, 1040, 230)]
        [InlineData(-900, 600, -1080, 1040, -900)]
        public void FitTop_WindowAlreadyFitsWorkArea_KeepsCurrentTop(double top, double height, double workAreaTop, double workAreaHeight, double expected)
        {
            // Arrange
            // The second case sits exactly on the bottom edge of the work area (top == workAreaTop + workAreaHeight - height).
            // The third case is a secondary monitor above the primary one (negative virtual-screen coordinates).

            // Act
            var fittedTop = WindowHeightFitter.FitTop(top, height, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(expected, fittedTop);
        }

        [Fact]
        public void FitTop_WindowTallerThanWorkArea_PinsToWorkAreaTop()
        {
            // Arrange
            const double top = 100;
            const double height = 900;
            const double workAreaTop = 40;
            const double workAreaHeight = 700;

            // Act
            var fittedTop = WindowHeightFitter.FitTop(top, height, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(workAreaTop, fittedTop);
        }
    }
}
