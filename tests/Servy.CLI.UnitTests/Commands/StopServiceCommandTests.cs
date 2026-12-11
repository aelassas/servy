using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Common;
using Servy.Core.Services;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.CLI.UnitTests.Commands
{
    [Collection(ElevationTestCollection.Name)]
    public class StopServiceCommandTests : ServiceCommandTestsBase<StopServiceCommand, StopServiceOptions>
    {
        protected override StopServiceCommand CreateCommandInstance() => new StopServiceCommand(MockServiceManager.Object);

        protected override StopServiceCommand CreateCommandInstanceWithManager(IServiceManager serviceManager) => new StopServiceCommand(serviceManager);

        protected override StopServiceOptions CreateValidOptions(string serviceName) => new StopServiceOptions { ServiceName = serviceName };

        protected override StopServiceOptions CreateEmptyOptions(string serviceName) => new StopServiceOptions { ServiceName = serviceName };

        protected override string ExpectedSuccessMessage(string serviceName) => string.Format(Strings.Msg_StopSuccess, serviceName);

        protected override string ExpectedGenericActionMessage(string serviceName) => string.Format(Strings.Msg_StopServiceAction, serviceName);

        protected override string ExpectedSuggestion => Strings.Msg_StopServiceSuggestion;

        protected override string ExpectedCommandName => "stop";

        protected override void SetupServiceManagerSuccess(Mock<IServiceManager> mockManager, string serviceName)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        }

        protected override void SetupServiceManagerFailure(Mock<IServiceManager> mockManager, string serviceName, string errorMsg)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure(errorMsg));
        }

        protected override void SetupServiceManagerException<TException>(Mock<IServiceManager> mockManager, string serviceName)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).Throws<TException>();
        }

        [Fact]
        public async Task Execute_ValidOptions_AsksTheManagerToLogTheSuccessfulStop()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            const string serviceName = "TestService";
            SetupServiceManagerSuccess(MockServiceManager, serviceName);

            // Act
            var result = await ExecuteCommandAsync(Command, CreateValidOptions(serviceName), cts.Token);

            // Assert
            Assert.True(result.IsSuccess);
            MockServiceManager.Verify(
                sm => sm.StopServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()),
                Times.Once);

            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            MockServiceManager.Verify(
                sm => sm.StopServicePreservingStateAsync(serviceName, true, cts.Token),
                Times.Once);

            cts.Dispose();
        }

        [Fact]
        public async Task Execute_ValidOptions_StopsThroughThePreservingStateHelperAndNeverThePlainStop()
        {
            // Arrange
            // A servy-cli stop is an explicit Stop action, so it must go through the helper that sets Manual once the service
            // has stopped (#8384). The helper itself calls the plain stop, so the command never does.
            const string serviceName = "PreservedService";
            SetupServiceManagerSuccess(MockServiceManager, serviceName);

            // Act
            var result = await ExecuteCommandAsync(Command, CreateValidOptions(serviceName));

            // Assert
            Assert.True(result.IsSuccess);
            MockServiceManager.Verify(
                sm => sm.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Once);
            MockServiceManager.Verify(
                sm => sm.StopServiceAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Execute_ServiceIsDisabled_IsNotRefused()
        {
            // Arrange
            // Unlike start and restart, this verb passes no NotDisabledPreCheck, so a Disabled service must still be handled.
            // Without a Disabled arrangement the loose mock reports an unknown startup type and adding the pre-check stays green.
            const string serviceName = "DisabledStopService";
            SetupServiceManagerSuccess(MockServiceManager, serviceName);
            MockServiceManager.Setup(sm => sm.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(Core.Enums.ServiceStartType.Disabled);

            // Act
            var result = await ExecuteCommandAsync(Command, CreateValidOptions(serviceName));

            // Assert
            Assert.True(result.IsSuccess);
            Assert.Equal(ExpectedSuccessMessage(serviceName), result.Message);
            MockServiceManager.Verify(
                sm => sm.StopServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }
}
