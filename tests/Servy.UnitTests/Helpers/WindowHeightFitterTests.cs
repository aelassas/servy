using Servy.Helpers;
using System.Globalization;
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

        [Theory]
        [InlineData("700", 700)]
        [InlineData("320", 320)]
        [InlineData("1024.5", 1024.5)]
        public void TryParseSavedHeight_ValidValue_ReturnsTrueAndTheHeight(string value, double expected)
        {
            // Arrange
            // The persisted form is written with the invariant culture, whatever the display language.

            // Act
            var parsed = WindowHeightFitter.TryParseSavedHeight(value, out var height);

            // Assert
            Assert.True(parsed);
            Assert.Equal(expected, height);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("tall")]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-700")]
        [InlineData("0")]
        [InlineData("319.99")]
        [InlineData("700,5")]
        public void TryParseSavedHeight_MissingInvalidOrBelowFallbackFloor_ReturnsFalse(string value)
        {
            // Arrange
            // A missing setting, a corrupted settings file, or a height below MinimumFallbackWindowHeight (320).

            // Act
            var parsed = WindowHeightFitter.TryParseSavedHeight(value, out var height);

            // Assert
            Assert.False(parsed);
            Assert.Equal(0, height);
        }

        [Theory]
        [InlineData("700", 1080, 680, 700)]
        [InlineData("900", 864, 680, 900)]
        public void GetStartupPreferredHeight_ValidSavedHeight_ReturnsSavedHeight(string savedHeight, double monitorHeight, double currentHeight, double expected)
        {
            // Arrange
            // The saved height wins over the default for the monitor; FitHeight then fits it to the work area.

            // Act
            var preferred = WindowHeightFitter.GetStartupPreferredHeight(savedHeight, monitorHeight, currentHeight);

            // Assert
            Assert.Equal(expected, preferred);
        }

        [Theory]
        [InlineData(null, 1080, 680, 810)]
        [InlineData("", 864, 680, 680)]
        [InlineData("not a number", 1440, 680, 810)]
        [InlineData("100", 864, 680, 680)]
        public void GetStartupPreferredHeight_MissingOrInvalidSavedHeight_ReturnsDefaultPreferredHeight(string savedHeight, double monitorHeight, double currentHeight, double expected)
        {
            // Arrange
            // expected = GetPreferredHeight(monitorHeight, currentHeight): 810 on a Full HD monitor, else the current height.

            // Act
            var preferred = WindowHeightFitter.GetStartupPreferredHeight(savedHeight, monitorHeight, currentHeight);

            // Assert
            Assert.Equal(expected, preferred);
        }

        [Theory]
        [InlineData(700, 500, "700")]
        [InlineData(712.346, 500, "712.35")]
        public void FormatHeightToSave_NormalState_ReturnsTheHeightInInvariantForm(double height, double restoreBoundsHeight, string expected)
        {
            // Arrange
            const bool isNormalState = true;

            // Act
            var saved = WindowHeightFitter.FormatHeightToSave(height, restoreBoundsHeight, isNormalState);

            // Assert
            Assert.Equal(expected, saved);
        }

        [Theory]
        [InlineData(1040, 650, "650")]
        [InlineData(0, 720.5, "720.5")]
        public void FormatHeightToSave_MinimizedOrMaximized_ReturnsTheRestoreBoundsHeight(double height, double restoreBoundsHeight, string expected)
        {
            // Arrange
            // A maximized window reports the monitor height and a minimized one a meaningless height; RestoreBounds holds the normal one.
            const bool isNormalState = false;

            // Act
            var saved = WindowHeightFitter.FormatHeightToSave(height, restoreBoundsHeight, isNormalState);

            // Assert
            Assert.Equal(expected, saved);
        }

        [Theory]
        [InlineData(double.NaN, 700, true)]
        [InlineData(double.PositiveInfinity, 700, true)]
        [InlineData(0, 700, true)]
        [InlineData(-10, 700, true)]
        [InlineData(700, double.NegativeInfinity, false)]
        [InlineData(700, 0, false)]
        public void FormatHeightToSave_InvalidHeight_ReturnsNull(double height, double restoreBoundsHeight, bool isNormalState)
        {
            // Arrange
            // The last two cases are the empty RestoreBounds of a window that was never shown in the normal state.

            // Act
            var saved = WindowHeightFitter.FormatHeightToSave(height, restoreBoundsHeight, isNormalState);

            // Assert
            Assert.Null(saved);
        }

        [Fact]
        public void IsResetHeight_NormalStateAtResetHeight_ReturnsTrue()
        {
            // Arrange
            const double height = 810;
            const double restoreBoundsHeight = 810;
            const bool isNormalState = true;
            double? resetHeight = 810;

            // Act
            var isReset = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, resetHeight);

            // Assert
            Assert.True(isReset);
        }

        [Theory]
        [InlineData(810, 700, true)]
        [InlineData(700, 810, false)]
        public void IsResetHeight_NormalState_ComparesTheHeightNotTheRestoreBounds(double height, double restoreBoundsHeight, bool expected)
        {
            // Arrange
            const bool isNormalState = true;
            double? resetHeight = 810;

            // Act
            var isReset = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, resetHeight);

            // Assert
            Assert.Equal(expected, isReset);
        }

        [Theory]
        [InlineData(1040, 810)]
        [InlineData(0, 810)]
        public void IsResetHeight_MinimizedOrMaximizedWithRestoreBoundsAtResetHeight_ReturnsTrue(double height, double restoreBoundsHeight)
        {
            // Arrange
            // A maximized window reports the monitor height and a minimized one a meaningless height; RestoreBounds holds the normal one.
            const bool isNormalState = false;
            double? resetHeight = 810;

            // Act
            var isReset = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, resetHeight);

            // Assert
            Assert.True(isReset);
        }

        [Theory]
        [InlineData(700, 700, true)]
        [InlineData(1040, 700, false)]
        [InlineData(810, 700, false)]
        public void IsResetHeight_ResizedAfterTheReset_ReturnsFalse(double height, double restoreBoundsHeight, bool isNormalState)
        {
            // Arrange
            // Last case: maximized on a monitor whose height happens to equal the reset height; the normal height still differs.
            double? resetHeight = 810;

            // Act
            var isReset = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, resetHeight);

            // Assert
            Assert.False(isReset);
        }

        [Theory]
        [InlineData(810, 810, true)]
        [InlineData(1040, 810, false)]
        public void IsResetHeight_NoReset_ReturnsFalse(double height, double restoreBoundsHeight, bool isNormalState)
        {
            // Arrange
            double? resetHeight = null;

            // Act
            var isReset = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, resetHeight);

            // Assert
            Assert.False(isReset);
        }

        [Fact]
        public void GetResetLayout_FullHdMonitor_RestoresFullHdHeightCenteredInTheWorkArea()
        {
            // Arrange
            const double monitorHeight = 1080;
            const double defaultHeight = 680;
            const double workAreaTop = 0;
            const double workAreaHeight = 1040;

            // Act
            var layout = WindowHeightFitter.GetResetLayout(monitorHeight, defaultHeight, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(WindowHeightFitter.FullHdPreferredWindowHeight, layout.Height);
            Assert.Equal(WindowHeightFitter.DefaultMinWindowHeight, layout.MinHeight);
            Assert.Equal(115, layout.Top);
        }

        [Theory]
        [InlineData(768, 680, 0, 728, 680, 480, 24)]
        [InlineData(600, 680, 0, 440, 424, 424, 8)]
        [InlineData(480, 680, 40, 300, 320, 320, 40)]
        [InlineData(1080, 680, -1080, 1040, 810, 480, -965)]
        public void GetResetLayout_SmallOrSecondaryWorkArea_FitsHeightMinHeightAndTopInsideTheWorkArea(
            double monitorHeight, double defaultHeight, double workAreaTop, double workAreaHeight,
            double expectedHeight, double expectedMinHeight, double expectedTop)
        {
            // Arrange
            // Second case: workAreaHeight < DefaultMinWindowHeight (480), so MinHeight is lowered to the fitted height.
            // Third case: workAreaHeight < MinimumFallbackWindowHeight (320), so the window is pinned to the work-area top.
            // Fourth case: a secondary monitor above the primary one (negative virtual-screen coordinates).

            // Act
            var layout = WindowHeightFitter.GetResetLayout(monitorHeight, defaultHeight, workAreaTop, workAreaHeight);

            // Assert
            Assert.Equal(expectedHeight, layout.Height);
            Assert.Equal(expectedMinHeight, layout.MinHeight);
            Assert.Equal(expectedTop, layout.Top);
        }

        [Theory]
        [InlineData(700, null, null)]
        [InlineData(700, 810.0, null)]
        [InlineData(700, null, 810.0)]
        [InlineData(700.5, 700.0, 700.0)]
        public void ShouldScheduleSave_NormalStateHeightTheUserChose_ReturnsTrue(double height, double? programmaticHeight, double? resetHeight)
        {
            // Arrange
            // Last case: the user resized the window after a reset that gave it 700.
            const bool isNormalState = true;

            // Act
            var shouldSave = WindowHeightFitter.ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.True(shouldSave);
        }

        [Fact]
        public void ShouldScheduleSave_MinimizedOrMaximized_ReturnsFalse()
        {
            // Arrange
            const double height = 1040;
            const bool isNormalState = false;
            double? programmaticHeight = null;
            double? resetHeight = null;

            // Act
            var shouldSave = WindowHeightFitter.ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.False(shouldSave);
        }

        [Fact]
        public void ShouldScheduleSave_HeightTheWindowCodeGaveTheWindow_ReturnsFalse()
        {
            // Arrange
            // For example the height fitted at startup or after a DPI change.
            const double height = 677;
            const bool isNormalState = true;
            double? programmaticHeight = 677;
            double? resetHeight = null;

            // Act
            var shouldSave = WindowHeightFitter.ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.False(shouldSave);
        }

        [Fact]
        public void ShouldScheduleSave_HeightTheResetGaveTheWindow_ReturnsFalse()
        {
            // Arrange
            // The window has the reset height while the reset marker is still set and no programmatic height is recorded.
            const double height = 810;
            const bool isNormalState = true;
            double? programmaticHeight = null;
            double? resetHeight = 810;

            // Act
            var shouldSave = WindowHeightFitter.ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.False(shouldSave);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(0)]
        [InlineData(-1)]
        public void ShouldScheduleSave_HeightThatCannotBePersisted_ReturnsFalse(double height)
        {
            // Arrange
            const bool isNormalState = true;
            double? programmaticHeight = null;
            double? resetHeight = null;

            // Act
            var shouldSave = WindowHeightFitter.ShouldScheduleSave(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.False(shouldSave);
        }

        [Theory]
        [InlineData(true, 810, 810)]
        [InlineData(false, 677, 810)]
        public void ApplyHeightChange_ResetAlone_SchedulesNothingKeepsBothMarkersAndClosingSkipsTheSave(
            bool isNormalState, double height, double restoreBoundsHeight)
        {
            // Arrange
            // The reset gave the window 810; the size change it causes arrives in the normal state, or the user minimized the window.
            double? programmaticHeight = 810;
            double? resetHeight = 810;

            // Act
            var change = WindowHeightFitter.ApplyHeightChange(height, isNormalState, programmaticHeight, resetHeight);
            var closingSkipsTheSave = WindowHeightFitter.IsResetHeight(height, restoreBoundsHeight, isNormalState, change.ResetHeight);

            // Assert
            Assert.False(change.ScheduleSave);
            Assert.Equal(programmaticHeight, change.ProgrammaticHeight);
            Assert.Equal(resetHeight, change.ResetHeight);
            Assert.True(closingSkipsTheSave);
        }

        /// <summary>
        /// Verifies that a size change the window code caused, without a reset before it, schedules no save, keeps the
        /// programmatic height marker and returns no reset height marker.
        /// </summary>
        /// <param name="isNormalState">Whether the window is in the normal state.</param>
        /// <param name="height">The height of the window after the size change, in DIPs.</param>
        [Theory]
        [InlineData(true, 677)]
        [InlineData(false, 1040)]
        public void ApplyHeightChange_WithoutAReset_KeepsTheProgrammaticMarkerAndNoResetMarker(bool isNormalState, double height)
        {
            // Arrange
            // The window opened at its fitted height, 677, and the menu item was not used. Its first size change arrives,
            // or the user maximizes the window.
            double? programmaticHeight = 677;
            double? resetHeight = null;

            // Act
            var change = WindowHeightFitter.ApplyHeightChange(height, isNormalState, programmaticHeight, resetHeight);

            // Assert
            Assert.False(change.ScheduleSave);
            Assert.Equal(programmaticHeight, change.ProgrammaticHeight);
            Assert.Null(change.ResetHeight);
        }

        [Fact]
        public void ApplyHeightChange_OneResizeAfterTheReset_SchedulesTheSaveAndRetiresBothMarkers()
        {
            // Arrange
            const double height = 850;
            const bool isNormalState = true;
            double? programmaticHeight = 810;
            double? resetHeight = 810;

            // Act
            var change = WindowHeightFitter.ApplyHeightChange(height, isNormalState, programmaticHeight, resetHeight);
            var closingSkipsTheSave = WindowHeightFitter.IsResetHeight(height, height, isNormalState, change.ResetHeight);

            // Assert
            Assert.True(change.ScheduleSave);
            Assert.Null(change.ProgrammaticHeight);
            Assert.Null(change.ResetHeight);
            Assert.False(closingSkipsTheSave);
            Assert.Equal("850", WindowHeightFitter.FormatHeightToSave(height, height, isNormalState));
        }

        [Fact]
        public void ApplyHeightChange_ResizeAwayAndBackToTheResetHeight_SchedulesBothSavesAndClosingSavesTheResetHeight()
        {
            // Arrange
            // The reset gave the window 810, the user resized it to 850 and the delayed save stored 850, then the user resized it back to 810.
            const double resetLayoutHeight = 810;
            const double intermediateHeight = 850;
            const bool isNormalState = true;
            var first = WindowHeightFitter.ApplyHeightChange(intermediateHeight, isNormalState, resetLayoutHeight, resetLayoutHeight);

            // Act
            var second = WindowHeightFitter.ApplyHeightChange(resetLayoutHeight, isNormalState, first.ProgrammaticHeight, first.ResetHeight);
            var closingSkipsTheSave = WindowHeightFitter.IsResetHeight(resetLayoutHeight, resetLayoutHeight, isNormalState, second.ResetHeight);

            // Assert
            Assert.True(first.ScheduleSave);
            Assert.True(second.ScheduleSave);
            Assert.Null(second.ProgrammaticHeight);
            Assert.Null(second.ResetHeight);
            Assert.False(closingSkipsTheSave);
            Assert.Equal("810", WindowHeightFitter.FormatHeightToSave(resetLayoutHeight, resetLayoutHeight, isNormalState));
        }

        [Fact]
        public void FormatHeightToSaveAndTryParseSavedHeight_UnderADecimalCommaCulture_KeepTheInvariantForm()
        {
            // Arrange
            var previous = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                // Act
                var saved = WindowHeightFitter.FormatHeightToSave(712.35, 500, isNormalState: true);
                var parsed = WindowHeightFitter.TryParseSavedHeight("712.35", out var height);
                var commaParsed = WindowHeightFitter.TryParseSavedHeight("712,35", out _);

                // Assert
                Assert.Equal("712.35", saved);
                Assert.True(parsed);
                Assert.Equal(712.35, height);
                Assert.False(commaParsed);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }
    }
}
