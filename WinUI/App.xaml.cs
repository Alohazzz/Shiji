using Microsoft.UI.Xaml;
using System.Threading;

namespace Daybook;
public partial class App : Application {
    MainWindow window;
    EventWaitHandle wake;
    RegisteredWaitHandle listener;
    public App() { InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args) {
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DayNoteStudio.Wake", out bool first);
        if (!first) { wake.Set(); Exit(); return; }
        try { window = new MainWindow();
        listener = ThreadPool.RegisterWaitForSingleObject(wake, (_,__) => window.DispatcherQueue.TryEnqueue(()=>window.Open(false)), null, Timeout.Infinite, false);
        window.Open(false); } catch (System.Exception ex) { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"DayNote-startup.txt"),ex.ToString()); Exit(); }
    }
}
