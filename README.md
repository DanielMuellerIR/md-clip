# md-clip

**🌐 Sprache / Language:** [English](README.md) · [Deutsch](README.de.md)

md-clip converts rich text from the clipboard, files or standard input (stdin)
to Markdown.

Copy a passage from a browser or Word, run md-clip, then paste Markdown with
headings, links and lists into your editor. The macOS and Windows 11 apps let
you preview the result before replacing the clipboard. The command-line tool
also runs on Linux.

md-clip uses German when the display language is German
and English otherwise. Restart md-clip after changing languages. On macOS
and Linux, the CLI checks `LC_ALL`, `LC_MESSAGES`, then `LANG`. To keep
messages and generated table labels consistent across systems, set
`MD_CLIP_LANGUAGE=en` or `MD_CLIP_LANGUAGE=de` before starting md-clip.

## Downloads

| System | Installation |
|---|---|
| macOS 14 or later, Apple silicon | [Signed and notarized DMG 1.12.1](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.1/md-clip-1.12.1.dmg) |
| Windows 11, Intel or AMD | [x64 installer 1.12.0](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/md-clip-1.12.0-windows-x64-setup.exe) |
| Windows 11, Arm processor | [ARM64 installer 1.12.0](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/md-clip-1.12.0-windows-arm64-setup.exe) |
| Linux, X11 or Wayland | [Install the CLI from source](#install-the-cli-from-source) |

[Release notes](https://github.com/DanielMuellerIR/md-clip/releases) ·
[SHA-256 checksum for macOS](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.1/SHA256SUMS) ·
[SHA-256 checksums for Windows](https://github.com/DanielMuellerIR/md-clip/releases/download/v1.12.0/SHA256SUMS)

**Before each replacement** md-clip tries to save the current clipboard.
By default, it proceeds even if it cannot save every format. You may lose
the current clipboard contents. To prevent that, [enable confirmation or
safe mode](#convert-and-undo).

## Install the macOS app

The DMG includes the app and pandoc.

1. Open the DMG and drag md-clip to **Applications**.
2. Launch the app from **Applications**. On first launch it can set up
   `md-clip` in `/usr/local/bin/`. macOS will ask for your password.
3. Copy rich text, launch md-clip and paste it into your Markdown editor.
   You can keep md-clip in the Dock for quick access.

The app quits after conversion. A helper checks for updates at most once a
day and asks before installing one. Run `md-clip --check-updates` to check
manually. The updated app runs the next time you launch it.
[App startup and CLI setup](docs/DISTRIBUTION.md#kommandozeile-aus-der-app)

![The macOS preview shows Markdown with headings, a list and a link.](assets/screenshots/macos-preview-en.png)

## Windows 11

The installer sets up the app and CLI for your user account. The Windows
installers are unsigned, so Windows may display a warning. This release has
no automatic Windows update feed. Get new versions from
[GitHub Releases](https://github.com/DanielMuellerIR/md-clip/releases).

In the **md-clip** Start menu folder, choose **Convert** to replace the
clipboard immediately, **Preview** to check the result first, **Undo** to
restore the last available backup or **Settings** to choose what happens
when a full backup is unavailable. To run `md-clip` in a terminal, select the
PATH option during installation and open a new terminal.

The app and CLI are native ARM64 programs on Arm. Windows emulates the
bundled x64 versions of pandoc and Perl.
[Windows guide and build instructions](docs/WINDOWS.md)

<img src="assets/screenshots/windows-settings-en.png" width="546" alt="Windows settings with “Ask before replacing” selected.">

## Install the CLI from source

```bash
git clone https://github.com/DanielMuellerIR/md-clip.git
cd md-clip
```

**macOS** requires [Homebrew](https://brew.sh) and the Xcode Command Line
Tools with Swift 6 (`xcode-select --install`). Run these commands in the repository.

```bash
brew bundle
./install.sh
```

**Linux** requires pandoc with its RTF reader and sandbox, Perl and Python 3.
X11 uses `xclip`, `libX11` and `libXfixes`. Wayland uses `wl-paste` from
`wl-clipboard`. Replace and undo require a compositor with `ext-data-control`
or `wlr-data-control`. Optional notifications use `notify-send`.

| Distribution | Install packages |
|---|---|
| Debian, Ubuntu, Mint | `sudo apt install pandoc perl python3 xclip wl-clipboard libx11-6 libxfixes3` |
| Fedora | `sudo dnf install pandoc perl python3 xclip wl-clipboard libX11 libXfixes` |
| Arch | `sudo pacman -S pandoc perl python xclip wl-clipboard libx11 libxfixes` |

For clipboard use, install the packages for your session. Ubuntu 22.04 needs a
[newer pandoc with RTF support](https://github.com/jgm/pandoc/releases).
Run `./install.sh`. Linux links the command into `~/.local/bin`, which must be
on your `PATH`. Keep the clone in place while using the link.

## Convert and undo

```bash
md-clip                         # write Markdown to stdout
md-clip --replace               # replace the clipboard
md-clip --preview --replace     # preview in the terminal first
md-clip --undo                  # restore the original formats
```

A copied paragraph with **bold text** and a [link](https://example.com)
becomes the following Markdown.

```markdown
A paragraph with **bold text** and a [link](https://example.com).
```

With a full backup, undo works once, for up to ten minutes or until the next
clipboard change, whichever comes first. If md-clip cannot save every format,
the default is to replace the clipboard and report that undo is unavailable.

| Mode | When a full backup is unavailable |
|---|---|
| `always` (default) | Replace anyway |
| `ask` | Cancel, replace once or always replace from now on |
| `safe` | Cancel the replacement |

```bash
md-clip --settings                 # open settings on Windows or macOS
md-clip --set-undo-mode ask        # save for the app and CLI
md-clip --get-undo-mode            # show the saved mode
md-clip --replace --undo-mode safe # override for one operation
```

The confirmation dialog warns that the current clipboard contents
may be lost. **Just Once** approves this replacement only. **Always** saves
`always`. **Cancel** leaves the clipboard unchanged.

On macOS, press Command-comma in the preview to open settings. In `ask` mode,
the CLI exits with code 4 if confirmation is needed and the terminal is
noninteractive. Empty or failed conversions and a detected new copy prevent
replacement in all modes. Type `yes` to accept an English terminal preview
or `ja` for German. If undo is unavailable, the English terminal prompt accepts
`once` or `always`, and the German prompt accepts `einmal` or `immer`.
[Undo and platform limits](docs/CLIPBOARD-UNDO.md)

## Files and stdin

```bash
printf '<p>Hello <strong>world</strong></p>' | md-clip --stdin --from html
md-clip --input article.html > article.md
md-clip --input notes.txt --plain > copy.txt
```

Files and stdin work without a desktop. Only `--replace` writes to the
clipboard. md-clip recognizes lowercase `.html`, `.htm`, `.rtf`, `.txt` and
`.md` file extensions. For stdin, use `--from html|rtf|plain` or `--plain`.
HTML files use UTF-8. Plain text passes through byte for byte.

stdout carries the output. Status messages and diagnostics go to stderr.
`--quiet` hides status messages and keeps errors visible.

| Exit code | Meaning |
|---|---|
| `0` | Success |
| `1` | Source or backup unavailable, clipboard changed or undo expired |
| `2` | Invalid arguments or missing dependency |
| `3` | Conversion rejected, conversion attempt failed or output error |
| `4` | Preview or confirmation cancelled |
| `130`, `143` | Interrupted by INT or TERM on Unix. Discard any partial stdout. |

## Sources and Markdown options

Automatic selection tries HTML, RTF and plain text in that order. RTF takes
precedence when md-clip recognizes Word HTML. Use `--from html` or `--from rtf`
to require a specific format. `--verbose` shows the conversion path and skipped sources.

| Option | Effect |
|---|---|
| `--plain`, `-p` | Output plain text |
| `--to gfm\|markdown\|commonmark` | Select a Markdown dialect. The default is GFM. |
| `--strict` | Reject known simplifications and fallback to plain text after rich text conversion fails |
| `--tables reject\|text` | Reject complex tables or render them as text with localized labels |
| `--images keep\|alt\|omit` | Keep image references, substitute alt text or remove images |
| `--notify`, `-n` | Show a success notification on macOS, Linux or Windows |
| `--help` | List options and shortcuts |

Some formatting may already be lost when copying. Strict mode detects known
conversion losses. Depending on pandoc and the selected dialect, code without
a language may use indentation or fences. Image references are kept by default.
Relative image paths must resolve at the destination. Two trailing spaces
preserve line breaks within a paragraph. Trimming them removes the break.
[Conversion examples and limits](docs/CONVERSION.md) ·
[Complex tables](docs/TABLES.md) · [Reports and strict mode](docs/CONVERSION-REPORT.md)

## Shortcuts and preview

On macOS, add a **Run Shell Script** action in **Shortcuts** with
`/usr/local/bin/md-clip --replace --notify`. Assign a key combination in the
shortcut details. If macOS blocks execution, allow scripts in Shortcuts settings.

These app actions also work without a CLI link.

```bash
open -n -a "md-clip" --args --preview   # since 1.10.0
open -n -a "md-clip" --args --undo      # since 1.9.0
open -n -a "md-clip" --args --settings  # since 1.11.0
```

Older versions may convert immediately when launched with arguments.
Use `md-clip --replace --preview-window` for the native preview from the CLI.
[Preview controls](docs/PREVIEW.md)

On Windows, assign a shortcut in the Start menu shortcut properties.
In the preview, Ctrl+Enter accepts the result, Escape cancels and Ctrl+Z
undoes the previous replacement. On Linux, assign `md-clip --replace --notify`
in the desktop keyboard settings.

## Diagnostics and development

```bash
md-clip --version
md-clip --doctor
md-clip --doctor --json
```

Doctor reports the backend, available tools and capabilities without reading
clipboard contents. [Diagnostics](docs/DIAGNOSTICS.md) · [Encoding](docs/ENCODING.md)

Run `./tests/run-all.sh` for the isolated base tests on macOS and Linux.
[Tests and contributing](CONTRIBUTING.md) ·
[Build and release the macOS app](docs/DISTRIBUTION.md) ·
[Sparkle updates](docs/SPARKLE-RELEASE.md) · [Changelog](CHANGELOG.md)

## Data handling

Conversion runs locally and can create working files in the system temporary
directory. The undo helper keeps the clipboard backup in
memory and discards it when it expires. On macOS, Sparkle checks an update
feed on GitHub Pages. The 1.12.0 Windows packages have no update feed.
[Clipboard backup details](docs/CLIPBOARD-UNDO.md) ·
[macOS update configuration](docs/SPARKLE-RELEASE.md)

## License

md-clip uses the [MIT license](LICENSE). The apps run pandoc as a separate
program and include third-party software. The [third-party notices](docs/THIRD-PARTY-NOTICES.md)
list the bundled components, license locations and where to request the
pandoc source code.
