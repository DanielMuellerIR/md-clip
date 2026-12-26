using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MdClip;

internal sealed class ConversionReport
{
    internal static readonly string WriteError = UiText.Pick("Konvertierungsbericht konnte nicht geschrieben werden.", "Could not write the conversion report.");

    private long cells;
    private long layoutTables;
    private long tablesText;
    private long imagesAlt;
    private long imagesOmitted;

    internal string? Reason { get; private set; }
    internal bool HasSimplifications => cells > 0 || layoutTables > 0 || tablesText > 0 ||
        imagesAlt > 0 || imagesOmitted > 0;

    internal static bool IsWriteError(string diagnostic) => Regex.IsMatch(diagnostic,
        @"(?:^|\.lua:[0-9]+: )" + Regex.Escape(WriteError) + @"\r?$", RegexOptions.Multiline);

    internal static ConversionReport Read(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ClipException(3, UiText.Pick("Konvertierungsbericht konnte nicht gelesen werden.", "Could not read the conversion report."));
        }

        var report = new ConversionReport();
        if (bytes.Length == 0)
            return report;
        if (bytes[^1] != '\n' || bytes.Contains((byte)0))
            throw new ClipException(3, UiText.Pick("Ungültiger Konvertierungsbericht.", "Invalid conversion report."));

        foreach (string row in Encoding.ASCII.GetString(bytes, 0, bytes.Length - 1).Split('\n'))
        {
            int tab = row.IndexOf('\t');
            if (tab < 1)
                throw new ClipException(3, UiText.Pick("Ungültiger Konvertierungsbericht.", "Invalid conversion report."));
            ReadOnlySpan<char> digits = row.AsSpan(tab + 1);
            if (digits.Length is < 1 or > 9 || digits.ContainsAnyExceptInRange('0', '9') ||
                !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1)
                throw new ClipException(3, UiText.Pick("Ungültiger Konvertierungsbericht.", "Invalid conversion report."));
            switch (row[..tab])
            {
                case "table-cells-flattened": report.cells += count; break;
                case "layout-tables-flattened": report.layoutTables += count; break;
                case "tables-text": report.tablesText += count; break;
                case "images-alt": report.imagesAlt += count; break;
                case "images-omitted": report.imagesOmitted += count; break;
                case "table-nested" or "table-spanned" or "table-ambiguous" or "empty-document" or "rtf-header-invalid":
                    report.Reason ??= row[..tab];
                    break;
                default:
                    throw new ClipException(3, UiText.Pick("Unbekannter Konvertierungsbericht.", "Unknown conversion report."));
            }
        }
        return report;
    }

    internal string FailureReason(bool strict, int status)
    {
        if (strict && (imagesAlt > 0 || imagesOmitted > 0))
            return UiText.Pick("Strenger Modus verbietet die Bildvereinfachung", "strict mode prevents image simplification");
        if (strict && HasSimplifications)
            return UiText.Pick("Strenger Modus verbietet die nötige Strukturvereinfachung", "strict mode prevents the required structural changes");
        return Reason switch
        {
            "rtf-header-invalid" => UiText.Pick("kein gültiger RTF-Kopf", "invalid RTF header"),
            "table-nested" => UiText.Pick("verschachtelte Tabelle nicht darstellbar", "cannot represent nested tables"),
            "table-spanned" => UiText.Pick("verbundene Tabellenzellen nicht darstellbar", "cannot represent merged table cells"),
            "table-ambiguous" => UiText.Pick("Tabellenzellen nicht eindeutig zuordenbar", "ambiguous table cell positions"),
            "empty-document" when imagesAlt > 0 || imagesOmitted > 0 => UiText.Pick("Bildbehandlung lässt keinen sichtbaren Inhalt", "no visible content remains after processing images"),
            "empty-document" => UiText.Pick("kein sichtbarer Rich-Text-Inhalt", "no visible rich text content"),
            _ when status == 2 => UiText.Pick("benötigtes Werkzeug oder Fähigkeit fehlt", "a required tool or feature is missing"),
            _ => UiText.Pick("Konvertierung fehlgeschlagen", "conversion failed"),
        };
    }

    internal IEnumerable<string> Notes()
    {
        if (cells > 0)
            yield return Note(cells, UiText.Pick("Tabellenzelle", "table cell"), UiText.Pick("Tabellenzellen", "table cells"), UiText.Pick("; Blockgrenzen und Umbrüche zusammengeführt.", "; merged block boundaries and line breaks."));
        if (layoutTables > 0)
            yield return Note(layoutTables, UiText.Pick("RTF-Layouttabelle", "RTF layout table"), UiText.Pick("RTF-Layouttabellen", "RTF layout tables"), UiText.Pick(" in Absätze umgewandelt.", " converted to paragraphs."));
        if (tablesText > 0)
            yield return Note(tablesText, UiText.Pick("Tabelle", "table"), UiText.Pick("Tabellen", "tables"), UiText.Pick(" als beschrifteten Text dargestellt.", " rendered as labeled text."));
        if (imagesAlt > 0)
            yield return Note(imagesAlt, UiText.Pick("Bild", "image"), UiText.Pick("Bilder", "images"), UiText.Pick(" auf Alternativtext reduziert.", " reduced to alt text."));
        if (imagesOmitted > 0)
            yield return Note(imagesOmitted, UiText.Pick("Bild", "image"), UiText.Pick("Bilder", "images"), UiText.Pick(" entfernt.", " removed."));
    }

    private static string Note(long count, string singular, string plural, string detail)
        => (UiText.German ? $"md-clip: Vereinfachung: {count} {(count == 1 ? singular : plural)}{detail}" : $"md-clip: Simplified: {count} {(count == 1 ? singular : plural)}{detail}");
}
