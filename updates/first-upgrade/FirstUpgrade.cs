// One-time, offline bootstrap for releases without an update client.
// Targets the Windows .NET Framework compiler. No HTTP or external DLLs.
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;

[assembly: AssemblyTitle("越刺 · 首次升级")]
[assembly: AssemblyVersion("2.4.17.0")]
internal static class FirstUpgrade
{
    static Stream Resource(string name)
    {
        var stream=typeof(FirstUpgrade).Assembly.GetManifestResourceStream(name);
        if(stream==null)throw new InvalidDataException();
        return stream;
    }
    static string Hash(string path)
    {
        using(var sha=SHA256.Create())
        using(var source=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(source)).Replace("-","").ToLowerInvariant();
    }
    static int Number(Stream s)
    {
        int result=0;
        for(int i=0;i<4;i++)
        {
            int n=s.ReadByte();
            if(n<0)throw new EndOfStreamException();
            result=(result<<8)|n;
        }
        return result;
    }
    static void CopyBytes(Stream s,Stream output,byte[] block,int n)
    {
        while(n>0)
        {
            int read=s.Read(block,0,Math.Min(n,block.Length));
            if(read<=0)throw new EndOfStreamException();
            output.Write(block,0,read);
            n-=read;
        }
    }
    static void Expand(string asset,string original,Stream output,int remaining)
    {
        var block=new byte[65536];
        using(var input=Resource(asset))
        using(var zip=new GZipStream(input,CompressionMode.Decompress))
        {
            if(original==null)CopyBytes(zip,output,block,remaining);
            else using(var source=File.OpenRead(original))
            {
                if(Number(zip)!=0x59434431)throw new InvalidDataException();
                for(int count=0;;count++)
                {
                    int op=zip.ReadByte();
                    if(op==0)break;
                    if(count>=100000 || (op!=1 && op!=2))throw new InvalidDataException();
                    int pos=op==1?Number(zip):0;
                    int n=Number(zip);
                    if(n<1 || n>remaining || pos<0)throw new InvalidDataException();
                    if(op==1)
                    {
                        if((long)pos+n>source.Length)throw new InvalidDataException();
                        source.Position=pos;
                        CopyBytes(source,output,block,n);
                    }
                    else CopyBytes(zip,output,block,n);
                    remaining-=n;
                }
                if(remaining!=0)throw new InvalidDataException();
            }
            if(zip.ReadByte()!=-1)throw new InvalidDataException();
        }
    }
    // Never run the selected program or overwrite an existing installation.
    internal static string Build(string selected)
    {
        var exe=new FileInfo(selected);
        bool live=exe.Name.Equals("YueCiLive.exe",StringComparison.OrdinalIgnoreCase);
        if(!live&&!exe.Name.Equals("YueCi.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请选择旧版的 YueCi.exe 或 YueCiLive.exe。");
        string side=live?"live":"windows", source=exe.DirectoryName;
        string hash=Hash(exe.FullName);
        var files=new List<string[]>();
        using(var reader=new StreamReader(Resource("catalog")))
        {
            string line;
            while((line=reader.ReadLine())!=null)
            {
                var cols=line.Split('|');
                if(cols[0]==side && (cols[4]=="copy" || cols[4]=="full" || cols[4]==hash))files.Add(cols);
            }
        }
        if(files.Count!=(live?7:8)||files.Count(f=>f[4]==hash)!=1)
            throw new InvalidOperationException("没有匹配这个程序的补丁。请使用完整的 2.4.17 压缩包。");
        var parent=exe.Directory.Parent??exe.Directory;
        string dest=Path.Combine(parent.FullName,live?"YueCi-Live-2.4.17-Windows-x64":"YueCi-2.4.17-Windows-x64");
        if(Directory.Exists(dest)||File.Exists(dest))
            throw new InvalidOperationException("目标已存在，没有覆盖任何文件。\r\n"+dest);
        string ffmpeg=Path.Combine(source,"ffmpeg.exe");
        if(!File.Exists(ffmpeg))throw new InvalidOperationException("请保留旧版同目录中的 ffmpeg.exe。");
        string tmp=Path.Combine(parent.FullName,".YueCi-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var created=new List<string>();
        try
        {
            foreach(var file in files)
            {
                string path=Path.Combine(tmp,file[1]);
                int size=int.Parse(file[2]);
                using(var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created.Add(path);
                    if(file[4]=="copy")
                    {
                        using(var input=File.OpenRead(ffmpeg))
                        {
                            if(input.Length!=size)throw new InvalidDataException();
                            input.CopyTo(output);
                        }
                    }
                    else Expand(file[5],file[4]=="full"?null:exe.FullName,output,size);
                }
                if(new FileInfo(path).Length!=size || Hash(path)!=file[3])throw new InvalidDataException();
            }
            Directory.Move(tmp,dest);
            return dest;
        }
        catch
        {
            foreach(string file in created)try{File.Delete(file);}catch(IOException){}
            try{Directory.Delete(tmp);}catch(IOException){}
            throw;
        }
    }
    [STAThread] static void Main()
    {
        Application.EnableVisualStyles();
        var form=new Form{Text="越刺 · 首次升级",ClientSize=new Size(504,254),MaximizeBox=false,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,
            BackColor=Color.FromArgb(246,249,248),Font=new Font("Microsoft YaHei UI",10),
            ForeColor=Color.FromArgb(24,50,50),AutoScaleMode=AutoScaleMode.Font};
        var title=new Label{Left=24,Top=22,AutoSize=true,Font=new Font(form.Font.FontFamily,16,FontStyle.Bold),Text="升级到越刺  2.4.17"};
        var text=new Label{Left=26,Top=75,Width=454,Height=102,Text="请选择旧版 2.4.10、2.4.15 或 2.4.16 的程序文件。\r\n\r\n会在旧版文件夹旁生成新版，保留原目录。全程离线，请预留 260 MB 空间。以后可在越刺里直接更新。"};
        var button=new Button{Left=265,Top=187,Width=211,Height=43,Text="选择旧版程序…",FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(16,112,96),ForeColor=Color.White};
        button.FlatAppearance.BorderSize=0;
        form.Controls.AddRange(new Control[]{title,text,button});
        form.FormClosing+=(s,e)=>{if(!button.Enabled&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        string result=null;
        button.Click+=async (s,e)=>{
            if(result!=null)
            {
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(result){UseShellExecute=true});}
                catch{MessageBox.Show(form,result);}
                return;
            }
            using(var picker=new OpenFileDialog{Title="选择旧版越刺",Filter="越刺程序|YueCi.exe;YueCiLive.exe",RestoreDirectory=true})
            {
                if(picker.ShowDialog(form)!=DialogResult.OK)return;
                string file=picker.FileName;
                button.Enabled=false;button.Text="正在合成…";
                text.Text="正在校验旧版并生成新文件，请稍候。";
                try
                {
                    result=await Task.Run(()=>Build(file));
                    title.Text="升级完成";
                    text.Text="今后请从这个新文件夹打开越刺。旧版仍然保留。\r\n\r\n"+result;
                }
                catch(InvalidOperationException ex){text.Text=ex.Message;}
                catch(InvalidDataException){text.Text="文件校验未通过，旧版仍然保留。请使用完整版。";}
                catch{text.Text="请确认旧版已完整解压，目录可写且空间足够。旧版仍然保留。";}
                finally{button.Enabled=true;button.Text=result==null?"重新选择…":"打开新版文件夹";}
            }
        };
        Application.Run(form);
    }
}
