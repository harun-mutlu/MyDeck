using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Kartın bilgisi gelmez olunca: sağ paneldeki "Bilgi gelmezse" bölümü.
sealed partial class EditorForm
{
    static readonly (int? Key, string Name)[] Keeps = { (0, T("Not at all")), (null, T("{0} min", PluginSpec.KeepNormally)), (60, T("1 hour")), (-1, T("Always")) };

    FlowLayoutPanel? _keepBox;
    Label? _keepWhy, _keepWhen, _keepRaw;
    ModernButton? _keepTry;
    string? _moodShown;

    /// <summary>Kartın hali tek cümleyle; yolundaysa boş.</summary>
    string? MoodLine(Tile t) => _server.Plugins.Mood(t) switch
    {
        null => null,
        { Busy: true } => T("Trying again"),
        { Kind: "wait" } => T("Waiting for information"),
        { Kind: "old" } m => T("The information is from {0}", m.Age),
        { } m => m.Title,
    };

    static string KeepSummary(Tile t) => t.Plugin?.Keep switch
    {
        0 => T("The error is shown right away"), 60 => T("The last information stays for 1 hour"), -1 => T("The last information always stays"), _ => "",
    };

    void BuildKeep(FlowLayoutPanel b, Tile t)
    {
        _keepBox = Ui.Stack();
        _keepBox.Margin = new Padding(0, 4, 0, 4);
        _keepWhy = Hint("");
        (_keepWhy.Font, _keepWhy.ForeColor) = (Ui.Body, Ui.Ink);
        _keepWhen = Hint("");
        _keepRaw = Hint("");
        var copy = ModernButton.Icon(Fx.I.Copy, T("Copy the error text"), size: 34);
        copy.Margin = new Padding(6, 0, 0, 0);
        copy.Click += (_, _) =>
        {
            if (_canvas.Selected is not { } s || _server.Plugins.Mood(s)?.Raw is not { Length: > 0 } raw) return;
            try { Clipboard.SetText(raw); SetStatus(T("Error text copied."), Ui.Muted); }
            catch (System.Runtime.InteropServices.ExternalException) { SetStatus(T("Couldn't copy, another program is using the clipboard."), Ui.Warn); }
        };
        _keepTry = new ModernButton { Text = T("Try now"), Glyph = "\uE72C", Height = 34, Tag = "flex", Margin = Padding.Empty };
        _keepTry.Click += (_, _) => { if (_canvas.Selected?.Plugin is { } s) { _server.Plugins.Retry(s); if (_canvas.Selected is { } x) KeepLive(x); } };
        var row = Ui.Row();
        row.Margin = new Padding(0, 8, 0, 0);
        row.Controls.AddRange(new Control[] { _keepTry, copy });
        _keepBox.Controls.AddRange(new Control[] { _keepWhy, _keepWhen, _keepRaw, row });
        b.Controls.Add(_keepBox);
        Chips(b, T("How long should the last information stay?"), Keeps, t.Plugin!.Keep, k => LookEdit("keep", x => x.Plugin!.Keep = k, rebuild: true));
        b.Controls.Add(Hint(t.Plugin.Keep switch
        {
            0 => T("When information stops coming, the tile shows the error."),
            -1 => T("The tile keeps showing the last information, faded and with its age."),
            _ => T("Until then the last information stays, faded and with its age. After that the error is shown."),
        }));
        KeepLive(t);
    }

    /// <summary>Hata yazısını ve düğmeyi günceller; bölüm açıkken saniyede bir çağrılır.</summary>
    bool KeepLive(Tile t)
    {
        if (_keepBox is not { IsDisposed: false }) return false;
        var m = _server.Plugins.Mood(t);
        var changed = false;
        void See(Control c, bool on) { if (Off.Contains(c) != on) return; Show(c, on); changed = true; }
        void Say(Label l, string s) { if (l.Text != s) { l.Text = s; changed = true; } See(l, s.Length > 0); }
        // Eklentisi olmayan ya da kapalı kartta denenecek bir şey yok, sebebi yine yazar
        See(_keepBox, m is { Kind: "old" or "fail" });
        if (m is not { Kind: "old" or "fail" }) return changed;
        Say(_keepWhy!, m.Title);
        Say(_keepWhen!, m.Kind == "old" ? T("The information is from {0}", m.Age) : m.Raw is null ? m.Hint : "");
        Say(_keepRaw!, m.Raw ?? "");
        See(_keepTry!.Parent!, m.Raw is not null);
        _keepTry.Enabled = !m.Busy;
        var say = m.Busy ? T("Trying") : T("Try now");
        if (_keepTry.Text != say) _keepTry.Text = say;
        return changed;
    }
}
