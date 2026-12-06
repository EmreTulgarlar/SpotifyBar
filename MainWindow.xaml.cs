using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MediaManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using MediaSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using StreamRef = Windows.Storage.Streams.IRandomAccessStreamReference;

namespace SpotifyBar
{
    public partial class MainWindow : Window
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "SpotifyBar";

        private readonly Settings _settings = Settings.Load();
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
        private IntPtr _hwnd;
        private int _tick;

        private MediaManager? _manager;
        private MediaSession? _session;
        private int _refreshVersion;
        private bool _hasMedia;
        private bool _fullscreen;
        private bool? _lightTheme;

        // Sürükleme
        private bool _mouseDown, _moved;
        private Point _downScreen;
        private int _downOffset;

        public MainWindow()
        {
            InitializeComponent();
            SourceInitialized += OnSourceInitialized;
            _timer.Tick += OnTick;
            AutoStartItem.IsChecked = IsAutoStartEnabled();
        }

        public async void Start()
        {
            new WindowInteropHelper(this).EnsureHandle();
            ApplyTheme();
            _timer.Start();
            try
            {
                _manager = await MediaManager.RequestAsync();
                _manager.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(PickSession);
                PickSession();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Medya servisine bağlanılamadı:\n" + ex.Message, AppName);
            }
        }

        // ---------------- Medya ----------------

