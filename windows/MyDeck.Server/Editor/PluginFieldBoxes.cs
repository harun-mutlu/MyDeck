using System.ComponentModel;
using System.Drawing.Drawing2D;
using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

/// <summary>Eklenti ayarlarının kutuları: yazı, liste, aç/kapa, sayı ve gizli anahtar. Sağ panel de deneme ekranı da bunu kullanır.</summary>
sealed class PluginFieldBoxes
{
    public required FlowLayoutPanel Host { get; init; }
    public required PluginHost Plugins { get; init; }
    public required PluginInfo Plugin { get; init; }
    public required PluginItem Item { get; init; }
    public required Func<Dictionary<string, string>?> Args { get; init; }
    public required Action<string, string> Set { get; init; }
    /// <summary>Kutular uzayıp kısaldı, genişlikler yeniden verilmeli.</summary>
    public Action? Fit { get; init; }
    public Action<string, Color>? Say { get; init; }
    /// <summary>Gizli anahtar kaydedildi ya da silindi.</summary>
    public Action? KeyChanged { get; init; }
    public HashSet<string>? Skip { get; init; }

    readonly List<(PluginField F, FlowLayoutPanel Box)> _lists = new();

    public void Build()
    {
        Host.SuspendLayout();
        foreach (var f in Item.Fields)
        {
            if (Skip?.Contains(f.Id) == true) continue;
            var box = Ui.Stack();
            Host.Controls.Add(box);
            switch (f.Type)
            {
                case "switch": Switch(box, f); break;
                case "number": Number(box, f); break;
                case "list": List(box, f); break;
                case "secret": Key(box, f, false); break;
                default: Words(box, f); break;
            }
        }
        Host.ResumeLayout();
    }

    static Label Note(string text, bool warn = false) => new()
    {
        Text = text, ForeColor = warn ? Ui.Warn : Ui.Muted, Font = Ui.Small, AutoSize = true, MaximumSize = new Size(262, 0), Margin = new Padding(0, 5, 0, 2), UseMnemonic = false,
    };

    void Hint(FlowLayoutPanel b, PluginField f) { if (f.Hint is { Length: > 0 } h) b.Controls.Add(Note(h)); }

    static void Empty(FlowLayoutPanel b)
    {
        var old = b.Controls.Cast<Control>().ToList();
        b.Controls.Clear();
        // Bu işi başlatan düğme de içindedir, onun olayı bitince silinsin
        void Drop() { foreach (var c in old) c.Dispose(); }
        if (b.IsHandleCreated) b.BeginInvoke(Drop); else Drop();
    }

    void Again(FlowLayoutPanel b, Action build)
    {
        b.SuspendLayout();
        Empty(b);
        build();
        b.ResumeLayout();
        Fit?.Invoke();
    }

    void Change(string id, string value)
    {
        Set(id, value);
        // Listesi başka bir ayara bakan kutu (giriş mi çıkış mı gibi) yeniden hazırlanır
        foreach (var (f, box) in _lists.ToList())
            if (f.Id != id && f.OptionsCommand!.Contains("{" + id + "}")) Again(box, () => List(box, f));
    }

    // ---- Yazı

    TextBox Box(PluginField f, string value, string hint, Action<string> set)
    {
        var box = Ui.TextBox();
        (box.PlaceholderText, box.Text, box.AccessibleName) = (hint, value, f.Name);
        box.TextChanged += (_, _) => set(box.Text.Trim());
        return box;
    }

    void Words(FlowLayoutPanel b, PluginField f)
    {
        b.Controls.Add(Ui.Caption(f.Name));
        var miss = f.Needed ? Note(T("{0} is empty", f.Name), warn: true) : null;
        var now = f.Read(Args());
        b.Controls.Add(Box(f, now, f.Hint ?? f.Default ?? "", v => { if (miss is not null) miss.Visible = v.Length == 0; Change(f.Id, v); }));
        if (miss is null) return;
        miss.Visible = string.IsNullOrWhiteSpace(now);
        b.Controls.Add(miss);
    }

    // ---- Aç / kapa

    void Switch(FlowLayoutPanel b, PluginField f)
    {
        var t = new ModernToggle { Text = f.Name, Checked = f.Read(Args()) == "true", AccessibleName = f.Name, Margin = new Padding(0, 10, 0, 0) };
        t.CheckedChanged += (_, _) => Change(f.Id, t.Checked ? "true" : "false");
        b.Controls.Add(t);
        Hint(b, f);
    }

