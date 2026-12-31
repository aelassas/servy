using Servy.Core.Config;
using Servy.Testing;
using Servy.UI.Theming;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace Servy.UI.UnitTests.Theming
{
    /// <summary>
    /// Tests that the implicit <c>TabControl</c> and <c>TabItem</c> styles live once, in
    /// <c>src/Servy.UI/Theming/SharedStyles.xaml</c>, and that the desktop app and Servy Manager both merge that
    /// dictionary instead of keeping their own copy (issue #8511), and that the shared control templates keep access
    /// keys, wrapping, read-only, default and keyboard-focus visuals (issue #8518), and that the idle control outlines
    /// take their opacity from the palette, so the high-contrast palette draws them fully opaque (issue #8525), and that the
    /// hover triggers do the same for the hovered outlines (issue #8529), and that every hover background is paired
    /// with the hover foreground (issue #8532), and that a later trigger that replaces that background replaces the
    /// foreground too (issue #8538), and that every window root uses the keyed window style that sets the base font size
    /// (issue #8547), and that no literal opacity outside disabled-state triggers fades system colours in High Contrast
    /// (issue #8560), and that the context-menu gutter takes its tint from the palette, which the high-contrast palette
    /// makes transparent (issue #8560), and that the tab headers keep a keyboard-focus cue (issue #8590) and take their
    /// hover colors from the dedicated tab hover brushes (issue #8512), and that the tab content viewers of the desktop
    /// app are not Tab stops (issue #8592), and that the console filter box of Servy Manager shows the keyboard focus on
    /// its border (issue #8595), and that the Copy PID button of the PID badge keeps a keyboard-focus cue
    /// (issue #8593), and that no focusable panel of the Servy Manager views is a Tab stop without a focus visual
    /// (issue #8600), and that every <c>StaticResource</c> key used by a XAML file is defined (issue #8612), and that the idle,
    /// hovered and focused borders of the console filter box take their colors from the palette (issue #8613), and that
    /// its focused border is as thin as the idle one (issue #8626), and that the arrow of a nested menu header takes the
    /// text color of the item in every state (issue #8836), and that the focus or open-list opacity of the password box,
    /// combo box, check box and radio button wins over the hover opacity (issue #8898),
    /// and that every <c>DynamicResource</c> key used by a XAML file of the desktop app or of Servy.UI is defined
    /// (issue #8899), and that pressed and selected win over hover in the button, combo box item and tab templates
    /// (issue #8907).
    /// </summary>
    public class SharedStylesTests
    {
        /// <summary>
        /// The WPF presentation namespace that holds <c>Style</c> and <c>ResourceDictionary</c>.
        /// </summary>
        private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        /// <summary>
        /// The XAML language namespace that holds the <c>x:Key</c> attribute.
        /// </summary>
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>
        /// The pack URI both <c>App.xaml</c> files use to merge the shared styles.
        /// </summary>
        private const string SharedStylesSource = "pack://application:,,,/Servy.UI;component/Theming/SharedStyles.xaml";

        /// <summary>
        /// The value of a setter that switches a border to the theme accent.
        /// </summary>
        private const string AccentBrush = "{DynamicResource AccentBrush}";

        /// <summary>
        /// The value of an <c>Opacity</c> attribute that takes the idle control outline opacity from the palette.
        /// </summary>
        private const string IdleOpacity = "{DynamicResource ControlBorderIdleOpacity}";

        /// <summary>
        /// Loads a XAML file of the repository.
        /// </summary>
        /// <param name="relativePath">The path under the repository root, one segment per element.</param>
        /// <returns>The parsed document.</returns>
        private static XDocument LoadXaml(params string[] relativePath)
        {
            var path = Path.Combine(new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory) }.Concat(relativePath).ToArray());
            return XDocument.Load(path);
        }

        /// <summary>
        /// Returns the <c>TargetType</c> of every <c>Style</c> in a document that has no <c>x:Key</c>, so applies implicitly.
        /// </summary>
        /// <param name="document">The parsed XAML document.</param>
        /// <returns>The target types, in document order.</returns>
        private static string[] ImplicitStyleTargets(XDocument document)
        {
            return document.Descendants(Presentation + "Style")
                .Where(style => style.Attribute(Xaml + "Key") == null)
                .Select(style => style.Attribute("TargetType")?.Value ?? string.Empty)
                .ToArray();
        }

        /// <summary>
        /// Returns the implicit style of the shared dictionary that targets a control type.
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        /// <returns>The <c>Style</c> element.</returns>
        private static XElement SharedImplicitStyle(string targetType)
        {
            return LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "Style")
                .Single(style => style.Attribute(Xaml + "Key") == null && style.Attribute("TargetType")?.Value == targetType);
        }

        /// <summary>
        /// Returns the setters of the single <c>Trigger</c> under an element that fires on a property value, keyed by
        /// <c>TargetName.Property</c>.
        /// </summary>
        /// <param name="container">The style or template that holds the trigger.</param>
        /// <param name="property">The property the trigger watches.</param>
        /// <param name="value">The value the trigger fires on.</param>
        /// <returns>The setter values, keyed by target name and property.</returns>
        private static Dictionary<string, string?> TriggerSetters(XElement container, string property, string value)
        {
            return container.Descendants(Presentation + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == property && trigger.Attribute("Value")?.Value == value)
                .Elements(Presentation + "Setter")
                .ToDictionary(
                    setter => $"{setter.Attribute("TargetName")?.Value}.{setter.Attribute("Property")!.Value}",
                    setter => setter.Attribute("Value")?.Value);
        }

        /// <summary>
        /// Verifies that the shared dictionary defines exactly one implicit style for each tab control type.
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        [Theory]
        [InlineData("TabControl")]
        [InlineData("TabItem")]
        public void SharedStyles_DefinesOneImplicitStyle(string targetType)
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");

            // Act
            var targets = ImplicitStyleTargets(document);

            // Assert
            Assert.Single(targets, target => target == targetType);
        }

        /// <summary>
        /// Verifies that the tab header hover uses the dedicated tab hover brushes, not the data grid row hover,
        /// which equals the tab header background in the dark and high-contrast palettes (issue #8512), and that they
        /// apply while the pointer is over the header, with the background on <c>HeaderGrid</c> (issue #8855).
        /// </summary>
        [Fact]
        public void SharedStyles_TabItemHover_UsesTheTabItemHoverBrushes()
        {
            // Arrange
            var tabItemStyle = SharedImplicitStyle("TabItem");

            // Act
            var hoverSetters = TriggerSetters(tabItemStyle, "IsMouseOver", "True");

            // Assert
            Assert.Equal("{DynamicResource TabItemHoverBackgroundBrush}", hoverSetters["HeaderGrid.Background"]);
            Assert.Equal("{DynamicResource TabItemHoverForegroundBrush}", hoverSetters[".Foreground"]);
        }

        /// <summary>
        /// Verifies that every trigger that sets a <c>TabItemHoverBackgroundBrush</c> or
        /// <c>MenuItemHoverBackgroundBrush</c> background also sets the <c>TabItemHoverForegroundBrush</c> foreground, so
        /// the high-contrast palette never draws the window text color on the hot-track color of a hovered button, a hovered
        /// or open top-level menu item (issue #8532) or a highlighted popup menu row (issue #8909).
        /// </summary>
        /// <param name="background">The resource key of the hover background.</param>
        [Theory]
        [InlineData("TabItemHoverBackgroundBrush")]
        [InlineData("MenuItemHoverBackgroundBrush")]
        public void SharedStyles_HoverBackground_IsAlwaysPairedWithTheHoverForeground(string background)
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");

            // Act
            var triggers = document.Descendants(Presentation + "Setter")
                .Where(setter => setter.Attribute("Property")?.Value == "Background"
                                 && setter.Attribute("Value")?.Value == $"{{DynamicResource {background}}}")
                .Select(setter => setter.Parent!)
                .ToArray();

            // Assert
            Assert.NotEmpty(triggers);
            Assert.All(triggers, trigger => Assert.Contains(
                trigger.Elements(Presentation + "Setter"),
                setter => setter.Attribute("Property")?.Value == "Foreground"
                          && setter.Attribute("TargetName") == null
                          && setter.Attribute("Value")?.Value == "{DynamicResource TabItemHoverForegroundBrush}"));
        }

        /// <summary>
        /// Verifies that every trigger declared after a hover trigger, in the same trigger collection, that replaces the
        /// background of the same named element also sets <c>Foreground</c>, so a pressed button or a highlighted selected
        /// combo box item never keeps the <c>TabItemHoverForegroundBrush</c> foreground on another background, which the
        /// high-contrast palette draws as the highlight text color on the button face color (issue #8538). A later trigger
        /// that sets the hover background again must set the hover foreground, and any other one <c>PrimaryTextBrush</c>.
        /// </summary>
        [Fact]
        public void SharedStyles_LaterBackgroundTrigger_AlsoReplacesTheHoverForeground()
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");
            var collections = document.Descendants()
                .Where(element => element.Name.LocalName.EndsWith(".Triggers", StringComparison.Ordinal));

            // Act
            var laterTriggers = new List<XElement>();
            foreach (var collection in collections)
            {
                var hoverTargets = new HashSet<string>();
                foreach (var trigger in collection.Elements())
                {
                    var setters = trigger.Elements(Presentation + "Setter").ToArray();
                    var backgroundTargets = setters
                        .Where(setter => setter.Attribute("Property")?.Value == "Background" && setter.Attribute("TargetName") != null)
                        .Select(setter => setter.Attribute("TargetName")!.Value)
                        .ToArray();
                    if (backgroundTargets.Any(hoverTargets.Contains))
                    {
                        laterTriggers.Add(trigger);
                    }

                    if (setters.Any(setter => setter.Attribute("Property")?.Value == "Foreground"
                                              && setter.Attribute("Value")?.Value == "{DynamicResource TabItemHoverForegroundBrush}"))
                    {
                        hoverTargets.UnionWith(backgroundTargets);
                    }
                }
            }

            // Assert
            Assert.NotEmpty(laterTriggers);
            Assert.All(laterTriggers, trigger =>
            {
                var setters = trigger.Elements(Presentation + "Setter").ToArray();
                var keepsHover = setters.Any(setter => setter.Attribute("Property")?.Value == "Background"
                                       && (setter.Attribute("Value")?.Value == "{DynamicResource TabItemHoverBackgroundBrush}"
                                           || setter.Attribute("Value")?.Value == "{DynamicResource MenuItemHoverBackgroundBrush}"));
                var expected = keepsHover
                    ? "{DynamicResource TabItemHoverForegroundBrush}"
                    : "{DynamicResource PrimaryTextBrush}";
                Assert.Contains(
                    setters,
                    setter => setter.Attribute("Property")?.Value == "Foreground"
                              && setter.Attribute("TargetName") == null
                              && setter.Attribute("Value")?.Value == expected);
            });
        }

        /// <summary>
        /// Verifies that the check box and radio button styles keep the content presenter in charge of string content,
        /// so access keys and non-string content work, and wrap string content through presenter-scoped styles.
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        [Theory]
        [InlineData("CheckBox")]
        [InlineData("RadioButton")]
        public void ToggleStyle_KeepsAccessKeysAndWrapsStringContent(string targetType)
        {
            // Arrange
            var style = SharedImplicitStyle(targetType);

            // Act
            var contentTemplateSetters = style.Elements(Presentation + "Setter")
                .Where(setter => setter.Attribute("Property")?.Value == "ContentTemplate");
            var presenter = style.Descendants(Presentation + "ContentPresenter").Single();
            var wrapping = presenter.Elements(Presentation + "ContentPresenter.Resources")
                .Elements(Presentation + "Style")
                .ToDictionary(
                    scoped => scoped.Attribute("TargetType")!.Value,
                    scoped => scoped.Elements(Presentation + "Setter")
                        .SingleOrDefault(setter => setter.Attribute("Property")?.Value == "TextWrapping")?
                        .Attribute("Value")?.Value);

            // Assert
            Assert.Empty(contentTemplateSetters);
            Assert.Equal("True", presenter.Attribute("RecognizesAccessKey")?.Value);
            Assert.Equal("Wrap", wrapping.GetValueOrDefault("TextBlock"));
            Assert.Equal("Wrap", wrapping.GetValueOrDefault("AccessText"));
        }

        /// <summary>
        /// Verifies that the check box and radio button indicators take the accent border on keyboard focus.
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        /// <param name="targetName">The named indicator element of the template.</param>
        /// <param name="property">The indicator property that draws its border.</param>
        [Theory]
        [InlineData("CheckBox", "CheckBoxBorder", "BorderBrush")]
        [InlineData("RadioButton", "OuterCircleBorder", "Stroke")]
        public void ToggleStyle_HighlightsTheIndicatorOnKeyboardFocus(string targetType, string targetName, string property)
        {
            // Arrange
            var style = SharedImplicitStyle(targetType);

            // Act
            var setters = TriggerSetters(style, "IsKeyboardFocused", "True");

            // Assert
            Assert.Equal(AccentBrush, setters.GetValueOrDefault($"{targetName}.{property}"));
        }

        /// <summary>
        /// Verifies that the shared button template gives the default button and the keyboard-focused button the
        /// accent border.
        /// </summary>
        /// <param name="property">The button state the template must show.</param>
        [Theory]
        [InlineData("IsDefaulted")]
        [InlineData("IsKeyboardFocused")]
        public void FlatButtonTemplate_HighlightsTheBorder(string property)
        {
            // Arrange
            var template = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "ControlTemplate")
                .Single(element => element.Attribute(Xaml + "Key")?.Value == "FlatButtonTemplate");

            // Act
            var setters = TriggerSetters(template, property, "True");

            // Assert
            Assert.Equal(AccentBrush, setters.GetValueOrDefault("RootBorder.BorderBrush"));
        }

        /// <summary>
        /// Verifies that a read-only text box gets its own background and never the accent focus border, while an
        /// editable one still takes the accent border on keyboard focus.
        /// </summary>
        [Fact]
        public void TextBoxStyle_ReadOnly_HasADistinctBackgroundAndNoAccentFocusBorder()
        {
            // Arrange
            var style = SharedImplicitStyle("TextBox");
            var editableBackground = style.Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "Background")
                .Attribute("Value")?.Value;

            // Act
            var readOnlySetters = TriggerSetters(style, "IsReadOnly", "True");
            var accentSetters = style.Descendants(Presentation + "Setter")
                .Where(setter => setter.Attribute("Value")?.Value == AccentBrush)
                .ToArray();

            // Assert
            Assert.NotNull(readOnlySetters.GetValueOrDefault("RootGrid.Background"));
            Assert.NotEqual(editableBackground, readOnlySetters["RootGrid.Background"]);
            Assert.NotEmpty(accentSetters);
            Assert.All(accentSetters, setter =>
            {
                Assert.Equal("False", ConditionsOf(setter).GetValueOrDefault("IsReadOnly"));
            });
            Assert.Contains(accentSetters, setter =>
            {
                var conditions = ConditionsOf(setter);
                return setter.Attribute("Property")?.Value == "BorderBrush" &&
                    conditions.GetValueOrDefault("IsKeyboardFocused") == "True";
            });
            Assert.Contains(accentSetters, setter =>
            {
                var conditions = ConditionsOf(setter);
                return setter.Attribute("Property")?.Value == "BorderBrush" &&
                    conditions.GetValueOrDefault("IsMouseOver") == "True";
            });
        }

        /// <summary>
        /// Returns the conditions of the multi-trigger that holds a setter, keyed by property.
        /// </summary>
        /// <param name="setter">The setter inside the multi-trigger.</param>
        /// <returns>The condition values, keyed by property.</returns>
        private static Dictionary<string, string> ConditionsOf(XElement setter)
        {
            return setter.Parent!
                .Descendants(setter.Name.Namespace + "Condition")
                .ToDictionary(
                    c => (string)c.Attribute("Property")!,
                    c => (string)c.Attribute("Value")!);
        }

        /// <summary>
        /// Verifies that a focused, editable text box keeps its full outline opacity while hovered: the focus trigger is
        /// declared after the hover trigger in the same collection, so it wins.
        /// </summary>
        [Fact]
        public void TextBoxStyle_HoveredAndFocused_FocusOpacityWinsOverHover()
        {
            // Arrange
            var style = SharedImplicitStyle("TextBox");
            var opacity = style.Descendants(Presentation + "MultiTrigger")
                .Elements(Presentation + "Setter")
                .Where(setter => setter.Attribute("TargetName")?.Value == "RootBorder"
                                 && setter.Attribute("Property")?.Value == "Opacity")
                .ToList();
            XElement For(string state) => opacity.Single(setter =>
                ConditionsOf(setter).GetValueOrDefault(state) == "True" &&
                ConditionsOf(setter).GetValueOrDefault("IsReadOnly") == "False");

            // Act
            var hover = For("IsMouseOver");
            var focus = For("IsKeyboardFocused");

            // Assert
            Assert.Same(hover.Parent!.Parent, focus.Parent!.Parent);
            Assert.True(opacity.IndexOf(hover) < opacity.IndexOf(focus));
            Assert.Equal("{DynamicResource ControlBorderHoverOpacity}", hover.Attribute("Value")?.Value);
            Assert.Equal("1", focus.Attribute("Value")?.Value);
        }

        /// <summary>
        /// Verifies that a control keeps its full outline opacity while it is hovered and focused, or hovered and open:
        /// the trigger of that state is declared after the hover trigger in the same collection, so it wins (issue #8898).
        /// </summary>
        /// <param name="targetType">The control type the style targets.</param>
        /// <param name="outline">The name of the outline element in the template.</param>
        /// <param name="state">The state that must win over the hover.</param>
        [Theory]
        [InlineData("PasswordBox", "RootBorder", "IsKeyboardFocused")]
        [InlineData("ComboBox", "ComboBoxBorder", "IsKeyboardFocused")]
        [InlineData("ComboBox", "ComboBoxBorder", "IsDropDownOpen")]
        [InlineData("CheckBox", "CheckBoxBorder", "IsKeyboardFocused")]
        [InlineData("RadioButton", "OuterCircleBorder", "IsKeyboardFocused")]
        public void ControlStyle_HoveredAndActive_ActiveOpacityWinsOverHover(string targetType, string outline, string state)
        {
            // Arrange
            var opacity = SharedImplicitStyle(targetType).Descendants(Presentation + "Trigger")
                .Where(trigger => trigger.Attribute("Value")?.Value == "True")
                .Elements(Presentation + "Setter")
                .Where(setter => setter.Attribute("TargetName")?.Value == outline
                                 && setter.Attribute("Property")?.Value == "Opacity")
                .ToList();

            // Act
            var hover = opacity.Single(setter => setter.Parent!.Attribute("Property")?.Value == "IsMouseOver");
            var active = opacity.Single(setter => setter.Parent!.Attribute("Property")?.Value == state);

            // Assert
            Assert.Same(hover.Parent!.Parent, active.Parent!.Parent);
            Assert.True(opacity.IndexOf(hover) < opacity.IndexOf(active));
            Assert.Equal("{DynamicResource ControlBorderHoverOpacity}", hover.Attribute("Value")?.Value);
            Assert.Equal("1", active.Attribute("Value")?.Value);
        }

        /// <summary>
        /// Verifies that a pressed button, a selected combo box item and a selected tab keep their own background and text
        /// color while the pointer is over them: the trigger of that state is declared after the hover trigger in the same
        /// collection, so it wins (issue #8907).
        /// </summary>
        /// <param name="template">The <c>x:Key</c> of the control template, or its target type when it has no key.</param>
        /// <param name="hover">The property of the hover trigger.</param>
        /// <param name="state">The property of the trigger that must win over the hover.</param>
        [Theory]
        [InlineData("FlatButtonTemplate", "IsMouseOver", "IsPressed")]
        [InlineData("ComboBoxItem", "IsHighlighted", "IsSelected")]
        [InlineData("TabItem", "IsMouseOver", "IsSelected")]
        public void ControlTemplate_HoveredAndActive_ActiveBackgroundWinsOverHover(string template, string hover, string state)
        {
            // Arrange
            var triggers = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "ControlTemplate")
                .Single(element => (element.Attribute(Xaml + "Key") ?? element.Attribute("TargetType"))?.Value == template)
                .Elements(Presentation + "ControlTemplate.Triggers")
                .Elements(Presentation + "Trigger")
                .Where(trigger => trigger.Attribute("Value")?.Value == "True")
                .Select(trigger => trigger.Attribute("Property")?.Value)
                .ToList();

            // Act
            var hoverIndex = triggers.IndexOf(hover);
            var stateIndex = triggers.IndexOf(state);

            // Assert
            Assert.True(hoverIndex >= 0, $"{template} has no {hover} trigger.");
            Assert.True(stateIndex > hoverIndex, $"The {state} trigger must come after the {hover} trigger, because the last active trigger wins.");
        }

        /// <summary>
        /// Verifies that the runtime variables check box shows its label as a text block, so the underscores in
        /// <c>JAVA_HOME</c> and <c>JAVA_OPTS</c> are not consumed as an access key now that the shared check box
        /// template recognizes access keys.
        /// </summary>
        [Fact]
        public void MainWindow_AllowOverriddenRuntimeVarsCheckBox_ShowsTheLabelAsATextBlock()
        {
            // Arrange
            var document = LoadXaml("src", "Servy", "Views", "MainWindow.xaml");

            // Act
            var checkBox = document.Descendants(Presentation + "CheckBox")
                .Single(element => element.Attribute("AutomationProperties.AutomationId")?.Value == "CheckBoxAllowOverriddenRuntimeVars");
            var label = checkBox.Elements(Presentation + "TextBlock").SingleOrDefault();

            // Assert
            Assert.Null(checkBox.Attribute("Content"));
            Assert.NotNull(label);
            Assert.Equal("{x:Static resx:Strings.Label_AllowOverriddenRuntimeVars}", label.Attribute("Text")?.Value);
        }

        /// <summary>
        /// Verifies that every border and ellipse of the shared templates that sets its own opacity takes it from the
        /// <c>ControlBorderIdleOpacity</c> palette resource, instead of a literal that would also soften the outlines in
        /// the high-contrast palette (issue #8525).
        /// </summary>
        [Fact]
        public void SharedStyles_IdleOutlines_TakeTheirOpacityFromThePalette()
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");

            // Act
            var opacities = document.Descendants()
                .Where(element => element.Name == Presentation + "Border" || element.Name == Presentation + "Ellipse")
                .Select(element => element.Attribute("Opacity")?.Value)
                .Where(opacity => opacity != null)
                .ToArray();

            // Assert
            Assert.NotEmpty(opacities);
            Assert.All(opacities, opacity => Assert.Equal(IdleOpacity, opacity));
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws the idle control outlines fully opaque, so they keep the system
        /// border color the user picked instead of a blend of it with the background (issue #8525).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_ControlBorderIdleOpacity_IsFullyOpaque()
        {
            // Arrange
            const double expected = 1.0;

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return dictionary["ControlBorderIdleOpacity"];
            });

            // Assert
            Assert.Equal(expected, Assert.IsType<double>(actual));
        }

        /// <summary>
        /// Verifies that every trigger setter that changes the opacity of a named border or ellipse of the shared templates
        /// either makes it fully opaque or takes the value from the palette, instead of a literal below 1 that would also
        /// fade the outline in the high-contrast palette (issue #8529).
        /// </summary>
        [Fact]
        public void SharedStyles_OutlineOpacitySetters_AreOneOrAPaletteResource()
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");
            var outlineNames = document.Descendants()
                .Where(element => element.Name == Presentation + "Border" || element.Name == Presentation + "Ellipse")
                .Select(element => element.Attribute(Xaml + "Name")?.Value)
                .Where(name => name != null)
                .ToArray();

            // Act
            var values = document.Descendants(Presentation + "Setter")
                .Where(setter => setter.Attribute("Property")?.Value == "Opacity"
                                 && outlineNames.Contains(setter.Attribute("TargetName")?.Value))
                .Select(setter => setter.Attribute("Value")?.Value ?? string.Empty)
                .ToArray();

            // Assert
            Assert.NotEmpty(outlineNames);
            Assert.NotEmpty(values);
            Assert.All(values, value => Assert.True(
                value == "1" || value.StartsWith("{DynamicResource ", StringComparison.Ordinal),
                $"Opacity setter value '{value}' is neither 1 nor a palette resource."));
        }

        /// <summary>
        /// Verifies that every <c>Opacity</c> attribute and <c>Opacity</c> setter in the shared dictionary is either 1 or
        /// a palette resource (apart from disabled-state <c>IsEnabled="False"</c> dimming), so High Contrast never fades a
        /// system color through a literal (issues #8525, #8529, #8560).
        /// </summary>
        [Fact]
        public void SharedStyles_OpacityValues_AreOneOrAPaletteResource()
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");

            // Act
            var attributeLiterals = document.Descendants()
                .Select(element => element.Attribute("Opacity")?.Value)
                .Where(value => value != null);

            var setterLiterals = document.Descendants(Presentation + "Setter")
                .Where(setter => setter.Attribute("Property")?.Value == "Opacity")
                .Where(setter => !(setter.Parent?.Name == Presentation + "Trigger"
                                   && setter.Parent.Attribute("Property")?.Value == "IsEnabled"
                                   && setter.Parent.Attribute("Value")?.Value == "False"))
                .Select(setter => setter.Attribute("Value")?.Value);

            var literals = attributeLiterals
                .Concat(setterLiterals)
                .Where(value => value != null && value != "1" && !value.StartsWith("{DynamicResource ", StringComparison.Ordinal))
                .ToArray();

            // Assert
            Assert.Empty(literals);
        }

        /// <summary>
        /// Verifies that the high-contrast palette draws the hovered text box, password box, combo box, check box and radio
        /// button outlines, the Servy Manager select-all column header dividers and the menu dividers fully opaque, so they
        /// keep the system color the user picked instead of a blend of it with the background (issues #8529, #8560).
        /// </summary>
        /// <param name="key">The opacity resource key.</param>
        [Theory]
        [InlineData("ControlBorderHoverOpacity")]
        [InlineData("ColumnHeaderDividerOpacity")]
        [InlineData("MenuDividerOpacity")]
        public void HighContrastDictionary_HoverAndDividerOpacity_IsFullyOpaque(string key)
        {
            // Arrange
            const double expected = 1.0;

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return dictionary[key];
            });

            // Assert
            Assert.Equal(expected, Assert.IsType<double>(actual));
        }

        /// <summary>
        /// Verifies that the context-menu gutter takes its tint from the palette instead of a literal color, so the
        /// high-contrast palette can make it transparent (issue #8560).
        /// </summary>
        [Fact]
        public void ContextMenuGutter_TakesItsFillFromThePalette()
        {
            // Arrange
            var style = SharedImplicitStyle("ContextMenu");

            // Act
            var gutter = style.Descendants(Presentation + "Rectangle")
                .Single(rectangle => rectangle.Attribute("Width")?.Value == "27");

            // Assert
            Assert.Equal("{DynamicResource MenuGutterBrush}", gutter.Attribute("Fill")?.Value);
        }

        /// <summary>
        /// Verifies that the arrow of a nested menu header is drawn in the foreground of the item, and that the idle,
        /// highlighted and disabled states set that foreground on the item itself, so the arrow always has the color of
        /// the text beside it (issue #8836).
        /// </summary>
        [Fact]
        public void SubmenuHeaderTemplate_Arrow_FollowsTheItemForegroundInEveryState()
        {
            // Arrange
            var idleForeground = SharedImplicitStyle("MenuItem").Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "Foreground")
                .Attribute("Value")?.Value;
            var template = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "ControlTemplate")
                .Single(element => element.Attribute(Xaml + "Key")?.Value == "SubmenuHeaderMenuItemTemplate");

            // Act
            var arrow = template.Descendants(Presentation + "Path").Single();
            var highlightedSetters = TriggerSetters(template, "IsHighlighted", "True");
            var disabledSetters = TriggerSetters(template, "IsEnabled", "False");

            // Assert
            Assert.Equal("{TemplateBinding Foreground}", arrow.Attribute("Stroke")?.Value);
            Assert.Equal("{DynamicResource PrimaryTextBrush}", idleForeground);
            Assert.Equal("{DynamicResource TabItemHoverForegroundBrush}", highlightedSetters.GetValueOrDefault(".Foreground"));
            Assert.Equal("{DynamicResource SecondaryTextBrush}", disabledSetters.GetValueOrDefault(".Foreground"));
        }

        /// <summary>
        /// Verifies that the high-contrast palette makes the context-menu gutter transparent, so it never draws a tint
        /// that is not one of the system colors the user picked (issue #8560).
        /// </summary>
        [Fact]
        public void HighContrastDictionary_MenuGutterBrush_IsTransparent()
        {
            // Arrange
            var expected = Colors.Transparent;

            // Act
            var actual = Helper.RunOnSTA(() =>
            {
                var dictionary = (ResourceDictionary)TestReflection.InvokeNonPublicStatic(typeof(ThemeManager), "CreateHighContrastDictionary")!;
                return Assert.IsType<SolidColorBrush>(dictionary["MenuGutterBrush"]).Color;
            });

            // Assert
            Assert.Equal(expected, actual);
        }

        /// <summary>
        /// Verifies that each application merges the shared dictionary into its application resources.
        /// </summary>
        /// <param name="project">The application project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void AppXaml_MergesSharedStyles(string project)
        {
            // Arrange
            var document = LoadXaml("src", project, "App.xaml");

            // Act
            var sources = document.Descendants(Presentation + "ResourceDictionary")
                .Select(dictionary => dictionary.Attribute("Source")?.Value)
                .Where(source => source != null)
                .ToArray();

            // Assert
            Assert.Contains(SharedStylesSource, sources);
        }

        /// <summary>
        /// Verifies that neither main window keeps its own copy of the tab styles.
        /// </summary>
        /// <param name="project">The application project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        public void MainWindow_DoesNotRedefineTheTabStyles(string project)
        {
            // Arrange
            var document = LoadXaml("src", project, "Views", "MainWindow.xaml");

            // Act
            var targets = ImplicitStyleTargets(document);

            // Assert
            Assert.NotEmpty(document.Descendants(Presentation + "TabControl"));
            Assert.DoesNotContain("TabControl", targets);
            Assert.DoesNotContain("TabItem", targets);
        }

        /// <summary>
        /// Verifies that every window root of the repository uses the keyed <c>ServyWindowStyle</c> of the shared
        /// dictionary, and that the style still sets the base font size (#8544: an implicit Window style does not
        /// reach a derived window).
        /// </summary>
        [Fact]
        public void EveryWindowRoot_UsesTheSharedWindowStyle()
        {
            // Arrange
            var src = Path.Combine(AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src");
            var windowRoots = Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories)
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .Select(path => (Path: path, Root: XDocument.Load(path).Root!))
                .Where(file => file.Root.Name == Presentation + "Window")
                .ToArray();
            var windowStyle = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml")
                .Descendants(Presentation + "Style")
                .Single(style => style.Attribute(Xaml + "Key")?.Value == "ServyWindowStyle");

            // Act
            var withoutStyle = windowRoots
                .Where(file => file.Root.Attribute("Style")?.Value != "{StaticResource ServyWindowStyle}")
                .Select(file => Path.GetRelativePath(src, file.Path))
                .ToArray();
            var fontSize = windowStyle.Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "FontSize")
                .Attribute("Value")?.Value;

            // Assert
            Assert.Equal(5, windowRoots.Length);
            Assert.Empty(withoutStyle);
            Assert.Equal("Window", windowStyle.Attribute("TargetType")?.Value);
            Assert.Equal("12", fontSize);
        }

        /// <summary>
        /// Verifies that the tab content viewers of the desktop app, which show no focus visual, are not Tab stops.
        /// </summary>
        [Fact]
        public void MainWindow_TabScrollViewers_AreNotTabStops()
        {
            // Arrange
            var document = LoadXaml("src", "Servy", "Views", "MainWindow.xaml");

            // Act
            var tabStops = document.Descendants(Presentation + "TabItem")
                .Select(tab => tab.Element(Presentation + "ScrollViewer")!)
                .Select(viewer => viewer.Attribute("IsTabStop")?.Value)
                .ToArray();

            // Assert
            Assert.Equal(9, tabStops.Length);
            Assert.All(tabStops, value => Assert.Equal("False", value));
        }

        /// <summary>
        /// Verifies that the tab headers keep a keyboard-focus cue: the implicit <c>TabItem</c> style uses the shared
        /// focus visual, and that visual draws its outline with a palette brush (issue #8590).
        /// </summary>
        [Fact]
        public void TabItemStyle_UsesTheTabItemFocusVisualStyle()
        {
            // Arrange
            var document = LoadXaml("src", "Servy.UI", "Theming", "SharedStyles.xaml");
            var tabItemStyle = SharedImplicitStyle("TabItem");

            // Act
            var focusVisual = tabItemStyle.Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "FocusVisualStyle")
                .Attribute("Value")?.Value;
            var outline = document.Descendants(Presentation + "Style")
                .Single(style => style.Attribute(Xaml + "Key")?.Value == "TabItemFocusVisualStyle")
                .Descendants(Presentation + "Rectangle")
                .Single();

            // Assert
            Assert.Equal("{StaticResource TabItemFocusVisualStyle}", focusVisual);
            Assert.Equal("{DynamicResource SecondaryTextBrush}", outline.Attribute("Stroke")?.Value);
        }

        /// <summary>
        /// Verifies that the console filter box highlights its border on keyboard focus, and that the focus trigger comes
        /// after the hover trigger, so a focused box keeps its focus border while it is hovered (issue #8595).
        /// </summary>
        [Fact]
        public void ConsoleFilterTextBox_KeyboardFocus_HighlightsTheBorderAfterTheHoverTrigger()
        {
            // Arrange
            var filterBox = LoadXaml("src", "Servy.Manager", "Views", "ConsoleView.xaml")
                .Descendants(Presentation + "TextBox")
                .Single(textBox => textBox.Attribute(Xaml + "Name")?.Value == "ConsoleFilterTextBox");

            // Act
            var focusSetters = TriggerSetters(filterBox, "IsKeyboardFocused", "True");
            var triggerOrder = filterBox.Descendants(Presentation + "Trigger")
                .Select(trigger => trigger.Attribute("Property")?.Value)
                .ToList();

            // Assert
            Assert.Equal("{DynamicResource ConsoleInputFocusBorderBrush}", focusSetters["RootBorder.BorderBrush"]);
            Assert.Equal("1", focusSetters["RootBorder.Opacity"]);
            Assert.Contains("IsMouseOver", triggerOrder);
            Assert.True(
                triggerOrder.IndexOf("IsKeyboardFocused") > triggerOrder.IndexOf("IsMouseOver"),
                "The focus trigger must come after the hover trigger, because the last active trigger wins.");
        }

        /// <summary>
        /// Verifies that the console filter box takes its idle, hovered and focused border from three different palette
        /// brushes through <c>DynamicResource</c>, so a live theme change and High Contrast recolor every state
        /// (issue #8613), and that the focused border is as thin as the idle one (issue #8626).
        /// </summary>
        [Fact]
        public void ConsoleFilterTextBox_BorderStates_UseDistinctDynamicPaletteBrushes()
        {
            // Arrange
            var filterBox = LoadXaml("src", "Servy.Manager", "Views", "ConsoleView.xaml")
                .Descendants(Presentation + "TextBox")
                .Single(textBox => textBox.Attribute(Xaml + "Name")?.Value == "ConsoleFilterTextBox");

            // Act
            var idleThickness = filterBox.Attribute("BorderThickness")?.Value;
            var idleBrush = filterBox.Attribute("BorderBrush")?.Value;
            var hoverBrush = TriggerSetters(filterBox, "IsMouseOver", "True")["RootBorder.BorderBrush"];
            var focusSetters = TriggerSetters(filterBox, "IsKeyboardFocused", "True");

            // Assert
            Assert.Equal("{DynamicResource ConsoleInputBorderBrush}", idleBrush);
            Assert.Equal("{DynamicResource ConsoleInputHoverBorderBrush}", hoverBrush);
            Assert.Equal("{DynamicResource ConsoleInputFocusBorderBrush}", focusSetters["RootBorder.BorderBrush"]);
            Assert.Equal("1", idleThickness);
            Assert.Equal("1", focusSetters["RootBorder.BorderThickness"]);
        }

        /// <summary>
        /// Verifies that the Copy PID button of the badge keeps a keyboard-focus cue: it turns off the default focus
        /// visual, so it needs a border the shared button template can draw, and it shows its icon at full opacity
        /// (issue #8593).
        /// </summary>
        [Fact]
        public void PidBadgeCopyButton_ShowsKeyboardFocus()
        {
            // Arrange
            var button = LoadXaml("src", "Servy.Manager", "Views", "Controls", "PidBadgeControl.xaml")
                .Descendants(Presentation + "Button")
                .Single();

            // Act
            var focusOpacity = button.Descendants(Presentation + "Trigger")
                .Single(trigger => trigger.Attribute("Property")?.Value == "IsKeyboardFocused"
                    && trigger.Attribute("Value")?.Value == "True")
                .Elements(Presentation + "Setter")
                .Single(setter => setter.Attribute("Property")?.Value == "Opacity")
                .Attribute("Value")?.Value;

            // Assert
            Assert.Equal("{x:Null}", button.Attribute("FocusVisualStyle")?.Value);
            Assert.Equal("1", button.Attribute("BorderThickness")?.Value);
            Assert.Equal("1.0", focusOpacity);
        }

        /// <summary>
        /// Verifies that no element of the Servy Manager views is a Tab stop without a focus visual: an element that is
        /// made focusable and turns its focus visual off must also leave the Tab order (issue #8600).
        /// </summary>
        /// <param name="relativePath">The view file under <c>src/Servy.Manager/Views</c>.</param>
        [Theory]
        [InlineData("MainWindow.xaml")]
        [InlineData("LogsView.xaml")]
        [InlineData("Controls/ServiceListControl.xaml")]
        public void ManagerView_FocusablePanel_IsNotAnInvisibleTabStop(string relativePath)
        {
            // Arrange
            var document = LoadXaml(new[] { "src", "Servy.Manager", "Views" }.Concat(relativePath.Split('/')).ToArray());

            // Act
            var focusable = document.Descendants()
                .Where(element => element.Attribute("Focusable")?.Value == "True")
                .ToArray();
            var invisibleTabStops = focusable
                .Where(element => element.Attribute("FocusVisualStyle")?.Value == "{x:Null}"
                    && element.Attribute("KeyboardNavigation.IsTabStop")?.Value != "False")
                .ToArray();

            // Assert
            Assert.NotEmpty(focusable);
            Assert.Empty(invisibleTabStops);
        }

        /// <summary>
        /// Verifies that every <c>StaticResource</c> key a XAML file of the project uses is defined in that file, in the
        /// <c>App.xaml</c> of the project or in the shared theming dictionaries. An undefined key compiles and only fails
        /// when the view is loaded (issue #8612).
        /// </summary>
        /// <param name="project">The project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.Manager")]
        [InlineData("Servy.UI")]
        public void XamlFiles_StaticResourceKeys_AreDefined(string project)
        {
            // Arrange
            var root = AppConfig.FindRepoRoot(AppContext.BaseDirectory);
            var use = new Regex("\\{StaticResource ([A-Za-z0-9_]+)\\}");
            string[] KeysOf(string text) => XDocument.Parse(text).Descendants().Attributes(Xaml + "Key")
                .Select(attribute => attribute.Value).ToArray();
            IEnumerable<string> UsesOf(string text) => XDocument.Parse(text).Descendants().Attributes()
                .SelectMany(attribute => use.Matches(attribute.Value).Select(match => match.Groups[1].Value));
            var appXaml = Path.Combine(root, "src", project, "App.xaml");
            var sharedKeys = Directory.GetFiles(Path.Combine(root, "src", "Servy.UI", "Theming"), "*.xaml")
                .Concat(File.Exists(appXaml) ? new[] { appXaml } : Array.Empty<string>())
                .SelectMany(path => KeysOf(File.ReadAllText(path)))
                .ToArray();
            var files = Directory.GetFiles(Path.Combine(root, "src", project), "*.xaml", SearchOption.AllDirectories)
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    && !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .ToArray();

            // Act
            var used = files
                .SelectMany(path => UsesOf(File.ReadAllText(path)).Select(key => (path, key)))
                .ToArray();
            var undefined = used
                .Where(item => !sharedKeys.Contains(item.key) && !KeysOf(File.ReadAllText(item.path)).Contains(item.key))
                .Select(item => Path.GetFileName(item.path) + ": " + item.key)
                .ToArray();

            // Assert
            Assert.NotEmpty(used);
            Assert.Empty(undefined);
        }

        /// <summary>
        /// Verifies that every <c>DynamicResource</c> key a XAML file of the desktop app or of Servy.UI uses is defined in
        /// that file, in the <c>App.xaml</c> of the project or in the shared theming dictionaries. An undefined key
        /// compiles and loads, and the property silently keeps its default value (issue #8899).
        /// </summary>
        /// <param name="project">The project folder under <c>src</c>.</param>
        [Theory]
        [InlineData("Servy")]
        [InlineData("Servy.UI")]
        public void XamlFiles_DynamicResourceKeys_AreDefined(string project)
        {
            // Arrange
            var root = AppConfig.FindRepoRoot(AppContext.BaseDirectory);
            var use = new Regex("\\{DynamicResource ([A-Za-z0-9_]+)\\}");
            string[] KeysOf(XDocument document) => document.Descendants().Attributes(Xaml + "Key")
                .Select(attribute => attribute.Value).ToArray();
            var appXaml = Path.Combine(root, "src", project, "App.xaml");
            var sharedKeys = Directory.GetFiles(Path.Combine(root, "src", "Servy.UI", "Theming"), "*.xaml")
                .Concat(File.Exists(appXaml) ? new[] { appXaml } : Array.Empty<string>())
                .SelectMany(path => KeysOf(XDocument.Load(path)))
                .ToArray();
            var files = Directory.GetFiles(Path.Combine(root, "src", project), "*.xaml", SearchOption.AllDirectories)
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    && !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .Select(path => (Name: Path.GetFileName(path), Document: XDocument.Load(path)))
                .ToArray();

            // Act
            var used = files
                .SelectMany(file => file.Document.Descendants().Attributes()
                    .SelectMany(attribute => use.Matches(attribute.Value).Select(match => (file, Key: match.Groups[1].Value))))
                .ToArray();
            var undefined = used
                .Where(item => !sharedKeys.Contains(item.Key) && !KeysOf(item.file.Document).Contains(item.Key))
                .Select(item => item.file.Name + ": " + item.Key)
                .ToArray();

            // Assert
            Assert.NotEmpty(used);
            Assert.Empty(undefined);
        }
    }
}
