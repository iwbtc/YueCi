using System.Windows;
using System.Windows.Media;
using System.Security.Cryptography;

namespace SpikeCut;

public partial class UpdateDialog : Window
{
    readonly UpdateClient client=UpdateUi.Client!;
    readonly CancellationTokenSource closed=new();
    UpdatePlan? plan;
    string Current=>"越刺"+(client.Platform=="live"?"实时剪辑":"")+"  v"+client.Current;
    static string Size(long n)=>n<1024?n+" B":n<1048576?$"{n/1024d:0.#} KB":$"{n/1048576d:0.##} MB";

    public UpdateDialog()
    {
        InitializeComponent();
        MaxHeight=Math.Min(MaxHeight,SystemParameters.WorkArea.Height-10);
        client.RouteChanged+=RefreshRoute;
        Closed+=(_,_)=>{client.RouteChanged-=RefreshRoute;closed.Cancel();};
        Loaded+=(_,_)=>{
            foreach(var key in new[]{"Field","Field2","Dim","Text","Accent"})
                if(Owner?.TryFindResource(key) is Brush color)Resources[key]=color;
            if(Resources["Accent"] is SolidColorBrush accent)
            {
                var c=accent.Color;
                if(c.R*.299+c.G*.587+c.B*.114<148)Resources["Ink"]=Brushes.White;
            }
            Restore();
            VersionLine.Text=Current;
            if(UpdateUi.Prepared!=null)Ready();
            else Find(UpdateUi.Available);
        };
    }
    void RefreshRoute()
    {
        if(closed.IsCancellationRequested)return;
        if(!Dispatcher.CheckAccess()){Dispatcher.InvokeAsync(RefreshRoute);return;}
        Route.Text=client.UsingProxy?"GH-Proxy  ·  备用线路":"GitHub  ·  直连";
    }
    void Restore()
    {
        AutoCheck.IsChecked=AutoGet.IsEnabled=UpdateUi.CheckOnStart;
        AutoGet.IsChecked=UpdateUi.Automatic;
        UseProxy.IsChecked=client.AllowProxy;
        RefreshRoute();
    }
    void SaveOptions(object sender,RoutedEventArgs e)
    {
        try{UpdateUi.Configure(AutoCheck.IsChecked==true,AutoGet.IsChecked==true,UseProxy.IsChecked==true);}
        catch{MessageBox.Show(this,"未能保存更新设置，请检查用户目录的写入权限。","越刺");}
        Restore();
    }
    void Display(string title,string message,string? button=null,bool active=false)
    {
        Headline.Text=title;
        StatusLine.Text=message;
        Progress.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        Progress.IsIndeterminate=active;
        Dismiss.Content=active?"取消":"关闭";
        Confirm.Content=button;
        Confirm.Visibility=button==null?Visibility.Collapsed:Visibility.Visible;
    }
    void Ready()
    {
        plan=null;
        Display("新版已经备好","文件已核对。请正常退出越刺，安装完成后重新打开即可使用新版。","撤销此次更新");
    }
    async void Find(byte[]? envelope=null,bool full=false)
    {
        plan=null;
        Display(full?"正在计算下载量":"正在检查更新",full?"重新核对本地文件…":"正在核对发布信息和本地版本…",active:true);
        using var wait=CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        wait.CancelAfter(TimeSpan.FromSeconds(35));
        try
        {
            envelope??=await UpdateUi.Check(wait.Token);
            if(envelope==null)
            {
                Display("暂无可用更新","可以继续使用当前版本。发现新版本时，越刺会在更新入口提示你。");
                return;
            }
            var next=await Task.Run(()=>client.Plan(envelope,full),wait.Token);
            wait.Token.ThrowIfCancellationRequested();
            plan=next;
            VersionLine.Text=Current+"   →   v"+next.Release.Version;
            Notes.Text=next.Release.Notes.Trim();
            NotesBox.Visibility=Notes.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            bool fullProgram=next.Parts.Any(p=>p.File.Name.EndsWith(".exe")&&p.Download.From==null);
            string details=full?"增量更新未完成。可改下有变化的完整文件，原版仍可使用。":
                fullProgram?"有程序文件需要完整下载。未变化的文件会复用。":
                $"只需更新 {next.Parts.Count} 个文件，其余文件会复用。";
            Display("发现新版本",details+"下载后会校验文件，正常退出时安装。","下载更新 · "+Size(next.Bytes));
        }
        catch(Exception ex)
        {
            if(closed.IsCancellationRequested)return;
            Display("未能检查更新",ex is InvalidDataException or CryptographicException ?
                "发布信息未通过校验。已停止更新，原版本不受影响。":
                client.AllowProxy?"未能取得更新信息，请检查网络或稍后重试。":"无法直连 GitHub。可开启下方备用线路后重试。","重试");
        }
    }
    async void Accept(object sender,RoutedEventArgs e)
    {
        if(UpdateUi.Prepared!=null)
        {
            try
            {
                UpdateUi.Discard();
                Display("已撤销本次更新","关闭程序后将继续保留当前版本。下次启动仍按上方选项检查。");
            }
            catch{Display("清理未完成","下次启动时会尝试清理临时文件。");}
            return;
        }
        if(plan is not {} next){Find();return;}
        Display("正在下载更新","正在准备文件…",active:true);
        Progress.IsIndeterminate=false;
        Progress.Maximum=next.Bytes;
        Progress.Value=0;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
        cancel.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            await UpdateUi.Stage(next,new Progress<long>(n=>{
                if(closed.IsCancellationRequested||!Progress.IsVisible)return;
                Progress.Value=n;
                StatusLine.Text=n>=next.Bytes?"正在合成并校验文件…":Size(n)+"  /  "+Size(next.Bytes);
            }),cancel.Token);
            Ready();
        }
        catch(Exception ex)
        {
            if(closed.IsCancellationRequested)return;
            if(next.Incremental && ex is InvalidDataException or EndOfStreamException or
                System.Net.Http.HttpRequestException {StatusCode:System.Net.HttpStatusCode.NotFound})
                Find(next.Envelope,true);
            else
                Display("更新未完成","原版本已保留。请检查网络、剩余空间及程序目录的写入权限，等录制和剪辑结束后再试。","重试 · "+Size(next.Bytes));
        }
    }
}
