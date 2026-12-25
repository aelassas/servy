using Servy.Core.Config;
using System.Xml.Linq;

namespace Servy.Manager.UnitTests.Views
{
    /// <summary>
    /// Tests that the Servy Manager views expose the UI Automation attributes added by the accessibility audit of
    /// issue #8471: a name on every list row and tree item, a stable <c>AutomationId</c> on every column header and
    /// column toggle menu item, and a name that is the shown value or text for the PID, CPU and RAM values and the
    /// information text blocks, instead of a fixed label that hides it from a screen reader.
    /// </summary>
    public class AutomationAttributesTests
    {
        /// <summary>
        /// The <c>x:Static</c> markup of the help text every column toggle menu item shares.
        /// </summary>
        private const string ToggleColumnHelpText = "{x:Static resx:Strings.Automation_ToggleColumnMenuItem_HelpText}";

        /// <summary>
        /// Loads a production view under <c>src/Servy.Manager/Views</c> as XML.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <returns>The parsed view.</returns>
        private static XDocument LoadView(string relativePath)
        {
            var segments = new[] { AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Views" }
                .Concat(relativePath.Split('/'))
                .ToArray();
            return XDocument.Load(Path.Combine(segments));
        }

        /// <summary>
        /// Returns the <c>Value</c> of every <c>Setter</c> of the given property directly inside a style.
        /// </summary>
        /// <param name="style">The <c>Style</c> element to read.</param>
        /// <param name="property">The setter's <c>Property</c> attribute, for example <c>AutomationProperties.Name</c>.</param>
        /// <returns>The values of the matching setters, in document order.</returns>
        private static string?[] SetterValues(XElement style, string property)
        {
            return style.Elements()
                .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == property)
                .Select(e => e.Attribute("Value")?.Value)
                .ToArray();
        }

        /// <summary>
        /// Verifies that the item container style of the given list gives each row or item an
        /// <c>AutomationProperties.Name</c> bound to the data it shows, so a screen reader announces the item
        /// instead of its type name.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <param name="containerType">The <c>TargetType</c> of the item container style.</param>
        /// <param name="expectedName">The expected <c>AutomationProperties.Name</c> setter value.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "DataGridRow", "{Binding Name}")]
        [InlineData("LogsView.xaml", "DataGridRow", "{Binding Message}")]
        [InlineData("Controls/ServiceListControl.xaml", "DataGridRow", "{Binding Name}")]
        [InlineData("ConsoleView.xaml", "ListBoxItem", "{Binding Text}")]
        [InlineData("DependenciesView.xaml", "TreeViewItem", "{Binding DisplayName}")]
        public void ItemContainerStyle_NamesEachItemAfterItsData(string relativePath, string containerType, string expectedName)
        {
            // Arrange
            var xaml = LoadView(relativePath);

            // Act
            var names = xaml.Descendants()
                .Where(e => e.Name.LocalName == "Style" && e.Attribute("TargetType")?.Value == containerType)
                .SelectMany(style => SetterValues(style, "AutomationProperties.Name"))
                .ToArray();

            // Assert
            Assert.Contains(expectedName, names);
        }

        /// <summary>
        /// Verifies that the header style of the given column sets a stable <c>AutomationProperties.AutomationId</c>
        /// next to its localized name. An <c>AutomationId</c> on the <c>DataGridColumn</c> itself never reaches UI
        /// Automation, because a column is not a UI element.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <param name="nameKey">The <c>Strings</c> key of the header's automation name.</param>
        /// <param name="expectedId">The expected <c>AutomationId</c>.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "Automation_SelectAllColumnHeader_Name", "SelectAllColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_NameColumnHeader_Name", "NameColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_DisplayNameColumnHeader_Name", "DisplayNameColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_DescriptionColumnHeader_Name", "DescriptionColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_StatusColumnHeader_Name", "StatusColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_StartupTypeColumnHeader_Name", "StartupTypeColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_LogOnAsColumnHeader_Name", "LogOnAsColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_PidColumnHeader_Name", "PidColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_CpuColumnHeader_Name", "CpuColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_RamColumnHeader_Name", "RamColumnHeader")]
        [InlineData("MainWindow.xaml", "Automation_ActionsColumnHeader_Name", "ActionsColumnHeader")]
        [InlineData("LogsView.xaml", "Automation_LogsTimeColumnHeader_Name", "LogsTimeColumnHeader")]
        [InlineData("LogsView.xaml", "Automation_LogsLevelColumnHeader_Name", "LogsLevelColumnHeader")]
        [InlineData("LogsView.xaml", "Automation_LogsEventIdColumnHeader_Name", "LogsEventIdColumnHeader")]
        [InlineData("LogsView.xaml", "Automation_LogsMessageColumnHeader_Name", "LogsMessageColumnHeader")]
        public void ColumnHeaderStyle_SetsAnAutomationIdNextToTheName(string relativePath, string nameKey, string expectedId)
        {
            // Arrange
            var xaml = LoadView(relativePath);
            var nameMarkup = "{x:Static resx:Strings." + nameKey + "}";

            // Act
            var headerStyle = xaml.Descendants()
                .Single(e => e.Name.LocalName == "Style"
                    && e.Attribute("TargetType")?.Value == "DataGridColumnHeader"
                    && SetterValues(e, "AutomationProperties.Name").Contains(nameMarkup));
            var ids = SetterValues(headerStyle, "AutomationProperties.AutomationId");

            // Assert
            Assert.Equal(new[] { expectedId }, ids);
        }

