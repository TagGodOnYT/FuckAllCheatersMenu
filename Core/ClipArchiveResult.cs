namespace FuckAllCheatersMenu
{
    // Produced by OBS capture worker; applied to Info.json and Index.json
    // strictly on the existing evidence writer thread.
    internal sealed class ClipArchiveResult
    {
        internal readonly string ReportId;
        internal readonly string Status;
        internal readonly string ClipFile;
        internal readonly string Error;

        internal ClipArchiveResult(string reportId, string status,
            string clipFile = "", string error = "")
        {
            ReportId = reportId;
            Status = status;
            ClipFile = clipFile;
            Error = error;
        }
    }
}
