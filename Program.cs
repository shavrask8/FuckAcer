using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FuckAcer;

static class Program
{
    static Mutex? single;

    [STAThread]
    static void Main(string[] args)
    {
        L.Load();

        // FuckAcer.exe --apply eco : for shortcuts and scripts; a running window will show it on its next start
        if (Array.IndexOf(args, "--apply") is var i and >= 0 && i + 1 < args.Length)
        {
            Modes.Apply(Modes.All.FirstOrDefault(m => m.Id == args[i + 1]) ?? throw new ArgumentException("ultra | eco | quiet | balanced | perf"));
            return;
        }

        // run by the installer on the copy it just put in place: shortcuts, "Apps" entry, autostart, Acer services
        if (args.Contains("--register"))
        {
            Setup.Register(args);
            return;
        }

        if (args.Contains("--uninstall"))
        {
            if (MessageBox.Show(L.T("Видалити Fuck Acer?\n\nУсе, що змінювала програма, повернеться як було до встановлення: схема й режим живлення, частота екрана, налаштування батареї та служби Acer."), "Fuck Acer",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Signal("FuckAcer.exit");
            Thread.Sleep(1000); // let a running copy close so its exe can be deleted
            Setup.Uninstall();
            MessageBox.Show(L.T("Fuck Acer видалено."), "Fuck Acer");
            Setup.DeleteSelfAfterExit(); // only now: until the message is closed our exe is still in use
            return;
        }

        single = new Mutex(true, "FuckAcer.single", out bool first);
        // a restart (after the language changes) waits for the old copy to let go
        if (!first && args.Contains("--restarted"))
            try { first = single.WaitOne(TimeSpan.FromSeconds(10)); } catch (AbandonedMutexException) { first = true; }
        if (!first) { Signal("FuckAcer.show"); return; }

        var app = new App();
        app.InitializeComponent();
        // the window is built before app.Run(): make awaits in it come back to the UI thread
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var main = new MainWindow();
        new WindowInteropHelper(main).EnsureHandle();
        Listen("FuckAcer.show", main.Dispatcher, main.ShowMain);
        Listen("FuckAcer.exit", main.Dispatcher, main.ExitApp);
        main.Restore();

        if (args.Contains("--tray")) main.StartInTray();
        else main.ShowMain();
        app.Run();
    }

    static void Signal(string name)
    {
        if (EventWaitHandle.TryOpenExisting(name, out var h)) using (h) h.Set();
    }

    static void Listen(string name, Dispatcher ui, Action action)
    {
        var h = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        ThreadPool.RegisterWaitForSingleObject(h, (_, _) => ui.BeginInvoke(action), null, -1, false);
    }
}