        private void PickSession()
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }

            _session = _manager?.GetSessions().FirstOrDefault(s =>
                s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));

            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            }
            _ = RefreshAsync();
        }

        private void OnMediaPropertiesChanged(MediaSession sender, Windows.Media.Control.MediaPropertiesChangedEventArgs args)
            => Dispatcher.InvokeAsync(RefreshTwiceAsync);

        private void OnPlaybackInfoChanged(MediaSession sender, Windows.Media.Control.PlaybackInfoChangedEventArgs args)
            => Dispatcher.InvokeAsync(UpdatePlayback);

        // Spotify kapağı bazen şarkı adından biraz sonra gönderiyor; kısa süre sonra tekrar oku.
        private async Task RefreshTwiceAsync()
        {
            await RefreshAsync();
            await Task.Delay(900);
            await RefreshAsync();
        }

        private async Task RefreshAsync()
        {
            int version = ++_refreshVersion;
            var session = _session;
            if (session == null)
            {
                _hasMedia = false;
                UpdateVisibility();
                return;
            }

            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (version != _refreshVersion) return;

                _hasMedia = !string.IsNullOrWhiteSpace(props.Title);
                TitleText.Text = _hasMedia ? props.Title : "Spotify";
                ArtistText.Text = props.Artist ?? "";
                Root.ToolTip = _hasMedia ? $"{props.Title}\n{props.Artist}" : null;

                ImageSource? cover = props.Thumbnail != null ? await LoadThumbnailAsync(props.Thumbnail) : null;
                if (version != _refreshVersion) return;

                CoverBrush.ImageSource = cover;
                PlaceholderIcon.Visibility = cover == null ? Visibility.Visible : Visibility.Collapsed;
            }
            catch
            {
                // Oturum kapanmış olabilir; bir sonraki olayda düzelir.
            }

            UpdatePlayback();
            UpdateVisibility();
        }

        private static async Task<ImageSource?> LoadThumbnailAsync(StreamRef reference)
        {
            try
            {
                using var ras = await reference.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                ms.Position = 0;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 96;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private void UpdatePlayback()
        {
            var session = _session;
            if (session == null) return;
            try
            {
                var info = session.GetPlaybackInfo();
                bool playing = info.PlaybackStatus == PlaybackStatus.Playing;
                PlayPauseBtn.Content = playing ? "" : "";
                PlayPauseBtn.ToolTip = playing ? "Durdur" : "Oynat";
                PrevBtn.IsEnabled = info.Controls.IsPreviousEnabled;
                NextBtn.IsEnabled = info.Controls.IsNextEnabled;
            }
            catch { }
        }

        private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e)
        {
            try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { }
        }

        private async void NextBtn_Click(object sender, RoutedEventArgs e)
        {
            try { if (_session != null) await _session.TrySkipNextAsync(); } catch { }
        }

        private async void PrevBtn_Click(object sender, RoutedEventArgs e)
        {
            try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { }
        }

        // ---------------- Görünürlük / konum ----------------

        private void UpdateVisibility()
        {
            bool shouldShow = _session != null && _hasMedia && !_fullscreen;
            if (shouldShow && !IsVisible)
            {
                Show();
                Reposition();
            }
            else if (!shouldShow && IsVisible)
            {
                Hide();
            }
        }

        private void OnTick(object? sender, EventArgs e)
        {
            _tick++;
            bool fs = IsForegroundFullscreen();
            if (fs != _fullscreen)
            {
                _fullscreen = fs;
                UpdateVisibility();
            }
            if (_tick % 7 == 0) ApplyTheme();
            if (IsVisible) Reposition();
        }

        private void Reposition()
        {
            if (_hwnd == IntPtr.Zero) return;
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero || !GetWindowRect(tray, out RECT tb)) return;

            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int w = (int)Math.Round(Width * scale);
            int h = (int)Math.Round(Height * scale);
            int tbWidth = tb.Right - tb.Left;
            int tbHeight = tb.Bottom - tb.Top;

            _settings.OffsetX = Math.Clamp(_settings.OffsetX, 0, Math.Max(0, tbWidth - w));
            int x = tb.Left + _settings.OffsetX;
            int y = tb.Top + (tbHeight - h) / 2;

            // Görev çubuğuna tıklanınca onun altında kalmamak için sürekli en üste al.
            SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private bool IsForegroundFullscreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _hwnd) return false;

            var cls = new StringBuilder(256);
            GetClassName(fg, cls, cls.Capacity);
            string c = cls.ToString();
            if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;

            if (!GetWindowRect(fg, out RECT r)) return false;
            IntPtr mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return false;
            var m = mi.rcMonitor;
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }

        private void ApplyTheme()
        {
            bool light = false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                light = key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch { }
            if (_lightTheme == light) return;
            _lightTheme = light;

            Resources["Fg"] = Brush(light ? "#E6000000" : "#FFFFFFFF");
            Resources["FgDim"] = Brush(light ? "#99000000" : "#B3FFFFFF");
            Resources["Hover"] = Brush(light ? "#0F000000" : "#1AFFFFFF");
            Resources["Pressed"] = Brush(light ? "#08000000" : "#0FFFFFFF");
            Resources["Placeholder"] = Brush(light ? "#14000000" : "#26FFFFFF");
            if (Root.IsMouseOver) Root.Background = (Brush)Resources["Hover"];
        }

        private static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // ---------------- Fare: sürükle / tıkla ----------------

        private void Root_MouseEnter(object sender, MouseEventArgs e) => Root.Background = (Brush)Resources["Hover"];
        private void Root_MouseLeave(object sender, MouseEventArgs e) => Root.Background = Brush("#01000000");

        private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _mouseDown = true;
            _moved = false;
            _downScreen = PointToScreen(e.GetPosition(this));
            _downOffset = _settings.OffsetX;
            Root.CaptureMouse();
        }

        private void Root_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_mouseDown) return;
            double dx = PointToScreen(e.GetPosition(this)).X - _downScreen.X;
            if (!_moved && Math.Abs(dx) > 4) _moved = true;
            if (_moved)
            {
                _settings.OffsetX = _downOffset + (int)Math.Round(dx);
                Reposition();
            }
        }

        private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_mouseDown) return;
            _mouseDown = false;
            Root.ReleaseMouseCapture();
            if (_moved) _settings.Save();
            else OpenSpotify();
        }

        // ---------------- Menü ----------------

        private void OpenSpotify_Click(object sender, RoutedEventArgs e) => OpenSpotify();

        private static void OpenSpotify()
        {
            try { Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true }); } catch { }
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            _settings.Save();
            Application.Current.Shutdown();
        }

        private void AutoStartItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key == null) return;
                if (AutoStartItem.IsChecked)
                    key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
                else
                    key.DeleteValue(AppName, throwOnMissingValue: false);
            }
            catch { }
            AutoStartItem.IsChecked = IsAutoStartEnabled();
        }

        private static bool IsAutoStartEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(AppName) != null;
            }
            catch { return false; }
        }

        // ---------------- Win32 ----------------

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
            // Alt+Tab'da görünmesin, tıklanınca diğer pencerelerden odağı çalmasın.
            SetWindowLong(_hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_TOPMOST = new(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    }
}
