using Servy.Design;
using System.Threading.Tasks;
using Xunit;

namespace Servy.UnitTests.Design
{
    public class DesignTimePasswordPromptServiceTests
    {
        [Fact]
        public async Task PromptForPasswordAsync_ReportsThePromptAsCanceled()
        {
            // Arrange
            var service = new DesignTimePasswordPromptService();

            // Act
            var password = await service.PromptForPasswordAsync(@".\username");

            // Assert
            Assert.Null(password);
        }
    }
}
