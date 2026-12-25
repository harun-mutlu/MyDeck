using System.Diagnostics;
using MyDeck.Server;
using MyDeck.Server.Core;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var root = ResolveRoot(args.Where(a => !a.StartsWith("--")).ToArray());
        var configDir = Path.Combine(root, "config");
        var firstRun = !File.Exists(Path.Combine(configDir, "app.json"));
        AppSettings.Load(configDir);
        if (firstRun && File.Exists(Path.Combine(configDir, "profile.json")))
        {
            AppSettings.Current.Language = "tr";
            AppSettings.Save();
        }
        L.Init(AppSettings.Current.Language);
        Feedback.Init(configDir);

        var restarting = args.Contains("--updated");
        using var single = new Mutex(false, "MyDeck.Server.Single");
        var owned = false;
        bool Wait(int seconds)
        {
            try { return single.WaitOne(TimeSpan.FromSeconds(seconds)); }
            catch (AbandonedMutexException) { return true; }
        }
        owned = Wait(restarting ? 3 : 0);
        if (!owned && restarting)
        {
            // 1.0.1 ve öncesi, dosyası değiştikten sonra kapanırken hata verip açık kalıyor.
            StopOldCopies();
            owned = Wait(15);
        }
        if (!owned)
        {
            MessageBox.Show(T("MyDeck is already running. Its icon is in the bottom-right corner of the taskbar."), "MyDeck",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Updater.CleanUp();
        ApplicationConfiguration.Initialize();
        MyDeck.Server.Editor.Chrome.InstallMenuRenderer();
        var hidden = args.Contains("--tepside") || (!restarting && AppSettings.Current.StartMinimized);
        Application.Run(new MainForm(root, startHidden: hidden));
        single.ReleaseMutex();
    }

    /// <summary>Yalnızca bu klasörden çalışan eski MyDeck'i kapatır.</summary>
    static void StopOldCopies()
    {
        var here = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        foreach (var p in Process.GetProcessesByName("MyDeck"))
            using (p)
                try
                {
                    if (p.Id != Environment.ProcessId && string.Equals(Path.GetDirectoryName(p.MainModule?.FileName), here, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    static string ResolveRoot(string[] args)
    {
        if (args.Length > 0 && Directory.Exists(args[0])) return Path.GetFullPath(args[0]);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "scripts")) && Directory.Exists(Path.Combine(dir.FullName, "android")))
                return dir.FullName;
            dir = dir.Parent;
        }
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyDeck");
        Directory.CreateDirectory(data);
        return data;
    }
}
