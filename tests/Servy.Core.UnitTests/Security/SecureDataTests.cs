using Moq;
using Servy.Core.Config;
using Servy.Core.Logging;
using Servy.Core.Security;
using Servy.Testing;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Servy.Core.UnitTests.Security
{
    public class SecureDataTests
    {
        private readonly byte[] _key = new byte[32]; // AES-256
        private readonly byte[] _iv = new byte[16];  // AES block size
        private readonly Mock<IProtectedKeyProvider> _mockProvider;

        public SecureDataTests()
        {
            for (var i = 0; i < _key.Length; i++) _key[i] = (byte)i;
            for (var i = 0; i < _iv.Length; i++) _iv[i] = (byte)(i + 1);

            _mockProvider = new Mock<IProtectedKeyProvider>();

            // Use .Clone() so the class clearing the array doesn't wipe the test's key
            _mockProvider.Setup(x => x.GetKey()).Returns(() => (byte[])_key.Clone());
            _mockProvider.Setup(x => x.GetIV()).Returns(() => (byte[])_iv.Clone());
        }

        #region Initialization & Constraints

        [Fact]
        public void Constructor_NullProvider_Throws()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => new SecureData(null));
        }

        [Fact]
        public void Constructor_KeyProviderThrows_RethrowsOriginalException()
        {
            // Arrange
            var mockProvider = new Mock<IProtectedKeyProvider>();
            mockProvider.Setup(p => p.GetKey()).Throws(new InvalidOperationException("DPAPI unavailable"));

            // Act & Assert: the constructor's cleanup catch must rethrow the original exception
            // unchanged, not swallow it or replace it.
            var ex = Assert.Throws<InvalidOperationException>(() => new SecureData(mockProvider.Object));
            Assert.Equal("DPAPI unavailable", ex.Message);
        }

        [Fact]
        public void Encrypt_Null_Throws()
        {
            // Arrange
            string input = null;
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                Assert.Throws<ArgumentNullException>(() => sp.Encrypt(input));
            }
        }

        [Fact]
        public void Encrypt_Empty_Throws()
        {
            // Arrange
            string input = string.Empty;
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                Assert.Throws<ArgumentException>(() => sp.Encrypt(input));
            }
        }

        #endregion

        #region Core Encryption/Decryption Logic

        [Fact]
        public void EncryptV2_HandlesComplexCharacters_Successfully()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Testing multi-byte character boundary safety (Emoji uses 4 bytes)
                var original = "Security is key! 🛡️🔐";

                // Act
                var encrypted = sp.Encrypt(original);
                var decrypted = sp.Decrypt(encrypted);

                // Assert
                Assert.Equal(original, decrypted);
                Assert.Contains("SERVY_ENC:v2:", encrypted);
            }
        }

        [Fact]
        public void Encrypt_SamePlaintextTwice_UsesAFreshIvEachTime()
        {
            // Arrange
            const string marker = "SERVY_ENC:v2:";
            const string secret = "MySecret123";
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act
                var first = sp.Encrypt(secret);
                var second = sp.Encrypt(secret);

                // Assert
                var firstIv = Convert.FromBase64String(first.Substring(marker.Length)).Take(16).ToArray();
                var secondIv = Convert.FromBase64String(second.Substring(marker.Length)).Take(16).ToArray();

                Assert.NotEqual(first, second);
                Assert.NotEqual(firstIv, secondIv);
                Assert.Contains(firstIv, b => b != 0);
                Assert.Equal(secret, sp.Decrypt(first));
                Assert.Equal(secret, sp.Decrypt(second));
            }
        }

        [Theory]
        [InlineData("SERVY_ENC:v1:")]
        [InlineData("SERVY_ENC:")]
        [InlineData("")]
        public void DecryptedV1_WithVariousPrefixes_Works(string prefix)
        {
            // Arrange
            if (!AppConfig.AllowLegacyV1Decryption)
            {
                // Skip this test if legacy decryption is disabled
                return;
            }

            using (var sp = new SecureData(_mockProvider.Object))
            {
                var secret = "LegacySecret";
                var rawV1Base64 = SecureDataHelper.CreateLegacyV1Base64(_key, _iv, secret);
                var fullCipherWithPrefix = prefix + rawV1Base64;

                // Act
                var decrypted = sp.Decrypt(fullCipherWithPrefix);

                // Assert
                Assert.Equal(secret, decrypted);
            }
        }

        [Fact]
        public void Decrypt_UnmarkedStrictBase64_LegacyDecryptionFails_ReturnsRawInputAsPlaintext()
        {
            // Arrange
            if (!AppConfig.AllowLegacyV1Decryption)
            {
                // Skip this test if legacy decryption is disabled
                return;
            }

            // 10 raw bytes -> "AQIDBAUGBwgJCg==": strictly Base64 (length is a multiple of 4, every
            // character is in the standard alphabet and the only padding is trailing), so the unmarked
            // payload reaches DecryptV1 - but 10 bytes is not a whole number of AES blocks, so the
            // CryptoStream read throws CryptographicException and the defensive fallback must catch it.
            var corruptLegacyPayload = Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });

            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act
                var result = sp.Decrypt(corruptLegacyPayload);

                // Assert
                // The documented fallback returns the input unchanged rather than propagating the failure.
                Assert.Equal(corruptLegacyPayload, result);
            }
        }

        #endregion

        #region Branch Coverage: Fallbacks & Tampering

        [Fact]
        public void Decrypt_Null_ThrowsArgumentNullException()
        {
            // Arrange
            string input = null;
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                var ex = Assert.Throws<ArgumentNullException>(() => sp.Decrypt(input));

                // Assert
                // Verify the parameter name matches for extra precision
                Assert.Equal("cipherText", ex.ParamName);
            }
        }

        [Fact]
        public void Decrypt_Empty_ThrowsArgumentException()
        {
            // Arrange
            string input = string.Empty;
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                var ex = Assert.Throws<ArgumentException>(() => sp.Decrypt(input));

                // Assert
                // Verify the parameter name matches for extra precision
                Assert.Equal("cipherText", ex.ParamName);
            }
        }

        [Fact]
        public void Decrypt_UnmarkedStrictBase64_WhenLegacyDisabled_ThrowsSecureDataLegacyBlockedException()
        {
            // Arrange
            if (AppConfig.AllowLegacyV1Decryption)
            {
                // Test targets disabled legacy v1 decryption policy
                return;
            }

            const string plaintextToEncrypt = "UnmarkedLegacyPayload";
            string rawBase64Ciphertext = SecureDataHelper.CreateLegacyV1Base64(_key, _iv, plaintextToEncrypt);

            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                var ex = Assert.Throws<SecureDataLegacyBlockedException>(() => sp.Decrypt(rawBase64Ciphertext));
                Assert.Contains("Raw legacy ciphertext detected", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_MarkedV1_WhenLegacyDisabled_ThrowsSecureDataLegacyBlockedException()
        {
            // Arrange
            if (AppConfig.AllowLegacyV1Decryption)
            {
                // Test targets disabled legacy v1 decryption policy
                return;
            }

            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                var ex = Assert.Throws<SecureDataLegacyBlockedException>(() => sp.Decrypt("SERVY_ENC:v1:anything"));
                Assert.Contains("Legacy v1 decryption is disabled in this version", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_UnmarkedNonBase64_ReturnsRawInput()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                string input = "NotBase64!";

                // Act
                var result = sp.Decrypt(input);

                // Assert
                // Unmarked strings still return as-is for backward compatibility
                Assert.Equal(input, result);
            }
        }

        [Fact]
        public void Decrypt_MarkedButInvalidFormat_ThrowsIntegrityException()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                string input = "SERVY_ENC:NotBase64!";

                // Act
                // Since the string has a marker, it MUST succeed or fail loud.
                // Returning a substring is no longer permitted as it masks integrity issues.
                var ex = Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(input));

                // Assert: a payload without a version tag is cut at 8 characters, never echoed whole (#1382)
                Assert.Equal("Unsupported encryption version marker: 'NotBase6'", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_MarkedUnknownVersionLongerThanTheSnippetCap_IsCutAtEightCharacters()
        {
            // Arrange: a 14-character tag in front of the colon, so the cap and not the colon decides the cut
            using (var sp = new SecureData(_mockProvider.Object))
            {
                string input = "SERVY_ENC:LongVersionTag:payload";

                // Act
                var ex = Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(input));

                // Assert
                Assert.Equal("Unsupported encryption version marker: 'LongVers'", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_MarkedUnknownVersionWithEmbeddedColon_ThrowsWithTruncatedSnippet()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // "v3:payload" carries an unrecognized version tag followed by a colon, so the
                // snippet is capped at the tag. The "SERVY_ENC:NotBase64!" case has no
                // colon at all and pins the other arm of that cap.
                string input = "SERVY_ENC:v3:payload";

                // Act & Assert
                // The message must not echo the rest of the payload back to the caller.
                var ex = Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(input));
                Assert.Contains("Unsupported encryption version marker: 'v3'", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_TamperedV2_ThrowsIntegrityException()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                var original = "MySecret123";

                // Encrypting creates a valid v2 payload: [IV + Ciphertext + HMAC]
                var encrypted = sp.Encrypt(original);

                // 1. Extract the Base64 payload after the "SERVY_ENC:v2:" marker
                var lastColonIndex = encrypted.LastIndexOf(':');
                var rawBase64 = encrypted.Substring(lastColonIndex + 1);
                byte[] data = Convert.FromBase64String(rawBase64);

                // 2. Tamper with the ciphertext
                // Flipping a bit here ensures the HMAC-SHA256 signature will no longer match.
                data[20] ^= 0x01;

                var tampered = "SERVY_ENC:v2:" + Convert.ToBase64String(data);

                // 3. Act & Assert
                // The Decrypt method now recognizes the v2 marker and enforces integrity.
                // It must throw an exception rather than returning tampered "junk".
                var ex = Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(tampered));

                // Assert
                // Verify the error message relates to the integrity check
                Assert.Contains("HMAC integrity check failed", ex.Message);
            }
        }

        [Fact]
        public void Decrypt_V2ValidHmacButInvalidPadding_WrapsAesFailureAsIntegrityException()
        {
            // Arrange
            // Every other v2 tamper test flips a byte of a genuine Encrypt output, so the HMAC check
            // rejects the payload before AES runs. This payload carries a CORRECT HMAC over a block
            // that is not PKCS7-padded, so it reaches the decryptor and fails there.
            // The derivation mirrors SecureData's private DeriveHkdf (HMAC-SHA256 extract + one
            // expand block) and its HkdfSalt / "V2_AES_ENCRYPTION" / "V2_HMAC_AUTHENTICATION" inputs.
            var salt = Encoding.UTF8.GetBytes("Servy.Core.Security.v2.Salt");
            var encKey = DeriveHkdf(_key, salt, "V2_AES_ENCRYPTION");
            var hmacKey = DeriveHkdf(_key, salt, "V2_HMAC_AUTHENTICATION");

            var iv = new byte[16];
            byte[] ciphertext;
            using (var aes = Aes.Create())
            {
                aes.Key = encKey;
                aes.IV = iv;

                // One all-zero block, unpadded: its decrypted last byte is 0x00, never a valid PKCS7 pad.
                aes.Padding = PaddingMode.None;
                using (var encryptor = aes.CreateEncryptor())
                {
                    ciphertext = encryptor.TransformFinalBlock(new byte[16], 0, 16);
                }
            }

            var signed = new byte[iv.Length + ciphertext.Length];
            Buffer.BlockCopy(iv, 0, signed, 0, iv.Length);
            Buffer.BlockCopy(ciphertext, 0, signed, iv.Length, ciphertext.Length);

            byte[] hmac;
            using (var hmacSha = new HMACSHA256(hmacKey))
            {
                hmac = hmacSha.ComputeHash(signed);
            }

            var combined = new byte[signed.Length + hmac.Length];
            Buffer.BlockCopy(signed, 0, combined, 0, signed.Length);
            Buffer.BlockCopy(hmac, 0, combined, signed.Length, hmac.Length);

            var payload = "SERVY_ENC:v2:" + Convert.ToBase64String(combined);

            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act
                var ex = Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(payload));

                // Assert
                // Assert.Throws matches the exact type, so removing the wrap (which would let the raw
                // CryptographicException through the outer rethrow) fails here; the message prefix
                // separates this arm from the HMAC arm.
                Assert.StartsWith("AES decryption failed:", ex.Message);
                Assert.IsAssignableFrom<CryptographicException>(ex.InnerException);
            }
        }

        /// <summary>
        /// Derives a 32-byte sub-key the same way SecureData's private DeriveHkdf does: an
        /// HMAC-SHA256 extract over the master key, then a single expand block over the info label.
        /// </summary>
        /// <param name="ikm">The master key material the key provider returns.</param>
        /// <param name="salt">The HKDF salt; SecureData uses a fixed, versioned value.</param>
        /// <param name="info">The context label, for example "V2_AES_ENCRYPTION".</param>
        /// <returns>The 32-byte derived sub-key.</returns>
        private static byte[] DeriveHkdf(byte[] ikm, byte[] salt, string info)
        {
            byte[] prk;
            using (var hmacExtract = new HMACSHA256(salt))
            {
                prk = hmacExtract.ComputeHash(ikm);
            }

            var infoBytes = Encoding.UTF8.GetBytes(info);
            var buffer = new byte[infoBytes.Length + 1];
            Buffer.BlockCopy(infoBytes, 0, buffer, 0, infoBytes.Length);
            buffer[buffer.Length - 1] = 0x01;

            using (var hmacExpand = new HMACSHA256(prk))
            {
                return hmacExpand.ComputeHash(buffer);
            }
        }

        [Fact]
        public void Decrypt_MarkedInvalidBase64_ThrowsException()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // This string has a marker, so the Decrypt method will attempt to decode it.
                // It is no longer allowed to "swallow" the failure and return the junk string.
                var tampered = "SERVY_ENC:v2:!!!NotBase64!!!";

                // Act & Assert
                // Invalid Base64 strings must always be caught and wrapped by the cryptographic
                // provider to guarantee a deterministic SecureDataIntegrityException surface.
                Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(tampered));
            }
        }

        [Fact]
        public void DecryptV2_Internal_InvalidBase64_Throws()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                var invalidBase64 = "!!!NotBase64!!!";

                // Act & Assert
                // TestReflection natively unwraps TargetInvocationException to restore the original exception frame context
                Assert.Throws<SecureDataIntegrityException>(() =>
                    TestReflection.InvokeNonPublic(sp, "DecryptV2", new object[] { invalidBase64 }));
            }
        }

        [Fact]
        public void Decrypt_UnmarkedLegacyCiphertextContainingASlash_WhenLegacyDisabled_IsRefusedNotReturned()
        {
            // Arrange
            if (AppConfig.AllowLegacyV1Decryption)
            {
                // Skip this test if legacy decryption is enabled
                return;
            }

            // "Z0Kq/vFmziq7aJ8//yXjhw==": uses '/', 'Z', 'z' and '0'
            string rawBase64Ciphertext = SecureDataHelper.CreateLegacyV1Base64(_key, _iv, "LegacySecret1");
            Assert.Contains("/", rawBase64Ciphertext);

            using (var sp = new SecureData(_mockProvider.Object))
            {
                // Act & Assert
                Assert.Throws<SecureDataLegacyBlockedException>(() => sp.Decrypt(rawBase64Ciphertext));
            }
        }

        [Theory]
        [InlineData(32)]   // a whole HMAC, no room for the IV
        [InlineData(47)]   // one byte below IV + HMAC
        public void DecryptV2_PayloadShorterThanIvPlusHmac_ThrowsInsufficientLength(int length)
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                var shortPayloadBase64 = Convert.ToBase64String(new byte[length]);

                // Act
                var ex = Assert.Throws<SecureDataIntegrityException>(() =>
                    TestReflection.InvokeNonPublic(sp, "DecryptV2", new object[] { shortPayloadBase64 }));

                // Assert
                Assert.Contains("V2 payload length is insufficient.", ex.Message);
            }
        }

        [Fact]
        public void DecryptV2_PayloadTooShort_Throws()
        {
            // Arrange
            using (var sp = new SecureData(_mockProvider.Object))
            {
                // A v2 payload must be at least 48 bytes (16-byte IV + 32-byte HMAC); ciphertext is additional.
                // We provide only 10 bytes here.
                var shortPayloadBase64 = Convert.ToBase64String(new byte[10]);

                // Act & Assert
                // TestReflection unwraps TargetInvocationException cleanly to target the inner exception directly
                var ex = Assert.Throws<SecureDataIntegrityException>(() =>
                    TestReflection.InvokeNonPublic(sp, "DecryptV2", new object[] { shortPayloadBase64 }));

                // Assert
                Assert.Contains("V2 payload length is insufficient.", ex.Message);
            }
        }

        #endregion

        #region Dispose Tests

        [Fact]
        public void Encrypt_ShouldThrowObjectDisposedException_WhenDisposed()
        {
            // Arrange
            var sp = new SecureData(_mockProvider.Object);
            sp.Dispose();

            // Act & Assert
            var exception = Assert.Throws<ObjectDisposedException>(() =>
                sp.Encrypt("Sensitive Data"));

            // Assert
            // Verify the exception mentions the correct class name
            Assert.Contains(nameof(SecureData), exception.ObjectName);
        }

        [Fact]
        public void Decrypt_ShouldThrowObjectDisposedException_WhenDisposed()
        {
            // Arrange
            var sp = new SecureData(_mockProvider.Object);
            sp.Dispose();

            // Act & Assert
            var exception = Assert.Throws<ObjectDisposedException>(() =>
                sp.Decrypt("SERVY_ENC:v2:dummy_payload"));

            // Assert
            Assert.Contains(nameof(SecureData), exception.ObjectName);
        }

        [Fact]
        public void Methods_ShouldWorkBeforeDisposal_ButThrowAfter()
        {
            // Arrange
            var sp = new SecureData(_mockProvider.Object);
            const string plainText = "SecureMessage";

            // Act 1: Should succeed before disposal
            var cipher = sp.Encrypt(plainText);

            // Assert 1
            Assert.NotNull(cipher);

            // Act 2: Dispose
            sp.Dispose();

            // Assert 2: Subsequent calls must fail
            Assert.Throws<ObjectDisposedException>(() => sp.Encrypt(plainText));
            Assert.Throws<ObjectDisposedException>(() => sp.Decrypt(cipher));
        }

        [Fact]
        public void Dispose_ZeroesV2KeyMaterialAndHandlesIdempotency()
        {
            // Arrange: Setup Mock Provider with dummy key data
            var mockProvider = new Mock<IProtectedKeyProvider>();
            byte[] dummyKey = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            byte[] dummyIv = { 10, 20, 30, 40, 50, 60, 70, 80 };

            mockProvider.Setup(p => p.GetKey()).Returns((byte[])dummyKey.Clone());
            mockProvider.Setup(p => p.GetIV()).Returns((byte[])dummyIv.Clone());

            var secureData = new SecureData(mockProvider.Object);

            // To verify zeroing, we use Reflection to grab the internal byte arrays.
            // This is necessary because the fields are private and we need to check
            // the content of the memory after Dispose.
            // Only the two v2 sub-keys exist in shipped builds: _v1MasterKey and _v1StaticIv are
            // assigned solely inside the AllowLegacyV1Decryption const-gated block in the constructor,
            // so there is no v1 material to zero here. See #2193, #2215.
            var v2Enc = TestReflection.GetField<byte[]>(secureData, "_v2EncryptionKey");
            var v2Hmac = TestReflection.GetField<byte[]>(secureData, "_v2HmacKey");

            // Pre-condition check: Ensure keys are not zero before Dispose
            Assert.Contains(v2Enc, b => b != 0);

            // Act 1: First Dispose (Covers all null-checks and zeroing logic)
            secureData.Dispose();

            // Assert 1: Verify all memory is zeroed
            Assert.All(v2Enc, b => Assert.Equal(0, b));
            Assert.All(v2Hmac, b => Assert.Equal(0, b));

            // Act 2: Second Dispose (covers SecureDisposable.Dispose(bool)'s early return when
            // Interlocked.Exchange(ref _disposed, 1) finds the flag already set)
            // This should not throw or cause any side effects
            var record = Record.Exception(() => secureData.Dispose());

            // Assert 2
            Assert.Null(record);

            // Verify state remains disposed
            int disposedField = TestReflection.GetField<int>(secureData, "_disposed");
            Assert.Equal(1, disposedField);
        }

        #endregion

        #region Helpers

        [Theory]
        // Branch 1: Null, Empty, or Whitespace
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("    ", false)]

        // Branch 2: Length not a multiple of 4
        [InlineData("abc", false)]
        [InlineData("abcde", false)]

        // Branch 3: Invalid Characters (hitting the loop and the if logic)
        [InlineData("abc!", false)]      // Special char
        [InlineData("abc?", false)]      // Special char
        [InlineData("abc ", false)]      // Space inside
        [InlineData("ab\n1", false)]     // Newline

        // Branch 4: Misplaced Padding ('=' not at the end)
        [InlineData("=abc", false)]      // Start
        [InlineData("a=bc", false)]      // Middle
        [InlineData("ab=c", false)]      // '=' is second-to-last but the final char isn't '=' (rejected by the
                                         // "trailing padding must be contiguous at the end" rule, not by paddingIndex < length-2)

        // Branch 5: Valid Base64 (The "Success" return)
        [InlineData("SGVsbG8=", true)]   // 1 padding
        [InlineData("SGVsbG82", true)]   // 0 padding
        [InlineData("SGVsbA==", true)]   // 2 padding
        [InlineData("YQ==", true)]       // Short valid string
        [InlineData("ab+/", true)]       // the two non-alphanumeric characters of the alphabet
        [InlineData("AZaz09+/", true)]   // first and last character of each range
        public void IsStrictBase64_ShouldCoverAllBranches(string input, bool expected)
        {
            // Arrange & Act
            // IsStrictBase64 is a private static method on SecureData
            var result = (bool)TestReflection.InvokeNonPublicStatic(typeof(SecureData), "IsStrictBase64", input);

            // Assert
            Assert.Equal(expected, result);
        }

        #endregion
    }

    /// <summary>
    /// Pins what <see cref="SecureData.Decrypt"/> writes to the log for a marked payload that is refused or fails its integrity check.
    /// </summary>
    [Collection(Logging.LoggerCollection.Name)]
    public class SecureDataLoggingTests
    {
        private static SecureData CreateSut()
        {
            var provider = new Mock<IProtectedKeyProvider>();
            provider.Setup(p => p.GetKey()).Returns(() => Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());
            provider.Setup(p => p.GetIV()).Returns(() => new byte[16]);
            return new SecureData(provider.Object);
        }

        [Fact]
        public void Decrypt_MarkedV1_WhenLegacyDisabled_LogsThePolicyWarningAndNoIntegrityError()
        {
            // Arrange
            if (AppConfig.AllowLegacyV1Decryption)
            {
                // Skip this test if legacy decryption is enabled
                return;
            }

            using (var sp = CreateSut())
            {
                // Act
                var log = LogCapture.Run(() =>
                {
                    Assert.Throws<SecureDataLegacyBlockedException>(() => sp.Decrypt("SERVY_ENC:v1:anything"));
                }, LogLevel.Debug);

                // Assert
                Assert.Contains("Security block: Attempted to decrypt a v1 payload", log, StringComparison.Ordinal);
                Assert.DoesNotContain("Integrity failure for marked payload", log, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void Decrypt_TamperedV2_LogsTheIntegrityFailureAtErrorLevel()
        {
            // Arrange
            using (var sp = CreateSut())
            {
                var encrypted = sp.Encrypt("MySecret123");
                var data = Convert.FromBase64String(encrypted.Substring("SERVY_ENC:v2:".Length));
                data[20] ^= 0x01;
                var tampered = "SERVY_ENC:v2:" + Convert.ToBase64String(data);

                // Act
                var log = LogCapture.Run(() =>
                {
                    Assert.Throws<SecureDataIntegrityException>(() => sp.Decrypt(tampered));
                }, LogLevel.Error);

                // Assert
                Assert.Contains("Integrity failure for marked payload.", log, StringComparison.Ordinal);
            }
        }
    }
}
