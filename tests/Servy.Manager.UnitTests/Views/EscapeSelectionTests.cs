using Servy.Core.Config;
using Servy.Manager.Views;
using Servy.Testing;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that Esc clears the selection of the services and logs grids and the dependencies tree view.
    /// </summary>
    public class EscapeSelectionTests
    {
        /// <summary>
        /// A presentation source without a window, which <see cref="KeyEventArgs"/> requires.
        /// </summary>
        private sealed class TestPresentationSource : PresentationSource
        {
            public override Visual RootVisual { get; set; }

            public override bool IsDisposed => false;

            protected override CompositionTarget GetCompositionTargetCore() => null;
        }

        /// <summary>
        /// Calls the key handler a view attaches to its grid. The handler uses only its arguments, so the view is created
        /// without running its constructor, which needs the resources of the application.
        /// </summary>
        /// <param name="viewType">The view that declares the handler.</param>
        /// <param name="grid">The grid that receives the key.</param>
        /// <param name="key">The key.</param>
        /// <returns>Whether the handler marked the event as handled.</returns>
        private static bool PressKey(Type viewType, DataGrid grid, Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, new TestPresentationSource(), 0, key)
            {
                RoutedEvent = UIElement.KeyDownEvent,
                Source = grid,
            };
            TestReflection.InvokeNonPublic(FormatterServices.GetUninitializedObject(viewType), "DataGrid_KeyDown", grid, args);
            return args.Handled;
        }

        /// <summary>
        /// Calls the key handler <see cref="DependenciesView"/> attaches to its dependency tree view. The view is created
        /// without running its constructor, and its <c>DependencyTreeView</c> field is assigned to the supplied tree.
        /// </summary>
        /// <param name="treeView">The tree view that receives the key.</param>
        /// <param name="source">The presentation source hosting <paramref name="treeView"/>.</param>
        /// <param name="key">The key.</param>
        /// <returns>Whether the handler marked the event as handled.</returns>
        private static bool PressTreeKey(TreeView treeView, PresentationSource source, Key key)
        {
            var view = FormatterServices.GetUninitializedObject(typeof(DependenciesView));
            TestReflection.SetField(view, "DependencyTreeView", treeView);

            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = UIElement.KeyDownEvent,
                Source = treeView,
            };
            TestReflection.InvokeNonPublic(view, "DependencyTreeView_KeyDown", treeView, args);
            return args.Handled;
        }

        /// <summary>
        /// Verifies that Esc clears the selection and is handled only when a row is selected, and that another key keeps it.
        /// </summary>
        [Theory]
        [InlineData(typeof(MainWindow), Key.Escape, true, true, 0)]
        [InlineData(typeof(MainWindow), Key.Escape, false, false, 0)]
        [InlineData(typeof(MainWindow), Key.Enter, true, false, 1)]
        [InlineData(typeof(LogsView), Key.Escape, true, true, 0)]
        [InlineData(typeof(LogsView), Key.Escape, false, false, 0)]
        [InlineData(typeof(LogsView), Key.Enter, true, false, 1)]
        public void DataGridKeyDown_OnlyEscapeClearsTheSelection(Type viewType, Key key, bool selectRow, bool expectedHandled, int expectedSelected)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var grid = new DataGrid { ItemsSource = new[] { "A", "B" } };
                if (selectRow)
                {
                    grid.SelectedItem = "A";
                }

                // Act
                var handled = PressKey(viewType, grid, key);

                // Assert
                Assert.Equal(expectedHandled, handled);
                Assert.Equal(expectedSelected, grid.SelectedItems.Count);
            });
        }

        /// <summary>
        /// Verifies that the XAML of both grids attaches the handler.
        /// </summary>
        [Theory]
        [InlineData("MainWindow.xaml", "ServicesDataGrid")]
        [InlineData("LogsView.xaml", "LogsDataGrid")]
        public void Grid_AttachesTheKeyHandler(string file, string gridName)
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", file);
            var view = XDocument.Load(path).Root;
            var name = view.GetNamespaceOfPrefix("x") + "Name";

            // Act
            var grid = view.Descendants(view.GetDefaultNamespace() + "DataGrid").Single(element => (string)element.Attribute(name) == gridName);

            // Assert
            Assert.Equal("DataGrid_KeyDown", (string)grid.Attribute("KeyDown"));
        }

        /// <summary>
        /// Verifies that Esc clears the selection and is handled only when a focused tree view item is selected,
        /// and that another key keeps it.
        /// </summary>
        /// <param name="key">The key to press.</param>
        /// <param name="selectItem">Whether the focused tree view item is selected before pressing the key.</param>
        /// <param name="expectedHandled">Whether the handler is expected to mark the event as handled.</param>
        /// <param name="expectedSelected">Whether the tree view item is expected to remain selected afterward.</param>
        [Theory]
        [InlineData(Key.Escape, true, true, false)]
        [InlineData(Key.Escape, false, false, false)]
        [InlineData(Key.Enter, true, false, true)]
        public void DependencyTreeViewKeyDown_OnlyEscapeClearsTheSelection(Key key, bool selectItem, bool expectedHandled, bool expectedSelected)
        {
            Helper.RunOnSTA(() =>
            {
                // Arrange
                var item = new TreeViewItem { Header = "NodeA" };
                var treeView = new TreeView();
                treeView.Items.Add(item);

                using (var source = new HwndSource(new HwndSourceParameters("EscapeSelectionTestHost") { Width = 100, Height = 100 })
                {
                    RootVisual = treeView,
                })
                {
                    treeView.UpdateLayout();
                    item.Focus();
                    Keyboard.Focus(item);
                    item.IsSelected = selectItem;

                    // Act
                    var handled = PressTreeKey(treeView, source, key);

                    // Assert
                    Assert.Equal(expectedHandled, handled);
                    Assert.Equal(expectedSelected, item.IsSelected);
                }
            });
        }

        /// <summary>
        /// Verifies that the XAML of the dependencies tree view attaches the key handler.
        /// </summary>
        [Fact]
        public void DependencyTreeView_AttachesTheKeyHandler()
        {
            // Arrange
            var path = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views", "DependenciesView.xaml");
            var view = XDocument.Load(path).Root;
            var name = view.GetNamespaceOfPrefix("x") + "Name";

            // Act
            var treeView = view.Descendants(view.GetDefaultNamespace() + "TreeView")
                .Single(element => (string)element.Attribute(name) == "DependencyTreeView");

            // Assert
            Assert.Equal("DependencyTreeView_KeyDown", (string)treeView.Attribute("KeyDown"));
        }
    }
}
