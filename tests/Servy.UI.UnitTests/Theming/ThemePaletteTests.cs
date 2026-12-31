using Servy.Core.Config;
using Servy.Testing;
using Servy.UI.Theming;
using System.Windows;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Theming
{
    /// <summary>
    /// Tests that the light, dark and high-contrast palettes define the same resource keys, so a
    /// <c>{DynamicResource}</c> that resolves in one theme never falls back to the Fluent default in another, and that
    /// their colors keep the states of a control apart and legible: the tab header hover, the borders of the console filter
    /// box, the dependency statuses and the toolbar pill buttons. Also checks the grid lines of the performance graphs and
    /// the system colors the high-contrast palette uses for the console error text and the selected dependency.
    /// </summary>
    public class ThemePaletteTests
    {
        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// Returns the <c>x:Key</c> of every resource in a palette under <c>src/Servy.UI/Theming</c>.
        /// </summary>
        /// <param name="fileName">The palette file name, for example <c>ThemeLight.xaml</c>.</param>
        /// <returns>The keys, sorted ordinally.</returns>
        /// <exception cref="InvalidOperationException">The palette defines no key.</exception>
        private static string[] PaletteKeys(string fileName)
        {
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", fileName);
            var keys = XDocument.Load(path).Root!.Elements()
                .Select(e => e.Attribute(Xaml + "Key")?.Value)
                .Where(key => key != null)
                .Select(key => key!)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();

            if (keys.Length == 0)
            {
                throw new InvalidOperationException($"No x:Key found in {path}.");
            }

            return keys;
        }

        /// <summary>
        /// Returns the <c>Color</c> attribute of a <c>SolidColorBrush</c> in a palette under <c>src/Servy.UI/Theming</c>.
        /// </summary>
        /// <param name="fileName">The palette file name, for example <c>ThemeLight.xaml</c>.</param>
        /// <param name="key">The <c>x:Key</c> of the brush.</param>
        /// <returns>The color as written in the palette, for example <c>#F0F0F0</c>.</returns>
        /// <exception cref="InvalidOperationException">The palette has no brush with that key, or the brush has no color.</exception>
        private static string PaletteBrushColor(string fileName, string key)
        {
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", fileName);
            var color = XDocument.Load(path).Root!.Elements()
                .Where(e => e.Attribute(Xaml + "Key")?.Value == key)
                .Select(e => e.Attribute("Color")?.Value)
                .SingleOrDefault();

            return color ?? throw new InvalidOperationException($"No SolidColorBrush {key} with a Color in {path}.");
        }

        /// <summary>
        /// Returns the relative luminance of a color as WCAG 2.x defines it.
        /// </summary>
        /// <param name="color">The opaque color.</param>
        /// <returns>The luminance, from 0 for black to 1 for white.</returns>
        private static double RelativeLuminance(System.Windows.Media.Color color)
        {
            double Linear(byte channel)
            {
                var value = channel / 255.0;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        /// <summary>
        /// Returns the WCAG 2.x contrast ratio of two colors.
        /// </summary>
        /// <param name="first">The first opaque color.</param>
        /// <param name="second">The second opaque color.</param>
        /// <returns>The ratio, from 1 for equal luminance to 21 for black on white.</returns>
        private static double ContrastRatio(System.Windows.Media.Color first, System.Windows.Media.Color second)
        {
            var luminances = new[] { RelativeLuminance(first), RelativeLuminance(second) };
            return (luminances.Max() + 0.05) / (luminances.Min() + 0.05);
        }

        /// <summary>
        /// Verifies that the dark palette defines exactly the keys of the light palette.
        /// </summary>
        [Fact]
        public void ThemeDark_DefinesTheSameKeysAsThemeLight()
        {
            // Arrange
            var lightKeys = PaletteKeys("ThemeLight.xaml");

            // Act
            var darkKeys = PaletteKeys("ThemeDark.xaml");

            // Assert
            Assert.Equal(lightKeys, darkKeys);
        }

        /// <summary>
        /// Verifies that the high-contrast palette, which <see cref="ThemeManager"/> builds in code from
        /// <see cref="SystemColors"/>, defines exactly the keys of the light palette.
        /// </summary>
        [Fact]
        public void HighContrastDictionary_DefinesTheSameKeysAsThemeLight()
        {
            // Arrange
            var lightKeys = PaletteKeys("ThemeLight.xaml");

            // Act
            var highContrastKeys = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return dictionary.Keys.Cast<object>()
                    .Select(key => key.ToString()!)
                    .OrderBy(key => key, StringComparer.Ordinal)
                    .ToArray();
            });

            // Assert
            Assert.Equal(lightKeys, highContrastKeys);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws standard-error lines in the Console tab with
        /// <see cref="SystemColors.ControlTextBrush"/>, the system partner of their
        /// <see cref="SystemColors.ControlBrush"/> background, so they stay readable in every contrast theme (issue #8507).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_ConsoleErrorText_UsesTheControlTextColor()
        {
            // Arrange
            var expected = Helper.RunOnSTA(() => SystemColors.ControlTextColor);

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return ((System.Windows.Media.SolidColorBrush)dictionary["ConsoleErrorTextBrush"]).Color;
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws the performance graph grid as a frozen tiled
        /// <see cref="System.Windows.Media.DrawingBrush"/> using <see cref="SystemColors.ControlDarkBrush"/>, with one
        /// horizontal and one vertical line in each absolute 40 by 20 tile (issue #8847).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_GraphGridBrush_IsAFrozenDrawingBrushUsingControlDark()
        {
            // Arrange
            var expectedColor = Helper.RunOnSTA(() => SystemColors.ControlDarkColor);
            var expectedTile = new Rect(0, 0, 40, 20);
            var expectedLines = new[]
            {
                (Start: new Point(0, 20), End: new Point(40, 20)),
                (Start: new Point(40, 0), End: new Point(40, 20))
            };

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                var brush = Assert.IsType<System.Windows.Media.DrawingBrush>(dictionary["GraphGridBrush"]);
                var drawing = Assert.IsType<System.Windows.Media.GeometryDrawing>(brush.Drawing);
                var penBrush = Assert.IsType<System.Windows.Media.SolidColorBrush>(drawing.Pen.Brush);
                var geometry = Assert.IsType<System.Windows.Media.GeometryGroup>(drawing.Geometry);
                var lines = geometry.Children.OfType<System.Windows.Media.LineGeometry>()
                    .Select(line => (Start: line.StartPoint, End: line.EndPoint))
                    .ToArray();
                return (brush.IsFrozen, brush.TileMode, penBrush.Color, brush.Viewport, brush.ViewportUnits, brush.Stretch, Lines: lines);
            });

            // Assert
            Assert.True(actual.IsFrozen);
            Assert.Equal(System.Windows.Media.TileMode.Tile, actual.TileMode);
            Assert.Equal(expectedColor, actual.Color);
            Assert.Equal(expectedTile, actual.Viewport);
            Assert.Equal(System.Windows.Media.BrushMappingMode.Absolute, actual.ViewportUnits);
            Assert.Equal(System.Windows.Media.Stretch.None, actual.Stretch);
            Assert.Equal(expectedLines, actual.Lines);
        }

        /// <summary>
        /// Verifies that the light and dark palettes draw the performance graph grid as a tiled <c>DrawingBrush</c> with
        /// one horizontal and one vertical line, 1 unit thick, in each absolute 40 by 20 tile.
        /// </summary>
        /// <param name="fileName">The palette file name.</param>
        [Theory]
        [InlineData("ThemeLight.xaml")]
        [InlineData("ThemeDark.xaml")]
        public void Palette_GraphGridBrush_TilesOneHorizontalAndOneVerticalLine(string fileName)
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", fileName);
            var root = XDocument.Load(path).Root!;
            var ns = root.Name.Namespace;
            var grid = root.Elements(ns + "DrawingBrush")
                .Single(e => e.Attribute(Xaml + "Key")?.Value == "GraphGridBrush");

            // Act
            var pen = grid.Descendants(ns + "Pen").Single();
            var lines = grid.Descendants(ns + "LineGeometry")
                .Select(line => $"{line.Attribute("StartPoint")?.Value} to {line.Attribute("EndPoint")?.Value}")
                .OrderBy(line => line, StringComparer.Ordinal)
                .ToArray();

            // Assert
            Assert.Equal("0,0,40,20", grid.Attribute("Viewport")?.Value);
            Assert.Equal("Absolute", grid.Attribute("ViewportUnits")?.Value);
            Assert.Equal("Tile", grid.Attribute("TileMode")?.Value);
            Assert.Equal("None", grid.Attribute("Stretch")?.Value);
            Assert.Equal("{StaticResource GraphGridPenBrush}", pen.Attribute("Brush")?.Value);
            Assert.Equal("1", pen.Attribute("Thickness")?.Value);
            Assert.Equal(new[] { "0,20 to 40,20", "40,0 to 40,20" }, lines);
        }

        /// <summary>
        /// Verifies that the light palette defines the menu bar, tab header and progress bar surfaces of issue #8506,
        /// which the two other tests then require in the dark and high-contrast palettes too.
        /// </summary>
        /// <param name="key">The resource key the views reference.</param>
        [Theory]
        [InlineData("MenuBarBackgroundBrush")]
        [InlineData("TabItemBackgroundBrush")]
        [InlineData("TabItemBorderBrush")]
        [InlineData("ProgressTrackBackgroundBrush")]
        [InlineData("ProgressTrackBorderBrush")]
        public void ThemeLight_DefinesTheMenuTabAndProgressSurfaces(string key)
        {
            // Arrange
            const string fileName = "ThemeLight.xaml";

            // Act
            var keys = PaletteKeys(fileName);

            // Assert
            Assert.Contains(key, keys);
        }

        /// <summary>
        /// Verifies that hovering an unselected tab header changes its background in the light and dark palettes,
        /// because the hover brush differs from the tab header brush (issue #8512).
        /// </summary>
        /// <param name="fileName">The palette file name.</param>
        [Theory]
        [InlineData("ThemeLight.xaml")]
        [InlineData("ThemeDark.xaml")]
        public void Palette_TabItemHoverBackground_DiffersFromTabItemBackground(string fileName)
        {
            // Arrange
            System.Windows.Media.Color Read(string key) =>
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(PaletteBrushColor(fileName, key));
            var tabBackground = Read("TabItemBackgroundBrush");

            // Act
            var hoverBackground = Read("TabItemHoverBackgroundBrush");

            // Assert
            Assert.NotEqual(tabBackground, hoverBackground);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws a hovered tab header and a highlighted popup menu row with
        /// <see cref="SystemColors.HotTrackBrush"/> and their text with <see cref="SystemColors.HighlightTextBrush"/>,
        /// instead of the <see cref="SystemColors.ControlBrush"/> of an idle tab header (issues #8512 and #8909).
        /// </summary>
        /// <param name="background">The resource key of the hover background.</param>
        [Theory]
        [InlineData("TabItemHoverBackgroundBrush")]
        [InlineData("MenuItemHoverBackgroundBrush")]
        public void HighContrastDictionary_HoverBackground_UsesHotTrackWithHighlightText(string background)
        {
            // Arrange
            var expected = Helper.RunOnSTA(() => (SystemColors.HotTrackColor, SystemColors.HighlightTextColor));

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return (((System.Windows.Media.SolidColorBrush)dictionary[background]).Color,
                        ((System.Windows.Media.SolidColorBrush)dictionary["TabItemHoverForegroundBrush"]).Color);
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the idle, hovered and focused borders of the console filter box are each darker than the border
        /// that state had before issue #8613, as the maintainer asked there, and that they still differ clearly from the
        /// console toolbar and from each other. The idle border, blended over the box at the idle outline opacity, is a gray
        /// slightly darker than the hovered one instead of near black, and the focused border, which is 1px thick like the
        /// other two, is the darkest of the three (issue #8626).
        /// </summary>
        /// <param name="fileName">The palette file name.</param>
        [Theory]
        [InlineData("ThemeLight.xaml")]
        [InlineData("ThemeDark.xaml")]
        public void Palette_ConsoleFilterBorderStates_AreDarkerThanBeforeAndDistinct(string fileName)
        {
            // Arrange
            const double minimumStep = 1.3;
            const double maximumIdleToHoverStep = 1.6;
            const double minimumFocusToBoxStep = 1.1;
            System.Windows.Media.Color Read(string key) =>
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(PaletteBrushColor(fileName, key));
            var toolbar = Read("ConsoleToolbarBackgroundBrush");
            var box = Read("ConsoleInputBackgroundBrush");
            var idleBrush = Read("ConsoleInputBorderBrush");
            var hover = Read("ConsoleInputHoverBorderBrush");
            var focus = Read("ConsoleInputFocusBorderBrush");
            var previousIdleBrush = Read("ControlBorderBrush");
            var previousHover = Read("ConsoleMutedTextBrush");
            var previousFocus = Read("ConsoleTextBrush");
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", fileName);
            var idleOpacity = (double)XDocument.Load(path).Root!.Elements()
                .Single(e => e.Attribute(Xaml + "Key")?.Value == "ControlBorderIdleOpacity");

            // Act
            byte Blend(byte over, byte under) => (byte)Math.Round(over * idleOpacity + under * (1 - idleOpacity));
            System.Windows.Media.Color OverBox(System.Windows.Media.Color brush) => System.Windows.Media.Color.FromRgb(
                Blend(brush.R, box.R), Blend(brush.G, box.G), Blend(brush.B, box.B));
            var idle = OverBox(idleBrush);
            var previousIdle = OverBox(previousIdleBrush);
            var alphas = new[] { toolbar, box, idleBrush, hover, focus, previousIdleBrush, previousHover, previousFocus }
                .Select(color => color.A)
                .ToArray();

            // Assert: the luminance and blend calculations above read RGB only, so every input must be opaque
            Assert.All(alphas, alpha => Assert.Equal(byte.MaxValue, alpha));
            Assert.True(RelativeLuminance(idle) < RelativeLuminance(previousIdle));
            Assert.True(RelativeLuminance(hover) < RelativeLuminance(previousHover));
            Assert.True(RelativeLuminance(focus) < RelativeLuminance(previousFocus));
            Assert.True(RelativeLuminance(idle) < RelativeLuminance(hover));
            Assert.True(RelativeLuminance(focus) < RelativeLuminance(idle));
            Assert.True(ContrastRatio(idle, toolbar) >= minimumStep);
            Assert.True(ContrastRatio(idle, box) >= minimumStep);
            Assert.True(ContrastRatio(hover, box) >= minimumStep);
            Assert.True(ContrastRatio(focus, box) >= minimumFocusToBoxStep);
            Assert.InRange(ContrastRatio(hover, idle), minimumStep, maximumIdleToHoverStep);
            Assert.True(ContrastRatio(focus, idle) >= minimumStep);
            Assert.True(ContrastRatio(focus, hover) >= minimumStep);
            Assert.True(ContrastRatio(focus, toolbar) >= minimumStep);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws the idle, hovered and focused borders of the console filter box
        /// with <see cref="SystemColors.GrayTextBrush"/>, <see cref="SystemColors.HotTrackBrush"/> and
        /// <see cref="SystemColors.WindowTextBrush"/>, three system text colors every contrast theme keeps legible on the
        /// <see cref="SystemColors.WindowBrush"/> background of the box (issue #8613).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_ConsoleFilterBorderStates_UseSystemTextColors()
        {
            // Arrange
            var expected = Helper.RunOnSTA(() =>
                (SystemColors.WindowColor, SystemColors.GrayTextColor, SystemColors.HotTrackColor, SystemColors.WindowTextColor));

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return (((System.Windows.Media.SolidColorBrush)dictionary["ConsoleInputBackgroundBrush"]).Color,
                        ((System.Windows.Media.SolidColorBrush)dictionary["ConsoleInputBorderBrush"]).Color,
                        ((System.Windows.Media.SolidColorBrush)dictionary["ConsoleInputHoverBorderBrush"]).Color,
                        ((System.Windows.Media.SolidColorBrush)dictionary["ConsoleInputFocusBorderBrush"]).Color);
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the high-contrast colors of a running, stopped, cyclic and unavailable dependency are four different
        /// colors that stay legible on the window color of every contrast theme of Windows. The cycle and unavailable colors
        /// also draw the service name at 0.8 opacity, so they must stay legible there too. Running and stopped share the gear
        /// glyph, so they must also differ in brightness (issue #8616).
        /// </summary>
        /// <param name="theme">The name of the contrast theme.</param>
        /// <param name="windowColor">The window color of that theme.</param>
        [Theory]
        [InlineData("Aquatic", "#202020")]
        [InlineData("Desert", "#FFFAEF")]
        [InlineData("Dusk", "#2D3236")]
        [InlineData("Night Sky", "#000000")]
        public void HighContrastStatusColors_AreLegibleAndDistinct(string theme, string windowColor)
        {
            // Arrange
            const double minimumTextContrast = 4.5;
            const double minimumGearStep = 1.5;
            const double serviceNameOpacity = 0.8;
            var background = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(windowColor);
            byte Blend(byte over, byte under) => (byte)Math.Round(over * serviceNameOpacity + under * (1 - serviceNameOpacity));
            System.Windows.Media.Color ServiceName(System.Windows.Media.Color color) => System.Windows.Media.Color.FromRgb(
                Blend(color.R, background.R), Blend(color.G, background.G), Blend(color.B, background.B));

            // Act
            var (running, stopped, cycle, unavailable) = ThemeManager.GetHighContrastStatusColors(background);

            // Assert
            Assert.Equal(4, new[] { running, stopped, cycle, unavailable }.Distinct().Count());
            Assert.All(
                new[] { running, stopped, cycle, unavailable, ServiceName(cycle), ServiceName(unavailable) },
                color => Assert.True(ContrastRatio(color, background) >= minimumTextContrast, $"{color} is not legible in {theme}."));
            Assert.True(ContrastRatio(running, stopped) >= minimumGearStep);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws the four dependency statuses with the status colors for its own
        /// panel background, instead of one system text color (issue #8616).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_DependencyStatusBrushes_UseTheStatusColorsForThePanelBackground()
        {
            // Arrange
            var panelBackground = Helper.RunOnSTA(() => SystemColors.WindowColor);
            var expected = ThemeManager.GetHighContrastStatusColors(panelBackground);

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                System.Windows.Media.Color Read(string key) => ((System.Windows.Media.SolidColorBrush)dictionary[key]).Color;
                return (Panel: Read("PanelBackgroundBrush"),
                        Status: (Read("DependencyRunningBrush"), Read("DependencyStoppedBrush"), Read("DependencyCycleBrush"), Read("DependencyUnavailableBrush")));
            });

            // Assert
            Assert.Equal(panelBackground, actual.Panel);
            Assert.Equal(expected, actual.Status);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws a selected dependency with the highlight color and its highlight
        /// text color, the pair every contrast theme keeps legible (issue #8616).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_SelectedDependency_UsesTheHighlightPair()
        {
            // Arrange
            var expected = Helper.RunOnSTA(() => (SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HighlightTextColor));

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return ((System.Windows.Media.Color)dictionary["SelectionHighlightColor"],
                        (System.Windows.Media.Color)dictionary["SelectionHighlightTextColor"],
                        ((System.Windows.Media.SolidColorBrush)dictionary["SelectionHighlightTextBrush"]).Color);
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that the light and dark palettes keep their green, red and orange dependency status colors (issue #8616).
        /// </summary>
        /// <param name="fileName">The palette file name.</param>
        /// <param name="running">The expected color of a running dependency.</param>
        /// <param name="stopped">The expected color of a stopped dependency.</param>
        /// <param name="cycle">The expected color of a cyclic dependency.</param>
        /// <param name="unavailable">The expected color of an unavailable dependency.</param>
        [Theory]
        [InlineData("ThemeLight.xaml", "#2ECC71", "#E74C3C", "#F39C12", "#E67E22")]
        [InlineData("ThemeDark.xaml", "#56D68B", "#FF6B6B", "#F7B84B", "#F09A4A")]
        public void Palette_DependencyStatusBrushes_KeepTheirColors(string fileName, string running, string stopped, string cycle, string unavailable)
        {
            // Arrange
            var keys = new[] { "DependencyRunningBrush", "DependencyStoppedBrush", "DependencyCycleBrush", "DependencyUnavailableBrush" };

            // Act
            var colors = keys.Select(key => PaletteBrushColor(fileName, key)).ToArray();

            // Assert
            Assert.Equal(new[] { running, stopped, cycle, unavailable }, colors);
        }

        /// <summary>
        /// Verifies that the toolbar pill button idle, hover and pressed brushes are distinct in the light and dark palettes.
        /// </summary>
        /// <param name="fileName">The palette file name.</param>
        [Theory]
        [InlineData("ThemeLight.xaml")]
        [InlineData("ThemeDark.xaml")]
        public void Palette_ToolbarPillBrushes_AreDistinct(string fileName)
        {
            // Arrange
            System.Windows.Media.Color Read(string key) =>
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(PaletteBrushColor(fileName, key));
            var background = Read("ToolbarPillBackgroundBrush");

            // Act
            var hover = Read("ToolbarPillHoverBrush");
            var pressed = Read("ToolbarPillPressedBrush");

            // Assert
            Assert.NotEqual(background, hover);
            Assert.NotEqual(background, pressed);
            Assert.NotEqual(hover, pressed);
        }
    }
}
