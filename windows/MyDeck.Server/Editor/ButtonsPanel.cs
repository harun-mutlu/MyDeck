using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

// Bilgi kartının içindeki düğmeler ve dokunulan satırlar: sağ paneldeki "Düğmeler" bölümü.
sealed partial class EditorForm
{
    /// <summary>Ayrıntısı açık duran düğme; yoksa -1.</summary>
    int _btnOpen = -1;
    bool _btnIcons;
    TextBox? _btnName;
    Label? _btnMiss;

    static int ButtonAt(string slot) => slot.StartsWith("btn:") ? int.Parse(slot[4..]) : -1;

    /// <summary>Eylem kutuları hangi işi değiştiriyor: karta basınca olan mı, içindeki bir düğme mi.</summary>
    string ActSlot => _lookOpen == "buttons" && _btnOpen >= 0 && _canvas.Selected?.Kind == "plugin" ? "btn:" + _btnOpen : _open;

    string ButtonName(CardButton b) => b.Label ?? Jobs.Face(b.Action, _server, _profile).Name;

    string ButtonsSummary(Tile t)
    {
        var s = Join((t.Plugin?.Buttons ?? new()).Select(ButtonName).ToArray());
        return t.Plugin?.RowTap == true ? Join(s, T("rows can be tapped")) : s;
    }

    void GiveJob(Tile t, int at, Job j)
    {
        var list = t.Plugin!.Buttons ??= new();
        if (at >= list.Count) { list.Add(new CardButton()); at = list.Count - 1; }
        var b = list[at];
        b.Action = j.Make!();
        (b.Label, b.Icon) = (null, j.Program ? j.Icon : null);
        b.Ask = b.Action.Type == "plugin" && _server.Plugins.Find(b.Action.Plugin!.Plugin)?.Actions.FirstOrDefault(a => a.Id == b.Action.Plugin.Item)?.Confirm == true ? true : null;
        _btnOpen = at;
        _btnIcons = false;
    }

    List<Job> OwnJobs(Tile t) => Catalog.Where(j => j.Make is not null && j.Kind == "button" && j.Id.StartsWith($"act:{t.Plugin?.Plugin}:")).ToList();

