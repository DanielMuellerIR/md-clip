using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MdClip;

internal static partial class ClipboardSource
{
    internal static ClipboardInput ToInput(IReadOnlyList<ClipboardEntry> entries, string? token = null, bool secured = false)
    {
        var html = entries.FirstOrDefault(entry => entry.Format == ClipboardNative.HtmlFormat)?.Bytes;
        var rtf = entries.FirstOrDefault(entry => entry.Format == ClipboardNative.RtfFormat)?.Bytes;
        var unicode = entries.FirstOrDefault(entry => entry.Format == ClipboardNative.UnicodeText)?.Bytes;
        return new ClipboardInput(html is null ? null : ExtractHtml(html), rtf is null ? null : TrimZero(rtf),
            unicode is null ? null : ExtractPlain(unicode), token, secured);
    }

    private static byte[] ExtractPlain(byte[] bytes)
    {
        int end = 0;
        while (end + 1 < bytes.Length && (bytes[end] != 0 || bytes[end + 1] != 0))
            end += 2;
        return Encoding.UTF8.GetBytes(Encoding.Unicode.GetString(bytes, 0, end));
    }

    private static byte[] TrimZero(byte[] bytes)
    {
        int end = bytes.Length;
        while (end > 0 && bytes[end - 1] == 0)
            end--;
        return end == bytes.Length ? bytes : bytes[..end];
    }

    private static byte[]? ExtractHtml(byte[] raw)
    {
        var bytes = (ReadOnlySpan<byte>)raw;
        var zero = bytes.IndexOf((byte)0);
        if (zero >= 0)
            bytes = bytes[..zero];

        // Die Angaben in CF_HTML zählen UTF-8-Bytes ab dem ersten Headerbyte.
        var firstTag = bytes.IndexOf((byte)'<');
        var headerEnd = Math.Min(8192, firstTag >= 0 ? firstTag : bytes.Length);
        var header = Encoding.ASCII.GetString(bytes[..headerEnd]);
        var offsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in OffsetPattern().Matches(header))
        {
            if (int.TryParse(match.Groups[2].ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset))
                offsets.TryAdd(match.Groups[1].Value, offset);
        }

        int start = offsets.GetValueOrDefault("StartFragment", -1);
        int end = offsets.GetValueOrDefault("EndFragment", -1);
        bool validFragment = start >= 0 && start <= end && end <= bytes.Length;
        int startHtml = offsets.GetValueOrDefault("StartHTML", -1);
        int endHtml = Math.Min(offsets.GetValueOrDefault("EndHTML", bytes.Length), bytes.Length);
        if (startHtml < 0 || startHtml > bytes.Length || endHtml < startHtml || endHtml > bytes.Length)
        {
            startHtml = validFragment && (firstTag < 0 || start < firstTag) ? start : firstTag;
            endHtml = bytes.Length;
        }
        if (startHtml < 0)
            return null;

        var document = bytes[startHtml..endHtml];
        ReadOnlySpan<byte> fragment;
        if (validFragment && start >= startHtml && end <= endHtml)
        {
            fragment = bytes[start..end];
        }
        else
        {
            var opening = "<!--StartFragment-->"u8;
            var openingIndex = document.IndexOf(opening);
            var closingIndex = document.LastIndexOf("<!--EndFragment-->"u8);
            fragment = openingIndex >= 0 && closingIndex >= openingIndex + opening.Length
                ? document[(openingIndex + opening.Length)..closingIndex]
                : document;
        }
        if (fragment.IsEmpty)
            return null;

        // Die Konvertierung erkennt Word wie auf macOS am Office-Marker. Wenn er
        // außerhalb der Auswahl steht, übernehmen wir nur den Marker als Kommentar.
        if (!IsWord(fragment) && IsWord(document))
        {
            var marker = "<!-- microsoft-com:office -->\n"u8;
            var result = new byte[marker.Length + fragment.Length];
            marker.CopyTo(result);
            fragment.CopyTo(result.AsSpan(marker.Length));
            return result;
        }
        return fragment.ToArray();
    }

    private static bool IsWord(ReadOnlySpan<byte> html)
    {
        if (html.IndexOf("microsoft-com:office"u8) >= 0 || html.IndexOf("name=Generator content=\"Microsoft"u8) >= 0)
            return true;
        var marker = "mso-"u8;
        for (int count = 0; count < 10; count++)
        {
            int index = html.IndexOf(marker);
            if (index < 0)
                return false;
            html = html[(index + marker.Length)..];
        }
        return true;
    }

    [GeneratedRegex(@"(?:^|(?<=\r))(StartHTML|EndHTML|StartFragment|EndFragment):[ \t]*(-?[0-9]+)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex OffsetPattern();
}
