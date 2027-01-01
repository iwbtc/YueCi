using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Net.Http;

namespace SpikeCut;

// Application files are swapped only after a normal exit. The worker is a
// local copy of the currently running app. No downloaded script is executed.
internal sealed class UpdateInstall(UpdateClient client)
{
    const string Marker="yueci-stage-v1";
    internal readonly string Stage=Path.Combine(client.Root,"."+client.Exe+".update");
    internal string InStage(string file)=>Path.Combine(Stage,file);
    string Installed(string file)=>Path.Combine(client.Root,file);
    static void Plain(string file)
    {
        if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("更新目录中存在链接。");
    }
    bool Ours()
    {
        if(!Directory.Exists(Stage))return false;
        Plain(Stage);
        return File.Exists(InStage(Marker));
    }
    public void Begin()
    {
        if(Directory.Exists(Stage))throw new IOException("此目录中已有更新任务，请重新打开越刺。");
        Directory.CreateDirectory(Stage);
        Plain(Stage);
        using var marker=File.Open(InStage(Marker),FileMode.CreateNew);
    }
    // Never recursively remove an installation directory or touch user files.
    public void Clean()
    {
        if(!Ours() || File.Exists(InStage("committing")))return;
        foreach(var name in client.Names)
            foreach(string suffix in new[]{".old",".next",".added"})File.Delete(InStage(name+suffix));
        foreach(string name in new[]{"transfer.tmp","release.json","apply.exe",Marker}) File.Delete(InStage(name));
        if(!Directory.EnumerateFileSystemEntries(Stage).Any())Directory.Delete(Stage);
    }
    UpdateRelease Read()
    {
        var file=InStage("release.json");
        if(!Ours() || new FileInfo(file).Length>UpdateClient.ManifestLimit)throw new InvalidDataException();
        return client.Verify(File.ReadAllBytes(file));
    }
    static bool Matches(string path,UpdateFile f) => UpdateClient.Matches(path,f.Size,f.Sha256);
    public void Commit()
    {
        var r=Read();
        if(Version.Parse(r.Version)<=client.Current)throw new InvalidDataException();
        var files=r.Targets[client.Platform];
        // Validate everything again, including unchanged files, after exit.
        List<UpdateFile> pending=[];
        foreach(var f in files.OrderBy(f=>f.Name==client.Exe))
        {
            var next=InStage(f.Name+".next");
            var target=Installed(f.Name);
            if(File.Exists(target))Plain(target);
            if(Matches(target,f))continue;
            Plain(next);
            if(!Matches(next,f))throw new InvalidDataException("待安装文件校验失败。");
            pending.Add(f);
        }
        if(!pending.Any(p=>p.Name==client.Exe))throw new InvalidDataException();
        using(File.Open(InStage("committing"),FileMode.CreateNew)){}
        try
        {
            foreach(var f in pending)
            {
                string target=Installed(f.Name), next=InStage(f.Name+".next");
                if(File.Exists(target))
                    File.Replace(next,target,InStage(f.Name+".old"));
                else
                {
                    using(File.Open(InStage(f.Name+".added"),FileMode.CreateNew)){}
                    File.Move(next,target);
                }
            }
            File.Delete(InStage("committing"));
        }
        catch
        {
            Undo(r);
            throw;
        }
    }
    void Undo(UpdateRelease r)
    {
        foreach(var f in r.Targets[client.Platform].OrderByDescending(f=>f.Name==client.Exe))
        {
            var path=Installed(f.Name);
            var old=InStage(f.Name+".old");
            if(File.Exists(old))
            {
                Plain(old);
                File.Move(old,path,true);
            }
            else if(File.Exists(InStage(f.Name+".added")) && Matches(path,f))File.Delete(path);
        }
        File.Delete(InStage("committing"));
    }
    public void Recover()
    {
        if(!Ours())return;
        if(File.Exists(InStage("committing")))
        {
            var r=Read();
            // The entry point is always last, so its new version proves the
            // transaction completed before an interruption.
            if(Version.Parse(r.Version)>client.Current)Undo(r);
            else if(r.Targets[client.Platform].All(f=>Matches(Installed(f.Name),f)))File.Delete(InStage("committing"));
            else throw new IOException("上次更新被中断，已保留备份。");
        }
        Clean();
    }

    const string Worker="--yueci-apply-update";
    static FileStream? running;
    static string Lease(string root)
    {
        string state=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YueCi","updates");
        Directory.CreateDirectory(state);
        string id=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(root)).ToUpperInvariant())));
        return Path.Combine(state,id+".lock");
    }
    internal static bool Start(string[] args)
    {
        string path=Environment.ProcessPath!;
        string root=Path.GetDirectoryName(path)!;
        if(args.Length>0 && args[0]==Worker)
        {
            try
            {
                if(args.Length!=2 || !int.TryParse(args[1],out int pid))return false;
                var parent=Directory.GetParent(root)!.FullName;
                using var http=new HttpClient();
                var client=UpdateClient.Installed(parent,http);
                var install=new UpdateInstall(client);
                if(!string.Equals(path,install.InStage("apply.exe"),StringComparison.OrdinalIgnoreCase))return false;
                try
                {
                    using var other=Process.GetProcessById(pid);
                    if(!other.WaitForExit(30000))throw new IOException();
                }
                catch(ArgumentException){} // Parent has already exited.
                using var exclusive=File.Open(Lease(parent),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                if(UpdateClient.Hash(path)!=UpdateClient.Hash(install.Installed(client.Exe)))throw new InvalidDataException();
                install.Commit();
            }
            catch
            {
                MessageBox.Show("更新未完成。请关闭此目录里的其他越刺窗口后，重新打开越刺检查更新。若仍然失败，请将新版完整解压到新目录。","越刺 · 更新");
            }
            return false;
        }
        try
        {
            var client=UpdateClient.Installed(root,UpdateUi.Http);
            if(!string.Equals(Path.GetFileName(path),client.Exe,StringComparison.OrdinalIgnoreCase))return true;
            var setup=new UpdateInstall(client);
            string lease=Lease(root);
            try
            {
                using var exclusive=File.Open(lease,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                setup.Recover();
            }
            catch(IOException) when(!File.Exists(setup.InStage("committing"))){ }
            try{running=File.Open(lease,FileMode.Open,FileAccess.Read,FileShare.Read);}
            catch(IOException)
            {
                MessageBox.Show("越刺正在完成更新，请稍后再打开。","越刺 · 更新");
                return false;
            }
            UpdateUi.SetClient(client,setup);
        }
        catch
        {
            // Read-only portable installations must still work offline.
            if(File.Exists(Path.Combine(root,"."+Path.GetFileName(path)+".update","committing")))
            {
                MessageBox.Show("上次更新还未完成。请稍后重新打开越刺。若问题持续，请将完整包解压到新目录。","越刺 · 更新");
                return false;
            }
        }
        return true;
    }
    internal static void Exit()
    {
        running?.Dispose();
        if(UpdateUi.Prepared is not {} install)return;
        try
        {
            string exe=install.InStage("apply.exe");
            File.Copy(Environment.ProcessPath!,exe,false);
            using var guard=File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(UpdateClient.Hash(Environment.ProcessPath!)!=Convert.ToHexString(SHA256.HashData(guard)).ToLowerInvariant())
                throw new InvalidDataException();
            var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=install.Stage};
            start.ArgumentList.Add(Worker);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            using var process=Process.Start(start);
        }
        catch { MessageBox.Show("未能启动更新。请确认越刺所在文件夹可写，然后重新检查更新。","越刺 · 更新"); }
    }
}
