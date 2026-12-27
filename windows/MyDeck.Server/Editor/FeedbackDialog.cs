using MyDeck.Server.Core;

namespace MyDeck.Server.Editor;

sealed class FeedbackDialog : DarkForm
{
    const int W = 452;

    readonly DeckServer _server;
    readonly ModernSegmented _kind;
    readonly ModernTextBox _message, _reply;
    readonly ModernToggle _technical;
    readonly Label _count, _error, _sent, _question;
    readonly ModernButton _picture, _see;
    readonly Button _send;
    readonly FlowLayoutPanel _form, _done;
    readonly Label _doneTitle, _doneText;
    byte[]? _image;

    public FeedbackDialog(DeckServer server)
    {
        _server = server;
        Text = T("Send feedback");
        BackColor = Ui.Panel; ForeColor = Ui.Ink; Font = Ui.Body;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        _form = Ui.Stack();
        _form.Location = new Point(24, 18);
        _form.Controls.Add(new Label { Text = T("Send feedback"), Font = Ui.Title, ForeColor = Ui.Ink, AutoSize = true });
        _form.Controls.Add(new Label { Text = T("Goes straight to the developer. No account needed."), ForeColor = Ui.Muted, AutoSize = true, Margin = new Padding(0, 2, 0, 6) });

        _form.Controls.Add(Ui.Caption(T("Topic")));
        _kind = new ModernSegmented { Items = new[] { T("Bug"), T("Suggestion"), T("Other") }, Glyphs = new[] { "\uEBE8", "\uEA80", "\uE8BD" }, Width = W };
        _kind.SelectedIndexChanged += (_, _) => Ask();
        _form.Controls.Add(_kind);

        // Soru kutunun içinde değil üstünde durur; yazmaya başlayınca kaybolmasın
        _question = Ui.Caption("");
        _form.Controls.Add(_question);
        _message = new ModernTextBox { Multiline = true, Width = W, Height = 110, MaxLength = Feedback.MaxLength };
        _form.Controls.Add(_message);

        var under = new Panel { Width = W, Height = 34, Margin = new Padding(0, 6, 0, 0) };
        _picture = new ModernButton { Height = 32, AutoSize = true, Location = Point.Empty };
        _picture.Click += (_, _) => { if (_image is null) PickImage(); else SetImage(null); };
        _count = new Label { ForeColor = Ui.Muted, Font = Ui.Small, Bounds = new Rectangle(W - 110, 7, 110, 18), TextAlign = ContentAlignment.MiddleRight };
        under.Controls.AddRange(new Control[] { _picture, _count });
        _form.Controls.Add(under);

        _form.Controls.Add(Ui.Caption(T("Email or Discord name, if you'd like a reply (optional)")));
        _reply = new ModernTextBox { Width = W, MaxLength = 200, AccessibleName = T("Email or Discord name, if you'd like a reply (optional)") };
        _form.Controls.Add(_reply);

        _technical = new ModernToggle { Text = T("Include technical details"), Checked = true, Width = W, Margin = new Padding(0, 10, 0, 0) };
        _technical.CheckedChanged += (_, _) => ShowSent();
        _form.Controls.Add(_technical);
        _see = new ModernButton { Kind = ButtonKind.Ghost, Text = T("See what will be sent"), Height = 28, AutoSize = true, Margin = new Padding(0, 2, 0, 0), Padding = new Padding(4, 0, 4, 0) };
        _sent = new Label { ForeColor = Ui.Ink2, BackColor = Ui.Bg, Font = Ui.Small, AutoSize = true, MinimumSize = new Size(W, 0), MaximumSize = new Size(W, 210), Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 4, 0, 0), Visible = false, UseMnemonic = false };
        _see.Click += (_, _) =>
        {
            _sent.Visible = !_sent.Visible;
            _see.Text = _sent.Visible ? T("Hide") : T("See what will be sent");
            ShowSent();
        };
        _form.Controls.Add(_see);
        _form.Controls.Add(_sent);

        _error = new Label { ForeColor = Ui.Bad, AutoSize = true, MinimumSize = new Size(0, 20), MaximumSize = new Size(W, 0), Margin = new Padding(0, 6, 0, 6) };
        _form.Controls.Add(_error);

        _send = Ui.Button(T("Send"), primary: true, width: 120);
        _send.Margin = Padding.Empty;
        _send.Click += async (_, _) => await SendAsync();
        var cancel = Ui.Button(T("Cancel"), width: 100);
        cancel.Click += (_, _) => Close();
        var row = new FlowLayoutPanel { Width = W, Height = 36, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        row.Controls.AddRange(new Control[] { _send, cancel });
        _form.Controls.Add(row);
        Controls.Add(_form);

        _done = Ui.Stack();
        _done.Location = new Point(24, 22);
        _done.Visible = false;
        _doneTitle = new Label { Font = Ui.Title, ForeColor = Ui.Good, AutoSize = true };
        _doneText = new Label { ForeColor = Ui.Ink2, AutoSize = true, MaximumSize = new Size(W, 0), Margin = new Padding(0, 6, 0, 18) };
        var ok = Ui.Button(T("OK"), primary: true, width: 100);
        ok.Click += (_, _) => Close();
        _done.Controls.AddRange(new Control[] { _doneTitle, _doneText, ok });
        Controls.Add(_done);

        _message.TextChanged += (_, _) => { _error.Text = ""; UpdateCount(); };
        UpdateCount();
        Ask();
        SetImage(null);
        _form.SizeChanged += (_, _) => Fit();
        _done.SizeChanged += (_, _) => Fit();
        Fit();
        CancelButton = cancel;
        Shown += (_, _) => _message.Focus();
    }