    // ---- Sayı

    static string? Range(PluginField f) => (f.Min, f.Max) switch
    {
        ({ } a, { } z) => T("Between {0} and {1}", Local(a), Local(z)),
        ({ } a, null) => T("At least {0}", Local(a)),
        (null, { } z) => T("At most {0}", Local(z)),
        _ => null,
    };

    static string Local(double v) => PluginField.Say(v).Replace(".", L.Culture.NumberFormat.NumberDecimalSeparator);

    void Number(FlowLayoutPanel b, PluginField f)
    {
        b.Controls.Add(Ui.Caption(f.Name));
        var now = PluginField.Number(f.Read(Args())) ?? 0;
        var row = Ui.Row();
        ModernButton Step(string glyph, string name) => new() { Glyph = glyph, Width = 34, Height = 34, Padding = Padding.Empty, Margin = Padding.Empty, AccessibleName = name };
        var less = Step(Fx.I.Remove, T("{0}: less", f.Name));
        var more = Step(Fx.I.Add, T("{0}: more", f.Name));
        var box = new ModernTextBox { Width = 84, Text = Local(now), TextAlign = HorizontalAlignment.Center, Margin = new Padding(6, 0, 6, 0), AccessibleName = f.Name, Font = Ui.Strong };
        var calm = Join(f.Hint, Range(f));
        var note = Note(calm);
        note.Visible = calm.Length > 0;
        row.Controls.AddRange(new Control[] { less, box, more });
        if (f.Unit is { Length: > 0 } unit) row.Controls.Add(new Label { Text = unit, ForeColor = Ui.Muted, AutoSize = true, Margin = new Padding(8, 8, 0, 0), UseMnemonic = false });

        // Yazılan sayı sınırın dışındaysa sebebi yazar, kutudan çıkınca düzelir
        bool Check()
        {
            var typed = PluginField.Number(box.Text);
            var bad = typed is not { } n ? T("Write a number here") : n < f.Min ? T("It can be at least {0}", Local(f.Min.Value)) : n > f.Max ? T("It can be at most {0}", Local(f.Max.Value)) : null;
            note.Text = bad ?? calm;
            note.ForeColor = bad is null ? Ui.Muted : Ui.Warn;
            note.Visible = note.Text.Length > 0;
            less.Enabled = bad is not null || !(now <= f.Min);
            more.Enabled = bad is not null || !(now >= f.Max);
            return bad is null;
        }
        void Take(double v)
        {
            v = f.Within(Math.Round(v, 6));
            if (v == now) return;
            now = v;
            Change(f.Id, PluginField.Say(v));
        }
        void Go(int way)
        {
            Take(now + way * (f.Step ?? 1));
            box.Text = Local(now);
            Check();
        }
        box.TextChanged += (_, _) => { if (PluginField.Number(box.Text) is { } n && f.Within(n) == n) Take(n); Check(); };
        box.LostFocus += (_, _) =>
        {
            if (PluginField.Number(box.Text) is { } n) Take(n);
            if (box.Text != Local(now)) box.Text = Local(now);
            Check();
        };
        box.KeyDown += (_, e) => { if (e.KeyCode is not (Keys.Up or Keys.Down)) return; e.Handled = e.SuppressKeyPress = true; Go(e.KeyCode == Keys.Up ? 1 : -1); };
        less.Click += (_, _) => Go(-1);
        more.Click += (_, _) => Go(1);
        b.Controls.Add(row);
        b.Controls.Add(note);
        Check();
    }

    static string Join(string? a, string? b) => string.Join(". ", new[] { a?.TrimEnd('.'), b }.Where(x => !string.IsNullOrEmpty(x)));

    // ---- Liste

    void List(FlowLayoutPanel b, PluginField f)
    {
        b.Controls.Add(Ui.Caption(f.Name));
        if (string.IsNullOrWhiteSpace(f.OptionsCommand)) { Pick(b, f, f.Options!); Hint(b, f); return; }
        if (_lists.All(x => x.Box != b)) _lists.Add((f, b));
        if (Plugins.KnownOptions(Plugin, Item, f, Args()) is { } known)
        {
            Pick(b, f, Merged(f, known.List));
            Hint(b, f);
            if (!known.Fresh) Load(b, f, known.List);
            return;
        }
        b.Controls.Add(new ModernButton { Text = T("Getting the list"), Enabled = false, Height = 34, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty, BackColor = Ui.Card });
        Load(b, f, null);
    }

