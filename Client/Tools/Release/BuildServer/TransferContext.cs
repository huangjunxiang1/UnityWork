sealed class TransferContext(string downloadUrl, Func<Update, Task> emit, CancellationToken token)
{
    readonly System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
    string? last;
    public void ReportProgress(double? fraction, string message)
    {
        token.ThrowIfCancellationRequested();
        if (message == last && timer.ElapsedMilliseconds < 200 && fraction != 1) return;
        last = message;
        timer.Restart();
        emit(new("step", message, Fraction: fraction)).GetAwaiter().GetResult();
    }
    internal bool TryDownloadLink(string relativePath, out string link)
    {
        link = "";
        if (string.IsNullOrWhiteSpace(downloadUrl)) return false;
        // downloadUrl already maps to path on the HTTP server.
        var root = downloadUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(root, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
        link = uri.AbsoluteUri.TrimEnd('/') + "/" +
            string.Join("/", Array.ConvertAll(relativePath.Split('/'), Uri.EscapeDataString));
        return true;
    }

}
