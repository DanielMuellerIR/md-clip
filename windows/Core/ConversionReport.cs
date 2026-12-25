using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MdClip;

internal sealed class ConversionReport
{
    internal const string WriteError = "Konvertierungsbericht konnte nicht geschrieben werden.";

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
            throw new ClipException(3, "Konvertierungsbericht konnte nicht gelesen werden.");
        }

        var report = new ConversionReport();
        if (bytes.Length == 0)
            return report;
        if (bytes[^1] != '\n' || bytes.Contains((byte)0))
            throw new ClipException(3, "Ungültiger Konvertierungsbericht.");

        foreach (string row in Encoding.ASCII.GetString(bytes, 0, bytes.Length - 1).Split('\n'))
        {
            int tab = row.IndexOf('\t');
            if (tab < 1)
                throw new ClipException(3, "Ungültiger Konvertierungsbericht.");
            ReadOnlySpan<char> digits = row.AsSpan(tab + 1);
            if (digits.Length is < 1 or > 9 || digits.ContainsAnyExceptInRange('0', '9') ||
                !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1)
                throw new ClipException(3, "Ungültiger Konvertierungsbericht.");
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
                    throw new ClipException(3, "Unbekannter Konvertierungsbericht.");
            }
        }
        return report;
    }

    internal string FailureReason(bool strict, int status)
    {
        if (strict && (imagesAlt > 0 || imagesOmitted > 0))
            return "Strenger Modus verbietet die Bildvereinfachung";
        if (strict && HasSimplifications)
            return "Strenger Modus verbietet die nötige Strukturvereinfachung";
        return Reason switch
        {
            "rtf-header-invalid" => "kein gültiger RTF-Kopf",
            "table-nested" => "verschachtelte Tabelle nicht darstellbar",
            "table-spanned" => "verbundene Tabellenzellen nicht darstellbar",
            "table-ambiguous" => "Tabellenzellen nicht eindeutig zuordenbar",
            "empty-document" when imagesAlt > 0 || imagesOmitted > 0 => "Bildbehandlung lässt keinen sichtbaren Inhalt",
            "empty-document" => "kein sichtbarer Rich-Text-Inhalt",
            _ when status == 2 => "benötigtes Werkzeug oder Fähigkeit fehlt",
            _ => "Konvertierung fehlgeschlagen",
        };
    }

    internal IEnumerable<string> Notes()
    {
        if (cells > 0)
            yield return Note(cells, "Tabellenzelle", "Tabellenzellen", "; Blockgrenzen und Umbrüche zusammengeführt.");
        if (layoutTables > 0)
            yield return Note(layoutTables, "RTF-Layouttabelle", "RTF-Layouttabellen", " in Absätze umgewandelt.");
        if (tablesText > 0)
            yield return Note(tablesText, "Tabelle", "Tabellen", " als beschrifteten Text dargestellt.");
        if (imagesAlt > 0)
            yield return Note(imagesAlt, "Bild", "Bilder", " auf Alternativtext reduziert.");
        if (imagesOmitted > 0)
            yield return Note(imagesOmitted, "Bild", "Bilder", " entfernt.");
    }

    private static string Note(long count, string singular, string plural, string detail)
        => $"md-clip: Vereinfachung: {count} {(count == 1 ? singular : plural)}{detail}";
}