        /// <summary>
        /// Verifies that no column header automation name in the given culture carries the role word "column", because
        /// a screen reader already announces the control type ("Name, column header"). Issue #8471 removed the word from
        /// 14 of the 15 headers and issue #8473 from the select-all header.
        /// </summary>
        /// <param name="resxFile">The resource file under <c>src/Servy.Manager/Resources</c>.</param>
        /// <param name="roleWord">The culture's word for "column", as the translations used it.</param>
        [Theory]
        [InlineData("Strings.resx", "Column")]
        [InlineData("Strings.de.resx", "Spalte")]
        [InlineData("Strings.es.resx", "Columna")]
        [InlineData("Strings.fr.resx", "Colonne")]
        [InlineData("Strings.it.resx", "Colonna")]
        [InlineData("Strings.ja.resx", "列")]
        [InlineData("Strings.ko.resx", "열")]
        [InlineData("Strings.pt-BR.resx", "Coluna")]
        [InlineData("Strings.pt-PT.resx", "Coluna")]
        [InlineData("Strings.zh-CN.resx", "列")]
        [InlineData("Strings.zh-TW.resx", "欄")]
        public void ColumnHeaderAutomationNames_DoNotCarryTheRoleWord(string resxFile, string roleWord)
        {
            // Arrange
            var resx = XDocument.Load(Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Resources", resxFile));

            // Act
            var names = resx.Descendants("data")
                .Select(e => new { Key = e.Attribute("name")?.Value ?? string.Empty, Value = e.Element("value")?.Value ?? string.Empty })
                .Where(d => d.Key.StartsWith("Automation_", StringComparison.Ordinal)
                    && d.Key.EndsWith("ColumnHeader_Name", StringComparison.Ordinal))
                .ToDictionary(d => d.Key, d => d.Value);
            var withRoleWord = names
                .Where(kv => kv.Value.IndexOf(roleWord, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(kv => kv.Key + " = " + kv.Value)
                .ToArray();

            // Assert
            Assert.Equal(15, names.Count);
            Assert.Empty(withRoleWord);
        }

        /// <summary>
        /// Verifies that the given arrow button of the log list scrollbar takes its <c>AutomationProperties.Name</c> from
        /// <c>Strings</c> instead of a hardcoded English literal (issue #8643).
        /// </summary>
        /// <param name="partName">The <c>x:Name</c> of the arrow button in the scrollbar template.</param>
        /// <param name="nameKey">The <c>Strings</c> key of the button's automation name.</param>
        [Theory]
        [InlineData("PART_ButtonScrollUp", "Automation_ScrollUpButton_Name")]
        [InlineData("PART_ButtonScrollDown", "Automation_ScrollDownButton_Name")]
        public void ConsoleScrollBarArrowButton_TakesItsNameFromStrings(string partName, string nameKey)
        {
            // Arrange
            var xaml = LoadView("ConsoleView.xaml");
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

            // Act
            var button = xaml.Descendants()
                .Single(e => e.Name.LocalName == "RepeatButton" && e.Attribute(x + "Name")?.Value == partName);

            // Assert
            Assert.Equal("{x:Static resx:Strings." + nameKey + "}", button.Attribute("AutomationProperties.Name")?.Value);
        }

        /// <summary>
        /// Verifies that every resource file names both arrow buttons of the log list scrollbar, each with the culture's
        /// word for its own direction, so no name is missing, left in English or swapped with the other (issue #8643).
        /// </summary>
        /// <param name="resxFile">The resource file under <c>src/Servy.Manager/Resources</c>.</param>
        /// <param name="upWord">The culture's word for "up", as the translation uses it.</param>
        /// <param name="downWord">The culture's word for "down", as the translation uses it.</param>
        [Theory]
        [InlineData("Strings.resx", "Up", "Down")]
        [InlineData("Strings.de.resx", "oben", "unten")]
        [InlineData("Strings.es.resx", "arriba", "abajo")]
        [InlineData("Strings.fr.resx", "haut", "bas")]
        [InlineData("Strings.it.resx", "alto", "basso")]
        [InlineData("Strings.ja.resx", "上", "下")]
        [InlineData("Strings.ko.resx", "위", "아래")]
        [InlineData("Strings.pt-BR.resx", "Cima", "Baixo")]
        [InlineData("Strings.pt-PT.resx", "cima", "baixo")]
        [InlineData("Strings.zh-CN.resx", "上", "下")]
        [InlineData("Strings.zh-TW.resx", "上", "下")]
        public void ConsoleScrollBarArrowButtonNames_SayTheirOwnDirection(string resxFile, string upWord, string downWord)
        {
            // Arrange
            var resx = XDocument.Load(Path.Combine(
                AppConfig.FindRepoRoot(AppContext.BaseDirectory), "src", "Servy.Manager", "Resources", resxFile));

            // Act
            var values = resx.Descendants("data")
                .ToDictionary(e => e.Attribute("name")?.Value ?? string.Empty, e => e.Element("value")?.Value ?? string.Empty);
            values.TryGetValue("Automation_ScrollUpButton_Name", out var up);
            values.TryGetValue("Automation_ScrollDownButton_Name", out var down);

            // Assert
            Assert.Contains(upWord, up, StringComparison.Ordinal);
            Assert.Contains(downWord, down, StringComparison.Ordinal);
            Assert.NotEqual(up, down);
        }

        /// <summary>
        /// Verifies that the column header context menu item that shows or hides the given column has a stable
        /// <c>AutomationId</c> and the shared help text.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <param name="columnName">The <c>x:Name</c> of the column the menu item toggles.</param>
        /// <param name="expectedId">The expected <c>AutomationId</c>.</param>
        [Theory]
        [InlineData("MainWindow.xaml", "ColDisplayName", "ToggleDisplayNameColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColDescription", "ToggleDescriptionColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColStatus", "ToggleStatusColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColStartupType", "ToggleStartupTypeColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColLogOnAs", "ToggleLogOnAsColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColPid", "TogglePidColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColCpu", "ToggleCpuColumnMenuItem")]
        [InlineData("MainWindow.xaml", "ColRam", "ToggleRamColumnMenuItem")]
        [InlineData("LogsView.xaml", "ColLogTime", "ToggleLogsTimeColumnMenuItem")]
        [InlineData("LogsView.xaml", "ColLogLevel", "ToggleLogsLevelColumnMenuItem")]
        [InlineData("LogsView.xaml", "ColLogEventId", "ToggleLogsEventIdColumnMenuItem")]
        public void ToggleColumnMenuItem_HasAnAutomationIdAndHelpText(string relativePath, string columnName, string expectedId)
        {
            // Arrange
            var xaml = LoadView(relativePath);
            var tag = "{x:Reference " + columnName + "}";

            // Act
            var menuItem = xaml.Descendants()
                .Single(e => e.Name.LocalName == "MenuItem" && e.Attribute("Tag")?.Value == tag);

            // Assert
            Assert.Equal(expectedId, menuItem.Attribute("AutomationProperties.AutomationId")?.Value);
            Assert.Equal(ToggleColumnHelpText, menuItem.Attribute("AutomationProperties.HelpText")?.Value);
        }

        /// <summary>
        /// Verifies that the text block with the given <c>AutomationId</c> gives UI Automation the same value as its
        /// <c>Text</c>, so a screen reader announces the PID, the CPU or RAM usage, or the information sentence the
        /// user sees, not a fixed label that replaces it.
        /// </summary>
        /// <param name="relativePath">The view's path relative to <c>src/Servy.Manager/Views</c>, with <c>/</c> separators.</param>
        /// <param name="automationId">The text block's <c>AutomationId</c>.</param>
        [Theory]
        [InlineData("Controls/PidBadgeControl.xaml", "PidValue")]
        [InlineData("PerformanceView.xaml", "CpuUsageLabel")]
        [InlineData("PerformanceView.xaml", "RamUsageLabel")]
        [InlineData("ConsoleView.xaml", "ConsoleInstructions")]
        [InlineData("DependenciesView.xaml", "DependenciesLegendInfo")]
        [InlineData("DependenciesView.xaml", "DependenciesUsageInfo")]
        [InlineData("DependenciesView.xaml", "DependenciesShortcutInfo")]
        [InlineData("LogsView.xaml", "LogsShortcutInfo")]
        [InlineData("LogsView.xaml", "LogsFooterText")]
        [InlineData("MainWindow.xaml", "MainShortcutInfo")]
        [InlineData("MainWindow.xaml", "MainFooterText")]
        public void ValueTextBlock_AutomationNameIsTheShownText(string relativePath, string automationId)
        {
            // Arrange
            var xaml = LoadView(relativePath);

            // Act
            var textBlock = xaml.Descendants()
                .Single(e => e.Name.LocalName == "TextBlock"
                    && e.Attribute("AutomationProperties.AutomationId")?.Value == automationId);
            var text = textBlock.Attribute("Text")?.Value;

            // Assert
            Assert.False(string.IsNullOrEmpty(text));
            Assert.Equal(text, textBlock.Attribute("AutomationProperties.Name")?.Value);
        }
    }
}
