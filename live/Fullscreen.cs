using System.Windows;
using System.Windows.Threading;

namespace SpikeCut;

internal sealed record GameWindows(Func<IntPtr> Current, Func<IntPtr,Target?> Resolve, Func<List<Target>> List);

// No handles are authorized beyond the current foreground confirmation.
// A deliberate "return to game" may bind to a newly created game window.
internal sealed class StartGate
{
    public bool Armed { get; private set; }
    public Target? Prompt { get; private set; }
    Target? candidate;
    (int Width, int Height) candidateSize;
    long deadline, since;

    public void Clear()
    {
        Prompt = candidate = null;
        Armed = false;
    }
    static bool Same(Target? left, Target right) => left != null && left.Pid == right.Pid && left.Hwnd == right.Hwnd;
    public void Arm(long now)
    {
        Clear();
        Armed = true;
        deadline = now + 120_000;
    }
    public bool Expired(long now, IntPtr foreground) =>
        (Armed || Prompt != null) && (now >= deadline || Prompt != null && Prompt.Hwnd != foreground);

    public bool Confirm(Target game, long now)
    {
        if (Same(Prompt,game) && now < deadline) return true;
        Clear();
        Prompt = game;
        deadline = now + 8_000;
        return false;
    }
    public bool Ready(Target? game, long now, (int Width, int Height) size)
    {
        if (!Armed || now >= deadline) return false;
        if (game == null || size.Width < 2 || size.Height < 2)
        {
            candidate = null;
            return false;
        }
        if (!Same(candidate,game) || size != candidateSize)
        {
            candidate = game;
            candidateSize = size;
            since = now;
            return false;
        }
        // Allow Windows to restore and resize the game before locking the capture dimensions.
        return now - since >= 300;
    }
}

public partial class PanelWindow
{

    internal GameWindows Games { get; set; } = new(GetForegroundWindow, Target.ForegroundGame, Target.Find);
    readonly StartGate gate = new();
    readonly DispatcherTimer watchGame = new() { Interval = TimeSpan.FromMilliseconds(160) };
    CaptureFeedback? feedback;
    IntPtr captureHandle;
    bool receiving;
    string? waitingForPicture;
    int missingHud;
    string toggleKey = "Ctrl + F8";
    long lastProbe;
    IntPtr inspected;
    Target? foreground;

    void Notify(CaptureSignal signal, string message = "", bool audible = true, IntPtr? target = null)
    {
        if (isolated) return;
        try
        {
            feedback ??= new();
            feedback.Indicator = ShowIndicator.IsChecked == true;
            feedback.Show(target ?? captureHandle,signal,message,audible && PlayCues.IsChecked == true);
        }
        catch (Exception ex) { Debug.WriteLine(ex); } // A failed status cue must not stop or lose a recording.
    }

    void UpdateActions()
    {
        Arm.Visibility = !busy && !gate.Armed ? Visibility.Visible : Visibility.Collapsed;
        Pin.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SettingsCard.IsEnabled = !busy && !gate.Armed;
        Toggle.Content = gate.Armed ? "取消待录" : busy ? "停止并生成视频" : "开始实时剪辑";
        if (!busy) Toggle.IsEnabled = true;
        CaptureChanged(busy || gate.Armed);
    }

    void ClearGate()
    {
        watchGame.Stop();
        gate.Clear();
        inspected = IntPtr.Zero;
        foreground = null;
    }
    void CancelGate(string message, bool silent = false)
    {
        var prompt = gate.Prompt;
        if (!gate.Armed && prompt == null) return;
        bool armed = gate.Armed;
        ClearGate();
        if (armed) UpdateActions();
        Badge.Text = "●  待机";
        Status.Text = message;
        if (!silent) Notify(CaptureSignal.Cancelled, message, target:prompt?.Hwnd ?? IntPtr.Zero);
    }

