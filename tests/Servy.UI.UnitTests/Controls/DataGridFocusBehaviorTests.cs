using Servy.Core.Config;
using Servy.Testing;
using Servy.UI.Controls;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Controls
{
    public class DataGridFocusBehaviorTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Style</c>, <c>MultiTrigger</c> and <c>Condition</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// The pack URI both <c>App.xaml</c> files use to merge the shared styles.
        /// </summary>
        private static readonly Uri SharedStylesUri = new("pack://application:,,,/Servy.UI;component/Theming/SharedStyles.xaml");

        [Fact]
        public void AttachedProperties_DefaultToFalse()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();

                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
                Assert.False(DataGridFocusBehavior.GetTrackKeyboardFocus(grid));
            });
        }

        [Fact]
        public void ShowKeyboardFocusCue_GetAndSet_RoundTrips()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();

                DataGridFocusBehavior.SetShowKeyboardFocusCue(grid, true);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                DataGridFocusBehavior.SetShowKeyboardFocusCue(grid, false);
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Fact]
        public void ShowKeyboardFocusCue_InheritsToChildElement()
        {
            Helper.RunOnSTA(() =>
            {
                var border = new Border();
                var host = new ContentControl { Content = border };
                DataGridFocusBehavior.SetShowKeyboardFocusCue(host, true);

                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(border));

                DataGridFocusBehavior.SetShowKeyboardFocusCue(host, false);
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(border));
            });
        }

        [Fact]
        public void TrackKeyboardFocus_OnNonDataGrid_DoesNotThrow()
        {
            Helper.RunOnSTA(() =>
            {
                var border = new Border();

                var ex = Record.Exception(() => DataGridFocusBehavior.SetTrackKeyboardFocus(border, true));

                Assert.Null(ex);
                Assert.True(DataGridFocusBehavior.GetTrackKeyboardFocus(border));
            });
        }

        [Theory]
        [InlineData(Key.Tab)]
        [InlineData(Key.Up)]
        [InlineData(Key.Down)]
        [InlineData(Key.Left)]
        [InlineData(Key.Right)]
        [InlineData(Key.Home)]
        [InlineData(Key.End)]
        [InlineData(Key.PageUp)]
        [InlineData(Key.PageDown)]
        public void PreviewKeyDown_NavigationKey_SetsShowKeyboardFocusCueTrue(Key key)
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);

                RaisePreviewKeyDown(grid, key);

                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Theory]
        [InlineData(Key.LeftCtrl)]
        [InlineData(Key.RightCtrl)]
        [InlineData(Key.LeftShift)]
        [InlineData(Key.RightShift)]
        [InlineData(Key.LeftAlt)]
        [InlineData(Key.RightAlt)]
        [InlineData(Key.Space)]
        [InlineData(Key.Enter)]
        [InlineData(Key.A)]
        [InlineData(Key.Escape)]
        [InlineData(Key.System)]
        public void PreviewKeyDown_NonNavigationKey_DoesNotSetShowKeyboardFocusCue(Key key)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);

                // Act
                RaisePreviewKeyDown(grid, key);

                // Assert
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Fact]
        public void PreviewKeyDown_Escape_ClearsShowKeyboardFocusCue()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);
                RaisePreviewKeyDown(grid, Key.Tab);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                // Act
                RaisePreviewKeyDown(grid, Key.Escape);

                // Assert
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Fact]
        public void PreviewMouseDown_ClearsShowKeyboardFocusCue()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);
                RaisePreviewKeyDown(grid, Key.Tab);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                RaisePreviewMouseDown(grid, MouseButton.Left);

                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        /// <summary>
        /// Verifies that a right or middle button press clears the cue too, not only the left button, so opening the
        /// context menu of a row with the mouse does not leave the keyboard cue on the focused cell.
        /// </summary>
        /// <param name="button">The pressed mouse button.</param>
        [Theory]
        [InlineData(MouseButton.Right)]
        [InlineData(MouseButton.Middle)]
        public void PreviewMouseDown_NonLeftButton_ClearsShowKeyboardFocusCue(MouseButton button)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);
                RaisePreviewKeyDown(grid, Key.Down);

                // Act
                RaisePreviewMouseDown(grid, button);

                // Assert
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        /// <summary>
        /// Verifies that the implicit <see cref="DataGrid"/> style of <c>SharedStyles.xaml</c>, loaded from its pack URI,
        /// turns tracking on and so subscribes the key handler, which also proves that the same-assembly
        /// <c>xmlns:controls="clr-namespace:Servy.UI.Controls"</c> declaration resolves when the dictionary loads.
        /// </summary>
        [Fact]
        public void SharedStyles_ImplicitDataGridStyle_EnablesTracking()
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var styles = new ResourceDictionary { Source = SharedStylesUri };
                var grid = new DataGrid { Style = (Style)styles[typeof(DataGrid)] };

                // Act
                RaisePreviewKeyDown(grid, Key.Tab);

                // Assert
                Assert.True(DataGridFocusBehavior.GetTrackKeyboardFocus(grid));
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            }, createApp: true);
        }

        /// <summary>
        /// Verifies that the grid style of the Manager <c>App.xaml</c> is based on the implicit <see cref="DataGrid"/>
        /// style and that all three grids under <c>Views</c> use it. Without either link no Manager grid would track the
        /// keyboard and the focused cell would show no focus cue.
        /// </summary>
        [Fact]
        public void ManagerGrids_UseAStyleBasedOnTheImplicitDataGridStyle()
        {
            // Arrange
            var manager = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager");
            var gridStyle = XDocument.Load(Path.Combine(manager, "App.xaml"))
                .Descendants(Presentation + "Style")
                .Single(style => style.Attribute(Xaml + "Key")?.Value == "DataGridSelectionColorsStyle");

            // Act
            var basedOn = gridStyle.Attribute("BasedOn")?.Value;
            var gridStyles = Directory.GetFiles(Path.Combine(manager, "Views"), "*.xaml", SearchOption.AllDirectories)
                .SelectMany(path => XDocument.Load(path).Descendants(Presentation + "DataGrid"))
                .Select(grid => grid.Attribute("Style")?.Value)
                .ToArray();

            // Assert
            Assert.Equal("{StaticResource {x:Type DataGrid}}", basedOn);
            Assert.Equal(3, gridStyles.Length);
            Assert.All(gridStyles, style => Assert.Equal("{StaticResource DataGridSelectionColorsStyle}", style));
        }

        /// <summary>
        /// Verifies the two focus-cue triggers of the shared <see cref="DataGridCell"/> template: both need keyboard focus
        /// within the cell and the cue, the unselected one uses <c>SecondaryTextBrush</c>, and the selected one uses
        /// <c>OnAccentTextBrush</c> and comes after it, because the later of two matching triggers wins.
        /// </summary>
        [Fact]
        public void SharedStyles_DataGridCellFocusTriggers_SelectedTriggerComesLast()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.UI", "Theming", "SharedStyles.xaml");
            var cellStyle = XDocument.Load(path)
                .Descendants(Presentation + "Style")
                .Single(style => style.Attribute(Xaml + "Key") == null && style.Attribute("TargetType")?.Value == "DataGridCell");

            // Act
            var triggers = cellStyle.Descendants(Presentation + "MultiTrigger")
                .Select(trigger => (
                    Conditions: trigger.Descendants(Presentation + "Condition")
                        .Select(condition => $"{condition.Attribute("Property")?.Value}={condition.Attribute("Value")?.Value}")
                        .OrderBy(condition => condition, StringComparer.Ordinal)
                        .ToArray(),
                    Setter: trigger.Elements(Presentation + "Setter")
                        .Select(setter => $"{setter.Attribute("TargetName")?.Value}.{setter.Attribute("Property")?.Value}={setter.Attribute("Value")?.Value}")
                        .Single()))
                .ToArray();

            // Assert
            Assert.Equal(2, triggers.Length);
            Assert.Equal(
                new[] { "IsKeyboardFocusWithin=True", "controls:DataGridFocusBehavior.ShowKeyboardFocusCue=True" },
                triggers[0].Conditions);
            Assert.Equal("FocusBorder.Stroke={DynamicResource SecondaryTextBrush}", triggers[0].Setter);
            Assert.Equal(
                new[] { "IsKeyboardFocusWithin=True", "IsSelected=True", "controls:DataGridFocusBehavior.ShowKeyboardFocusCue=True" },
                triggers[1].Conditions);
            Assert.Equal("FocusBorder.Stroke={DynamicResource OnAccentTextBrush}", triggers[1].Setter);
        }

        [Fact]
        public void CtrlKey_AfterMouseDown_DoesNotReenableShowKeyboardFocusCue()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);

                RaisePreviewKeyDown(grid, Key.Tab);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                RaisePreviewKeyDown(grid, Key.LeftCtrl);
                RaisePreviewMouseDown(grid, MouseButton.Left);
                RaisePreviewKeyDown(grid, Key.LeftCtrl); // simulates key repeat while held

                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Fact]
        public void TrackKeyboardFocus_SetToFalse_UnsubscribesHandlers()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, false);

                RaisePreviewKeyDown(grid, Key.Tab);
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                DataGridFocusBehavior.SetShowKeyboardFocusCue(grid, true);
                RaisePreviewMouseDown(grid, MouseButton.Left);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        [Fact]
        public void TrackKeyboardFocus_ToggleOffAndOn_ResubscribesCleanly()
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, false);
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);

                RaisePreviewKeyDown(grid, Key.Down);
                Assert.True(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));

                RaisePreviewMouseDown(grid, MouseButton.Left);
                Assert.False(DataGridFocusBehavior.GetShowKeyboardFocusCue(grid));
            });
        }

        private static void RaisePreviewKeyDown(UIElement target, Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, new TestPresentationSource(), 0, key)
            {
                RoutedEvent = UIElement.PreviewKeyDownEvent,
                Source = target
            };
            target.RaiseEvent(args);
        }

        private static void RaisePreviewMouseDown(UIElement target, MouseButton button)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button)
            {
                RoutedEvent = UIElement.PreviewMouseDownEvent,
                Source = target
            };
            target.RaiseEvent(args);
        }

        private sealed class TestPresentationSource : PresentationSource
        {
            private Visual? _rootVisual;

            public override Visual? RootVisual
            {
                get => _rootVisual;
                set => _rootVisual = value;
            }

            public override bool IsDisposed => false;

            protected override CompositionTarget GetCompositionTargetCore() => null!;
        }
    }
}
