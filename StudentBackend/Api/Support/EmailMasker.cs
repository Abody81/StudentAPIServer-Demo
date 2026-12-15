namespace StudentBackend.Api.Support;

/// <summary>
/// One masking rule for every audit line: emails stay recognizable so
/// attack patterns remain visible, without spreading full PII through
/// logs, backups and external sinks.
/// </summary>
public static class EmailMasker
{
    public static string Mask(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "***";   // no '@' or no local part

        // local part of 3 chars or fewer: show stars only
        if (at <= 3)
            return string.Concat("***".AsSpan(), email.AsSpan(at));

        // keep the first 2 chars, then one '*' per remaining local char
        return string.Create(email.Length, (email, at), static (span, state) =>
        {
            var (src, atIdx) = state;
            src.AsSpan(0, 2).CopyTo(span);          // "al"
            span.Slice(2, atIdx - 2).Fill('*');     // "******"
            src.AsSpan(atIdx).CopyTo(span[atIdx..]); // "@gmail.com"
        });
    }
}
