using System.Diagnostics;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SpikeCut;

internal enum CaptureSignal
{
    Ready, Confirm, Connecting, Recording, Marked, Finishing, Saved, Failed, Cancelled, Idle, NoHud, Waiting, Resumed
}

// The game keeps focus. This small surface belongs to YueCi, separate from
// the game's captured HWND and from the game process audio loopback.
internal sealed class CaptureFeedback : IDisposable
{
    const int Popup = unchecked((int)0x80000000);
    const int NoActivate = 0x08000000, Transparent = 0x20, ToolWindow = 0x80;
    const int ShowWithoutFocus = 0x40 | 0x10 | 0x200; // SHOWWINDOW, NOACTIVATE, NOOWNERZORDER
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int show);

    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
    readonly Stopwatch recording = new();
    readonly Stopwatch message = new();
    IntPtr target;
    HwndSource? surface;
    Border? badge, dot;
    TextBlock? caption;
    CaptureSignal signal;
    CaptureSignal recordingStatus = CaptureSignal.Recording;
    string recordingTitle = Label(CaptureSignal.Recording);
    string title = "";
    bool enabled = true, disposed;
    (int X, int Y, int W, int H)? bounds;

    internal CaptureFeedback() => timer.Tick += Tick;
    internal bool Indicator
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled = value;
            if (!enabled) Stop();
            else if (!disposed && message.IsRunning) Update();
        }
    }

    internal void Show(IntPtr target, CaptureSignal signal, string text = "", bool audible = true)
    {
        if (disposed) return;
        // Freeze elapsed time while no picture is arriving and keep it on resume.
        if (signal == CaptureSignal.Waiting) recording.Stop();
        else if (signal is CaptureSignal.Recording or CaptureSignal.Resumed or CaptureSignal.NoHud)
        {
            // Ctrl+F10 asks for the current status without specifying its
            // text. Keep the cause, just as we do after the mark toast.
            if (signal == CaptureSignal.NoHud && recordingStatus == signal && string.IsNullOrWhiteSpace(text))
                text = recordingTitle;
            recordingStatus = signal == CaptureSignal.NoHud ? CaptureSignal.NoHud : CaptureSignal.Recording;
            recordingTitle = signal == CaptureSignal.NoHud && !string.IsNullOrWhiteSpace(text)
                ? text : Label(recordingStatus);
            recording.Start();
        }
        else if (signal != CaptureSignal.Marked) recording.Reset();
        this.target = target;
        this.signal = signal;
        title = string.IsNullOrWhiteSpace(text) ? Label(signal) : text;
        message.Restart();
        if (audible) Notify(signal);
        if (enabled) Update();
    }

    static string Label(CaptureSignal s) => s switch
    {
        CaptureSignal.Ready => "全屏待录",
        CaptureSignal.Confirm => "再按 Ctrl + F8 开始 · 未选片段会删除",
        CaptureSignal.Connecting => "正在连接游戏…",
        CaptureSignal.Recording => "录制中",
        CaptureSignal.Waiting => "画面中断 · 等待恢复",
        CaptureSignal.Resumed => "已恢复录制",
        CaptureSignal.Marked => "已标记近 30 秒",
        CaptureSignal.Finishing => "已停止录制 · 正在保存",
        CaptureSignal.Saved => "已保存",
        CaptureSignal.Failed => "录制异常 · 请检查越刺",
        CaptureSignal.Cancelled => "已取消录制",
        CaptureSignal.NoHud => "录制中 · 等待游戏信息",
        _ => "未在录制"
    };

    void Tick(object? sender, EventArgs e) => Update();
    void Update()
    {
        if (disposed || !enabled || target == IntPtr.Zero) { Stop(); return; }
        double duration = signal switch
        {
            CaptureSignal.Recording or CaptureSignal.Waiting or CaptureSignal.NoHud => double.PositiveInfinity,
            CaptureSignal.Confirm => 8,
            CaptureSignal.Connecting => 18,
            CaptureSignal.Failed => 5,
            _ => 3
        };
        if (message.Elapsed.TotalSeconds >= duration)
        {
            if (!recording.IsRunning) { Stop(); return; }
            signal = recordingStatus;
            title = recordingTitle;
        }
        if (!timer.IsEnabled) timer.Start();
        try
        {
            if (GetForegroundWindow() != target || IsIconic(target) || !IsWindowVisible(target) ||
                !GetClientRect(target, out var area)) { Hide(); return; }
            var corner = new Point { X = area.Right, Y = area.Top };
            if (!ClientToScreen(target, ref corner)) { Hide(); return; }
            if (surface == null) Create(corner);
            var scale = VisualTreeHelper.GetDpi(badge!);
            int pad = (int)Math.Ceiling(14 * scale.DpiScaleX);
            int available = area.Right - area.Left - pad * 2;
            if (available < 100 * scale.DpiScaleX) { Hide(); return; }
            var now = recording.Elapsed;
            string label = signal is CaptureSignal.Recording or CaptureSignal.NoHud or CaptureSignal.Waiting or CaptureSignal.Resumed
                ? $"{title}   {(int)now.TotalHours:00}:{now.Minutes:00}:{now.Seconds:00}" : title;
            if (caption!.Text != label)
            {
                caption.Text = label;
                dot!.Background = signal switch
                {
                    CaptureSignal.Recording or CaptureSignal.NoHud or CaptureSignal.Resumed or CaptureSignal.Failed
                        => new SolidColorBrush(Color.FromRgb(255, 85, 101)),
                    CaptureSignal.Ready or CaptureSignal.Saved or CaptureSignal.Marked => Brushes.MediumSpringGreen,
                    CaptureSignal.Idle or CaptureSignal.Cancelled => Brushes.LightSlateGray,
                    _ => Brushes.Gold
                };
            }
            badge!.Measure(new Size(Math.Min(460, available / scale.DpiScaleX), double.PositiveInfinity));
            int w = (int)Math.Ceiling(badge.DesiredSize.Width * scale.DpiScaleX);
            int h = (int)Math.Ceiling(badge.DesiredSize.Height * scale.DpiScaleY);
            if (w < 1 || h < 1 || h + 2 * pad > area.Bottom - area.Top) { Hide(); return; }
            var next = (X: corner.X - pad - w, Y: corner.Y + pad, W: w, H: h);
            if (next != bounds && SetWindowPos(surface!.Handle, new IntPtr(-1), next.X, next.Y, w, h, ShowWithoutFocus))
                bounds = next;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException or ArgumentException)
        {
            // Missing desktop/compositor access must not interrupt the capture.
            Stop();
        }
    }

    void Create(Point corner)
    {
        dot = new Border
        {
            Width = 8, Height = 8, CornerRadius = new(4), Margin = new(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        caption = new TextBlock
        {
            FontFamily = new FontFamily("Microsoft YaHei UI"), FontSize = 14, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
        Typography.SetNumeralAlignment(caption, FontNumeralAlignment.Tabular);
        badge = new Border
        {
            IsHitTestVisible = false, UseLayoutRounding = true, CornerRadius = new(17), Padding = new(13, 6, 13, 6),
            Background = new SolidColorBrush(Color.FromArgb(230, 15, 24, 34)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 222, 234, 255)), BorderThickness = new(1),
            Child = new DockPanel { Children = { dot, caption } }
        };
        // WS_EX_TRANSPARENT and a layered popup pass clicks through to the
        // game. Win32 receives physical client bounds, WPF measures in DIPs.
        surface = new HwndSource(new HwndSourceParameters("越刺录制状态")
        {
            Width = 1, Height = 1, PositionX = corner.X - 1, PositionY = corner.Y,
            WindowStyle = Popup, ExtendedWindowStyle = NoActivate | Transparent | ToolWindow,
            UsesPerPixelOpacity = true
        }) { RootVisual = badge };
    }

    void Hide()
    {
        if (bounds != null && surface is { IsDisposed: false }) ShowWindow(surface.Handle, 0);
        bounds = null;
    }
    void Stop() { timer.Stop(); Hide(); }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
        timer.Tick -= Tick;
        surface?.Dispose();
        surface = null;
    }

    // Short, gently ramped PCM pulses through this application's audio
    // session. No sound device access or playback delay on the WPF thread.
    static void Notify(CaptureSignal s)
    {
        var (frequency, ms, repetitions) = s switch
        {
            CaptureSignal.Recording or CaptureSignal.NoHud or CaptureSignal.Resumed => (1040, 75, 2),
            CaptureSignal.Waiting => (700, 145, 1),
            CaptureSignal.Finishing => (510, 220, 1),
            CaptureSignal.Failed => (340, 105, 3),
            CaptureSignal.Idle or CaptureSignal.Cancelled => (400, 95, 1),
            CaptureSignal.Marked => (1280, 80, 1),
            CaptureSignal.Saved => (810, 145, 1),
            _ => (700, 85, 1)
        };
        _ = Task.Run(() =>
        {
            try
            {
                const int rate = 24000, gap = 60 * rate / 1000;
                int tone = ms * rate / 1000, samples = tone * repetitions + gap * (repetitions - 1);
                using var wave = new MemoryStream(44 + 2 * samples);
                using var writer = new BinaryWriter(wave);
                writer.Write("RIFF"u8); writer.Write(36 + 2 * samples); writer.Write("WAVEfmt "u8);
                writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
                writer.Write(2 * rate); writer.Write((short)2); writer.Write((short)16);
                writer.Write("data"u8); writer.Write(2 * samples);
                for (int i = 0; i < samples; i++)
                {
                    int j = i % (tone + gap);
                    double gain = Math.Clamp(Math.Min(j, tone - j) / (rate * .007), 0, 1);
                    writer.Write((short)(6200 * gain * Math.Sin(Math.Tau * frequency * j / rate)));
                }
                wave.Position = 0;
                using var player = new SoundPlayer(wave);
                player.PlaySync();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or TimeoutException) { }
        });
    }
}
