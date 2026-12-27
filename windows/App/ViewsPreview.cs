using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace MdClip;

internal sealed class PreviewView : Window
{
    private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(2);
    private readonly Func<(bool Valid, bool Undo, bool StandaloneOnly)> readStatus;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = StatusInterval };
    private readonly Button accept;
    private readonly Button undo;
    private readonly Button cancel;
    private readonly TextBox notesBox;
    private readonly TextBlock statusLabel;
    private Task<(bool Valid, bool Undo, bool StandaloneOnly)>? pendingStatus;
    private bool closed;
    private bool firstStatus = true;
    internal int Action { get; private set; } = 4;

    internal PreviewView(string text, string notes, Func<(bool Valid, bool Undo, bool StandaloneOnly)> status, bool? dark = null)
    {
        readStatus = status;
        Width = 876;
        Height = 700;
        MinWidth = 656;
        MinHeight = 560;
        Title = UiText.Pick("Markdown-Vorschau — md-clip", "Markdown Preview — md-clip");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ViewTheme.Apply(this, "md-clip-preview", dark);
        SourceInitialized += (_, _) =>
        {
            ViewNative.SizePreview(this, new Size(860, 660), new Size(640, 520));
            if (!ShowActivated)
                ViewNative.MakePassive(this, clickThrough: false);
        };

        // Die mittlere Zeile wächst. Die übrigen Zeilen übernehmen Maße und
        // Reihenfolge der AppKit-Ansicht.
        var panel = new DockPanel { Margin = new Thickness(20) };
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        var layout = new Grid { Height = 360 };
        for (int row = 0; row < 6; row++)
        {
            layout.RowDefinitions.Add(new RowDefinition
            {
                Height = row == 4 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
                MinHeight = row == 4 ? 128 : 0,
            });
        }
        Content = panel;

        var title = ViewControls.Label(UiText.Pick("Markdown vor dem Ersetzen prüfen", "Review Markdown before replacing"), 17);
        title.FontWeight = FontWeights.Bold;
        title.Margin = new Thickness(0, 0, 0, 8);
        ViewControls.Place(layout, title, 0);
        var explanation = ViewControls.Label(UiText.Pick("Das Clipboard wird erst nach Übernehmen ersetzt. Der Text ist schreibgeschützt; lange Zeilen werden nur zur Anzeige umgebrochen.", "Click Apply to replace the clipboard contents. This text is read-only. Long lines wrap for display only."), color: ViewColor.Secondary);
        explanation.FontSize = 12.8;
        explanation.Margin = new Thickness(0, 0, 0, 8);
        ViewControls.Place(layout, explanation, 1);
        var metrics = MeasureText(text);
        var count = ViewControls.Label((UiText.German ? $"{metrics.Characters} Zeichen · {metrics.Lines} {(metrics.Lines == 1 ? "Zeile" : "Zeilen")}" : $"{metrics.Characters} {(metrics.Characters == 1 ? "character" : "characters")} · {metrics.Lines} {(metrics.Lines == 1 ? "line" : "lines")}"), color: ViewColor.Secondary);
        count.FontSize = 12.8;
        count.Margin = new Thickness(0, 0, 0, 8);
        ViewControls.Place(layout, count, 2);

        string trimmedNotes = notes.Trim('\r', '\n', '\v', '\f', '\u0085', '\u2028', '\u2029');
        notesBox = Document(trimmedNotes, UiText.Pick("Quelle und Konvertierungshinweise", "Source and conversion notes"), "md-clip-preview-notes", 0);
        notesBox.Height = Math.Clamp(MeasureText(trimmedNotes).Lines * 17 + 16, 52, 112);
        ViewControls.Place(layout, notesBox, 3);

        var markdown = Document(text, UiText.Pick("Markdown-Ergebnis", "Markdown output"), "md-clip-preview-content", 1);
        // Mit Auto würde WPF den ganzen Text synchron vermessen. Eine feste
        // Scrollbar-Spalte erlaubt schrittweises Layout großer Dokumente.
        markdown.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        // WPF berechnet die Zielposition von ScrollIntoView mit ungerundeten
        // Zeilenhöhen. Runden pro Zeile verschiebt das Ziel bei langen Texten.
        markdown.UseLayoutRounding = false;
        markdown.FontFamily = ViewTheme.MonoFont;
        markdown.FontSize = 13.75;
        ViewControls.Place(layout, markdown, 4);

        statusLabel = ViewControls.Label(UiText.Pick("Verfügbarkeit wird geprüft …", "Checking availability…"), color: ViewColor.Secondary);
        statusLabel.FontSize = 12.8;
        statusLabel.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetAutomationId(statusLabel, "md-clip-preview-status");
        AutomationProperties.SetHelpText(statusLabel, UiText.Pick("Vorschau-Status", "Preview status"));
        AutomationProperties.SetLiveSetting(statusLabel, AutomationLiveSetting.Polite);
        ViewControls.Place(layout, statusLabel, 5);

        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        undo = ViewControls.CreateButton(UiText.Pick("Letzte Ersetzung zurücknehmen", "Undo Last Replacement"), "md-clip-preview-undo");
        undo.ToolTip = UiText.Pick("Die vorige Ersetzung zurücknehmen: einmalig, zehn Minuten und nur bis zum nächsten Kopieren.", "Undo the last replacement once, within ten minutes and before copying again.");
        undo.MinWidth = 219;
        undo.TabIndex = 2;
        undo.IsEnabled = false;
        undo.Click += (_, _) => FinishIfEnabled(undo, 5);
        cancel = ViewControls.CreateButton(UiText.Pick("Abbrechen", "Cancel"), "md-clip-preview-cancel");
        cancel.MinWidth = 90;
        cancel.TabIndex = 3;
        cancel.Click += (_, _) => Finish(4);
        accept = ViewControls.CreateButton(UiText.Pick("Übernehmen", "Apply"), "md-clip-preview-accept", primary: true);
        accept.MinWidth = 103;
        accept.Margin = new Thickness(12, 0, 0, 0);
        accept.TabIndex = 4;
        accept.IsEnabled = false;
        accept.IsDefault = true;
        accept.Click += (_, _) => FinishIfEnabled(accept, 0);
        ViewControls.Place(actions, undo, 0);
        ViewControls.Place(actions, cancel, 0, 2);
        ViewControls.Place(actions, accept, 0, 3);
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actions.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 440;
            bool stacked = e.NewSize.Width < 220;
            undo.MinWidth = narrow ? 0 : 219;
            cancel.MinWidth = stacked ? 0 : 90;
            accept.MinWidth = stacked ? 0 : 103;
            Grid.SetColumnSpan(undo, narrow ? 4 : 1);
            Grid.SetColumn(cancel, stacked ? 0 : 2);
            Grid.SetColumn(accept, stacked ? 0 : 3);
            Grid.SetColumnSpan(cancel, stacked ? 4 : 1);
            Grid.SetColumnSpan(accept, stacked ? 4 : 1);
            Grid.SetRow(cancel, narrow ? 1 : 0);
            Grid.SetRow(accept, stacked ? 2 : narrow ? 1 : 0);
            accept.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(12, 0, 0, 0);
            undo.Margin = new Thickness(0, 0, 0, narrow ? 8 : 0);
        };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        // Auf kleinen Arbeitsflächen bleiben die Aktionen stehen. Die Höhe
        // begrenzen, damit WPF auch dann nur den sichtbaren Markdown-Teil misst.
        var body = new ScrollViewer
        {
            Content = layout,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        // Umgebrochene Hinweise und Statuszeilen zählen zur scrollbaren Höhe.
        FrameworkElement[] fixedRows = [title, explanation, count, notesBox, statusLabel];
        void FitBody(object sender, SizeChangedEventArgs e)
        {
            double required = fixedRows.Sum(row => row.ActualHeight + row.Margin.Top + row.Margin.Bottom);
            layout.Height = Math.Max(body.ActualHeight, required + layout.RowDefinitions[4].MinHeight);
        }
        foreach (var row in fixedRows) row.SizeChanged += FitBody;
        body.SizeChanged += FitBody;
        panel.Children.Add(body);

        Loaded += (_, _) =>
        {
            timer.Start();
            Poll();
        };
        timer.Tick += (_, _) => Poll();
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
        };
    }

    private static (int Characters, int Lines) MeasureText(string text)
    {
        int characters = 0;
        int lines = 1;
        foreach (var rune in text.EnumerateRunes())
        {
            characters++;
            if (rune.Value == '\n')
                lines++;
        }
        return (characters, lines);
    }

    private static TextBox Document(string text, string label, string id, int tabIndex)
    {
        var document = new TextBox
        {
            Text = text,
            FontSize = 12.6,
            IsReadOnly = true,
            IsUndoEnabled = false,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(13, 8, 13, 8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 8),
            TabIndex = tabIndex,
            IsInactiveSelectionHighlightEnabled = true,
        };
        document.SetResourceReference(BackgroundProperty, ViewColor.TextBox);
        document.SetResourceReference(ForegroundProperty, ViewColor.Text);
        document.SetResourceReference(BorderBrushProperty, ViewColor.Outline);
        AutomationProperties.SetName(document, label);
        AutomationProperties.SetAutomationId(document, id);
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = UiText.Pick("Kopieren", "Copy"), Command = ApplicationCommands.Copy, CommandTarget = document });
        menu.Items.Add(new MenuItem { Header = UiText.Pick("Alles auswählen", "Select All"), Command = ApplicationCommands.SelectAll, CommandTarget = document });
        document.ContextMenu = menu;
        if (tabIndex == 0)
        {
            TextBlock.SetLineHeight(document, 15);
            TextBlock.SetLineStackingStrategy(document, LineStackingStrategy.BlockLineHeight);
        }
        var scrollBar = new Style(typeof(ScrollBar));
        var empty = new Trigger { Property = RangeBase.MaximumProperty, Value = 0.0 };
        empty.Setters.Add(new Setter(OpacityProperty, 0.0));
        scrollBar.Triggers.Add(empty);
        document.Resources[typeof(ScrollBar)] = scrollBar;
        return document;
    }

    private async void Poll()
    {
        if (closed || pendingStatus is not null)
            return;

        var current = Task.Run(readStatus);
        pendingStatus = current;
        try
        {
            var result = await current.WaitAsync(StatusTimeout);
            if (!closed)
                Update(result);
        }
        catch (TimeoutException) when (!current.IsCompleted)
        {
            if (!closed)
                Update(null);

            // Die nächste Abfrage darf auch nach einer Zeitüberschreitung erst
            // starten, wenn der frühere Aufruf abgeschlossen ist.
            try { await current; }
            catch { }
        }
        catch
        {
            if (!closed)
                Update(null);
        }
        finally
        {
            pendingStatus = null;
        }
    }

    private void Update((bool Valid, bool Undo, bool StandaloneOnly)? value)
    {
        accept.IsEnabled = value?.Valid == true;
        undo.IsEnabled = value is { Valid: true, Undo: true };
        if (firstStatus && IsActive && (Keyboard.FocusedElement is null || IsKeyboardFocused))
            Keyboard.Focus(accept.IsEnabled ? accept : notesBox);
        firstStatus = false;

        string message = value switch
        {
            { Valid: true, StandaloneOnly: true } => UiText.Pick(
                "Zum Rückgängigmachen Vorschau schließen und md-clip --undo aufrufen.",
                "To undo, close the preview and run md-clip --undo."),
            { Valid: true } => UiText.Pick("Bereit zum Übernehmen.", "Ready to apply."),
            null => UiText.Pick("Statusprüfung fehlgeschlagen. Bitte Vorschau schließen.", "Could not check the status. Please close the preview."),
            _ => UiText.Pick("Diese Vorschau ist nicht mehr gültig. Clipboard geändert oder Sicherung nicht mehr verfügbar; bitte neu starten.", "This preview has expired. The clipboard changed or the backup is unavailable. Open a new preview."),
        };
        if (statusLabel.Text == message)
            return;

        statusLabel.Text = message;
        statusLabel.SetResourceReference(TextBlock.ForegroundProperty, value switch
        {
            { Valid: true } => ViewColor.Secondary,
            null => ViewColor.Error,
            _ => ViewColor.Warning,
        });
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(statusLabel)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var modifiers = Keyboard.Modifiers;
        if (e.Key == Key.Return && modifiers is ModifierKeys.None or ModifierKeys.Control)
        {
            e.Handled = true;
            if (modifiers == ModifierKeys.None && cancel.IsKeyboardFocused) Finish(4);
            else if (modifiers == ModifierKeys.None && undo.IsKeyboardFocused) FinishIfEnabled(undo, 5);
            else FinishIfEnabled(accept, 0);
            return;
        }

        int action = (e.Key, modifiers) switch
        {
            (Key.Z, ModifierKeys.Control) when undo.IsEnabled => 5,
            (Key.Escape, ModifierKeys.None) or (Key.Q, ModifierKeys.Control) => 4,
            _ => -1,
        };
        if (action < 0)
            return;

        e.Handled = true;
        Finish(action);
    }

    private void FinishIfEnabled(Button button, int action)
    {
        if (button.IsEnabled)
            Finish(action);
    }

    private void Finish(int action)
    {
        if (closed)
            return;

        Action = action;
        Close();
    }
}
