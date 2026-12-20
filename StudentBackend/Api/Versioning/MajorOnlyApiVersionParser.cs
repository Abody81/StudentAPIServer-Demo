using Asp.Versioning;
using System.Diagnostics.CodeAnalysis;

namespace StudentApi.Backend.Versioning;

/// <summary>
/// Parses public URL versions as major numbers only, for example "2".
/// Declared versions such as [ApiVersion("2.0")] are unchanged.
/// </summary>
internal sealed class MajorOnlyApiVersionParser : ApiVersionParser
{
    public override ApiVersion Parse(ReadOnlySpan<char> text)
    {
        if (!IsMajorOnly(text))
        {
            throw new FormatException(
                "The URL API version must be a major version number, such as '2'.");
        }

        return base.Parse(text);
    }

    public override bool TryParse(
        ReadOnlySpan<char> text,
        [MaybeNullWhen(false)] out ApiVersion apiVersion)
    {
        if (!IsMajorOnly(text))
        {
            apiVersion = default!;
            return false;
        }

        return base.TryParse(text, out apiVersion);
    }

    private static bool IsMajorOnly(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
