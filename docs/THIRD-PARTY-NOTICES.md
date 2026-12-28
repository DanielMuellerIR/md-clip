# Bundled third-party software

[Deutsch](#deutsch)

The [MIT license](../LICENSE) for md-clip is included as
`Contents/Resources/Licenses/md-clip-LICENSE.txt` on macOS and
`Licenses/md-clip-LICENSE.txt` on Windows. These notices describe
components included by the macOS and Windows packaging scripts. The CLI
installed from source on macOS or Linux uses tools installed on the system.

| Package | Component | Where to find the notices |
|---|---|---|
| macOS | pandoc 3.9.0.2 (arm64), unmodified binary under GPL version 2 or later | `Contents/Resources/Licenses/pandoc-COPYRIGHT.txt`, `pandoc-COPYING.md` and `README.txt` in the same directory |
| macOS | Sparkle 2.9.4 (MIT), checks for app updates | `Contents/Resources/Licenses/Sparkle-LICENSE.txt` |
| Windows | pandoc 3.9.0.2 (x64), unmodified binary under GPL version 2 or later | `Licenses/pandoc/` |
| Windows | Strawberry Perl 5.42.2.1 Portable (x64), selected runtime files | `Licenses/strawberry-perl/` |
| Windows | .NET Desktop Runtime and .NET Runtime | `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt` next to the executable files |
| Windows builds after the 1.12.0 tag | Geist and Geist Mono 1.10.0 (SIL Open Font License 1.1) | `Licenses/Geist-OFL.txt` and `Licenses/Geist-SOURCE.json` |

Pandoc lists copyright holders and exceptions in [COPYRIGHT](https://github.com/jgm/pandoc/blob/3.9.0.2/COPYRIGHT).
The full license is in [COPYING.md](https://github.com/jgm/pandoc/blob/3.9.0.2/COPYING.md).
Earlier macOS packages may only include the copyright notice.

See the [Windows packaging notices](../windows/Packaging/THIRD-PARTY.txt)
for the Strawberry Perl build recipe, upstream source code and libraries.

The complete source code for the bundled pandoc version is available on request
for at least three years after distribution. Contact the project through
[GitHub Issues](https://github.com/DanielMuellerIR/md-clip/issues).
The [pandoc source tag](https://github.com/jgm/pandoc/tree/3.9.0.2) is also
available directly. Run `md-clip --version` to see which version it uses.

## Deutsch

Die [MIT-Lizenz](../LICENSE) von md-clip liegt unter macOS in
`Contents/Resources/Licenses/md-clip-LICENSE.txt` und unter Windows in
`Licenses/md-clip-LICENSE.txt`. Die folgende Tabelle führt Komponenten auf,
die die Paketskripte für macOS und Windows mitliefern.
Die unter macOS oder Linux aus dem Quelltext installierte CLI verwendet die
auf dem System installierten Werkzeuge.

| Paket | Komponente | Hinweise im Paket |
|---|---|---|
| macOS | pandoc 3.9.0.2 (arm64), unveränderte Binärdatei unter GPL Version 2 oder neuer | `Contents/Resources/Licenses/pandoc-COPYRIGHT.txt`, `pandoc-COPYING.md` und `README.txt` im selben Ordner |
| macOS | Sparkle 2.9.4 (MIT) für App-Updates | `Contents/Resources/Licenses/Sparkle-LICENSE.txt` |
| Windows | pandoc 3.9.0.2 (x64), unveränderte Binärdatei unter GPL Version 2 oder neuer | `Licenses/pandoc/` |
| Windows | Strawberry Perl 5.42.2.1 Portable (x64), ausgewählte Laufzeitdateien | `Licenses/strawberry-perl/` |
| Windows | .NET Desktop Runtime und .NET Runtime | `LICENSE.txt` und `THIRD-PARTY-NOTICES.txt` neben den Programmdateien |
| Windows-Builds nach dem Tag 1.12.0 | Geist und Geist Mono 1.10.0 (SIL Open Font License 1.1) | `Licenses/Geist-OFL.txt` und `Licenses/Geist-SOURCE.json` |

Pandoc nennt Rechteinhaber und Ausnahmen in [COPYRIGHT](https://github.com/jgm/pandoc/blob/3.9.0.2/COPYRIGHT).
Der vollständige Lizenztext steht in [COPYING.md](https://github.com/jgm/pandoc/blob/3.9.0.2/COPYING.md).
In älteren macOS-Paketen kann der vollständige Text fehlen.

Die [Hinweise des Windows-Pakets](../windows/Packaging/THIRD-PARTY.txt)
verweisen auf das Build-Rezept, die Originalquellen und die Bibliotheken
von Strawberry Perl.

Der vollständige Quellcode der mitgelieferten pandoc-Version ist ab Verteilung
mindestens drei Jahre auf Anfrage über die
[GitHub-Issues des Projekts](https://github.com/DanielMuellerIR/md-clip/issues)
erhältlich. Der Stand ist auch direkt als
[pandoc-Quelltag](https://github.com/jgm/pandoc/tree/3.9.0.2) verfügbar.
`md-clip --version` zeigt die verwendete Version.
