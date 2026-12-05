using Moq;
using Servy.Core.Config;
using Servy.Core.DTOs;
using Servy.Core.Enums;
using Servy.Core.Logging;
using Servy.Core.Native;
using Servy.Core.Resources;
using Servy.Core.Services;
using Servy.Testing;
using System.Diagnostics.Eventing.Reader;   // EventLogException
using System.Security;

namespace Servy.Core.UnitTests.Services
{
    public class EventLogServiceTests
    {
        private EventLogService CreateService(Mock<IEventLogReader> mockReader)
        {
            return new EventLogService(mockReader.Object);
        }

        private ServyEventLogEntry CreateFakeEvent(int id, byte level, DateTime time, string message)
        {
            return new ServyEventLogEntry
            {
                EventId = id,
                Level = Core.Logging.EventLogReader.ParseLevel(level),
                Time = time,
                ProviderName = AppConfig.EventSource,
                Message = message
            };
        }

        private static IEnumerable<ServyEventLogEntry> ThrowingIterator(Exception ex)
        {
            yield return new ServyEventLogEntry { Message = "[service] ok", ProviderName = AppConfig.EventSource };
            throw ex;
        }

        private static IEnumerable<ServyEventLogEntry> CancellingIterator(CancellationTokenSource cts)
        {
            yield return new ServyEventLogEntry { Message = "[service] first", ProviderName = AppConfig.EventSource };

            // Cancelled only after the loop body has run once, so the throw can come from the
            // in-loop checkpoint and from nowhere else
            cts.Cancel();

            yield return new ServyEventLogEntry { Message = "[service] second", ProviderName = AppConfig.EventSource };
        }

        [Fact]
        public void Constructor_WhenReaderIsNull_ThrowsArgumentNullException()
        {
            // Arrange & Act & Assert
            var ex = Assert.Throws<ArgumentNullException>(() => new EventLogService(null!));
            Assert.Equal("reader", ex.ParamName);
        }

        [Fact]
        public void Constructor_WhenSourceNameIsNull_UsesDefaultFromConfig()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();

            // Act
            var service = new EventLogService(mockReader.Object, null);

            // Assert: Use reflection helper to verify the private field _sourceName
            var actualValue = TestReflection.GetField<string>(service, "_sourceName");

            Assert.Equal(AppConfig.EventSource, actualValue);
        }

        [Fact]
        public void Constructor_WhenSourceNameIsProvided_SetsInternalField()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            const string customSource = "MyCustomSource";

            // Act
            var service = new EventLogService(mockReader.Object, customSource);

            // Assert
            var actualValue = TestReflection.GetField<string>(service, "_sourceName");

