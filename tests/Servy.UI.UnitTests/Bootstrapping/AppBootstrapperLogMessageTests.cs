using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Testing;
using Servy.UI.Bootstrapping;
using System;
using Xunit;

namespace Servy.UI.UnitTests.Bootstrapping
{
    /// <summary>
    /// Covers <c>AppBootstrapper.WithEnglishLogMessage</c>, which keeps the start-up's embedded-resource extraction failures
    /// in English in the file log while their <see cref="Exception.Message"/> follows the display language (#8335).
    /// </summary>
    public class AppBootstrapperLogMessageTests
    {
        [Fact]
        public void WithEnglishLogMessage_TranslatedUiCulture_StoresEnglishLogTextAndKeepsTheTranslatedMessage()
        {
            // Arrange
            const string english = "Failed to extract embedded resource 'Servy.Service.exe'. The application cannot start safely - see file log for details.";

            using (new UiCultureScope("fr")) // the message is French, the log text must stay English
            {
                var translated = string.Format(Strings.Msg_EmbeddedResourceExtractionFailed, "Servy.Service.exe");
                var exception = new InvalidOperationException(translated);

                // Act
                var result = (InvalidOperationException)TestReflection.InvokeNonPublicStatic(
                    typeof(AppBootstrapper), "WithEnglishLogMessage",
                    exception, nameof(Strings.Msg_EmbeddedResourceExtractionFailed), new object[] { "Servy.Service.exe" });

                // Assert
                Assert.Same(exception, result);
                Assert.Equal(translated, result.Message);
                Assert.NotEqual(english, result.Message);
                Assert.Equal(english, result.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
        }

        [Fact]
        public void WithEnglishLogMessage_BatchExtractionFailureWithoutArguments_StoresEnglishLogTextAndKeepsTheTranslatedMessage()
        {
            // Arrange
            const string english = "Failed to extract embedded resources. The application cannot start safely - see file log for details.";

            using (new UiCultureScope("fr")) // the message is French, the log text must stay English
            {
                var translated = Strings.Msg_EmbeddedResourcesExtractionFailed;
                var exception = new InvalidOperationException(translated);

                // Act
                var result = (InvalidOperationException)TestReflection.InvokeNonPublicStatic(
                    typeof(AppBootstrapper), "WithEnglishLogMessage",
                    exception, nameof(Strings.Msg_EmbeddedResourcesExtractionFailed), new object[0]);

                // Assert
                Assert.Same(exception, result);
                Assert.Equal(translated, result.Message);
                Assert.NotEqual(english, result.Message);
                Assert.Equal(english, result.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
        }
    }
}
