using Servy.Core.Services;
using Servy.Manager.Views;
using Servy.Testing;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Xunit;
using GlyphPath = System.Windows.Shapes.Path;
using Helper = Servy.Testing.Helper;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the dependency tree draws running, stopped, cyclic and unavailable dependencies in distinct colors, which
    /// are darker in Windows High Contrast, where they must be legible on the white tree panel (issue #8616). The view is
    /// laid out without a window, on the thread of the shared test <see cref="Application"/>.
    /// </summary>
    [Collection(AmbientTestCollection.Name)]
    public class DependencyStatusBrushesTests
    {
        /// <summary>
        /// The size the view is laid out at.
        /// </summary>
        private static readonly Size ViewSize = new Size(1000, 600);

        /// <summary>
        /// The status colors outside High Contrast, in the order of <see cref="StatusColors"/>.
        /// </summary>
        private static readonly Color[] NormalColors = new[] { "#2ECC71", "#E74C3C", "#F39C12", "#E67E22" }
            .Select(color => (Color)ColorConverter.ConvertFromString(color))
            .ToArray();

        /// <summary>
        /// Builds a laid-out <see cref="DependenciesView"/> with a running, a stopped, a cyclic and an unavailable root
        /// dependency on the thread of the shared test application, raises its <c>Loaded</c> event and runs
        /// <paramref name="test"/> on it there. The keyed resources the view takes from the Servy Manager <c>App.xaml</c>
        /// are replaced by placeholders for the duration of the call.
        /// </summary>
        /// <param name="highContrast">Reports whether Windows High Contrast is on.</param>
        /// <param name="test">The test body.</param>
        private static void OnDependenciesView(Func<bool> highContrast, Action<DependenciesView> test)
        {
            var app = Helper.EnsureApplication();
            app.Dispatcher.Invoke(() =>
            {
                var resources = new ResourceDictionary
                {
                    { "ToolbarPillButtonStyle", new Style(typeof(Button)) },
                    { "DataGridSelectionColorsStyle", new Style(typeof(DataGrid)) },
                    { "TreeViewItemSelectionColorsStyle", new Style(typeof(TreeViewItem)) },
                    { "ToolbarFocusVisualStyle", new Style(typeof(Control)) },
                    { "AccentBrush", Brushes.Black },
                    { "RowHoverBrush", Brushes.LightGray },
                };
                var originalReader = TestReflection.GetFieldStatic<Func<bool>>(typeof(DependenciesView), "_highContrastReader");
                app.Resources.MergedDictionaries.Add(resources);
                TestReflection.SetFieldStatic(typeof(DependenciesView), "_highContrastReader", highContrast);
                try
                {
                    var view = new DependenciesView
                    {
                        DataContext = new
                        {
                            DependencyTree = new[]
                            {
                                new ServiceDependencyNode("running", "Running", isRunning: true),
                                new ServiceDependencyNode("stopped", "Stopped"),
                                new ServiceDependencyNode("cyclic", "Cyclic", isCyclic: true),
                                new ServiceDependencyNode("unavailable", "Unavailable", isUnavailable: true),
                            },
                        },
                    };
                    view.Measure(ViewSize);
                    view.Arrange(new Rect(ViewSize));
                    view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                    try
                    {
                        Settle(view);
                        test(view);
                    }
                    finally
                    {
                        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                    }
                }
                finally
                {
                    TestReflection.SetFieldStatic(typeof(DependenciesView), "_highContrastReader", originalReader);
                    app.Resources.MergedDictionaries.Remove(resources);
                }
            });
        }

        /// <summary>
        /// Completes the pending layout of the view and the dispatcher work it queued, including the resulting layout.
        /// </summary>
        /// <param name="view">The view.</param>
        private static void Settle(DependenciesView view)
        {
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            view.UpdateLayout();
        }

        /// <summary>
        /// Returns the descendants of a type in the visual tree of an element.
        /// </summary>
        /// <typeparam name="T">The type to look for.</typeparam>
        /// <param name="parent">The element to search below.</param>
        /// <returns>The descendants, in visual tree order.</returns>
        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                {
                    yield return match;
                }

                foreach (var descendant in Descendants<T>(child))
                {
                    yield return descendant;
                }
            }
        }

        /// <summary>
        /// Returns the tree items of the running, stopped, cyclic and unavailable dependency, in that order.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The four tree items.</returns>
        private static TreeViewItem[] TreeItems(DependenciesView view)
        {
            var items = Descendants<TreeViewItem>(view.DependencyTreePanel).ToArray();
            Assert.Equal(4, items.Length);
            return items;
        }

        /// <summary>
        /// Returns the color of the one status glyph a tree item shows, leaving out the expander arrow of its template.
        /// </summary>
        /// <param name="item">The tree item.</param>
        /// <returns>The fill color of the glyph.</returns>
        private static Color GlyphColor(TreeViewItem item)
        {
            var glyph = Descendants<GlyphPath>(item).Single(path => path.Parent is StackPanel && path.Visibility == Visibility.Visible);
            return ((SolidColorBrush)glyph.Fill).Color;
        }

        /// <summary>
        /// Returns the colors of the display name and the service name of a tree item.
        /// </summary>
        /// <param name="item">The tree item.</param>
        /// <returns>The two text colors.</returns>
        private static Color[] TextColors(TreeViewItem item)
        {
            return Descendants<TextBlock>(item)
                .Where(text => text.Parent is StackPanel)
                .Select(text => ((SolidColorBrush)text.Foreground).Color)
                .ToArray();
        }

        /// <summary>
        /// Returns the glyph colors of the running, stopped, cyclic and unavailable dependency, in that order.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>The four colors.</returns>
        private static Color[] StatusColors(DependenciesView view)
        {
            return TreeItems(view).Select(GlyphColor).ToArray();
        }

        /// <summary>
        /// Returns the relative luminance of a color as WCAG 2.x defines it.
        /// </summary>
        /// <param name="color">The opaque color.</param>
        /// <returns>The luminance, from 0 for black to 1 for white.</returns>
        private static double RelativeLuminance(Color color)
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
        private static double ContrastRatio(Color first, Color second)
        {
            var luminances = new[] { RelativeLuminance(first), RelativeLuminance(second) };
            return (luminances.Max() + 0.05) / (luminances.Min() + 0.05);
        }

        /// <summary>
        /// Verifies that outside High Contrast the tree keeps its green, red and orange status colors.
        /// </summary>
        [Fact]
        public void Loaded_WithoutHighContrast_KeepsTheStatusColors()
        {
            OnDependenciesView(() => false, view =>
            {
                // Arrange
                var expected = NormalColors;

                // Act
                var actual = StatusColors(view);

                // Assert
                Assert.Equal(expected, actual);
            });
        }

        /// <summary>
        /// Verifies that in High Contrast the four statuses have four different colors that are legible on the tree panel,
        /// also as the color of the service name, which is drawn at 0.8 opacity. Running and stopped share the gear glyph,
        /// so they must also differ in brightness.
        /// </summary>
        [Fact]
        public void Loaded_InHighContrast_DrawsLegibleAndDistinctStatusColors()
        {
            OnDependenciesView(() => true, view =>
            {
                // Arrange
                const double minimumTextContrast = 4.5;
                const double minimumGearStep = 1.5;
                const double serviceNameOpacity = 0.8;
                var panel = ((SolidColorBrush)view.DependencyTreePanel.Background).Color;
                byte Blend(byte over, byte under) => (byte)Math.Round(over * serviceNameOpacity + under * (1 - serviceNameOpacity));
                Color ServiceName(Color color) => Color.FromRgb(Blend(color.R, panel.R), Blend(color.G, panel.G), Blend(color.B, panel.B));

                // Act
                var colors = StatusColors(view);
                var cycleText = TextColors(TreeItems(view)[2]);
                var unavailableText = TextColors(TreeItems(view)[3]);

                // Assert
                Assert.Equal(4, colors.Distinct().Count());
                Assert.All(colors, color => Assert.True(ContrastRatio(color, panel) >= minimumTextContrast));
                Assert.True(ContrastRatio(colors[0], colors[1]) >= minimumGearStep);
                Assert.Equal(new[] { colors[2], colors[2] }, cycleText);
                Assert.Equal(new[] { colors[3], colors[3] }, unavailableText);
                Assert.True(ContrastRatio(ServiceName(colors[2]), panel) >= minimumTextContrast);
                Assert.True(ContrastRatio(ServiceName(colors[3]), panel) >= minimumTextContrast);
            });
        }

        /// <summary>
        /// Verifies that switching High Contrast on and off while the view is loaded changes the colors of the tree items
        /// that are already shown, and that a change of another system parameter does not.
        /// </summary>
        [Fact]
        public void SystemParametersChanged_HighContrast_SwitchesTheStatusColors()
        {
            var highContrast = false;
            OnDependenciesView(() => highContrast, view =>
            {
                // Arrange
                void Raise(string propertyName)
                {
                    TestReflection.InvokeNonPublic(view, "OnSystemParametersChanged", null, new PropertyChangedEventArgs(propertyName));
                    Settle(view);
                }

                // Act
                highContrast = true;
                Raise(nameof(SystemParameters.WorkArea));
                var afterOtherChange = StatusColors(view);
                Raise(nameof(SystemParameters.HighContrast));
                var switchedOn = StatusColors(view);
                highContrast = false;
                Raise(nameof(SystemParameters.HighContrast));
                var switchedOff = StatusColors(view);

                // Assert
                Assert.Equal(NormalColors, afterOtherChange);
                Assert.Empty(NormalColors.Intersect(switchedOn));
                Assert.Equal(NormalColors, switchedOff);
            });
        }

        /// <summary>
        /// Verifies that the glyph and the text of a selected dependency are white, with and without High Contrast, so they
        /// stay legible on the selection color whatever the status is.
        /// </summary>
        /// <param name="highContrast">Whether Windows High Contrast is on.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SelectedItem_IsDrawnInWhite(bool highContrast)
        {
            OnDependenciesView(() => highContrast, view =>
            {
                // Arrange
                var items = TreeItems(view);

                // Act
                var colors = new List<Color>();
                foreach (var item in items)
                {
                    item.IsSelected = true;
                    Settle(view);
                    colors.Add(GlyphColor(item));
                    colors.AddRange(TextColors(item));
                }

                // Assert
                Assert.Equal(Enumerable.Repeat(Colors.White, items.Length * 3), colors);
            });
        }
    }
}
