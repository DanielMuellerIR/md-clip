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
        ? value : throw new ClipException(2, "Ungültiger Undo-Modus. Erlaubt sind always, ask und safe.");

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
            Require(o.Action == "convert" || o.Action == action, "Nur eine Aktion erlaubt.");
            o.Action = action;
        }

        for (int i = 0; i < args.Length; i++)
        {
            var option = args[i];
            string Next(params string[] values)
            {
                Require(++i < args.Length && args[i].Length != 0, $"Wert für {option} fehlt.");
                Require(values.Length == 0 || values.Contains(args[i]), $"Ungültiger Wert für {option}.");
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
                case "--": Require(i == args.Length - 1, "Unerwartetes Argument nach --."); continue;
                case "--stdin": Require(o.Clipboard, "Nur eine Eingabequelle erlaubt."); o.Stdin = true; break;
                case "--input": Require(o.Clipboard, "Nur eine Eingabequelle erlaubt."); o.Input = Next(); break;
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
                default: throw new ClipException(2, "Unbekanntes Argument. Siehe md-clip --help.");
            }
            conversion = true;
        }

        Require(o.Action == "convert" || !conversion, "Diese Aktion erlaubt keine Konvertierungsoptionen.");
        Require(!o.Json || o.Action == "doctor", "--json benötigt --doctor.");
        Require(!o.Preview || !o.Window, "Nur eine Vorschau erlaubt.");
        Require(o.Replace || !(o.Preview || o.Window || (o.Action == "convert" && o.Mode != null)),
            "Vorschau und --undo-mode benötigen --replace.");
        if (plain)
        {
            Require(o.From is "auto" or "plain", "--plain widerspricht --from.");
            o.From = "plain";
        }
        if (!o.Clipboard && o.From == "auto")
            o.From = Path.GetExtension(o.Input) switch
            {
                ".html" or ".htm" => "html",
                ".rtf" => "rtf",
                ".txt" or ".md" => "plain",
                _ => throw new ClipException(2, "Bitte --from html|rtf|plain angeben.")
            };
        if (o.Input != null) Require(File.Exists(o.Input), "Eingabedatei fehlt oder ist nicht lesbar.");
        return o;
    }
}
