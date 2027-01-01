using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SpikeCut;

// dotnet run --project editor-tests/EditorChecks.csproj -- [optional screenshot directory]
// All controls belong to this process. No game, input simulation or media files are needed.
static partial class Program
{
    static readonly MethodInfo Switch = typeof(MainWindow).GetMethod("SwitchTo",
        BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMethodException("MainWindow.SwitchTo");
    static string? screenshots;
    static int passed;

    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // The test pumps WPF in short steps instead of calling Application.Run.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        Motion.Enabled = false;
        var temp = Directory.CreateTempSubdirectory("YueCi-EditorChecks-");
        var file = Path.Combine(temp.FullName, "live.json");
        try
        {
            if (args.Length > 0 && !args[0].StartsWith("--")) screenshots = Directory.CreateDirectory(args[0]).FullName;
            if(Array.IndexOf(args,"--retry") is int retryIndex && retryIndex>=0){
                CheckRetry(temp.FullName,file,Path.GetFullPath(args[retryIndex+1]));
                Console.WriteLine($"{passed} retry checks passed");
                return 0;
            }
            if(Array.IndexOf(args,"--sample") is int sampleIndex && sampleIndex>=0){
                int copy=Array.IndexOf(args,"--copy-to");
                CheckSample(temp.FullName,file,Path.GetFullPath(args[sampleIndex+1]),copy<0?null:Path.GetFullPath(args[copy+1]));
                Console.WriteLine($"{passed} sample checks passed");
                return 0;
            }
            if(args.Contains("--sharing")){
                CheckSharing(temp.FullName,file);
                Console.WriteLine($"{passed} sharing checks passed");
                return 0;
            }
            if(Array.IndexOf(args,"--timeline") is int timelineIndex && timelineIndex>=0){
                CheckTimeline(temp.FullName,file,Path.GetFullPath(args[timelineIndex+1]));
                Console.WriteLine($"{passed} timeline checks passed");
                return 0;
            }
            if(args.Contains("--playback")){
                CheckPlayback(temp.FullName,file);
                Console.WriteLine($"{passed} playback checks passed");
                return 0;
            }
            if(args.Contains("--warnings")){
                CheckWarnings(temp.FullName,file);
                Console.WriteLine($"{passed} warning checks passed");
                return 0;
            }
            if(args.Contains("--fullscreen")){
                CheckFullscreen(temp.FullName,file,args.Contains("--cpu"));
                Console.WriteLine($"{passed} fullscreen checks passed");
                return 0;
            }
            if(args.Contains("--capture")){
                CheckRecording(temp.FullName, file, args.Contains("--cpu"));
                Console.WriteLine($"{passed} integration checks passed");
                return 0;
            }
            var seed = new Options(temp.FullName, Paws: new PawOptions());
            File.WriteAllText(file, JsonSerializer.Serialize(seed));
            InspectEditor(file);
            Check(JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is
                { Cpu: true, Fps: 30, Buffer: 300, Paws: { Corner: 1, Desk: 2 } },
                "Closing from the live workspace saves capture settings without recording");
            var reopened = new MainWindow(file);
            try
            {
                ShowOffscreen(reopened);
                var panel = OpenLive(reopened, reopened.LiveButton);
                Check((string)panel.Profile.SelectedValue == "cpu" && reopened.LayoutMode.SelectedIndex == 2 &&
                    panel.BufferTime.SelectedIndex == 2 && reopened.Tail.IsChecked == false,
                    "Live settings survive an editor restart");
                ReturnToEditor(reopened);
            }
            finally { reopened.Close(); }
            Console.WriteLine($"{passed} editor checks passed");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            app.Shutdown();
            temp.Delete(true);
        }
    }

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("FAIL " + label);
        Console.WriteLine("PASS " + label);
        passed++;
    }

    static void ShowOffscreen(Window window)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -24000;
        window.Show();
        Layout(window);
    }

    static void Layout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(window.UpdateLayout));
    }

    static void Click(MainWindow window, Button button)
    {
        if (!button.IsVisible || !button.IsEnabled)
            throw new InvalidOperationException($"{button.Name} cannot be clicked");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Layout(window);
    }

    static PanelWindow OpenLive(MainWindow window, Button entry)
    {
        Click(window, entry);
        Check(window.LiveHost.IsVisible && !window.EditorBody.IsVisible &&
            window.LiveHost.Child is PanelWindow { IsVisible: true },
            $"{entry.Name} opens integrated live capture");
        return (PanelWindow)window.LiveHost.Child;
    }

    static void ReturnToEditor(MainWindow window)
    {
        Click(window, window.LiveButton);
        Check(!window.LiveHost.IsVisible && window.EditorBody.IsVisible && window.Pick.IsVisible && window.Pick.IsEnabled &&
            window.PickLive.IsVisible && window.Import.IsEnabled, "Return to the recording importer");
    }

    static Rect Bounds(FrameworkElement child, FrameworkElement parent) =>
        child.TransformToAncestor(parent).TransformBounds(new Rect(child.RenderSize));

    static bool Fits(FrameworkElement child, FrameworkElement parent, bool horizontalOnly = false)
    {
        if (!child.IsVisible || child.ActualWidth <= 0 || child.ActualHeight <= 0) return false;
        var box = Bounds(child, parent);
        return box.Left >= -1 && box.Right <= parent.ActualWidth + 1 &&
            (horizontalOnly || box.Top >= -1 && box.Bottom <= parent.ActualHeight + 1);
    }

    static void CheckHeader(MainWindow window, string name)
    {
        var shell = window.Shell;
        var actions = window.TopActions;
        var buttons = actions.Children.OfType<Button>().Where(b => b.IsVisible).ToArray();
        Check(window.LiveButton.IsVisible && buttons.Length > 0 &&
            buttons.All(b => Fits(b, shell) && Fits(b, actions)) &&
            Bounds(window.MotionButton, shell).Right <= Bounds(actions, shell).Left + 1,
            $"{name} title buttons fit and do not overlap the theme controls");
    }

    static void InspectEditor(string file)
    {
        var window = new MainWindow(file);
        try
        {
            ShowOffscreen(window);
            Check(!window.LiveHost.IsVisible && window.PickLive.IsVisible && window.LiveButton.IsVisible,
                "Existing editor opens first with both capture entry points");
            var automatic = window.Auto.IsChecked;
            foreach (int width in new[] { 940, 1260 })
            {
                window.Width = width;
                window.Height = width == 940 ? 620 : 868;
                Layout(window);
                foreach (Skin skin in new[] { Skin.Ink, Skin.Summer, Skin.Paper })
                {
                    // The public theme buttons write a preference. Use only the in-memory switch.
                    Switch.Invoke(window, [skin]);
                    Layout(window);
                    string name = $"{skin}-{width}";
                    Save(window.Shell, name + "-editor");
                    CheckHeader(window, name + " editor");
                    Check(Fits(window.PickLive, window.Welcome) && Fits(window.Pick, window.Welcome),
                        $"{name} import and capture actions fit in welcome area");
                    var panel = OpenLive(window, width == 940 ? window.PickLive : window.LiveButton);
                    Save(window.Shell, name + "-live");
                    CheckHeader(window, name + " live");
                    Check(Fits(window.LiveHost, window.Shell) &&
                        new FrameworkElement[] { panel.Profile, panel.BufferTime, panel.SharedLink, panel.PawOn, panel.Toggle, panel.Arm, panel.ShowIndicator, panel.PlayCues }
                            .All(item => Fits(item, window.Shell, horizontalOnly: true)),
                        $"{name} capture controls fit horizontally");
                    Check((string)panel.Profile.SelectedValue == "50" && panel.PawIcon.Source != null &&
                        !panel.Pin.IsEnabled && panel.Toggle.IsEnabled, $"{name} idle profile and cat illustration");
                    foreach (string mode in new[] {"light50","100","120"}) {
                        panel.Profile.SelectedValue = mode;
                        Check((string?)panel.Profile.SelectedValue == mode && panel.Toggle.IsEnabled,
                            $"{name} recording profile {mode} available");
                    }
                    panel.Profile.SelectedValue = "50";
                    Check(Fits(panel.LossWarning,window.Shell)&&Fits(panel.Keys,window.Shell)&&panel.Keys.Text.Contains("F10")&&Fits(panel.Arm,window.Shell),
                        $"{name} loss warning and shortcuts fit");
                    Click(window,panel.SharedLink);
                    Check(window.Params.IsVisible&&!panel.RecorderPage.IsVisible&&Fits(window.ApplyCuts,window.SideRail),
                        $"{name} shared cutting panel");
                    Save(window.Shell,name+"-cuts");
                    Click(window,window.CaptureTab);
                    ReturnToEditor(window);
                    Check(window.Auto.IsChecked == automatic, $"{name} import preference retained");
                }
            }
            var live = OpenLive(window, window.PickLive);
            live.Profile.SelectedValue = "cpu";
            window.LayoutMode.SelectedIndex = 2;
            live.BufferTime.SelectedIndex = 2;
            window.Tail.IsChecked = false;
            Switch.Invoke(window, [Skin.Ink]);
            Layout(window);
            Check(window.LiveHost.Child is PanelWindow current && current.IsVisible &&
                (string)current.Profile.SelectedValue == "cpu" && current.BufferTime.SelectedIndex == 2,
                "Switch theme during capture setup without discarding changes");
            var paws = new PawWindow(window, new PawOptions(), null);
            try
            {
                ShowOffscreen(paws);
                Check(paws.Sample.Source != null && paws.ApplyButton.IsEnabled &&
                    paws.Result is { Corner: 1, Desk: 2 }, "Open cat preview with bottom-left milk desk defaults");
                Save((FrameworkElement)paws.Content, "cat-preview");
            }
            finally { paws.Close(); }
        }
        finally { window.Close(); }
    }

    static void Save(FrameworkElement view, string name)
    {
        if (screenshots == null) return;
        var image = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),
            (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(screenshots, name + ".png"));
        encoder.Save(output);
    }
}