    void BuildButtons(FlowLayoutPanel b, Tile t)
    {
        var list = t.Plugin!.Buttons ?? new();
        if (_btnOpen >= list.Count) _btnOpen = -1;
        _btnName = null;
        _btnMiss = null;
        for (var i = 0; i < list.Count; i++)
        {
            var (at, btn) = (i, list[i]);
            var (own, icon) = Jobs.Face(btn.Action, _server, _profile);
            icon = btn.Icon ?? icon;
            var name = btn.Label ?? own;
            var line = Ui.Row();
            line.Margin = new Padding(0, 4, 0, 0);
            var open = ModernButton.Icon(icon.StartsWith("glyph:") && int.TryParse(icon[6..], System.Globalization.NumberStyles.HexNumber, null, out var code) && code is > 0 and <= 0xFFFF ? ((char)code).ToString() : "\uE8A7", T("What should it do, what icon should it have?"), size: 32);
            open.Kind = at == _btnOpen ? ButtonKind.Secondary : ButtonKind.Ghost;
            open.AccessibleName = T("{0}: settings", name);
            open.Margin = new Padding(0, 2, 4, 0);
            open.Click += (_, _) => { _btnOpen = _btnOpen == at ? -1 : at; _btnIcons = false; FillLookRows(t); };
            var box = Ui.TextBox();
            (box.Text, box.PlaceholderText, box.Tag, box.Margin, box.AccessibleName) = (btn.Label ?? "", own, "flex", Padding.Empty, T("Text on the button"));
            box.TextChanged += (_, _) => LookEdit("btn.name" + at, y => { if (y.Plugin!.Buttons?.ElementAtOrDefault(at) is { } x) x.Label = Empty(box.Text)?.Trim(); });
            if (at == _btnOpen) _btnName = box;
            var up = ModernButton.Icon("\uE70E", T("Move forward"), size: 28);
            up.AccessibleName = T("{0}: move forward", name);
            up.Margin = new Padding(2, 4, 0, 0);
            up.Enabled = at > 0;
            up.Click += (_, _) => LookEdit("btn.move", y => { var l = y.Plugin!.Buttons!; (l[at - 1], l[at]) = (l[at], l[at - 1]); _btnOpen = -1; }, rebuild: true);
            var del = ModernButton.Icon(Fx.I.Delete, T("Remove the button"), size: 28);
            del.AccessibleName = T("{0}: remove the button", name);
            del.Margin = new Padding(2, 4, 0, 0);
            del.Click += (_, _) => LookEdit("btn.del", y => { y.Plugin!.Buttons!.RemoveAt(at); _btnOpen = -1; }, rebuild: true);
            line.Controls.AddRange(new Control[] { open, box, up, del });
            b.Controls.Add(line);
            if (at == _btnOpen) b.Controls.Add(ButtonBody(t, btn, at, icon));
        }

        var add = new ModernButton { Text = T("Add a button"), Glyph = "\uE710", Height = 34, Margin = new Padding(0, 8, 0, 0), Enabled = list.Count < CardButtons.Most };
        add.Click += (_, _) =>
        {
            // Eklentinin kendi işi varsa onunla başlar, yoksa iş listesi açılır
            var used = list.Select(x => Jobs.IdOf(x.Action)).ToHashSet();
            if (OwnJobs(t).FirstOrDefault(j => !used.Contains(j.Id)) is { } j) LookEdit("btn.add", y => GiveJob(y, list.Count, j), rebuild: true);
            else OpenJobs("btn:" + list.Count);
        };
        b.Controls.Add(add);

        var size = _canvas.TileSize(t);
        var fits = CardButtons.Fits(list.Count, size.Width, size.Height);
        void Warn(string text) { var h = Hint(text); h.ForeColor = Ui.Warn; b.Controls.Add(h); }
        if (list.Count > 0 && fits == 0) Warn(T("There's no room for buttons at this size, the tile only shows information. They appear when you make it bigger."));
        else if (list.Count > fits) Warn(T("{0} buttons fit at this size. The last {1} appear when the tile is bigger.", fits, list.Count - fits));
        else if (list.Count == CardButtons.Most) b.Controls.Add(Hint(T("A tile can have at most 4 buttons.")));

        if (RichOf(t) is not { Layout: "list" or "status" } r || _server.Plugins.RowAction(t.Plugin) is not { } act) return;
        b.Controls.Add(Sub(T("Rows")));
        var on = t.Plugin.RowTap == true;
        Switch(b, r.Layout == "list" ? T("Tapping a row does this: {0}", act.Name) : T("Put this button on every row: {0}", act.Name), on,
            v => LookEdit("btn.rows", y => y.Plugin!.RowTap = v ? true : null, rebuild: true));
        if (!on) return;
        if (r.Layout == "status") Switch(b, T("Ask \"Are you sure?\" first"), t.Plugin.RowAsk != false, v => LookEdit("btn.rowask", y => y.Plugin!.RowAsk = v ? null : false));
        var (right, bottom) = CardButtons.Inset(list.Count, size.Width, size.Height);
        if (r.View(t.Plugin.View) != r.Layout) Warn(T("Rows can be tapped only in the plugin's own drawing."));
        else if (!CardButtons.RowsFit(size.Width - right, size.Height - bottom)) Warn(T("Rows can't be tapped at this size. Make the tile bigger."));
    }

    void ShowMissing(CardButton b)
    {
        if (_btnMiss is not { IsDisposed: false } l) return;
        l.Text = Jobs.Missing(b.Action, _profile, _server) ?? "";
        l.Visible = l.Text.Length > 0;
    }