    void ArmClick(object sender,RoutedEventArgs e)
    {
        if (busy || confirming || gate.Armed || !Arm.IsEnabled || !Toggle.IsEnabled) return;
        CancelGate("已取消快捷键请求。", true);
        if (!ApproveButton(true)) return;
        gate.Arm(Environment.TickCount64);
        UpdateActions();
        Clock.Text = "00:00:00"; Counters.Text = "0   /   0"; Bar.Value = 0;
        Badge.Text = "●  待录";
        Status.Text = "请在 2 分钟内切回要录的游戏。进入前台后自动开录，无需再按开始键。";
        watchGame.Start();
    }

    bool Interactive => !confirming && host.IsEnabled && IsEnabled && (hwnd == IntPtr.Zero || IsWindowEnabled(hwnd));
    void WatchGame(object? sender,EventArgs e)
    {
        long now = Environment.TickCount64;
        var fg = Games.Current();
        if (gate.Expired(now,fg))
        {
            CancelGate(gate.Armed ? "等待超时，未开始录制。" : "未确认，已取消录制请求。");
            return;
        }
        if (!gate.Armed || !Interactive) { gate.Ready(null,now,default); return; }
        // No process enumeration in the polling loop. Recheck a stable non-game
        // window occasionally in case the game is still starting up.
        if (fg != inspected || now - lastProbe >= 1000)
        {
            inspected = fg;
            lastProbe = now;
            foreground = Games.Resolve(fg);
        }
        var target = foreground is {Active:true} ? foreground : null;
        if (!gate.Ready(target,now,target?.ClientSize ?? default) || target == null) return;
        if (Games.Resolve(Games.Current()) is not {Active:true} active ||
            active.Pid != target.Pid || active.Hwnd != target.Hwnd) return;
        StartForeground(active);
    }

    void StartForeground(Target game)
    {
        if (!game.Active || Games.Current() != game.Hwnd || !Interactive) return;
        if (gate.Armed && !gate.Ready(game,Environment.TickCount64,game.ClientSize)) return;
        ClearGate();
        var matches = Games.List();
        var selected = matches.FirstOrDefault(t => t.Hwnd == game.Hwnd && t.Pid == game.Pid);
        if (selected == null) { matches.Add(game); selected = game; }
        Targets.ItemsSource = matches;
        Targets.SelectedItem = selected;
        BeginCapture(selected,true);
    }

    string ConfirmationText() => BufferTime.SelectedIndex == 3
        ? $"全程保留原片，占用更多空间。8 秒内再按 {toggleKey} 开录"
        : $"未选片段会自动删除，无法恢复。8 秒内再按 {toggleKey} 开录";

    void ShowState(IntPtr fg)
    {
        if (busy)
        {
            if (stopped) Notify(CaptureSignal.Finishing);
            else if (waitingForPicture != null) Notify(CaptureSignal.Waiting,waitingForPicture);
            else if (!receiving) Notify(CaptureSignal.Connecting);
            else if (missingHud >= 2) Notify(CaptureSignal.NoHud);
            else Notify(CaptureSignal.Recording);
            return;
        }
        if (gate.Expired(Environment.TickCount64,fg)) CancelGate("已超时或离开游戏，未开始录制。",true);
        if (gate.Prompt is Target game) Notify(CaptureSignal.Confirm,ConfirmationText().Replace("8 秒内",""),target:game.Hwnd);
        else if (gate.Armed) Notify(CaptureSignal.Ready,"待录 · 切回游戏自动开始",target:Games.Resolve(fg)?.Hwnd ?? IntPtr.Zero);
        else Notify(CaptureSignal.Idle,target:Games.Resolve(fg)?.Hwnd ?? IntPtr.Zero);
    }

    void GameShortcut(Target game)
    {
        if (!Toggle.IsEnabled || !game.Active) return;
        if (!skipWarning && !gate.Confirm(game,Environment.TickCount64))
        {
            Badge.Text = "●  待确认";
            Status.Text = ConfirmationText();
            Notify(CaptureSignal.Confirm,Status.Text,target:game.Hwnd);
            watchGame.Start();
            return;
        }
        StartForeground(game);
    }
}
