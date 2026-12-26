using System.Globalization;

namespace MdClip;

public static class UiText
{
    // Die Anzeigesprache gilt für den ganzen Prozess, unabhängig vom Zahlenformat.
    public static readonly bool German = Environment.GetEnvironmentVariable("MD_CLIP_LANGUAGE") switch
    {
        "de" => true,
        "en" => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de",
    };

    public static string Pick(string de, string en) => German ? de : en;

    // Ein laufender Clipboard-Dienst kann eine ältere Version oder Sprache haben.
    // Seine Protokollantworten bleiben unverändert, auch bei neuer Anzeigesprache.
    public static string ForDisplay(string message) => German ? message : message switch
    {
        "Die Windows-Zwischenablage konnte nicht vollständig geschrieben werden." => "Could not write all data to the Windows clipboard.",
        "Die Windows-Zwischenablage ist belegt oder nicht erreichbar." => "The Windows clipboard is busy or unavailable.",
        "Die Formate der Windows-Zwischenablage konnten nicht ermittelt werden." => "Could not enumerate the Windows clipboard formats.",
        "Die Zwischenablage wurde inzwischen geändert." => "The clipboard has changed.",
        "Der Eigentümer der Windows-Zwischenablage antwortet nicht." => "The Windows clipboard owner is not responding.",
        "Der Auftrag für die Zwischenablage ist nicht mehr gültig." => "The clipboard request has expired.",
        "Ein benötigtes Windows-Zwischenablageformat ist nicht verfügbar." => "A required Windows clipboard format is unavailable.",
        "Eine Windows-Zwischenablagequelle hat nicht rechtzeitig geantwortet." => "A Windows clipboard source timed out.",
        "Die Zwischenablage wurde während der Sicherung geändert." => "The clipboard changed during backup.",
        "Die Windows-Zwischenablage konnte nicht gelesen werden." => "Could not read the Windows clipboard.",
        "Der Windows-Zwischenablageprozess konnte nicht gestartet werden." => "Could not start the Windows clipboard process.",
        "Der Windows-Zwischenablageprozess konnte nicht beendet werden." => "Could not stop the Windows clipboard process.",
        "Das angeforderte Windows-Zwischenablageformat ist unbekannt." => "Unknown Windows clipboard format.",
        "Die Zwischenablage wurde während der Vorbereitung geändert." => "The clipboard changed during preparation.",
        "Der Zwischenablage-Eigentümer wurde während des Lesens geändert." => "The clipboard owner changed while reading.",
        "Der Zwischenablage-Eigentümer wurde während der Sicherung geändert." => "The clipboard owner changed during backup.",
        "Windows-Zwischenablagetext darf keine Nullzeichen enthalten." => "Windows clipboard text cannot contain null characters.",
        "Das Ergebnis überschreitet die Größenbegrenzung der Zwischenablage." => "The result exceeds the clipboard size limit.",
        "Es gibt keine gültige Ersetzung zum Rückgängigmachen." => "No replacement is available to undo.",
        "Die Vorbereitung der Zwischenablage ist nicht mehr gültig." => "The pending clipboard operation has expired.",
        "Eine interaktive Windows-Zwischenablage ist nicht verfügbar." => "No interactive Windows clipboard is available.",
        "Der Windows-Zwischenablagedienst ist nicht erreichbar." => "Cannot reach the Windows clipboard service.",
        "Bitte zuerst die laufende Vorschau schließen." => "Close the current preview first.",
        "Eine andere Ersetzung ist bereits vorbereitet." => "Another replacement is already pending.",
        "Die vorbereitende Anwendung ist nicht mehr erreichbar." => "Cannot reach the app that prepared the replacement.",
        "Die vorbereitende Anwendung wurde beendet." => "The app that prepared the replacement has quit.",
        "Die Vorbereitung ist abgelaufen oder die Zwischenablage wurde geändert." => "The pending operation expired or the clipboard changed.",
        "Diese Vorschau ist nicht mehr gültig." => "This preview has expired.",
        "Ungültige Windows-Zwischenablageanfrage." => "Invalid Windows clipboard request.",
        _ => message,
    };
}
