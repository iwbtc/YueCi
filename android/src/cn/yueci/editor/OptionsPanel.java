package cn.yueci.editor;

import android.app.*;
import android.content.*;
import android.net.Uri;
import android.view.*;
import android.widget.*;
import android.util.Base64;
import java.nio.*;
import java.util.*;

final class OptionsPanel {
    final MainActivity a;
    final SharedPreferences prefs;
    ScanRules rules;
    String sampleName;
    OutputProfile output;
    OptionsPanel(MainActivity activity){
        a=activity;prefs=a.getPreferences(0);
        output=new OutputProfile(prefs);rules=load();
    }
    ScanRules load(){
        ScanRules r=new ScanRules();
        r.threshold=prefs.getInt("threshold",75)/100d;
        r.radius=prefs.getInt("radius",72)/100d;
        r.pad=Math.round(prefs.getFloat("pad",.23f)*100)/100d;
        r.minimum=Math.max(.3,Math.round(prefs.getFloat("min",.65f)*100)/100d);
        r.menuSeconds=prefs.getInt("menu",20)/10d;
        r.tail=!prefs.getBoolean("tail",false);
        r.useAudio=prefs.getBoolean("useAudio",true);r.useCoords=prefs.getBoolean("useCoords",true);
        r.layout=prefs.getInt("layout",0);r.fast=prefs.getBoolean("fast",true);r.cache=prefs.getBoolean("cache",true);
        try{
            String enc=prefs.getString("template",null);
            if(enc!=null){
                byte[] raw=Base64.decode(enc,Base64.NO_WRAP);
                if(raw.length==840*4){
                    float[] s=new float[840];ByteBuffer.wrap(raw).asFloatBuffer().get(s);
                    if(SoundMatch.valid(s)){r.effect=s;sampleName=prefs.getString("sample","自定义存档音");}
                }
            }
        }catch(IllegalArgumentException ignored){}
        return r;
    }
    void save(ScanRules r,String name){
        String raw=null;
        if(r.effect!=null){
            ByteBuffer b=ByteBuffer.allocate(r.effect.length*4);
            b.asFloatBuffer().put(r.effect);raw=Base64.encodeToString(b.array(),Base64.NO_WRAP);
        }
        prefs.edit().putInt("threshold",(int)Math.round(r.threshold*100)).putInt("radius",(int)Math.round(r.radius*100))
          .putFloat("min",(float)r.minimum).putFloat("pad",(float)r.pad).putInt("menu",(int)Math.round(r.menuSeconds*10))
          .putBoolean("tail",!r.tail).putBoolean("useAudio",r.useAudio).putBoolean("useCoords",r.useCoords)
          .putInt("layout",r.layout).putBoolean("fast",r.fast).putBoolean("cache",r.cache)
          .putString("sample",name).putString("template",raw).apply();
        rules=r;sampleName=name;
    }
    LinearLayout page(){
        LinearLayout p=a.box(false);p.setPadding(a.dp(20),a.dp(7),a.dp(20),a.dp(12));return p;
    }
    void note(LinearLayout p,String s){a.add(p,a.label(s,13,a.DIM,false),-1,-2,0,6);}
    void heading(LinearLayout p,String s){a.add(p,a.label(s,16,a.GREEN,true),-1,-2,0,14);}
    AlertDialog.Builder dialog(String title,LinearLayout p){
        ScrollView scroll=new ScrollView(a);scroll.addView(p);
        return new AlertDialog.Builder(a).setTitle(title).setView(scroll).setNegativeButton("取消",null);
    }
    CheckBox check(LinearLayout p,String s,boolean on){
        CheckBox b=new CheckBox(a);b.setText(s);b.setTextColor(a.INK);b.setTextSize(14);b.setChecked(on);
        a.add(p,b,-1,43,0,1);return b;
    }
    Spinner select(LinearLayout p,String title,String[] names,int init){
        LinearLayout l=a.box(true);a.add(p,l,-1,45,0,3);
        a.add(l,a.label(title,14,a.INK,true),-2,-1,0,0);
        Spinner b=new Spinner(a);b.setContentDescription(title);
        ArrayAdapter<String> adapter=new ArrayAdapter<>(a,android.R.layout.simple_spinner_item,names);
        adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item);
        b.setAdapter(adapter);b.setSelection(Math.max(0,init));a.add(l,b,0,-1,1,6);return b;
    }
    SeekBar number(LinearLayout p,String name,int v,int min,int max,int scale){
        LinearLayout row=a.box(true);a.add(p,row,-1,40,0,8);
        TextView t=a.label("",14,a.INK,true);a.add(row,t,0,-1,1,0);
        SeekBar b=new SeekBar(a);b.setContentDescription(name);b.setMax(max-min);
        Runnable text=()->{
            int n=min+b.getProgress();
            String value=scale==1?n+"%":scale==10?(n==0?"关闭":String.format(Locale.ROOT,"%.1f 秒",n/10d)):
                String.format(Locale.ROOT,"%.2f",n/100d)+(scale==100?" 秒":"");
            t.setText(name+"   "+value);
        };
        b.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar b){}
            public void onStopTrackingTouch(SeekBar b){}
            public void onProgressChanged(SeekBar b,int value,boolean user){text.run();}
        });
        for(int i:new int[]{-1,1}){
            Button q=a.button(i<0?"−":"＋",false,z->b.incrementProgressBy(i));q.setContentDescription((i<0?"减小":"增加")+name);
            a.add(row,q,37,36,0,4);
        }
        b.setProgress(v-min);text.run();a.add(p,b,-1,34,0,0);return b;
    }
    Button sample,folder;
    String pendingName;
    float[] pendingEffect;
    Uri pendingTree;
    void cuts(){cuts(rules,sampleName);}
    void cuts(ScanRules r,String name){
        a.pause();LinearLayout p=page();
        heading(p,"01   存档识别");
        CheckBox audio=check(p,"匹配存档音效",r.useAudio);
        pendingName=name;pendingEffect=r.effect;
        LinearLayout sound=a.box(true);a.add(p,sound,-1,43,0,2);
        sample=a.button(name==null?"更换内置存档音":name,false,v->a.pickSound(32));sample.setSingleLine();
        sample.setEllipsize(android.text.TextUtils.TruncateAt.MIDDLE);
        a.add(sound,sample,0,42,1,0);
        a.add(sound,a.button("用内置",false,v->{pendingEffect=null;pendingName=null;sample.setText("更换内置存档音");}),-2,42,0,6);
        note(p,"选择干净的存档音，只用于识别。保存后移动原文件也能用。");
        SeekBar threshold=number(p,"匹配阈值",(int)Math.round(r.threshold*100),62,98,1);
        CheckBox coords=check(p,"用复活坐标补充存档",r.useCoords);
        SeekBar radius=number(p,"同点距离",(int)Math.round(r.radius*100),10,200,0);
        heading(p,"02   片段裁剪");
        SeekBar pad=number(p,"存档后保留",(int)Math.round(r.pad*100),0,150,100);
        SeekBar menu=number(p,"短菜单上限",(int)Math.round(r.menuSeconds*10),0,50,10);
        note(p,"保留同一轮中短暂的 Esc / Tab 操作。设为 0 使用旧版判定。");
        SeekBar min=number(p,"最短片段",(int)Math.round(r.minimum*100),30,400,100);
        CheckBox tail=check(p,"保留未确认的末轮",r.tail);
        note(p,"通关和接续会自动保留。开启后，未确认的末轮仅默认勾选最后一份。");
        heading(p,"03   扫描设置");
        Spinner layout=select(p,"游戏布局",new String[]{"自动定位","左上 · 按高度","居中 · 16∶10","左上 · 按宽度"},r.layout);
        CheckBox fast=check(p,"快速模式",r.fast),cache=check(p,"复用识别缓存",r.cache);
        boolean loaded=!a.sources.isEmpty();
        if(loaded)note(p,"保存后用于下次导入。立即重算会替换当前手动修改。");
        AlertDialog d=dialog("剪辑参数",p).setPositiveButton("保存",null).setNeutralButton("恢复默认",null).create();
        Button recalc=a.button("应用并重算",true,v->{});if(loaded)a.add(p,recalc,-1,46,0,12);
        Button currentSample=sample;d.setOnDismissListener(q->{if(sample==currentSample)sample=null;});d.show();
        d.getButton(-3).setOnClickListener(v->{d.dismiss();cuts(new ScanRules(),null);});
        View.OnClickListener apply=v->{
            ScanRules next=new ScanRules();next.threshold=(threshold.getProgress()+62)/100d;
            next.radius=(radius.getProgress()+10)/100d;next.minimum=(min.getProgress()+30)/100d;next.pad=pad.getProgress()/100d;
            next.menuSeconds=menu.getProgress()/10d;next.useAudio=audio.isChecked();next.useCoords=coords.isChecked();
            next.tail=tail.isChecked();next.fast=fast.isChecked();next.cache=cache.isChecked();next.layout=layout.getSelectedItemPosition();
            next.effect=pendingEffect;save(next,pendingName);d.dismiss();
            if(v==recalc)a.confirmAnalyze(new ArrayList<>(a.sources),false);
            else a.status.setText("剪辑参数已保存，下次导入生效");
        };
        d.getButton(-1).setOnClickListener(apply);recalc.setOnClickListener(apply);
    }
    void receiveSample(Uri uri){
        if(sample==null)return;
        VideoEngine engine=new VideoEngine(a,(n,s)->{});
        AlertDialog loading=new AlertDialog.Builder(a).setMessage("正在提取存档音特征…").setCancelable(false)
            .setNegativeButton("取消",(d,i)->engine.cancelled=true).show();
        a.worker.submit(()->{
            try{
                float[] effect=ScanRules.sample(engine,uri);
                String title=a.display(uri,"自定义存档音");
                a.main.post(()->{
                    if(a.isDestroyed())return;
                    loading.dismiss();if(engine.cancelled||sample==null)return;
                    pendingName=title;pendingEffect=effect;sample.setText(title);
                });
            }catch(Exception ex){a.main.post(()->{if(!a.isDestroyed()){loading.dismiss();if(!engine.cancelled)a.hint("无法使用此音效，"+ex.getMessage());}});}
        });
    }
    void settings(){
        a.pause();LinearLayout p=page();
        AlertDialog dlg=dialog("越刺  ·  设置",p).setNegativeButton("关闭",null).create();
        for(String title:new String[]{"导出设置","剪辑参数","声音与配乐  ·  "+a.soundMode(),"使用说明"}){
            a.add(p,a.button(title,false,v->{
                dlg.dismiss();
                if(title.startsWith("导出"))exports(output);
                else if(title.startsWith("剪辑"))cuts();
                else if(title.startsWith("声音"))a.sounds();
                else help();
            }),-1,46,0,8);
        }
        heading(p,"外观");
        LinearLayout strip=a.box(true);a.add(p,strip,-1,42,0,8);
        for(int i=0;i<3;i++){
            final int theme=i;
            a.add(strip,a.button(new String[]{"极简","国风","二次元"}[i],i==a.skin,v->{
                dlg.dismiss();prefs.edit().putInt("skin",theme).apply();a.theme(theme);
            }),0,42,1,i==0?0:5);
        }
        CheckBox motion=check(p,"切换动效",prefs.getBoolean("motion",true));
        motion.setOnCheckedChangeListener((v,on)->prefs.edit().putBoolean("motion",on).apply());
        heading(p,"版本更新");
        CheckBox auto=check(p,"启动时自动检查更新",a.updates.automatic());
        auto.setOnCheckedChangeListener((v,on)->a.updates.automatic(on));
        CheckBox backup=check(p,"连接失败时自动切换备用线路",a.updates.backup());
        backup.setOnCheckedChangeListener((v,on)->a.updates.backup(on));
        note(p,"每天最多自动检查一次，优先连接 GitHub。备用线路通过第三方 GH-Proxy 获取公开更新，关闭后仅直连 GitHub。确认后才下载更新，不上传录屏。");
        a.add(p,a.button(a.updates.buttonText(),false,v->{dlg.dismiss();a.updates.check(true);}),-1,46,0,6);
        note(p,"Android "+a.updates.current+"   ·   本机处理，原文件保留");
        dlg.show();
    }
    void help(){
        LinearLayout p=page();
        heading(p,"整理录屏");note(p,"多选或追加录屏，在「素材」中排序、移除或切换源文件。录屏要保留左上角的死亡次数和坐标。钻石和金币计数会自动识别。");
        heading(p,"识别进度");note(p,"会结合存档音、复活位置、收集数和换房判断进度。弹幕遮挡数字、复活或换房时，会核对前后多帧。拿到金币后仍在移动，会多保留一小段操作。确认收集、换房或极限存档时，片段可以短于最短时长。旧录屏被压扁时，选「自动定位」可尝试还原 16∶10。");
        heading(p,"预览");note(p,"点列表从片头播放，勾选框只决定是否导出。连播从播放头开始，跳过未勾选片段和空白，后面没有可播片段时从头开始。");
        heading(p,"调整切点");note(p,"点时间轴或拖动刻度定位。拖动片段边缘改变起止，双指缩放，双击片段放大。左右滑动编辑工具栏可查看更多操作。空白处点「补入」可添加最长 3 秒的片段。删除和分割都能撤销。");
        heading(p,"重配音");note(p,"重配音移除原声和人声，再叠加游戏音效与可选配乐。首次预览需要先合成。返回时会定位到原片里的对应位置。切点、声音或输出格式改变后会重新合成。");
        heading(p,"导出");note(p,"请在前台等待完成。默认保存到 Movies / 越刺。高分辨率和高帧率取决于系统编码器。未确认的末轮、通知或菜单可能保留，请预览后再分享。");
        dialog("使用说明",p).setNegativeButton("知道了",null).show();
    }
    int at(int[] vals,int value){for(int i=0;i<vals.length;i++)if(vals[i]==value)return i;return 0;}
    void receiveTree(Uri uri){if(folder!=null){pendingTree=uri;OutputProfile selected=new OutputProfile();selected.tree=uri;folder.setText(selected.folder());}}
    void exports(OutputProfile o){
        LinearLayout p=page();
        heading(p,"保存位置");pendingTree=o.tree;
        folder=a.button(o.folder(),false,v->a.startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE)
                .addFlags(Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION|Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION),33));
        folder.setSingleLine();folder.setEllipsize(android.text.TextUtils.TruncateAt.MIDDLE);
        a.add(p,folder,-1,44,0,8);
        a.add(p,a.button("恢复相册目录",false,v->{pendingTree=null;folder.setText(new OutputProfile().folder());}),-1,42,0,6);
        heading(p,"成片文件名");
        EditText pattern=new EditText(a);pattern.setText(o.pattern);pattern.setSingleLine();pattern.setTextSize(15);
        a.add(p,pattern,-1,46,0,3);
        note(p,"支持 {原名}  {类型}  {日期}  {时间}，自动添加 .mp4");
        CheckBox automatic=check(p,"导入后自动导出",o.automatic),reveal=check(p,"保存后打开成片",o.reveal);
        heading(p,"画面与声音");
        Spinner height=select(p,"分辨率",new String[]{"原尺寸","540p · 省电","720p","800p · 兼容","1080p","1440p","2160p"},at(OutputProfile.HEIGHT,o.height));
        Spinner fps=select(p,"帧率",new String[]{"原帧率","24 fps","25 fps","30 fps","50 fps","60 fps"},at(OutputProfile.RATE,o.fps));
        Spinner quality=select(p,"画质",new String[]{"小文件","均衡","高画质"},o.quality);
        Spinner rate=select(p,"音频码率",new String[]{"128 kbps","192 kbps","256 kbps","320 kbps"},at(OutputProfile.KBPS,o.kbps));
        note(p,"分辨率为上限，不放大小尺寸素材。若手机不支持所选规格，请尝试 800p、30 fps。");
        AlertDialog d=dialog("导出设置",p).setPositiveButton("保存",null).setNeutralButton("恢复默认",null).create();
        Button currentFolder=folder;d.setOnDismissListener(q->{if(folder==currentFolder)folder=null;});d.show();
        d.getButton(-3).setOnClickListener(v->{d.dismiss();exports(new OutputProfile());});
        d.getButton(-1).setOnClickListener(v->{
            OutputProfile q=new OutputProfile();q.tree=pendingTree;q.pattern=pattern.getText().toString().trim();
            try{q.name(a.sources.isEmpty()?"录屏":a.sources.get(0).name,a.sources.size()>1);}
            catch(IllegalArgumentException ex){pattern.setError(ex.getMessage());pattern.requestFocus();return;}
            if(q.tree!=null&&!q.tree.equals(output.tree))try{
                a.getContentResolver().takePersistableUriPermission(q.tree,Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            }catch(SecurityException e){a.hint("无法记住这个位置，请重新选择文件夹");return;}
            q.automatic=automatic.isChecked();q.reveal=reveal.isChecked();
            q.height=OutputProfile.HEIGHT[height.getSelectedItemPosition()];q.fps=OutputProfile.RATE[fps.getSelectedItemPosition()];
            q.quality=quality.getSelectedItemPosition();q.kbps=OutputProfile.KBPS[rate.getSelectedItemPosition()];
            if(!q.sameFormat(output))a.invalidateFilm();
            q.save(prefs);
            if(output.tree!=null&&!output.tree.equals(q.tree))try{
                a.getContentResolver().releasePersistableUriPermission(output.tree,Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            }catch(SecurityException ignored){}
            output=q;d.dismiss();a.status.setText("导出设置已保存  ·  "+q.folder());
        });
    }
}
