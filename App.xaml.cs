using System.Threading;
using System.Windows;

namespace SpotifyBar
{
    public partial class App : Application
    {
        private static Mutex? _mutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Tek kopya çalışsın
            _mutex = new Mutex(true, "SpotifyBar_SingleInstance", out bool created);
            if (!created)
            {
                Shutdown();
                return;
            }

            base.OnStartup(e);
            var window = new MainWindow();
            window.Start();
        }
    }
}
