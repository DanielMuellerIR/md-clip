namespace MdClip;

public sealed class ClipException(int exitCode, string message) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

public static class Preferences
{
    public static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "md-clip");
    private static readonly string ModeFile = Path.Combine(DirectoryPath, "undo-mode");

    public static string Validate(string value) => value is "always" or "ask" or "safe"
        ? value : throw new ClipException(2, UiText.Pick("Ungültiger Undo-Modus. Erlaubt sind always, ask und safe.", "Invalid undo mode. Choose always, ask or safe."));

    public static string Read()
    {
        try { return Validate(File.ReadAllText(ModeFile).Trim()); }
        catch (FileNotFoundException) { return "always"; }
        catch (DirectoryNotFoundException) { return "always"; }
    }

    public static void Save(string value)
    {
        Validate(value);
        Directory.CreateDirectory(DirectoryPath);
        var temp = Path.Combine(DirectoryPath, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temp, value + "\n");
            File.Move(temp, ModeFile, true);
        }
        finally { File.Delete(temp); }
    }
}

public sealed class Options
{
    public string Action { get; private set; } = "convert";
    public string? Input { get; private set; }
    public bool Stdin { get; private set; }
    public bool Clipboard => Input is null && !Stdin;
    public string From { get; private set; } = "auto";
    public string To { get; private set; } = "gfm";
    public string Images { get; private set; } = "keep";
    public string Tables { get; private set; } = "reject";
    public string? Mode { get; private set; }
    public bool Strict { get; private set; }
    public bool Replace { get; private set; }
    public bool Preview { get; private set; }
    public bool Window { get; private set; }
    public bool Notify { get; private set; }
    public bool Quiet { get; private set; }
    public bool Verbose { get; private set; }
    public bool Json { get; private set; }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        bool plain = false, conversion = false;
        void Require(bool ok, string why)
        {
            if (!ok) throw new ClipException(2, why);
        }
        void Select(string action)
        {
            Require(o.Action == "convert" || o.Action == action, UiText.Pick("Nur eine Aktion erlaubt.", "Choose only one action."));
            o.Action = action;
        }

        for (int i = 0; i < args.Length; i++)
        {
            var option = args[i];
            string Next(params string[] values)
            {
                Require(++i < args.Length && args[i].Length != 0, (UiText.German ? $"Wert für {option} fehlt." : $"Missing value for {option}."));
                Require(values.Length == 0 || values.Contains(args[i]), (UiText.German ? $"Ungültiger Wert für {option}." : $"Invalid value for {option}."));
                return args[i];
            }
            switch (option)
            {
                case "-h" or "--help": Select("help"); continue;
                case "-v" or "--version": Select("version"); continue;
                case "--doctor": Select("doctor"); continue;
                case "--check-updates": Select("updates"); continue;
                case "--undo": Select("undo"); continue;
                case "--settings": Select("settings"); continue;
                case "--set-undo-mode": Select("set-mode"); o.Mode = Preferences.Validate(Next()); continue;
                case "--get-undo-mode": Select("get-mode"); continue;
                case "--json": o.Json = true; continue;
                case "-V" or "--verbose": o.Verbose = true; continue;
                case "-q" or "--quiet": o.Quiet = true; continue;
                case "-n" or "--notify": o.Notify = true; continue;
                case "--": Require(i == args.Length - 1, UiText.Pick("Unerwartetes Argument nach --.", "Unexpected argument after --.")); continue;
                case "--stdin": Require(o.Clipboard, UiText.Pick("Nur eine Eingabequelle erlaubt.", "Choose only one input source.")); o.Stdin = true; break;
                case "--input": Require(o.Clipboard, UiText.Pick("Nur eine Eingabequelle erlaubt.", "Choose only one input source.")); o.Input = Next(); break;
                case "-r" or "--replace": o.Replace = true; break;
                case "-p" or "--plain": plain = true; break;
                case "-f" or "--from": o.From = Next("auto", "html", "rtf", "plain"); break;
                case "-t" or "--to": o.To = Next("markdown", "gfm", "commonmark"); break;
                case "--tables": o.Tables = Next("reject", "text"); break;
                case "--images": o.Images = Next("keep", "alt", "omit"); break;
                case "--strict": o.Strict = true; break;
                case "--preview": o.Preview = true; break;
                case "--preview-window": o.Window = true; break;
                case "--undo-mode": o.Mode = Preferences.Validate(Next()); break;
                default: throw new ClipException(2, UiText.Pick("Unbekanntes Argument. Siehe md-clip --help.", "Unknown argument. See md-clip --help."));
            }
            conversion = true;
        }

        Require(o.Action == "convert" || !conversion, UiText.Pick("Diese Aktion erlaubt keine Konvertierungsoptionen.", "This action does not accept conversion options."));
        Require(!o.Json || o.Action == "doctor", UiText.Pick("--json benötigt --doctor.", "--json requires --doctor."));
        Require(!o.Preview || !o.Window, UiText.Pick("Nur eine Vorschau erlaubt.", "Choose only one preview mode."));
        Require(o.Replace || !(o.Preview || o.Window || (o.Action == "convert" && o.Mode != null)),
            UiText.Pick("Vorschau und --undo-mode benötigen --replace.", "Preview and --undo-mode require --replace."));
        if (plain)
        {
            Require(o.From is "auto" or "plain", UiText.Pick("--plain widerspricht --from.", "--plain conflicts with --from."));
            o.From = "plain";
        }
        if (!o.Clipboard && o.From == "auto")
            o.From = Path.GetExtension(o.Input) switch
            {
                ".html" or ".htm" => "html",
                ".rtf" => "rtf",
                ".txt" or ".md" => "plain",
                _ => throw new ClipException(2, UiText.Pick("Bitte --from html|rtf|plain angeben.", "Specify --from html|rtf|plain."))
            };
        if (o.Input != null) Require(File.Exists(o.Input), UiText.Pick("Eingabedatei fehlt oder ist nicht lesbar.", "Input file missing or unreadable."));
        return o;
    }
}
