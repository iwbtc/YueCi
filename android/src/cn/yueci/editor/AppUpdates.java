package cn.yueci.editor;

import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.*;
import java.io.*;
import java.util.*;
import java.lang.ref.WeakReference;
import cn.yueci.editor.UpdateFiles.Asset;
import cn.yueci.editor.UpdateSources.Source;

final class AppUpdates {
    static final long DAY=24L*60*60*1000;
    final MainActivity a;
    final SharedPreferences prefs;
    final String current;
    final File base;
    final Runnable idle=()->check(false);
    Thread task;
    UpdateSources request;
    Source preferred=Source.DIRECT;
    AlertDialog progress;
    boolean foreground,manual;
    Runnable onReturn;
    UpdateFeed found;
    int session=-1;
    static WeakReference<AppUpdates> installing=new WeakReference<>(null);

    AppUpdates(MainActivity activity){
        a=activity;prefs=a.getPreferences(0);
        base=new File(a.getApplicationInfo().sourceDir);
        String v="?";
        try{v=a.getPackageManager().getPackageInfo(a.getPackageName(),0).versionName;}
        catch(PackageManager.NameNotFoundException ignored){}
        current=v;
    }
    boolean automatic(){return prefs.getBoolean("autoUpdateCheck",true);}
    void automatic(boolean value){
        prefs.edit().putBoolean("autoUpdateCheck",value).apply();
        if(!value){a.main.removeCallbacks(idle);if(!manual)cancel();}
    }
    boolean backup(){return prefs.getBoolean("updateBackup",true);}
    void backup(boolean value){
        prefs.edit().putBoolean("updateBackup",value).apply();
        if(!value){
            preferred=Source.DIRECT;
            if(request!=null)cancel();
        }
    }
    void connecting(Source source,boolean retry){
        Thread owner=Thread.currentThread();
        a.main.post(()->{
            if(task!=owner||progress==null)return;
            progress.setMessage((retry?"正在切换到 ":"正在连接 ")+source.label+"…");
        });
    }
    String buttonText(){return found==null?"检查更新":"查看新版本  "+found.version;}
    boolean alive(){return !a.isFinishing()&&!a.isDestroyed();}
    boolean editing(){return a.job!=null||a.trimmer!=null||a.movie!=null||a.playing;}
    boolean quiet(){return a.sources.isEmpty()&&!editing()&&a.hasWindowFocus();}
    void pause(){foreground=false;a.main.removeCallbacks(idle);}
    void resume(){
        foreground=true;
        if(onReturn!=null){Runnable r=onReturn;onReturn=null;r.run();}
        a.main.removeCallbacks(idle);
        if(automatic())a.main.postDelayed(idle,3000);
    }
    void cancel(){
        if(request!=null){request.cancel();request=null;}
        if(task!=null){task.interrupt();task=null;}
        if(progress!=null){progress.dismiss();progress=null;}
    }
    void close(){
        cancel();onReturn=null;
        if(installing.get()==this)installing.clear();
    }
    void whenVisible(Runnable fn){
        if(!alive())return;
        if(foreground)fn.run();else onReturn=fn;
    }
    void showProgress(String text){
        progress=new AlertDialog.Builder(a).setTitle("越刺更新").setMessage(text)
            .setNegativeButton("取消",(d,w)->cancel()).setOnCancelListener(d->cancel()).show();
        progress.setCanceledOnTouchOutside(false);
    }
    void post(Thread owner,Runnable fn){
        a.main.post(()->{
            if(task!=owner||!alive())return;
            task=null;request=null;
            if(progress!=null){progress.dismiss();progress=null;}
            whenVisible(fn);
        });
    }
    void check(boolean user){
        if(!alive()||!foreground)return;
        if(session>=0){if(user)a.hint("请先完成系统安装确认");return;}
        if(user&&found!=null){offer(found,found.patch==null,false);return;}
        if(task!=null){
            if(user&&!manual){manual=true;showProgress("正在检查可用版本…");}
            return;
        }
        long now=System.currentTimeMillis(),last=prefs.getLong("updateCheckTime",0);
        if(!user&&(!automatic()||!quiet()||found!=null||now>=last&&now-last<DAY))return;
        prefs.edit().putLong("updateCheckTime",now).apply();
        manual=user;
        if(user)showProgress("正在检查可用版本…");
        UpdateSources routes=request=new UpdateSources(backup(),Source.DIRECT,this::connecting);
        task=new Thread(()->{
            try(InputStream input=a.getAssets().open("update-key.der")){
                byte[] key=UpdateFiles.limited(input,2048);
                UpdateFeed update=routes.check(bytes->UpdateFeed.parse(bytes,key,current,base));
                post(Thread.currentThread(),()->{
                    preferred=backup()?routes.source():Source.DIRECT;
                    found=update;
                    if(update==null){if(manual)a.hint(routes.source().label+" · 当前没有可用更新");return;}
                    if(manual||(automatic()&&quiet()))offer(update,update.patch==null,false);
                    else a.options.setText("设置 •");
                });
            }catch(Exception e){
                post(Thread.currentThread(),()->{
                    if(manual)a.hint(routes.source()==Source.BACKUP?
                        "GitHub 和 GH-Proxy 都未能提供可信的更新信息":"未能获取可信的更新信息，请稍后重试");
                });
            }
        },"YueCi-check");
        task.start();
    }
    static String size(long bytes){
        return String.format(Locale.ROOT,bytes>=1048576?"%.2f MB":"%.0f KB",bytes/(bytes>=1048576?1048576d:1024d));
    }
    void offer(UpdateFeed update,boolean full,boolean retry){
        if(editing()||task!=null||session>=0)return;
        Asset file=full?update.full:update.patch;
        String info=retry?"增量包无法使用，当前版本未改变。可改用完整安装包。":
            full?"没有匹配当前版本的增量包，将下载完整安装包。":
            "只需下载 "+size(file.size)+"，预计节省 "+size(update.full.size-file.size)+"。";
        info+="\n下载线路 · "+preferred.label;
        if(!update.notes.isEmpty())info+="\n\n"+update.notes;
        info+="\n\n下载并校验后由系统确认安装。";
        if(!a.sources.isEmpty())info+="安装会关闭越刺，尚未导出的剪辑会丢失，请先导出。";
        String button=full?"下载整包 "+size(file.size):"下载增量更新";
        new AlertDialog.Builder(a).setTitle("越刺 "+update.version).setMessage(info)
            .setNegativeButton("稍后",null).setPositiveButton(button,(d,w)->allowInstall(update,file)).show();
    }
    void allowInstall(UpdateFeed update,Asset file){
        if(a.getPackageManager().canRequestPackageInstalls()){download(update,file);return;}
        new AlertDialog.Builder(a).setTitle("需要系统安装授权")
            .setMessage("请在系统设置中允许越刺安装更新。返回后会继续下载，安装前仍需你确认。")
            .setNegativeButton("取消",null).setPositiveButton("打开设置",(d,w)->{
                try{
                    onReturn=()->{
                        if(a.getPackageManager().canRequestPackageInstalls())download(update,file);
                        else a.hint("未获得安装授权，已取消本次更新");
                    };
                    a.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        Uri.parse("package:"+a.getPackageName())));
                }catch(ActivityNotFoundException|SecurityException ex){
                    onReturn=null;a.hint("请在系统设置中允许越刺安装应用");
                }
            }).show();
    }
    void download(UpdateFeed update,Asset file){
        if(task!=null||editing()||session>=0)return;
        UpdateSources routes=request=new UpdateSources(backup(),preferred,this::connecting);
        manual=true;showProgress("正在连接 "+routes.source().label+"…");
        task=new Thread(()->{
            Thread owner=Thread.currentThread();
            File apk=null,patch=null;
            boolean verified=false;
            try{
                apk=File.createTempFile("yueci-update-",".apk",a.getCacheDir());
                boolean delta=file==update.patch;
                if(delta)patch=File.createTempFile("yueci-update-",".ycd",a.getCacheDir());
                routes.download(update.version,file,delta?patch:apk,(source,n)->a.main.post(()->{
                    if(task==owner&&progress!=null)
                        progress.setMessage(source.label+(n<100?" · 正在下载  "+n+"%  ·  "+size(file.size):" · 正在校验安装包…"));
                }));
                if(delta)UpdateFiles.rebuild(base,patch,apk,update.full);
                checkPackage(apk,update.version);
                verified=true;
                UpdateFiles.active();
                stage(apk,owner);
            }catch(Exception e){
                boolean fallback=file==update.patch&&!verified;
                post(owner,()->{
                    preferred=backup()?routes.source():Source.DIRECT;
                    if(fallback)offer(update,true,true);
                    else a.hint("更新未完成，请检查网络及剩余空间后重试。原版本已保留。");
                });
            }finally{
                if(patch!=null)patch.delete();
                if(apk!=null)apk.delete();
            }
        },"YueCi-update");
        task.start();
    }
    void checkPackage(File apk,String version) throws Exception {
        PackageManager pm=a.getPackageManager();
        PackageInfo original=pm.getPackageInfo(a.getPackageName(),PackageManager.GET_SIGNING_CERTIFICATES);
        PackageInfo next=pm.getPackageArchiveInfo(apk.getAbsolutePath(),PackageManager.GET_SIGNING_CERTIFICATES);
        if(next==null||!a.getPackageName().equals(next.packageName)||!version.equals(next.versionName)
            ||next.getLongVersionCode()<=original.getLongVersionCode()||next.signingInfo==null||original.signingInfo==null
            ||next.signingInfo.getApkContentsSigners().length==0
            ||!Arrays.equals(original.signingInfo.getApkContentsSigners(),next.signingInfo.getApkContentsSigners()))
            throw new SecurityException("untrusted APK");
    }
    void stage(File apk,Thread owner)throws Exception{
        PackageInstaller installer=a.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams params=new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setAppPackageName(a.getPackageName());params.setSize(apk.length());
        if(Build.VERSION.SDK_INT>=31)params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED);
        int id=installer.createSession(params);
        boolean posted=false;
        try(PackageInstaller.Session staging=installer.openSession(id)){
            try(InputStream in=new FileInputStream(apk);OutputStream out=staging.openWrite("base.apk",0,apk.length())){
                byte[] buf=new byte[UpdateFiles.BUFFER];
                for(int n;(n=in.read(buf))!=-1;){UpdateFiles.active();out.write(buf,0,n);}
                staging.fsync(out);
            }
            UpdateFiles.active();
            // The activity drops pending UI callbacks on destroy. Use an
            // independent handler so a cancelled install is always abandoned.
            posted=new android.os.Handler(a.getMainLooper()).post(()->{
                if(task!=owner||!foreground||!alive()||editing()){
                    abandon(installer,id);
                    if(task==owner){cancel();if(alive()&&foreground)a.hint("请在空闲时重试更新");}
                    return;
                }
                if(request!=null)preferred=request.source();
                request=null;task=null;if(progress!=null){progress.dismiss();progress=null;}
                commit(installer,id);
            });
        }finally{if(!posted)abandon(installer,id);}
    }
    static void abandon(PackageInstaller installer,int id){
        try{installer.abandonSession(id);}catch(RuntimeException ignored){}
    }
    void commit(PackageInstaller installer,int id){
        try(PackageInstaller.Session staged=installer.openSession(id)){
            session=id;installing=new WeakReference<>(this);
            Intent callback=new Intent(a,UpdateResult.class).setAction(a.getPackageName()+".UPDATE_RESULT");
            // PackageInstaller must populate the status extras. Keep this
            // mutable callback explicit and private to our installation.
            int flags=PendingIntent.FLAG_UPDATE_CURRENT;
            if(Build.VERSION.SDK_INT>=31)flags|=PendingIntent.FLAG_MUTABLE;
            staged.commit(PendingIntent.getBroadcast(a,id,callback,flags).getIntentSender());
        }catch(Exception e){
            session=-1;abandon(installer,id);a.hint("未能启动系统安装程序");
        }
    }
    void status(Intent result){
        if(!alive()||session<0||result.getIntExtra(PackageInstaller.EXTRA_SESSION_ID,-1)!=session)return;
        int code=result.getIntExtra(PackageInstaller.EXTRA_STATUS,PackageInstaller.STATUS_FAILURE);
        if(code==PackageInstaller.STATUS_PENDING_USER_ACTION){
            Intent confirm=result.getParcelableExtra(Intent.EXTRA_INTENT);
            whenVisible(()->{
                try{if(confirm!=null&&!editing()){a.startActivity(confirm);return;}}
                catch(ActivityNotFoundException|SecurityException ignored){}
                abandon(a.getPackageManager().getPackageInstaller(),session);
                session=-1;a.hint("未能打开安装确认，请稍后重试");
            });
        }else{
            session=-1;installing.clear();
            if(code!=PackageInstaller.STATUS_SUCCESS)whenVisible(()->a.hint("更新未安装，仍使用当前版本"));
        }
    }
}
