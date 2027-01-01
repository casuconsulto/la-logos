namespace Logos.Core;

// take recovery (oz jan 1): a take submitted while the
// target input was not focused inserted nowhere and the
// text was effectively lost -- it existed in the brain's
// take record, but finding it meant searching the disk.
// the record is saved before insertion brain-side; this
// is the pure surface logic: toast route, list rows,
// what text copy/re-insert uses.
public sealed record TakeRecord(
    string Id,
    string PipelineId,
    DateTimeOffset StartedAt,
    string Mode,
    string TargetApp,
    string RawText,
    string CleanedText,
    string CleanupPath,
    string Status,
    string AudioFile,
    long DurationMs)
{
    // copy/re-insert uses the cleaned text the take would
    // have inserted; raw is the fallback when cleanup
    // produced nothing (asr-failed keeps raw empty too).
    public string Text =>
        !string.IsNullOrWhiteSpace(CleanedText)
            ? CleanedText
            : RawText ?? "";

    public bool HasText =>
        !string.IsNullOrWhiteSpace(Text);
}

public static class TakeRecovery
{
    // toast click route: deck dispatch sends
    // logos-take-open:<id> back to this module, which
    // opens the recovery window on that take. route
    // carries only the id, never take text.
    public const string ToastRoutePrefix = "logos:";
    public const string OpenActionPrefix =
        "logos-take-open:";

    public static string ToastRoute(string takeId) =>
        string.IsNullOrWhiteSpace(takeId)
            ? "error"
            : ToastRoutePrefix + takeId.Trim();

    public static bool TryParseOpenAction(
        string action, out string takeId)
    {
        takeId = "";
        if (action == null
            || !action.StartsWith(
                OpenActionPrefix,
                StringComparison.Ordinal))
            return false;
        takeId = action.Substring(
            OpenActionPrefix.Length).Trim();
        return takeId.Length > 0
            && takeId.IndexOfAny(
                new[] { '/', '\\', ' ', '\t' }) < 0;
    }

    // one-line list label: time, pipeline, status when
    // not complete, text preview. text shape, never
    // colour alone (protanomaly rule).
    public static string RowLabel(TakeRecord take)
    {
        var when = take.StartedAt.LocalDateTime
            .ToString("HH:mm:ss");
        var status = string.IsNullOrEmpty(take.Status)
            || take.Status == "complete"
            ? ""
            : " [" + take.Status + "]";
        var text = take.HasText
            ? Preview(take.Text, 90)
            : "(no text -- " +
              (string.IsNullOrEmpty(take.CleanupPath)
                  ? "empty"
                  : take.CleanupPath) + ")";
        return when + "  " +
            (string.IsNullOrEmpty(take.PipelineId)
                ? "dictation"
                : take.PipelineId) +
            status + "  " + text;
    }

    public static string Preview(
        string text, int maxChars)
    {
        var flat = (text ?? "")
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();
        while (flat.Contains("  "))
            flat = flat.Replace("  ", " ");
        if (flat.Length <= maxChars) return flat;
        return flat.Substring(0, maxChars - 1)
            .TrimEnd() + "…";
    }

    // detail pane: everything recovery needs without
    // opening the json by hand.
    public static string Detail(TakeRecord take)
    {
        var lines = new List<string>
        {
            take.Id,
            "started: " + take.StartedAt.LocalDateTime
                .ToString("yyyy-MM-dd HH:mm:ss"),
            "pipeline: " +
                (string.IsNullOrEmpty(take.PipelineId)
                    ? "dictation" : take.PipelineId) +
                "  mode: " + take.Mode +
                (string.IsNullOrEmpty(take.TargetApp)
                    ? ""
                    : "  target: " + take.TargetApp),
            "status: " +
                (string.IsNullOrEmpty(take.Status)
                    ? "complete (pre-recovery record)"
                    : take.Status) +
                "  cleanup: " + take.CleanupPath +
                (take.DurationMs > 0
                    ? "  duration: " +
                      (take.DurationMs / 1000.0)
                          .ToString("0.0") + "s"
                    : ""),
            "audio: " +
                (string.IsNullOrEmpty(take.AudioFile)
                    ? "none kept"
                    : take.AudioFile),
            "",
            take.HasText ? take.Text : "(no text)",
        };
        if (!string.IsNullOrWhiteSpace(take.RawText)
            && take.RawText.Trim() != take.Text.Trim())
        {
            lines.Add("");
            lines.Add("raw: " + take.RawText.Trim());
        }
        return string.Join("\n", lines);
    }
}
