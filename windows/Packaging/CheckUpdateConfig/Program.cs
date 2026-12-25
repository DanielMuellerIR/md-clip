using MdClip;

// Läuft mit dem SDK des Build-Rechners, auch bei fremder Zielarchitektur.
try
{
    _ = new UpdateFeed(args.Single(), requireHttps: true);
    return 0;
}
catch (Exception error) when (error is IOException or ArgumentException or FormatException
    or InvalidDataException or System.Security.Cryptography.CryptographicException)
{
    Console.Error.WriteLine("Ungültige Update-Konfiguration. HTTPS-Basisadresse und öffentlichen RSA-Schlüssel prüfen.");
    return 1;
}
