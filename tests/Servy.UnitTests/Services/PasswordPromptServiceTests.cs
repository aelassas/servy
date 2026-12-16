using Moq;
using Servy.Services;
using Servy.Testing;
using Servy.UI;
using Servy.UI.Services;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Servy.UnitTests.Services
{
    /// <summary>
    /// Serializes the tests that change the process-global <see cref="UiHeadless.IsEnabled"/> flag.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class UiHeadlessStateCollection
    {
        public const string Name = "UiHeadless state (Servy.UnitTests)";
    }

    [Collection(UiHeadlessStateCollection.Name)]
    public class PasswordPromptServiceTests
    {
        [Fact]
        public void Constructor_NullDispatcher_ThrowsArgumentNullException()
        {
            // Arrange, Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new PasswordPromptService(null));
            Assert.Equal("dispatcher", ex.ParamName);
        }

        [Fact]
        public async Task PromptForPasswordAsync_InHeadlessMode_ReturnsNullWithoutDispatching()
        {
            // Arrange
            var dispatcher = new Mock<IUiDispatcher>(MockBehavior.Strict);
            var service = new PasswordPromptService(dispatcher.Object);
            var previous = UiHeadless.IsEnabled;
            UiHeadless.IsEnabled = true;
            try
            {
                // Act
                var captured = await ConsoleCapture.RunAsync(() => service.PromptForPasswordAsync(@".\svc-user"));

                // Assert
                Assert.Null(captured.Result);
                Assert.Contains(@"[HEADLESS PASSWORD] .\svc-user -> Auto-answering 'Cancel'.", captured.StdOut);
                dispatcher.VerifyNoOtherCalls();
            }
            finally
            {
                UiHeadless.IsEnabled = previous;
            }
        }

        [Fact]
        public async Task PromptForPasswordAsync_NotHeadless_ReturnsTheDispatchedPromptResult()
        {
            // Arrange
            var dispatcher = new Mock<IUiDispatcher>(MockBehavior.Strict);
            dispatcher
                .Setup(d => d.InvokeAsync(It.IsAny<Func<string>>()))
                .ReturnsAsync("s3cret");
            var service = new PasswordPromptService(dispatcher.Object);
            var previous = UiHeadless.IsEnabled;
            UiHeadless.IsEnabled = false;
            try
            {
                // Act
                var result = await service.PromptForPasswordAsync(@".\svc-user");

                // Assert
                Assert.Equal("s3cret", result);
                dispatcher.Verify(d => d.InvokeAsync(It.IsAny<Func<string>>()), Times.Once);
                dispatcher.VerifyNoOtherCalls();
            }
            finally
            {
                UiHeadless.IsEnabled = previous;
            }
        }
    }
}