    static List<PluginOption> Merged(PluginField f, List<PluginOption> made) => (f.Options ?? new()).Concat(made).DistinctBy(o => o.Value).ToList();

    async void Load(FlowLayoutPanel b, PluginField f, List<PluginOption>? shown)
    {
        try
        {
            var got = await Plugins.OptionsAsync(Plugin, Item, f, Args());
            if (b.IsDisposed || Plugins.KnownOptions(Plugin, Item, f, Args())?.List != got) return;
            if (shown is not null && (shown.SequenceEqual(got) || b.Controls.OfType<ComboBox>().Any(c => c.DroppedDown || c.Focused) || b.ContainsFocus)) return;
            Again(b, () =>
            {
                b.Controls.Add(Ui.Caption(f.Name));
                var all = Merged(f, got);
                if (all.Count == 0) ByHand(b, f, T("Nothing was found, you can type it yourself."));
                else { Pick(b, f, all); Hint(b, f); }
            });
        }
        catch (Exception ex)
        {
            if (b.IsDisposed || shown is not null) return;
            Again(b, () =>
            {
                b.Controls.Add(Ui.Caption(f.Name));
                ByHand(b, f, T("The list couldn't be prepared, you can type it yourself."));
                ModernButton.SharedTip.SetToolTip(b.Controls[^1], ex.Message);
                var again = Ui.Button(T("Try again"));
                again.Margin = new Padding(0, 6, 0, 0);
                again.Click += (_, _) => Again(b, () => List(b, f));
                b.Controls.Add(again);
            });
        }
    }

    void ByHand(FlowLayoutPanel b, PluginField f, string why)
    {
        b.Controls.Add(Box(f, f.Read(Args()), f.Hint ?? "", v => Change(f.Id, v)));
        b.Controls.Add(Note(why, warn: true));
    }

    void Pick(FlowLayoutPanel b, PluginField f, List<PluginOption> options)
    {
        var now = f.Read(Args());
        var at = options.FindIndex(o => o.Value == now);
        var own = f.Other && at < 0 && Args()?.ContainsKey(f.Id) == true;
        // Kayıtlı seçim artık listede yoksa (kulaklık çekilmiş gibi) sessizce değiştirilmez
        if (at < 0 && !own && now.Length > 0) { options = options.Prepend(new PluginOption(now, T("{0} (not in the list now)", now))).ToList(); at = 0; }
        var few = options.Count + (f.Other ? 1 : 0) <= 4 && options.Sum(o => TextRenderer.MeasureText(o.Name, Ui.Small).Width + 24) < 560;
        if (at < 0 && !own && !few) { options = options.Prepend(new PluginOption("", T("Not chosen"))).ToList(); at = 0; }
        var names = options.Select(o => o.Name).ToList();
        if (f.Other) names.Add(T("Something else"));
        if (own) at = options.Count;

        TextBox? text = null;
        var miss = Note(T("Choose one"), warn: true);
        miss.Visible = f.Needed && now.Length == 0;
        void Took(int i)
        {
            var other = i == options.Count;
            if (other) { if (text is not null) return; Change(f.Id, ""); AddText(focus: true); }
            else
            {
                if (text is not null) { var host = text.Parent is { Controls.Count: 1 } p && p != b ? p : text; b.Controls.Remove(host); host.Dispose(); text = null; }
                Change(f.Id, options[i].Value);
            }
            miss.Visible = f.Needed && (other || options[i].Value.Length == 0);
            Fit?.Invoke();
        }
        void AddText(bool focus)
        {
            text = Box(f, own ? now : "", f.Hint ?? "", v => { miss.Visible = f.Needed && v.Length == 0; Change(f.Id, v); });
            text.Margin = new Padding(0, 6, 0, 0);
            b.Controls.Add(text);
            // Kutu kendi çerçevesine girer; seçimin hemen altına alınan o çerçevedir
            b.Controls.SetChildIndex(text.Parent == b ? text : text.Parent!, 2);
            if (focus) text.Focus();
        }

        if (few)
        {
            var c = new ChipRow(names.ToArray(), at) { AccessibleName = f.Name };
            c.Picked += Took;
            b.Controls.Add(c);
        }
        else
        {
            var c = Ui.Combo();
            c.AccessibleName = f.Name;
            foreach (var n in names) c.Items.Add(n);
            c.SelectedIndex = at;
            c.SelectedIndexChanged += (_, _) => { if (c.SelectedIndex >= 0) Took(c.SelectedIndex); };
            b.Controls.Add(c);
        }
        if (own) AddText(focus: false);
        b.Controls.Add(miss);
    }

