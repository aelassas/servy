using Moq;
using Servy.CLI.Commands;
using Servy.CLI.Options;
using Servy.CLI.Resources;
using Servy.Core.Common;
using Servy.Core.Data;
using Servy.Core.Services;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Servy.CLI.UnitTests.Commands
{
    [Collection(ElevationTestCollection.Name)]
    public class RestartServiceCommandTests : ServiceCommandTestsBase<RestartServiceCommand, RestartServiceOptions>
    {
        protected override RestartServiceCommand CreateCommandInstance() => new RestartServiceCommand(MockServiceManager.Object, MockServiceRepository.Object);

        protected override RestartServiceCommand CreateCommandInstanceWithManager(IServiceManager serviceManager) => new RestartServiceCommand(serviceManager, MockServiceRepository.Object);

        protected override RestartServiceOptions CreateValidOptions(string serviceName) => new RestartServiceOptions { ServiceName = serviceName };

        protected override RestartServiceOptions CreateEmptyOptions(string serviceName) => new RestartServiceOptions { ServiceName = serviceName };

        protected override string ExpectedSuccessMessage(string serviceName) => string.Format(Strings.Msg_RestartSuccess, serviceName);

        protected override string ExpectedGenericActionMessage(string serviceName) => string.Format(Strings.Msg_RestartServiceAction, serviceName);

        protected override string ExpectedSuggestion => Strings.Msg_RestartServiceSuggestion;

        protected override string ExpectedCommandName => "restart";

        protected override void SetupServiceManagerSuccess(Mock<IServiceManager> mockManager, string serviceName)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(Core.Enums.ServiceStartType.Automatic);
            mockManager.Setup(sm => sm.RestartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Success());
        }

        protected override void SetupServiceManagerFailure(Mock<IServiceManager> mockManager, string serviceName, string errorMsg)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(Core.Enums.ServiceStartType.Automatic);
            mockManager.Setup(sm => sm.RestartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(OperationResult.Failure(errorMsg));
        }

        protected override void SetupServiceManagerException<TException>(Mock<IServiceManager> mockManager, string serviceName)
        {
            mockManager.Setup(sm => sm.IsServiceInstalled(serviceName, It.IsAny<CancellationToken>())).Returns(true);
            mockManager.Setup(sm => sm.GetServiceStartupType(serviceName, It.IsAny<CancellationToken>())).Returns(Core.Enums.ServiceStartType.Automatic);
            mockManager.Setup(sm => sm.RestartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>())).Throws<TException>();
        }

        [Fact]
        public Task Execute_ServiceIsDisabled_ReturnsServiceDisabledError() => AssertDisabledStartupTypeIsRefusedAsync();

        [Fact]
        public Task Execute_ServiceIsNotDisabled_DoesNotReadTheStoredRecord() => AssertNonDisabledServiceDoesNotReadTheStoredRecordAsync();

        [Fact]
        public Task Execute_DisabledServiceThatPreservesItsState_SkipsTheDisabledPreCheck() => AssertDisabledServiceThatPreservesItsStateIsNotRefusedAsync();

        [Fact]
        public Task Execute_DisabledServiceWithPreserveServiceStateOff_ReturnsServiceDisabledError() => AssertDisabledServiceWithTheOptionOffIsRefusedAsync();

        [Fact]
        public Task Execute_DisabledServiceWhoseRecordCannotBeRead_ReturnsServiceDisabledError() => AssertDisabledServiceWhoseRecordCannotBeReadIsRefusedAsync();

        [Fact]
        public Task Execute_DisabledServiceWhoseRecordReadIsCancelled_ReturnsCancelledResult() => AssertDisabledServiceWhoseRecordReadIsCancelledReportsCancellationAsync();

        [Fact]
        public void Constructor_NullServiceRepository_ThrowsArgumentNullException()
        {
            // Arrange
            IServiceRepository nullRepository = null;

            // Act & Assert
            Assert.Throws<ArgumentNullException>("serviceRepository", () => new RestartServiceCommand(MockServiceManager.Object, nullRepository));
        }

        [Fact]
        public async Task Execute_ValidOptions_AsksTheManagerToLogTheSuccessfulRestart()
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
                sm => sm.RestartServicePreservingStateAsync(serviceName, true, It.IsAny<CancellationToken>()),
                Times.Once);

            // Exact token, not It.IsAny: a hand-over that passes default matches nothing.
            MockServiceManager.Verify(
                sm => sm.RestartServicePreservingStateAsync(serviceName, true, cts.Token),
                Times.Once);

            cts.Dispose();
        }

        [Fact]
        public async Task Execute_ValidOptions_RestartsThroughThePreservingStateHelperAndNeverThePlainRestart()
        {
            // Arrange
            // A servy-cli restart is an explicit Restart action, so it must go through the helper that applies the preserved
            // startup type in its start phase (#8384). The helper itself calls the plain restart when the option is off, so the
            // command never does.
            const string serviceName = "PreservedService";
            SetupServiceManagerSuccess(MockServiceManager, serviceName);

            // Act
            var result = await ExecuteCommandAsync(Command, CreateValidOptions(serviceName));

            // Assert
            Assert.True(result.IsSuccess);
            MockServiceManager.Verify(
                sm => sm.RestartServicePreservingStateAsync(serviceName, It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Once);
            MockServiceManager.Verify(
                sm => sm.RestartServiceAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }
}
