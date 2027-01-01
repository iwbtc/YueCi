using System.Net.Http;
using System.Text.Json;
using System.Windows;

namespace SpikeCut;

internal static class UpdateUi
{
    internal static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(25)};
    internal static UpdateClient? Client {get;private set;}
    static UpdateInstall? setup;
    internal static UpdateInstall? Prepared {get;private set;}
    internal static byte[]? Available {get;private set;}
    static Action<string>? announce;
    static string settings="";
    static Func<bool> idle=()=>true;
    static CancellationTokenSource? background;
    static readonly SemaphoreSlim transfer=new(1,1);
    sealed record Preferences(bool Check=true,bool Automatic=false,DateTime Last=default,bool AllowProxy=true);
    static Preferences prefs=new();
    internal static bool CheckOnStart=>prefs.Check;
    internal static bool Automatic=>prefs.Automatic;
    internal static string Label=>Prepared!=null?"退出后更新":Available!=null?"有新版本":"检查更新";

    internal static void SetClient(UpdateClient client,UpdateInstall install)
    {
        Client=client;setup=install;
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("YueCi/"+client.Current);
        settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YueCi","updates",client.Platform+".json");
        try{prefs=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(settings))??new();}catch{}
        client.AllowProxy=prefs.AllowProxy;
    }
    static void Save(Preferences value)
    {
        string temp=settings+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,JsonSerializer.Serialize(value));
            File.Move(temp,settings,true);
            prefs=value;
        }
        finally{try{File.Delete(temp);}catch{}}
    }
    internal static void Configure(bool check,bool automatic,bool proxy)
    {
        Save(prefs with{Check=check,Automatic=check&&automatic,AllowProxy=proxy,Last=default});
        Client!.AllowProxy=proxy;
    }

    // Check a small signed manifest at most daily. A release that has not
    // been installed is checked again next launch so the badge never disappears.
    internal static async void Watch(Window host,Func<bool> isIdle,Action<string> notify)
    {
        if(Client==null)return;
        announce=notify;idle=isIdle;
        var elapsed=DateTime.UtcNow-prefs.Last;
        if(!prefs.Check || elapsed.TotalHours is >=0 and <24)return;
        using var cancel=new CancellationTokenSource();
        background=cancel;
        void Stop(object? sender,EventArgs args)=>cancel.Cancel();
        host.Closed+=Stop;
        try
        {
            await Task.Delay(3500,cancel.Token);
            while(!host.IsVisible || !isIdle())await Task.Delay(15000,cancel.Token);
            cancel.CancelAfter(TimeSpan.FromSeconds(30));
            var envelope=await Check(cancel.Token);
            if(envelope==null || !prefs.Automatic || !isIdle())return;
            cancel.CancelAfter(TimeSpan.FromMinutes(10));
            var plan=await Task.Run(()=>Client.Plan(envelope),cancel.Token);
            // Automatic mode never falls back to a full executable.
            if(plan.Parts.Any(p=>p.File.Name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                p.Download.From==null) || !isIdle())return;
            await Stage(plan,null,cancel.Token);
        }
        catch{ /* Offline startup remains silent. Manual checks show errors. */ }
        finally{host.Closed-=Stop;background=null;}
    }
    internal static async Task<byte[]?> Check(CancellationToken ct)
    {
        var result=await Client!.Check(ct);
        ct.ThrowIfCancellationRequested();
        Available=result;
        announce?.Invoke(Label);
        try{Save(prefs with{Last=result==null?DateTime.UtcNow:default});}catch{}
        return result;
    }
    internal static async Task Stage(UpdatePlan plan,IProgress<long>? progress,CancellationToken ct)
    {
        await transfer.WaitAsync(ct);
        try
        {
            if(Prepared!=null)return;
            if(!idle())throw new IOException("请在录制或剪辑任务结束后更新。");
            var install=setup!;
            install.Begin();
            try
            {
                await Task.Run(()=>Client!.Download(plan,install.Stage,n=>progress?.Report(n),ct),ct);
                ct.ThrowIfCancellationRequested();
                Prepared=install;
            }
            catch{try{install.Clean();}catch{}throw;}
            announce?.Invoke(Label);
        }
        finally{transfer.Release();}
    }
    internal static void Discard()
    {
        var install=Prepared;
        Prepared=null;
        announce?.Invoke(Label);
        install?.Clean();
    }
    internal static void Show(Window owner)
    {
        if(Client==null)
        {
            MessageBox.Show(owner,"请从完整解压的正式版本打开越刺，保留主程序原名。","越刺 · 更新");
            return;
        }
        background?.Cancel();
        new UpdateDialog {Owner=owner}.ShowDialog();
    }
}