            Assert.Equal(customSource, actualValue);
        }

        [Fact]
        public void Constructor_WithValidArgs_InitializesCorrectly()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();

            // Act
            var service = new EventLogService(mockReader.Object);

            // Assert
            var actualValue = TestReflection.GetField<object>(service, "_reader");

            Assert.NotNull(actualValue);
            Assert.Same(mockReader.Object, actualValue);
        }

        #region Explicit Branch Coverage Tests for Query String Generation

        [Theory]
        [InlineData("   ")]
        [InlineData("\t")]
        public async Task SearchAsync_WhenSourceNameIsWhitespaceOnly_UsesWildcardQuery(string source)
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) => capturedQuery = xpathQuery)
                      .Returns(Array.Empty<ServyEventLogEntry>());

            var service = new EventLogService(mockReader.Object, source);

            // Act
            await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert: a blank source name is the wildcard mode, never a provider filter on blanks
            Assert.Equal("*", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WhenSourceNameIsPadded_QueriesTheTrimmedProvider()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) => capturedQuery = xpathQuery)
                      .Returns(Array.Empty<ServyEventLogEntry>());

            var service = new EventLogService(mockReader.Object, "  MyCustomSource  ");

            // Act
            await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal("*[System[Provider[@Name='MyCustomSource']]]", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WithNoExplicitFilters_BuildsDefaultSourceSystemQuery()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                {
                    capturedQuery = xpathQuery;
                })
                .Returns(Array.Empty<ServyEventLogEntry>());

            var service = CreateService(mockReader);

            // Act: All system filters are null.
            await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert: Default source name produces the provider-filtered system query exactly
            Assert.NotNull(capturedQuery);
            Assert.Equal($"*[System[Provider[@Name='{AppConfig.EventSource}']]]", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_PassesLogNameAndNewestFirstToTheReader()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(Array.Empty<ServyEventLogEntry>());

            var service = CreateService(mockReader);

            // Act
            await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert: the log to read and the newest-first direction now cross the seam as values,
            // so both are assertable without reflecting over EventLogQuery internals.
            mockReader.Verify(r => r.ReadEvents(
                AppConfig.EventLogName,
                $"*[System[Provider[@Name='{AppConfig.EventSource}']]]",
                true,
                AppConfig.EventLogMaxResults * AppConfig.EventLogPrefetchCushion), Times.Once);
        }

        [Fact]
        public async Task SearchAsync_PopulatedSystemFilterString_BuildsSystemTagQuery()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                {
                    capturedQuery = xpathQuery;
                })
                .Returns(Array.Empty<ServyEventLogEntry>());

            var service = CreateService(mockReader);

            // Act: At least one system filter is explicitly provided (Level)
            await service.SearchAsync(EventLogLevel.Error, null, null, null!, TestContext.Current.CancellationToken);

            // Assert: Verify the system query string construction
            Assert.NotNull(capturedQuery);
            Assert.StartsWith("*[System[", capturedQuery);

            // Assert the full composite clause to verify that both Critical (1) and Error (2) levels are queried.
            Assert.Contains("(Level=1 or Level=2)", capturedQuery);

            Assert.EndsWith("]]", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WhenLevelIsAll_OmitsLevelClauseFromQuery()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                {
                    capturedQuery = xpathQuery;
                })
                .Returns(Array.Empty<ServyEventLogEntry>());

            var service = CreateService(mockReader);

            // Act: EventLogLevel.All is the sentinel for "no level filter" and the Manager's
            // default SelectedLevel, so it must not reach the query as Level=0 (LogAlways),
            // which Servy never writes and which would return an empty log view.
            await service.SearchAsync(EventLogLevel.All, null, null, null!, TestContext.Current.CancellationToken);

            // Assert: All and null produce the same query
            Assert.NotNull(capturedQuery);
            Assert.Equal($"*[System[Provider[@Name='{AppConfig.EventSource}']]]", capturedQuery);
            Assert.DoesNotContain("Level=", capturedQuery);
        }

        #endregion

        #region Security & Allowlist Tests

        [Theory]
        [InlineData("Servy'] | //*")]
        [InlineData("Bad<Source>")]
        [InlineData("Src&Name")]
        public async Task SearchAsync_WhenSourceNameViolatesAllowlist_ThrowsSecurityException(string source)
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var service = new EventLogService(mockReader.Object, source);

            // Act & Assert
            await Assert.ThrowsAsync<SecurityException>(() =>
                service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));
        }

        [Theory]
        [InlineData("Microsoft-Windows-Servy Agent 2.0")]
        [InlineData("Servy_Test-1")]
        public async Task SearchAsync_WhenSourceNameIsUnusualButAllowed_DoesNotThrow(string source)
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(Array.Empty<ServyEventLogEntry>());

            var service = new EventLogService(mockReader.Object, source);

            // Act & Assert
            var ex = await Record.ExceptionAsync(() =>
                service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));

            Assert.Null(ex);
        }

        #endregion

        #region Exception Translation Tests

        [Fact]
        public async Task SearchAsync_WhenReaderThrowsEventLogException_ThrowsInvalidOperationException()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(ThrowingIterator(new EventLogException("Service stopped")));

            var service = CreateService(mockReader);

            // Act & Assert
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));

            Assert.Equal(Strings.Msg_EventLogUnavailable, ex.Message);
            Assert.IsType<EventLogException>(ex.InnerException);
        }

        [Fact]
        public async Task SearchAsync_WhenReaderThrowsUnauthorizedAccessException_ThrowsSecurityException()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(ThrowingIterator(new UnauthorizedAccessException("Access denied")));

            var service = CreateService(mockReader);

            // Act & Assert
            var ex = await Assert.ThrowsAsync<SecurityException>(() =>
                service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));

            Assert.Equal(Strings.Msg_EventLogAccessDenied, ex.Message);
            Assert.IsType<UnauthorizedAccessException>(ex.InnerException);
        }

        [Fact]
        public async Task SearchAsync_WhenReaderThrowsEventLogException_StoresEnglishLogMessage()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(ThrowingIterator(new EventLogException("Service stopped")));

            var service = CreateService(mockReader);
            const string english = "Cannot access Windows Event Log. Ensure the 'Windows Event Log' service is running and the query is valid.";

            using (new UiCultureScope("fr")) // the message is French, the log text must stay English
            {
                // Act
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));

                // Assert
                Assert.NotEqual(english, ex.Message);
                Assert.Equal(english, ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
        }

        [Fact]
        public async Task SearchAsync_WhenReaderThrowsUnauthorizedAccessException_StoresEnglishLogMessage()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(ThrowingIterator(new UnauthorizedAccessException("Access denied")));

            var service = CreateService(mockReader);
            const string english = "Access denied to Windows Event Log. Please ensure the application is running with sufficient privileges (Administrator).";

            using (new UiCultureScope("fr")) // the message is French, the log text must stay English
            {
                // Act
                var ex = await Assert.ThrowsAsync<SecurityException>(() =>
                    service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken));

                // Assert
                Assert.NotEqual(english, ex.Message);
                Assert.Equal(english, ex.Data[NativeMethodsHelpers.LogMessageDataKey]);
            }
        }

        #endregion

        [Fact]
        public async Task SearchAsync_NoFilters_ReturnsResult()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(1, 2, DateTime.UtcNow, "[service] error happened");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal(EventLogLevel.Error, entry.Level);
        }

        [Fact]
        public async Task SearchAsync_WithLevelFilter_ReturnsCorrectLevel()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(2, 3, DateTime.UtcNow, "[service] warning");
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                      {
                          capturedQuery = xpathQuery;
                      })
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(EventLogLevel.Warning, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal(EventLogLevel.Warning, entry.Level);

            // The entry's level is read back from the fixture: SearchAsync filters by level only through
            // the XPath query, so the non-Error arm of the level clause is pinned by the query alone.
            Assert.Equal($"*[System[Provider[@Name='{AppConfig.EventSource}'] and Level=3]]", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WithStartDateAndEndDate_AppendsBothFilters()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(3, 4, DateTime.UtcNow, "[service] info");
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                      {
                          capturedQuery = xpathQuery;
                      })
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            var start = DateTime.UtcNow.AddDays(-1);
            var end = DateTime.UtcNow.AddDays(1);

            // Act
            var result = await service.SearchAsync(null, start, end, null!, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal(EventLogLevel.Information, entry.Level);

            mockReader.Verify(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()), Times.Once);

            // Assert: both bounds are local calendar days converted to UTC - the caller's
            // time of day is discarded and the end bound is widened to the last tick of the day
            var expectedStartUtc = DateTime.SpecifyKind(start.Date, DateTimeKind.Local).ToUniversalTime();
            var expectedEndUtc = DateTime.SpecifyKind(end.Date.AddDays(1).AddTicks(-1), DateTimeKind.Local).ToUniversalTime();

            Assert.NotNull(capturedQuery);
            Assert.Contains($"TimeCreated[@SystemTime >= '{expectedStartUtc:o}']", capturedQuery);
            Assert.Contains($"TimeCreated[@SystemTime <= '{expectedEndUtc:o}']", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WithOnlyEndDate_AppendsFilterCorrectly()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(4, 0, DateTime.UtcNow, "[service] unknown level");
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                      {
                          capturedQuery = xpathQuery;
                      })
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            var end = DateTime.UtcNow;

            // Act
            var result = await service.SearchAsync(null, null, end, null!, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal(EventLogLevel.Information, entry.Level);

            mockReader.Verify(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()), Times.Once);

            // Assert: only the upper bound is emitted, widened to the last tick of the local day
            var expectedEndUtc = DateTime.SpecifyKind(end.Date.AddDays(1).AddTicks(-1), DateTimeKind.Local).ToUniversalTime();

            Assert.NotNull(capturedQuery);
            Assert.Contains($"TimeCreated[@SystemTime <= '{expectedEndUtc:o}']", capturedQuery);
            Assert.DoesNotContain("SystemTime >=", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WithKeyword_AddsKeywordFilter()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(5, 2, DateTime.UtcNow, "[service] servy failed");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, "servy", TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Contains("servy", entry.Message);
        }

        [Fact]
        public async Task SearchAsync_WithKeywordInDifferentCase_StillMatches()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(5, 2, DateTime.UtcNow, "[service] Servy failed");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, "SERVY FAILED", TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal("[service] Servy failed", entry.Message);
        }

        [Fact]
        public async Task SearchAsync_MultipleEntries()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt1 = CreateFakeEvent(5, 2, DateTime.UtcNow, "[service] servy failed");
            var fakeEvt2 = CreateFakeEvent(6, 2, DateTime.UtcNow.AddHours(-1), "[service] servy failed");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt1, fakeEvt2 });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, string.Empty, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(2, result.Count());
        }

        [Theory]
        [InlineData("servy failed")]
        [InlineData("[service servy failed")]
        [InlineData("service] servy failed")]
        public async Task Search_MessageWithoutBracketFormat_IsExcluded(string message)
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(5, 2, DateTime.UtcNow, message);
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(result);
        }

        [Fact]
        public async Task SearchAsync_WithKeyword_NoMatch()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var fakeEvt = CreateFakeEvent(5, 2, DateTime.UtcNow, "[service] servy failed");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, "unknown", TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(result);
        }

        [Fact]
        public async Task SearchAsync_PreservesEntryTimestamp()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var timestamp = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var fakeEvt = CreateFakeEvent(6, 4, timestamp, "[service] valid time");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(new[] { fakeEvt });

            var service = CreateService(mockReader);

            // Act
            var result = await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(result);
            Assert.Equal(timestamp, entry.Time);
        }

        [Fact]
        public async Task SearchAsync_ShouldReturnEmptyCollectionWhenFormatDescriptionIsNull()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var evt = CreateFakeEvent(1, 1, DateTime.UtcNow, null!);
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>())).Returns(new[] { evt });

            var service = CreateService(mockReader);

            // Act
            var results = await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            Assert.Empty(results);
        }

        [Fact]
        public async Task SearchAsync_WhenLevelIsNull_OmitsLevelClauseFromQuery()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) =>
                {
                    capturedQuery = xpathQuery;
                })
                .Returns(Array.Empty<ServyEventLogEntry>());

            var service = CreateService(mockReader);

            // Act
            await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            Assert.NotNull(capturedQuery);
            Assert.DoesNotContain("Level=", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_ShouldThrowWhenCancelled()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var evt = CreateFakeEvent(1, 1, DateTime.UtcNow, "[service] Message");
            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>())).Returns(new[] { evt });

            var service = CreateService(mockReader);
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();

                // Act & Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    service.SearchAsync(null, null, null, null!, cts.Token));
            }
        }

        [Fact]
        public async Task SearchAsync_WhenCancelledDuringEnumeration_Throws()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();

            using (var cts = new CancellationTokenSource())
            {
                // The token is still uncancelled when SearchAsync is called, so Task.Run does run
                // the delegate and the cancellation can only come from the in-loop checkpoint
                mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                          .Returns(CancellingIterator(cts));

                var service = CreateService(mockReader);

                // Act & Assert
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    service.SearchAsync(null, null, null, null!, cts.Token));
            }
        }

        [Fact]
        public async Task SearchAsync_WhenSourceNameIsEmpty_UsesWildcardQuery()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            string? capturedQuery = null;

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Callback<string, string, bool, int>((logName, xpathQuery, newestFirst, limit) => capturedQuery = xpathQuery)
                      .Returns(Array.Empty<ServyEventLogEntry>());

            // Inject string.Empty to force systemFilterString to be empty
            var service = new EventLogService(mockReader.Object, string.Empty);

            // Act
            await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert: Hits the 'true' branch of the ternary
            Assert.Equal("*", capturedQuery);
        }

        [Fact]
        public async Task SearchAsync_WhenResultsExceedMaxResults_BreaksLoop()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();

            const int limit = AppConfig.EventLogMaxResults;

            // Feed one more than the service's cap (limit + 1) so the 'break' is forced.
            // Ascending time values (+i) keep the mock data unsorted, so OrderByDescending has to reverse it.
            var excessiveResults = Enumerable.Range(1, limit + 1)
                .Select(i => CreateFakeEvent(
                    id: i,
                    level: 4,
                    time: DateTime.UtcNow.AddSeconds(i), // Varying ascending time for genuine Sort coverage
                    message: $"[service] Message {i}"))
                .ToList();

            mockReader.Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                      .Returns(excessiveResults);

            var service = CreateService(mockReader);

            // Act
            var results = await service.SearchAsync(null, null, null, null!, TestContext.Current.CancellationToken);

            // Assert
            // 1. Verify the loop broke exactly at the limit
            var resultsList = results.ToList();
            Assert.Equal(limit, resultsList.Count);

            // 2. Verify the list is fully ordered (covers the .OrderByDescending branch rigorously)
            for (int k = 1; k < resultsList.Count; k++)
            {
                Assert.True(resultsList[k - 1].Time >= resultsList[k].Time,
                    $"Results are out of sequence at index {k}. Elements must be monotonically ordered by descending time across the entire dataset.");
            }
        }

        [Fact]
        public async Task SearchAsync_WildcardMode_FiltersOutNonServyProviderEvents()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var matchingEvent = CreateFakeEvent(1, 4, DateTime.UtcNow, "[Service] Servy event log entry");
            matchingEvent.ProviderName = AppConfig.EventSource;

            var nonMatchingEvent = CreateFakeEvent(2, 4, DateTime.UtcNow, "[Service] Unrelated system event entry");
            nonMatchingEvent.ProviderName = "Microsoft-Windows-Kernel-General";

            mockReader
                .Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Returns(new[] { matchingEvent, nonMatchingEvent });

            var service = new EventLogService(mockReader.Object, string.Empty);

            // Act
            var results = await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(results);
            Assert.Equal(1, entry.EventId);
            Assert.Equal(AppConfig.EventSource, entry.ProviderName);
        }

        [Fact]
        public async Task SearchAsync_NamedSource_KeepsAnEventWhoseProviderIsNotTheDefaultSource()
        {
            // Arrange: with a source name the XPath query is the only provider filter
            var mockReader = new Mock<IEventLogReader>();
            var evt = CreateFakeEvent(1, 4, DateTime.UtcNow, "[Service] custom source entry");
            evt.ProviderName = "MyCustomSource";
            mockReader
                .Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Returns(new[] { evt });
            var service = new EventLogService(mockReader.Object, "MyCustomSource");

            // Act
            var results = await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(results);
            Assert.Equal("MyCustomSource", entry.ProviderName);
        }

        [Theory]
        [InlineData("SERVY")]        // case differs from AppConfig.EventSource
        [InlineData("Servy.Host")]   // contains AppConfig.EventSource
        public async Task SearchAsync_WildcardMode_KeepsProvidersThatContainTheSourceNameInAnyCase(string providerName)
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var evt = CreateFakeEvent(1, 4, DateTime.UtcNow, "[Service] entry");
            evt.ProviderName = providerName;
            mockReader
                .Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Returns(new[] { evt });
            var service = new EventLogService(mockReader.Object, string.Empty);

            // Act
            var results = await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(results);
            Assert.Equal(providerName, entry.ProviderName);
        }

        [Fact]
        public async Task SearchAsync_WildcardMode_DropsAnEventWithoutAProviderName()
        {
            // Arrange
            var mockReader = new Mock<IEventLogReader>();
            var withoutProvider = CreateFakeEvent(1, 4, DateTime.UtcNow, "[Service] no provider");
            withoutProvider.ProviderName = null!;
            var servyEvent = CreateFakeEvent(2, 4, DateTime.UtcNow, "[Service] Servy entry");
            mockReader
                .Setup(r => r.ReadEvents(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
                .Returns(new[] { withoutProvider, servyEvent });
            var service = new EventLogService(mockReader.Object, string.Empty);

            // Act
            var results = await service.SearchAsync(null, null, null, null, TestContext.Current.CancellationToken);

            // Assert
            var entry = Assert.Single(results);
            Assert.Equal(2, entry.EventId);
        }
    }
}
