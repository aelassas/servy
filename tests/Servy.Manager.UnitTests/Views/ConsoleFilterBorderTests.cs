using Servy.Core.Config;
using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the console filter box of Servy Manager draws its idle, hovered and focused border with three different
    /// dynamic brushes of the Servy Manager <c>App.xaml</c>, and that those borders are dark, as the maintainer asked, and
    /// distinct from the box and from each other (issue #8613).
    /// </summary>
    public class ConsoleFilterBorderTests
    {
        /// <summary>
        /// The WPF presentation namespace.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> and <c>x:Name</c> attributes.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// Loads a XAML file of the Servy Manager project.
        /// </summary>
        /// <param name="relativePath">The path under <c>src/Servy.Manager</c>, one segment per element.</param>
        /// <returns>The parsed document.</returns>
        private static XDocument LoadXaml(params string[] relativePath)
        {
            var root = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager");
            return XDocument.Load(Path.Combine(new[] { root }.Concat(relativePath).ToArray()));
        }

        /// <summary>
        /// Returns the console filter box of the console view.
        /// </summary>
        /// <returns>The <c>TextBox</c> element.</returns>
        private static XElement LoadFilterBox()
        {
            return LoadXaml("Views", "ConsoleView.xaml")
                .Descendants(Presentation + "TextBox")
                .Single(textBox => textBox.Attribute(Xaml + "Name")?.Value == "ConsoleFilterTextBox");
        }

        /// <summary>
        /// Returns the value a trigger of the filter box template sets on the border.
        /// </summary>
        /// <param name="filterBox">The filter box element.</param>
        /// <param name="triggerProperty">The property the trigger watches for <c>True</c>.</param>
        /// <param name="property">The border property the setter changes.</param>
        /// <returns>The setter value.</returns>
        private static string TriggerValue(XElement filterBox, string triggerProperty, string property)
        {
            return filterBox.Descendants(Presentation + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == triggerProperty && trigger.Attribute("Value")?.Value == "True")
                .Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("TargetName")?.Value == "RootBorder" && setter.Attribute("Property")?.Value == property)
                .Attribute("Value")?.Value;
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
        /// Verifies that every border state takes its own brush through <c>DynamicResource</c>, that the focused border is
        /// as thin as the idle one (issue #8626), and that the focus trigger comes after the hover trigger, so a focused box
        /// keeps its focus border while it is hovered.
        /// </summary>
        [Fact]
        public void BorderStates_UseDistinctDynamicBrushes()
        {
            // Arrange
            var filterBox = LoadFilterBox();

            // Act
            var idleBrush = filterBox.Attribute("BorderBrush")?.Value;
            var idleThickness = filterBox.Attribute("BorderThickness")?.Value;
            var hoverBrush = TriggerValue(filterBox, "IsMouseOver", "BorderBrush");
            var focusBrush = TriggerValue(filterBox, "IsKeyboardFocused", "BorderBrush");
            var focusThickness = TriggerValue(filterBox, "IsKeyboardFocused", "BorderThickness");
            var triggerOrder = filterBox.Descendants(Presentation + "Trigger")
                .Select(trigger => trigger.Attribute("Property")?.Value)
                .ToArray();

            // Assert
            Assert.Equal("{DynamicResource ConsoleInputBorderBrush}", idleBrush);
            Assert.Equal("{DynamicResource ConsoleInputHoverBorderBrush}", hoverBrush);
            Assert.Equal("{DynamicResource ConsoleInputFocusBorderBrush}", focusBrush);
            Assert.Equal("1", idleThickness);
            Assert.Equal("1", focusThickness);
            Assert.Equal(new[] { "IsMouseOver", "IsKeyboardFocused" }, triggerOrder);
        }

        /// <summary>
        /// Verifies that the hovered and focused borders are darker than the ones the <c>main</c> branch had before issue
        /// #8613, and that the three states differ clearly from the console toolbar and from each other. The idle border is a
        /// gray slightly darker than the hovered one instead of near black, and the focused border, which is 1px thick like
        /// the other two, is the darkest of the three (issue #8626).
        /// </summary>
        [Fact]
        public void BorderStates_AreDarkAndDistinct()
        {
            // Arrange
            const double minimumStep = 1.3;
            const double maximumIdleToHoverStep = 1.6;
            const double minimumBoxStep = 1.1;
            var filterBox = LoadFilterBox();
            var brushes = LoadXaml("App.xaml").Descendants(Presentation + "SolidColorBrush").ToArray();
            Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
            Color Read(string key) => Parse(brushes.Single(brush => brush.Attribute(Xaml + "Key")?.Value == key).Attribute("Color")?.Value);

            // Act
            var box = Parse(filterBox.Attribute("Background")?.Value);
            var toolbar = Parse(filterBox.Ancestors(Presentation + "Border").First().Attribute("Background")?.Value);
            var idle = Read("ConsoleInputBorderBrush");
            var hover = Read("ConsoleInputHoverBorderBrush");
            var focus = Read("ConsoleInputFocusBorderBrush");
            var previousHover = Parse("#9A9A9A");
            var previousFocus = Parse("#DDDDDD");

            // Assert
            Assert.True(RelativeLuminance(idle) < RelativeLuminance(hover));
            Assert.True(RelativeLuminance(focus) < RelativeLuminance(idle));
            Assert.True(RelativeLuminance(hover) < RelativeLuminance(previousHover));
            Assert.True(RelativeLuminance(focus) < RelativeLuminance(previousFocus));
            Assert.True(ContrastRatio(idle, toolbar) >= minimumStep);
            Assert.True(ContrastRatio(idle, box) >= minimumBoxStep);
            Assert.True(ContrastRatio(hover, box) >= minimumStep);
            Assert.True(ContrastRatio(focus, box) >= minimumBoxStep);
            Assert.InRange(ContrastRatio(hover, idle), minimumStep, maximumIdleToHoverStep);
            Assert.True(ContrastRatio(focus, idle) >= minimumStep);
            Assert.True(ContrastRatio(focus, hover) >= minimumStep);
            Assert.True(ContrastRatio(focus, toolbar) >= minimumStep);
        }
    }
}
