using Servy.Testing;
using Servy.UI.Controls;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Servy.UI.UnitTests.Controls
{
    public class DataGridFocusBehaviorTests
    {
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
        public void PreviewKeyDown_NonNavigationKey_DoesNotSetShowKeyboardFocusCue(Key key)
        {
            Helper.RunOnSTA(() =>
            {
                var grid = new DataGrid();
                DataGridFocusBehavior.SetTrackKeyboardFocus(grid, true);

                RaisePreviewKeyDown(grid, key);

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