    void Fit()
    {
        var p = _form.Visible || !_done.Visible ? _form : _done;
        ClientSize = new Size(W + 48, p.Top + p.PreferredSize.Height + 20);
    }

    void Ask() => _question.Text = _message.AccessibleName = _kind.SelectedIndex switch
    {
        1 => T("What would make MyDeck better for you?"),
        2 => T("Write whatever is on your mind."),
        _ => T("What happened? What were you doing?"),
    };

    void UpdateCount() => _count.Text = $"{_message.TextLength}/{Feedback.MaxLength}";

    // ---- Resim

    void SetImage(byte[]? image)
    {
        _image = image;
        _picture.Glyph = image is null ? "\uE8B9" : Fx.I.Close;
        _picture.Text = image is null ? T("Add a picture") : T("Remove the picture");
        ModernButton.SharedTip.SetToolTip(_picture, image is null ? T("You can also paste a screenshot with Ctrl+V.") : "");
        _picture.Parent?.Controls.OfType<PictureBox>().ToList().ForEach(p => { p.Image?.Dispose(); p.Dispose(); });
        if (image is null) return;
        using var src = Image.FromStream(new MemoryStream(image));
        _picture.Parent!.Controls.Add(new PictureBox { Image = new Bitmap(src, new Size(Math.Clamp(32 * src.Width / src.Height, 12, 90), 32)), SizeMode = PictureBoxSizeMode.AutoSize, Location = new Point(_picture.Width + 10, 0) });
    }

    void PickImage()
    {
        using var dlg = new OpenFileDialog { Title = T("Choose a picture"), Filter = T("Pictures") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif" };
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenPicture(() => Image.FromStream(new MemoryStream(File.ReadAllBytes(dlg.FileName))));
    }

    void OpenPicture(Func<Image?> open)
    {
        _error.Text = "";
        try { using var src = open(); if (src is not null) SetImage(Feedback.Prepare(src)); }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            _error.Text = T("This file couldn't be opened as a picture.");
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.V) && _form.Visible && _send.Enabled && !Clipboard.ContainsText() && Clipboard.ContainsImage()) { OpenPicture(Clipboard.GetImage); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- Gönderme

    (string Tablet, string Events) Technical() => (_server.DeviceSummary(), Feedback.RecentEvents());

    void ShowSent()
    {
        if (!_sent.Visible) return;
        var l = new List<string> { T("App version") + ": " + Updater.CurrentText, T("Computer") + ": " + Feedback.OsName };
        if (_technical.Checked)
        {
            var (tablet, events) = Technical();
            if (tablet.Length > 0) l.Add(T("Tablet") + ": " + tablet);
            if (events.Length > 0) l.Add(T("Recent events") + ":\n" + events);
        }
        l.Add(T("No files or profile data are sent."));
        _sent.Text = string.Join("\n", l);
    }

    async Task SendAsync()
    {
        var message = _message.Text.Trim();
        if (message.Length < 3) { _error.Text = T("Write something before sending."); _message.Focus(); return; }
        if (!Feedback.CanSend(out var wait))
        {
            _error.Text = T("You've sent a lot of feedback recently. Try again in {0} min.", Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes)));
            return;
        }
        _send.Enabled = false;
        _send.Text = T("Sending…");
        var technical = _technical.Checked;
        var reply = _reply.Text.Trim();
        var details = new Dictionary<string, string> { ["Sürüm"] = Updater.CurrentText, ["Bilgisayar"] = Feedback.OsName };
        string? events = null;
        if (technical)
        {
            (var tablet, events) = Technical();
            if (tablet.Length > 0) details["Tablet"] = tablet;
        }
        var item = new FeedbackItem((FeedbackKind)Math.Max(0, _kind.SelectedIndex), message, reply.Length == 0 ? null : reply, details, events, technical, L.Lang, DateTime.UtcNow, _image);

        var result = await Feedback.Submit(item);
        if (IsDisposed) return;
        if (result == FeedbackResult.Failed)
        {
            _error.Text = T("Couldn't send it. Try again later.");
            _send.Enabled = true;
            _send.Text = T("Send");
            return;
        }
        _doneTitle.Text = result == FeedbackResult.Sent ? T("Thanks, it arrived") : T("Thanks, it's saved");
        _doneText.Text = result == FeedbackResult.Sent
            ? T("The developer will read it soon.")
            : T("You're offline. It will be sent on its own when you're back online.");
        _form.Visible = false;
        _done.Visible = true;
        Fit();
    }
}