    // ---- Gizli anahtar

    void Key(FlowLayoutPanel b, PluginField f, bool change)
    {
        b.Controls.Add(Ui.Caption(f.Needed ? f.Name : T("{0} (optional)", f.Name)));
        var saved = Plugins.HasKey(Plugin.Id, f.Id);
        var row = Ui.Row();
        if (saved && !change)
        {
            var edit = Ui.Button(T("Change"));
            edit.Margin = new Padding(6, 0, 0, 0);
            edit.Click += (_, _) => Again(b, () => Key(b, f, true));
            var del = ModernButton.Icon(Fx.I.Delete, T("Delete the saved one"));
            var sure = false;
            var wait = new System.Windows.Forms.Timer { Interval = 3500 };
            del.Disposed += (_, _) => wait.Dispose();
            wait.Tick += (_, _) => { wait.Stop(); sure = false; (del.Text, del.Glyph, del.Kind, del.Width) = ("", Fx.I.Delete, ButtonKind.Ghost, 34); Fit?.Invoke(); };
            del.Click += (_, _) =>
            {
                if (sure) { Save(null); return; }
                sure = true;
                (del.Text, del.Glyph, del.Kind) = (T("Are you sure?"), null, ButtonKind.Danger);
                del.Width = TextRenderer.MeasureText(del.Text, del.Font).Width + 18;
                Fit?.Invoke();
                wait.Start();
            };
            row.Controls.AddRange(new Control[] { new KeySaved { Tag = "flex", Height = 34, Margin = Padding.Empty }, edit, del });
            b.Controls.Add(row);
            b.Controls.Add(Note(T("All tiles of this plugin use the same one. It's kept encrypted on this PC and isn't put in backups.")));
            return;
        }
        var box = new ModernTextBox { UseSystemPasswordChar = true, Tag = "flex", Margin = Padding.Empty, PlaceholderText = T("Paste it here"), AccessibleName = f.Name };
        var ok = Ui.Button(T("Save"));
        ok.Margin = new Padding(6, 0, 0, 0);
        ok.Enabled = false;
        box.TextChanged += (_, _) => ok.Enabled = box.Text.Trim().Length > 0;
        ok.Click += (_, _) => Save(box.Text.Trim());
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && ok.Enabled) { e.Handled = e.SuppressKeyPress = true; Save(box.Text.Trim()); }
            else if (e.KeyCode == Keys.Escape && saved) { e.Handled = e.SuppressKeyPress = true; Again(b, () => Key(b, f, false)); }
        };
        row.Controls.AddRange(new Control[] { box, ok });
        if (saved)
        {
            var no = ModernButton.Icon(Fx.I.Close, T("Cancel"));
            no.Click += (_, _) => Again(b, () => Key(b, f, false));
            row.Controls.Add(no);
        }
        b.Controls.Add(row);
        if (saved) b.Controls.Add(Note(T("The old one keeps working until you save a new one."))); else Hint(b, f);
        if (saved) box.Focus();

        void Save(string? value)
        {
            if (!Plugins.SetKey(Plugin.Id, f.Id, value)) { Say?.Invoke(T("Couldn't save it on this PC."), Ui.Bad); return; }
            Say?.Invoke(value is null ? T("{0} deleted", f.Name) : T("{0} saved", f.Name), Ui.Good);
            Again(b, () => Key(b, f, false));
            KeyChanged?.Invoke();
        }
    }

    /// <summary>"Kayıtlı" yazan kutu. Anahtarın kendisi burada da durmaz.</summary>
    sealed class KeySaved : Control
    {
        public KeySaved()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Text = T("It's saved");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Fx.ClearToParent(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Fx.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 9))
            using (var b = new SolidBrush(Ui.Bg))
            using (var pen = new Pen(Ui.Border)) { g.FillPath(b, p); g.DrawPath(pen, p); }
            Fx.Glyph(g, "\uE72E", 14, Ui.Good, new RectangleF(8, 0, 20, Height));
            TextRenderer.DrawText(g, Text, Ui.Body, new Rectangle(32, 0, Width - 36, Height), Ui.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }
}
