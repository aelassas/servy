namespace Servy.UnitTests
{
    /// <summary>
    /// Serializes the test classes that redirect the static <c>Logger</c> through <c>LogCapture</c>, so one capture
    /// cannot re-initialize the logger while another one is reading it back.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class LogCaptureCollection
    {
        /// <summary>Collection name; reference this instead of repeating the string literal.</summary>
        public const string Name = "LogCapture (Servy.UnitTests)";
    }
}
