using Servy.Services;
using System;
using System.Collections.Generic;
using System.Security.Principal;
using Xunit;

namespace Servy.UnitTests.Services
{
    public class CurrentUserServiceTests
    {
        [Theory]
        [InlineData(@".\Administrator")]
        [InlineData(@"WS01\Administrator")]
        [InlineData(@".\administrator")]
        [InlineData(@"ws01\ADMINISTRATOR")]
        [InlineData(@"  .\Administrator  ")]
        public void IsCurrentUser_LocalAccountFormOfTheCurrentUserWithoutSids_ReturnsTrue(string userAccount)
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Administrator");

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.True(result);
        }

        [Theory]
        [InlineData(@".\Operator")]
        [InlineData(@"WS02\Administrator")]
        [InlineData(@"CONTOSO\Administrator")]
        [InlineData(@".\Administrator2")]
        [InlineData("Administrator@contoso.com")]
        public void IsCurrentUser_OtherAccountWithoutSids_ReturnsFalse(string userAccount)
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Administrator");

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.False(result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void IsCurrentUser_BlankAccount_ReturnsFalse(string userAccount)
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Administrator");

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.False(result);
        }

        [Theory]
        [InlineData(@"CONTOSO\jdoe")]
        [InlineData(@"contoso\JDOE")]
        public void IsCurrentUser_DomainAccountOfTheCurrentUserWithoutSids_ReturnsTrue(string userAccount)
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"CONTOSO\jdoe");

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void IsCurrentUser_LocalShorthandWhileLoggedOnToADomain_ReturnsFalse()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"CONTOSO\jdoe");

            // Act
            var result = service.IsCurrentUser(@".\jdoe");

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsCurrentUser_BareNameOfADomainUser_TranslatesTheNameUnexpandedAndMatchesBySid()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"CONTOSO\jdoe", currentUserSid: "S-1-5-21-9-9-9-1104");
            service.Sids["jdoe"] = "S-1-5-21-9-9-9-1104";

            // Act
            var result = service.IsCurrentUser("jdoe");

            // Assert
            Assert.True(result);
            Assert.Equal(new[] { "jdoe" }, service.TranslatedNames);
        }

        [Theory]
        [InlineData(@"CONTOSO\jdoe", true)]
        [InlineData(@"CONTOSO\other", false)]
        public void IsCurrentUser_AccountDoesNotTranslateWhileTheCurrentUserSidIsKnown_ComparesTheNames(string userAccount, bool expected)
        {
            // Arrange: no entry in Sids, so the account name does not translate, as when the domain cannot be reached
            var service = new FakeCurrentUserService("WS01", @"CONTOSO\jdoe", currentUserSid: "S-1-5-21-9-9-9-1104");

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(@"CONTOSO\jdoe", true)]
        [InlineData(@"CONTOSO\other", false)]
        public void IsCurrentUser_AccountTranslatesWhileTheCurrentUserSidIsUnknown_ComparesTheNames(string userAccount, bool expected)
        {
            // Arrange: the account has a SID, but the SID of the current user cannot be read
            var service = new FakeCurrentUserService("WS01", @"CONTOSO\jdoe");
            service.Sids[userAccount] = "S-1-5-21-9-9-9-1104";

            // Act
            var result = service.IsCurrentUser(userAccount);

            // Assert
            Assert.Equal(expected, result);
        }

        [Fact]
        public void IsCurrentUser_BareNameWithoutSids_IsNotExpandedToTheMachineName()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Administrator");

            // Act
            var result = service.IsCurrentUser("Administrator");

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsCurrentUser_TranslatedSidMatchesTheCurrentUserSid_ReturnsTrueWhateverTheNames()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Renamed", currentUserSid: "S-1-5-21-1-2-3-1001");
            service.Sids[@"WS01\Administrator"] = "S-1-5-21-1-2-3-1001";

            // Act
            var result = service.IsCurrentUser(@".\Administrator");

            // Assert
            Assert.True(result);
            Assert.Equal(new[] { @"WS01\Administrator" }, service.TranslatedNames);
        }

        [Fact]
        public void IsCurrentUser_TranslatedSidDiffersFromTheCurrentUserSid_ReturnsFalseEvenWhenTheNamesMatch()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", @"WS01\Administrator", currentUserSid: "S-1-5-21-1-2-3-1001");
            service.Sids[@"WS01\Administrator"] = "S-1-5-21-1-2-3-1002";

            // Act
            var result = service.IsCurrentUser(@"WS01\Administrator");

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsCurrentUser_NoSidsAndNoCurrentUserName_ReturnsFalse()
        {
            // Arrange
            var service = new FakeCurrentUserService("WS01", null);

            // Act
            var result = service.IsCurrentUser(@".\Administrator");

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void IsCurrentUser_RealCurrentWindowsUser_ReturnsTrue()
        {
            // Arrange
            var service = new CurrentUserService();
            string currentUserName;
            using (var identity = WindowsIdentity.GetCurrent())
            {
                currentUserName = identity.Name;
            }

            // Act
            var result = service.IsCurrentUser(currentUserName);

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void IsCurrentUser_RealUnknownAccount_ReturnsFalse()
        {
            // Arrange
            var service = new CurrentUserService();

            // Act
            var result = service.IsCurrentUser(@".\servy-no-such-user-8449");

            // Assert
            Assert.False(result);
        }

        /// <summary>
        /// Replaces the Windows lookups of <see cref="CurrentUserService"/> with fixed values.
        /// </summary>
        private sealed class FakeCurrentUserService : CurrentUserService
        {
            private readonly string _machineName;
            private readonly string _currentUserName;
            private readonly string _currentUserSid;

            public FakeCurrentUserService(string machineName, string currentUserName, string currentUserSid = null)
            {
                _machineName = machineName;
                _currentUserName = currentUserName;
                _currentUserSid = currentUserSid;
            }

            public Dictionary<string, string> Sids { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public List<string> TranslatedNames { get; } = new List<string>();

            protected override string MachineName => _machineName;

            protected override string GetCurrentUserName() => _currentUserName;

            protected override string GetCurrentUserSid() => _currentUserSid;

            protected override string TranslateToSid(string accountName)
            {
                TranslatedNames.Add(accountName);
                return Sids.TryGetValue(accountName, out var sid) ? sid : null;
            }
        }
    }
}
