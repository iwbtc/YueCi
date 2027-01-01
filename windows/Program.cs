using System.Windows;
namespace SpikeCut;
class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        if (!UpdateInstall.Start(args)) return;
        var app = new Application();
        var main = new MainWindow();
        var files = args.Where(File.Exists).Select(Path.GetFullPath).ToArray();
        if (files.Length > 0)
        {
            main.Loaded += (_, _) => main.ImportFiles(files);
        }
        app.Run(main);
        UpdateInstall.Exit();
    }
}
