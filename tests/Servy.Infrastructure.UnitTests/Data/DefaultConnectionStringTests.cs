using Servy.Core.Config;
using System.Data.SQLite;
using Xunit;

namespace Servy.Infrastructure.UnitTests.Data
{
    public class DefaultConnectionStringTests
    {
        [Fact]
        public void DefaultConnectionString_SetsAFiveSecondBusyTimeout()
        {
            // Arrange
            var builder = new SQLiteConnectionStringBuilder(AppConfig.DefaultConnectionString);

            // Act
            var busyTimeout = builder.BusyTimeout;

            // Assert
            // System.Data.SQLite reads the key "BusyTimeout"; a spelling it does not know is ignored and leaves 0.
            Assert.Equal(5000, busyTimeout);
        }
    }
}
