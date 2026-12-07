namespace FossPDF.Previewer
{
    /// <summary>
    /// Shared between the FossPDF library and the previewer tool.
    /// </summary>
    internal static class PreviewerProtocol
    {
        public const string ClientHeaderName = "X-FossPDF-Previewer-Client";
        public const string ClientHeaderValue = "1";
    }
}
