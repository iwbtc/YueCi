using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
namespace SpikeCut;
public partial class QueueWindow : Window
{
    internal const string VideoFilter = "视频录屏|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v|所有文件|*.*";
    const string ListFilter = "越刺录屏清单|*.yueci";
    readonly List<string> paths = [];
    internal string[] Paths => paths.ToArray();
    internal bool Automatic => AutoOut.IsChecked == true;
    public QueueWindow(Window owner, string[] initial, bool auto)
    {
        Owner = owner; InitializeComponent();
        Loaded += (_,_) => Motion.Reveal(Files,0,16,350);
        StateChanged += (_, _) => ((FrameworkElement)Content).Margin =
            new Thickness(WindowState == WindowState.Maximized ? 30 : 22);
        AutoOut.IsChecked = auto;
        Append(initial);
    }
    void Append(IEnumerable<string> files)
    {
        int index = paths.Count;
        foreach (string path in files.Where(File.Exists).Select(Path.GetFullPath))
            if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);
        Refresh(index);
    }
    void Refresh(int focus)
    {
        Files.ItemsSource = paths.Select((p, i) => new { Path = p, Number = (i + 1).ToString("00"), Name = Path.GetFileName(p), Folder = Path.GetDirectoryName(p) }).ToArray();
        Files.SelectedIndex = Math.Min(focus, paths.Count - 1);
        if (Files.SelectedItem != null) Files.ScrollIntoView(Files.SelectedItem);
        Update();
    }
    void Changed(object sender, SelectionChangedEventArgs e) => Update();
    void Update()
    {
        int i = Files.SelectedIndex;
        Summary.Text = $"{paths.Count} 个文件";
        Empty.Visibility = paths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Go.IsEnabled = Store.IsEnabled = Clear.IsEnabled = paths.Count > 0;
        Remove.IsEnabled = i >= 0; Sort.IsEnabled = paths.Count > 1;
        Up.IsEnabled = i > 0; Down.IsEnabled = i >= 0 && i < paths.Count - 1;
    }
    void Shift(int delta)
    {
        int i = Files.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= paths.Count) return;
        (paths[i], paths[j]) = (paths[j], paths[i]); Refresh(j);
    }
    void MoveUp(object s, RoutedEventArgs e) => Shift(-1);
    void MoveDown(object s, RoutedEventArgs e) => Shift(1);
    void Order(object s, RoutedEventArgs e)
    {
        paths.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        Refresh(0);
    }
    void DeleteRow(object s, RoutedEventArgs e) { int i = Files.SelectedIndex; if (i >= 0) { paths.RemoveAt(i); Refresh(i); } }
    void ClearAll(object s, RoutedEventArgs e) { paths.Clear(); Refresh(0); }
    void Start(object s, RoutedEventArgs e) { if (paths.Count > 0) DialogResult = true; }
    void AddFiles(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = VideoFilter, Multiselect = true };
        if (dlg.ShowDialog(this) == true) Append(dlg.FileNames.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase));
    }
    void DropFiles(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Append(files.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase));
    }
    void OpenList(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = ListFilter };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var items = File.ReadAllLines(d.FileName);
            if (items.Length < 2 || items[0] != "SpikeCut / 1") throw new InvalidDataException("清单格式无效。");
            var missing = items.Skip(1).FirstOrDefault(p => !Path.IsPathFullyQualified(p) || !File.Exists(p));
            if (missing != null) throw new FileNotFoundException("找不到录屏，清单未载入。\n" + missing);
            paths.Clear(); Append(items.Skip(1)); Refresh(0);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "打开清单失败"); }
    }
    void SaveList(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Filter = ListFilter, DefaultExt = ".yueci", FileName = "跳刺录屏", InitialDirectory = Path.GetDirectoryName(paths[0]) };
        if (d.ShowDialog(this) != true) return;
        try
        {
            if (!string.Equals(Path.GetExtension(d.FileName), ".yueci", StringComparison.OrdinalIgnoreCase) || paths.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) throw new IOException("请使用 .yueci 清单文件名。");
            File.WriteAllLines(d.FileName, paths.Prepend("SpikeCut / 1"));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存清单失败"); }
    }
}