    Control ButtonBody(Tile t, CardButton btn, int at, string icon)
    {
        var b = Ui.Stack();
        b.Padding = new Padding(10, 0, 10, 10);
        b.Margin = new Padding(0, 2, 0, 6);
        var id = Jobs.IdOf(btn.Action);
        var own = OwnJobs(t);
        if (own.Count > 0)
            Chips(b, T("This plugin's jobs"), own.Select(j => ((string?)j.Id, j.Name)).ToArray(), id, k => LookEdit("btn.job", y => GiveJob(y, at, own.First(j => j.Id == k)), rebuild: true));
        var mine = own.Any(j => j.Id == id);
        b.Controls.Add(Sub(mine ? T("MyDeck's jobs") : T("Job")));
        var pick = new ModernButton { Text = mine ? T("Pick another job") : JobOf(id)?.Name ?? ActionText.Describe(btn.Action, _profile), Glyph = "\uE8FD", Height = 34, Margin = Padding.Empty };
        pick.Click += (_, _) => OpenJobs("btn:" + at);
        b.Controls.Add(pick);

        BuildActionPanel(btn.Action, b);
        _btnMiss = Hint("");
        _btnMiss.ForeColor = Ui.Warn;
        ShowMissing(btn);
        b.Controls.Add(_btnMiss);

        b.Controls.Add(Sub(T("Icon")));
        var all = IconPicker.All();
        void Set(string hex) => LookEdit("btn.icon", y => { if (y.Plugin!.Buttons?.ElementAtOrDefault(at) is { } x) x.Icon = "glyph:" + hex; }, rebuild: true);
        var now = icon.StartsWith("glyph:") ? icon[6..].ToUpperInvariant() : null;
        var grid = IconGrid.Compact(8, scrolls: _btnIcons);
        grid.Margin = Padding.Empty;
        grid.AccessibleName = T("Icon");
        if (_btnIcons)
        {
            var find = Ui.TextBox();
            find.PlaceholderText = T("Search icons");
            find.Margin = new Padding(0, 0, 0, 6);
            void Fill()
            {
                var q = find.Text.Trim().ToLower(MyDeck.Server.Core.L.Culture);
                grid.SetItems(q.Length == 0 ? all : all.Where(i => i.Names.Contains(q) || i.Hex.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList());
            }
            find.TextChanged += (_, _) => Fill();
            Fill();
            grid.Height = 176;
            b.Controls.Add(find);
        }
        else
        {
            grid.SetItems(ButtonIcons(JobOf(id), now).Select(h => all.FirstOrDefault(a => a.Hex == h) is { Hex: not null } f ? f : (h, "", "")).ToList());
            grid.Height = 2 * grid.CellSize + 10;
            grid.Resize += (_, _) => grid.Height = 2 * grid.CellSize + 10;
        }
        grid.Current = now;
        grid.Picked += Set;
        b.Controls.Add(grid);
        var more = new LinkText(_btnIcons ? T("Show less") : T("All icons")) { Margin = new Padding(0, 6, 0, 0) };
        more.Click += (_, _) => { _btnIcons = !_btnIcons; FillLookRows(t); };
        b.Controls.Add(more);

        Switch(b, T("Ask \"Are you sure?\" first"), btn.Ask == true, v => LookEdit("btn.ask", y => { if (y.Plugin!.Buttons?.ElementAtOrDefault(at) is { } x) x.Ask = v ? true : null; }));
        return b;
    }

    static readonly string[] Handy = "E74E E777 E72C E774 E785 E722 E74D E7E8 E768 E895 E710 E8E5 E765 E8A5 E734 E7F4 E781 E80F".Split(' ');

    static IEnumerable<string> ButtonIcons(Job? job, string? now) =>
        new[] { now, job?.Glyph }.Where(s => s is not null).Select(s => s!).Concat(Handy).Distinct().Take(16);
}
