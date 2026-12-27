package cn.yueci.editor;
import android.app.*;
import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.os.*;
import android.view.*;
import android.widget.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.provider.OpenableColumns;
import java.util.*;
import java.util.concurrent.*;

public final class MainActivity extends Activity {
    static final int BG=0xfff4f8f6,INK=0xff142e2a,DIM=0xff526d65,GREEN=0xff076e60,PALE=0xffe2f2ec,WHITE=Color.WHITE;
    final ArrayList<VideoEngine.Source> sources=new ArrayList<>();
    final ArrayList<Clip> clips=new ArrayList<>();
    final ExecutorService worker=Executors.newSingleThreadExecutor();
    final Handler main=new Handler(Looper.getMainLooper());
    VideoEngine job;
    LinearLayout root,edit,empty;
    TextView jobTitle,jobHint;
    TextView status,summary,range,caption;
    Button choose,action,more,options,open,review;
    ListView rows; Rows adapter;VideoView video;SeekBar seek;ProgressBar progress;
    int current=-1,loaded=-1;
    boolean ready,playing,chain,mute,noTail;
    double minimum=.65,pad=.23;int width=1280;
    Uri result;
    int dp(float v){return Math.round(v*getResources().getDisplayMetrics().density);}
    GradientDrawable card(int color,int radius){
        GradientDrawable bg=new GradientDrawable();bg.setCornerRadius(dp(radius));bg.setColor(color);return bg;
    }
    TextView label(String text,int size,int color,boolean bold){
        TextView t=new TextView(this);t.setText(text);t.setTextSize(size);t.setTextColor(color);
        if(bold)t.setTypeface(Typeface.DEFAULT_BOLD);t.setGravity(Gravity.CENTER_VERTICAL);return t;
    }
    Button button(String text,boolean primary,View.OnClickListener fn){
        Button b=new Button(this);b.setText(text);b.setTextSize(14);b.setAllCaps(false);b.setMinWidth(0);b.setMinimumWidth(0);
        b.setStateListAnimator(null);b.setPadding(dp(10),0,dp(10),0);b.setTextColor(primary?WHITE:GREEN);
        b.setBackground(new android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(0x29009678),card(primary?GREEN:PALE,13),null));
        b.setOnClickListener(fn);return b;
    }
    LinearLayout box(boolean horizontal){
        LinearLayout l=new LinearLayout(this);l.setOrientation(horizontal?LinearLayout.HORIZONTAL:LinearLayout.VERTICAL);l.setGravity(Gravity.CENTER_VERTICAL);return l;
    }
    void add(LinearLayout l,View v,int w,int h,float weight,int margin){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(w<0?w:dp(w),h<0?h:dp(h),weight);
        if(l.getOrientation()==0)p.leftMargin=dp(margin);else p.topMargin=dp(margin);l.addView(v,p);
    }
    String stamp(double t){return String.format(Locale.ROOT,"%02d:%02d.%d",Math.round(t*10)/600,Math.round(t*10)/10%60,Math.round(t*10)%10);}
    @Override public void onCreate(Bundle state){
        super.onCreate(state);Effects.init(this);root=box(false);root.setBackgroundColor(BG);root.setPadding(dp(18),dp(12),dp(18),dp(12));
        if(Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,in)->{
                android.graphics.Insets p=in.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
                v.setPadding(dp(18)+p.left,dp(12)+p.top,dp(18)+p.right,dp(12)+p.bottom);return in;
            });
        }
        SharedPreferences sp=getPreferences(0);
        mute=sp.getBoolean("mute",false);noTail=sp.getBoolean("tail",false);minimum=sp.getFloat("min",.65f);pad=sp.getFloat("pad",.23f);width=sp.getInt("w",1280);
        remix=sp.getBoolean("remix",false);loop=sp.getBoolean("loop",true);jump=sp.getInt("jump",85);save=sp.getInt("save",85);bgm=sp.getInt("bgm",26);
        String song=sp.getString("song",null);music=song==null?null:Uri.parse(song);
        LinearLayout bar=box(true);add(root,bar,-1,46,0,0);
        add(bar,label("越刺",26,INK,true),0,-1,1,0);
        options=button("设置",false,v->settings());add(bar,options,-2,39,0,0);
        choose=button("＋ 录屏",true,v->pick(false));add(bar,choose,-2,39,0,9);
        empty=box(false);empty.setGravity(Gravity.CENTER);add(root,empty,-1,0,1,0);
        add(empty,new Art(),-1,getResources().getConfiguration().screenHeightDp<680?116:194,0,0);
        add(empty,jobTitle=label("把成功的跳跃留下",24,INK,true),-2,-2,0,10);
        TextView tip=jobHint=label("选择一段或多段横屏录屏\n保留左上角的死亡计数和 X、Y 坐标",14,DIM,false);
        tip.setGravity(Gravity.CENTER);tip.setLineSpacing(dp(4),1);add(empty,tip,-1,-2,0,14);
        more=button("选择视频",true,v->pick(false));add(empty,more,184,52,0,24);
        edit=box(false);edit.setVisibility(View.GONE);add(root,edit,-1,0,1,12);
        FrameLayout stage=new FrameLayout(this);stage.setBackground(card(0xff112924,16));stage.setClipToOutline(true);
        video=new VideoView(this);stage.addView(video,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        add(edit,stage,-1,0,0.87f,0);
        stage.setOnClickListener(v->toggle());video.setOnClickListener(v->toggle());
        video.setOnPreparedListener(mp->{player=mp;ready=true;mp.setOnSeekCompleteListener(done->{if(done==player && ready && playing && !video.isPlaying())start();});position();});
        video.setOnCompletionListener(mp->advance());
        video.setOnErrorListener((mp,a,b)->{ready=false;pause();status.setText("系统播放器无法预览此文件");return true;});
        LinearLayout transport=box(true);add(edit,transport,-1,44,0,6);
        review=button("播放",false,v->toggle());add(transport,review,-2,38,0,0);
        seek=new SeekBar(this);add(transport,seek,0,-1,1,0);
        range=label("",12,DIM,true);add(transport,range,-2,-1,0,0);
        seek.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar b){pause();}
            public void onStopTrackingTouch(SeekBar b){}
            public void onProgressChanged(SeekBar b,int val,boolean user){if(user&&current>=0&&ready)player.seekTo((long)(1000*clips.get(current).start)+val,android.media.MediaPlayer.SEEK_CLOSEST);}
        });
        tools=box(true);add(edit,tools,-1,44,0,4);
        add(tools,button("调切点",false,v->trim()),0,40,1,0);
        add(tools,soundButton=button("声音 · "+soundMode(),false,v->sounds()),0,40,1.55f,6);
        add(tools,previewButton=button("预览成片",true,v->render(true)),0,40,1.2f,6);
        title=box(true);add(edit,title,-1,48,0,6);
        summary=label("",16,INK,true);add(title,summary,0,-1,1,0);
        add(title,button("连播",false,v->{int i=next(0);if(i>=0){chain=true;select(i,true);}}),-2,36,0,5);
        add(title,button("追加",false,v->pick(true)),-2,36,0,6);
        rows=new ListView(this);rows.setDivider(null);rows.setDividerHeight(dp(7));rows.setAdapter(adapter=new Rows());
        rows.setOnItemClickListener((p,v,i,id)->{chain=false;select(i,true);});add(edit,rows,-1,0,1,3);
        progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(100);progress.setVisibility(View.GONE);add(root,progress,-1,10,0,8);
        status=label("本机处理  ·  不上传录屏  ·  不改动原文件",13,DIM,false);status.setGravity(Gravity.CENTER);
        add(root,status,-1,-2,0,10);
        controls=box(true);add(root,controls,-1,-2,0,10);
        open=button("查看成片",false,v->{try{startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(result,"video/mp4").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));}catch(Exception ex){status.setText("请在相册中打开成片");}});
        action=button("导出 MP4",true,v->{if(job!=null){job.cancelled=true;status.setText("正在取消…");}else render(false);});
        add(controls,open,-2,50,0,0);add(controls,action,0,50,1,6);action.setVisibility(View.GONE);open.setVisibility(View.GONE);
        setContentView(root);
    }
    final class Art extends View{
        Art(){super(MainActivity.this);}
        protected void onDraw(Canvas c){
            Paint p=new Paint(3);float k=Math.min(getWidth()/320f,getHeight()/200f);
            c.translate(getWidth()*.5f,getHeight()*.5f);c.scale(k,k);p.setColor(PALE);c.drawCircle(0,0,94,p);
            p.setColor(0xffc5e6db);c.drawCircle(0,0,70,p);
            p.setColor(GREEN);p.setStyle(Paint.Style.STROKE);p.setStrokeWidth(1.6f);p.setPathEffect(new DashPathEffect(new float[]{4,5},0));
            Path flight=new Path();flight.moveTo(-130,40);flight.cubicTo(-55,75,-43,8,-80,32);flight.cubicTo(-104,54,-38,76,-11,12);c.drawPath(flight,p);
            p.setStyle(Paint.Style.FILL);p.setPathEffect(null);
            int[][] parts={{WHITE,-76,-15,92,-62,-17,9},{0xff248274,-17,9,92,-62,-22,52},{0xff0d5147,-22,52,0,20,14,30},{WHITE,-2,16,92,-62,50,55}};
            for(int[] a:parts){p.setColor(a[0]);Path t=new Path();t.moveTo(a[1],a[2]);t.lineTo(a[3],a[4]);t.lineTo(a[5],a[6]);t.close();c.drawPath(t,p);}
            p.setColor(GREEN);c.drawCircle(99,6,4,p);c.drawCircle(-84,-52,2.5f,p);
        }
    }
    class Rows extends BaseAdapter{
        public int getCount(){return clips.size();}
        public Object getItem(int i){return clips.get(i);}
        public long getItemId(int i){return i;}
        public View getView(int i,View view,ViewGroup parent){
            LinearLayout l;
            if(view==null){
                l=box(true);l.setPadding(dp(8),dp(9),dp(12),dp(9));
                CheckBox tick=new CheckBox(MainActivity.this);tick.setFocusable(false);
                add(l,tick,43,42,0,0);add(l,label("",13,INK,true),0,-2,1,4);
                add(l,label("",12,GREEN,false),-2,-2,0,4);
            }else l=(LinearLayout)view;
            Clip c=clips.get(i);l.setBackground(card(i==current?0xffdaf1e8:WHITE,13));
            CheckBox tick=(CheckBox)l.getChildAt(0);tick.setOnCheckedChangeListener(null);tick.setChecked(c.keep);
            tick.setContentDescription("保留片段 "+(i+1));tick.setOnCheckedChangeListener((v,on)->{c.keep=on;invalidateFilm();update();});
            ((TextView)l.getChildAt(1)).setText(exact(c.start)+" – "+exact(c.end));
            ((TextView)l.getChildAt(2)).setText((sources.size()>1?(c.source+1)+" · ":"")+(c.start==c.originalStart&&c.end==c.originalEnd?c.why:"已微调"));
            return l;
        }
    }
    Runnable pulse=new Runnable(){public void run(){
        if(!playing||!ready||current<0)return;
        Clip c=clips.get(current);int pos=video.getCurrentPosition();
        seek.setProgress(Math.max(0,pos-(int)(1000*c.start)));
        if(pos>=1000*c.end-25)advance();else main.postDelayed(this,35);
    }};
    void pause(){main.removeCallbacks(pulse);playing=chain=false;video.pause();review.setText("播放");}
    int next(int from){for(int i=from;i<clips.size();i++)if(clips.get(i).keep)return i;return -1;}
    void advance(){if(!playing)return;int i=next(current+1);if(chain&&i>=0)select(i,true);else pause();}
    void select(int i,boolean play){
        main.removeCallbacks(pulse);video.pause();current=i;playing=play;Clip c=clips.get(i);
        range.setText(stamp(c.end-c.start));seek.setMax((int)((c.end-c.start)*1000));seek.setProgress(0);
        adapter.notifyDataSetChanged();if(i<rows.getFirstVisiblePosition()||i>rows.getLastVisiblePosition())rows.setSelection(i);
        if(loaded!=c.source){ready=false;loaded=c.source;video.setVideoURI(sources.get(loaded).uri);}
        else if(ready)position();
    }
    android.media.MediaPlayer player;
    void position(){
        if(current<0)return;
        player.seekTo((long)(1000*clips.get(current).start),android.media.MediaPlayer.SEEK_CLOSEST);
    }
    void start(){video.start();playing=true;review.setText("暂停");main.removeCallbacks(pulse);main.postDelayed(pulse,180);}
    void toggle(){
        if(current<0||!ready)return;if(playing){pause();return;}
        Clip c=clips.get(current);int pos=video.getCurrentPosition();
        if(trimmer!=null){playing=true;position();return;}
        if(pos<c.start*1000-80||pos>=c.end*1000-80){playing=true;position();return;}
        start();
    }
    void update(){
        int n=0;double sec=0;for(Clip c:clips)if(c.keep){n++;sec+=c.end-c.start;}
        summary.setText("保留 "+n+" 段  ·  "+stamp(sec));action.setEnabled(n>0||job!=null);
        action.setAlpha(n>0||job!=null?1:.5f);
    }
    boolean append;
    void pick(boolean add){
        if(job!=null||trimmer!=null)return;pause();append=add;
        Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("video/*").addCategory(Intent.CATEGORY_OPENABLE);
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);startActivityForResult(i,12);
    }
    @Override protected void onActivityResult(int code,int resultCode,Intent data){
        super.onActivityResult(code,resultCode,data);
        if(code==31&&resultCode==RESULT_OK&&data!=null&&data.getData()!=null&&songPick!=null&&"content".equals(data.getData().getScheme())){pendingMusic=data.getData();songPick.setText(musicName(pendingMusic));return;}
        if(code!=12||resultCode!=RESULT_OK||data==null)return;
        LinkedHashSet<Uri> list=new LinkedHashSet<>();
        if(data.getClipData()!=null)for(int i=0;i<data.getClipData().getItemCount();i++)list.add(data.getClipData().getItemAt(i).getUri());
        else if(data.getData()!=null)list.add(data.getData());
        ArrayList<VideoEngine.Source> all=new ArrayList<>();if(append)for(VideoEngine.Source old:sources)all.add(new VideoEngine.Source(old.uri,old.name));
        for(Uri uri:list){
            if(!"content".equals(uri.getScheme()))continue;
            boolean has=false;for(VideoEngine.Source s:all)if(s.uri.equals(uri))has=true;if(has)continue;
            String name="录屏 "+(all.size()+1);
            try(Cursor r=getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){if(r!=null&&r.moveToFirst())name=r.getString(0);}catch(Exception ignored){}
            all.add(new VideoEngine.Source(uri,name));
        }
        if(append&&all.size()==sources.size()){status.setText("所选录屏已在列表中");return;}
        if(all.size()>0){
            boolean changed=false;
            for(Clip c:clips)if(c.start!=c.originalStart||c.end!=c.originalEnd||c.keep!=c.originalKeep){changed=true;break;}
            if(changed)new AlertDialog.Builder(this).setTitle(append?"保留当前调整？":"替换当前录屏？")
              .setMessage(append?"追加录屏时可保留现有切点和勾选，也可以重新识别全部录屏。":"导入新的录屏会清空当前切点和勾选。")
              .setNegativeButton("取消",null).setPositiveButton(append?"保留并追加":"继续导入",(d,w)->analyze(all,append))
              .setNeutralButton(append?"全部重算":null,(d,w)->analyze(all,false)).show();
            else analyze(all,false);
        }
    }
    interface Job{Runnable run(VideoEngine engine)throws Exception;}
    void runJob(String text,Job task){
        if(job!=null)return;
        pause();video.stopPlayback();loaded=-1;ready=false;getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        choose.setEnabled(false);options.setEnabled(false);more.setEnabled(false);empty.setVisibility(View.VISIBLE);edit.setVisibility(View.GONE);
        jobTitle.setText(text);jobHint.setText("请保持应用在前台，完成后会自动返回");more.setVisibility(View.GONE);
        status.setText(text);progress.setProgress(0);progress.setVisibility(View.VISIBLE);action.setText("取消任务");action.setEnabled(true);action.setAlpha(1);action.setVisibility(View.VISIBLE);open.setVisibility(View.GONE);
        VideoEngine engine=job=new VideoEngine(this,(n,msg)->main.post(()->{if(job!=null){progress.setProgress(n);status.setText(msg+"  ·  "+n+"%");}}));
        worker.submit(()->{
            Runnable resultUI;
            try{resultUI=task.run(engine);}
            catch(Exception e){
                String msg=engine.cancelled?"已取消，原视频未修改":e.getMessage()==null?"无法处理该录屏":e.getMessage();
                resultUI=()->status.setText(msg);
            }
            Runnable done=resultUI;
            main.post(()->{
                if(isDestroyed()){if(engine.pendingPreview!=null)engine.pendingPreview.delete();return;}
                job=null;getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);choose.setEnabled(true);options.setEnabled(true);more.setEnabled(true);
                more.setVisibility(View.VISIBLE);jobTitle.setText("把成功的跳跃留下");
                jobHint.setText("选择一段或多段横屏录屏\n保留左上角的死亡计数和 X、Y 坐标");
                progress.setVisibility(View.GONE);done.run();boolean any=!clips.isEmpty();
                empty.setVisibility(any?View.GONE:View.VISIBLE);edit.setVisibility(any?View.VISIBLE:View.GONE);
                action.setVisibility(any?View.VISIBLE:View.GONE);open.setVisibility(result==null?View.GONE:View.VISIBLE);
                action.setText("导出 MP4");update();if(any&&loaded<0)select(current>=0?current:Math.max(0,next(0)),false);
            });
        });
    }
    int deathCount;
    void analyze(ArrayList<VideoEngine.Source> all,boolean preserve){
        runJob("正在读取录屏",engine->{
            ArrayList<Clip> out=new ArrayList<>();int deaths=preserve?deathCount:0;
            if(preserve)out.addAll(clips);
            int from=preserve?sources.size():0;
            for(int i=from;i<all.size();i++){
                Detector d=engine.analyze(all.get(i),i-from,all.size()-from);
                d.plan(i,i==all.size()-1,minimum,pad,out);deaths+=d.deaths;
            }
            if(out.isEmpty())throw new java.io.IOException("未识别到通过片段，可尝试调低最短时长");
            if(noTail)for(Clip c:out)if(c.source>=from&&c.why.equals("末轮待确认"))c.keep=c.originalKeep=false;
            int totalDeaths=deaths;
            String msg=all.size()+" 份录屏  ·  "+deaths+" 次死亡  ·  点片段预览";
            return ()->{deathCount=totalDeaths;video.stopPlayback();loaded=current=-1;ready=false;sources.clear();sources.addAll(all);clips.clear();clips.addAll(out);adapter.notifyDataSetChanged();invalidateFilm();status.setText(msg);};
        });
    }
    java.io.File preview;
    String counts="";
    boolean remix;
    Button soundButton,previewButton;
    Uri music;
    int jump=85,save=85,bgm=26;
    boolean loop=true;
    VideoView movie;
    android.media.AudioTrack demo;
    void invalidateFilm(){
        if(preview!=null)preview.delete();
        preview=null;counts="";result=null;open.setVisibility(View.GONE);
    }
    void render(boolean watch){
        if(job!=null||trimmer!=null)return;
        pause();
        ArrayList<Clip> selected=new ArrayList<>();for(Clip c:clips)if(c.keep)selected.add(c);
        if(selected.isEmpty()){status.setText("请先勾选要保留的片段");return;}
        if(!mute&&!remix&&!VideoEngine.canCopyAudio(sources,selected)){
            status.setText("原声音轨规格不同，请选择静音或重配音");return;
        }
        if(watch&&preview!=null&&preview.exists()){playFilm();return;}
        Mixer.Options cfg=remix?new Mixer.Options(music,jump,save,bgm,loop):null;
        java.io.File cached=preview;
        runJob(watch?"准备成片预览":"准备导出",engine->{
            boolean reuse=cached!=null&&cached.exists();
            java.io.File file=reuse?cached:engine.render(sources,selected,mute,width,cfg);
            if(watch){
                if(engine.cancelled){file.delete();engine.check();}
                engine.pendingPreview=file;
                return ()->{preview=file;counts=engine.mixCounts;status.setText(counts.isEmpty()?"成片预览已就绪":counts);main.post(this::playFilm);};
            }
            try{
                Uri uri=engine.publish(file);
                return ()->{result=uri;status.setText("已保存到相册  ·  Movies / 越刺");};
            }finally{if(!reuse)file.delete();}
        });
    }
    void playFilm(){
        if(isDestroyed()||isFinishing()||preview==null||job!=null||movie!=null)return;
        pause();
        VideoView v=new VideoView(this);movie=v;
        MediaController ctl=new MediaController(this);
        LinearLayout p=box(false);p.setPadding(dp(15),dp(14),dp(15),dp(10));
        add(p,label(remix?"重配音预览":"成片预览",20,INK,true),-1,44,0,0);
        FrameLayout holder=new FrameLayout(this);holder.setBackgroundColor(0xff0d2822);
        holder.addView(v,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        add(p,holder,-1,220,0,6);
        add(p,label(counts.isEmpty()?"点击画面可暂停或拖动进度":counts+"  ·  点画面调进度",13,DIM,false),-1,-2,0,12);
        AlertDialog d=new AlertDialog.Builder(this).setView(p).setNegativeButton("返回剪辑",null)
          .setPositiveButton("保存成片",(q,w)->main.post(()->render(false))).create();
        d.setOnDismissListener(q->{ctl.hide();v.stopPlayback();movie=null;});
        d.show();
        ctl.setAnchorView(v);v.setMediaController(ctl);v.setVideoPath(preview.getAbsolutePath());
        v.setOnErrorListener((mp,x,y)->{d.dismiss();status.setText("预览失败，请尝试省电导出");invalidateFilm();return true;});
        v.setOnPreparedListener(mp->{if(movie==v){v.start();ctl.show(1500);}});
    }
    String soundMode(){return remix?"重配音":mute?"静音":"原声";}
    String musicName(Uri uri){
        if(uri==null)return "选择背景音乐";
        try(Cursor r=getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){
            if(r!=null&&r.moveToFirst())return r.getString(0);
        }catch(Exception ignored){}
        return "已选配乐 · 点此更换";
    }
    void stopDemo(){
        if(demo!=null){demo.release();demo=null;}
    }
    void demo(boolean isSave,int volume){
        stopDemo();
        if(volume==0){Toast.makeText(this,"这项音量为零",Toast.LENGTH_SHORT).show();return;}
        float[] wave=Effects.sound(isSave?Effects.SAVE:0);
        if(!isSave&&Effects.hasOriginals()){
            int gap=14400,length=gap*(Effects.SAVE-1);
            for(int k=0;k<Effects.SAVE;k++)length+=Effects.sound(k).length;
            wave=new float[length];
            int at=0;
            for(int k=0;k<Effects.SAVE;k++){
                float[] part=Effects.sound(k);
                System.arraycopy(part,0,wave,at,part.length);at+=part.length+gap;
            }
        }
        short[] pcm=new short[wave.length];
        for(int i=0;i<pcm.length;i++)pcm[i]=(short)(wave[i]*32767*volume*.01);
        try{
            demo=new android.media.AudioTrack.Builder()
              .setAudioAttributes(new android.media.AudioAttributes.Builder().setUsage(android.media.AudioAttributes.USAGE_MEDIA).build())
              .setAudioFormat(new android.media.AudioFormat.Builder().setEncoding(2).setSampleRate(48000)
                .setChannelMask(android.media.AudioFormat.CHANNEL_OUT_MONO).build())
              .setBufferSizeInBytes(pcm.length*2).setTransferMode(android.media.AudioTrack.MODE_STATIC).build();
            demo.write(pcm,0,pcm.length);demo.play();
        }catch(Exception ex){stopDemo();Toast.makeText(this,"暂时无法试听",Toast.LENGTH_SHORT).show();}
    }
    Uri pendingMusic;
    Button songPick;
    SeekBar gain(LinearLayout parent,String name,int value,int test){
        LinearLayout line=box(true);add(parent,line,-1,39,0,4);
        TextView text=label(name+"   "+value+"%",14,INK,true);add(line,text,0,-1,1,0);
        SeekBar s=new SeekBar(this);s.setMax(100);s.setProgress(value);
        if(test>=0)add(line,button("试听",false,v->demo(test==1,s.getProgress())),-2,36,0,0);
        add(parent,s,-1,32,0,0);
        s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar b,int n,boolean user){text.setText(name+"   "+n+"%");}
            public void onStartTrackingTouch(SeekBar b){}
            public void onStopTrackingTouch(SeekBar b){}
        });
        return s;
    }
    void sounds(){
        pause();pendingMusic=music;
        LinearLayout panel=box(false);panel.setPadding(dp(20),dp(12),dp(20),0);
        RadioGroup modes=new RadioGroup(this);modes.setOrientation(LinearLayout.HORIZONTAL);
        for(String m:new String[]{"原声","静音","重配音"}){
            RadioButton b=new RadioButton(this);b.setId(View.generateViewId());b.setText(m);b.setTextSize(14);
            modes.addView(b,new RadioGroup.LayoutParams(-2,-2,1));if(m.equals(soundMode()))modes.check(b.getId());
        }
        add(panel,modes,-1,-2,0,0);
        LinearLayout mix=box(false);add(panel,mix,-1,-2,0,6);
        add(mix,label(Effects.hasOriginals()?"移除录屏原声和人声，按动作重放游戏原版音效。跳跃试听依次播放普通跳、IW 跳、二段跳和蹬墙跳。":"移除录屏原声和人声，按动作重放音效。配乐会跨片段连续播放。",13,DIM,false),-1,-2,0,0);
        LinearLayout pick=box(true);add(mix,pick,-1,46,0,12);
        songPick=button(musicName(music),false,v->{
            Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("audio/*").addCategory(Intent.CATEGORY_OPENABLE);
            startActivityForResult(i,31);
        });songPick.setSingleLine();songPick.setEllipsize(android.text.TextUtils.TruncateAt.MIDDLE);
        add(pick,songPick,0,43,1,0);
        add(pick,button("移除",false,v->{pendingMusic=null;songPick.setText(musicName(null));}),-2,43,0,5);
        CheckBox looping=new CheckBox(this);looping.setText("配乐不足时循环");looping.setChecked(loop);add(mix,looping,-1,40,0,5);
        SeekBar b=gain(mix,"配乐",bgm,-1),j=gain(mix,"跳跃",jump,0),s=gain(mix,"存档",save,1);
        TextView tip=label("原声保留录屏已有的声音。重配音可添加自己的音乐和跳跃、存档音效。",14,DIM,false);
        add(panel,tip,-1,-2,0,8);
        Runnable show=()->{boolean on=((RadioButton)modes.getChildAt(2)).isChecked();mix.setVisibility(on?View.VISIBLE:View.GONE);tip.setVisibility(on?View.GONE:View.VISIBLE);};
        modes.setOnCheckedChangeListener((rg,id)->show.run());show.run();
        ScrollView sv=new ScrollView(this);sv.addView(panel);
        AlertDialog dlg=new AlertDialog.Builder(this).setTitle("声音与配乐").setView(sv)
          .setNegativeButton("取消",null).setPositiveButton("应用",null)
          .setNeutralButton(clips.isEmpty()?null:"应用并预览",null).create();
        dlg.setOnDismissListener(q->{stopDemo();songPick=null;});
        dlg.show();
        View.OnClickListener apply=v->{
            boolean on=((RadioButton)modes.getChildAt(2)).isChecked();
            if(on&&j.getProgress()+s.getProgress()==0&&(pendingMusic==null||b.getProgress()==0)){
                Toast.makeText(this,"请开启至少一项音效或添加配乐",Toast.LENGTH_SHORT).show();return;
            }
            remix=on;mute=((RadioButton)modes.getChildAt(1)).isChecked();music=pendingMusic;
            jump=j.getProgress();save=s.getProgress();bgm=b.getProgress();loop=looping.isChecked();
            if(music!=null)try{getContentResolver().takePersistableUriPermission(music,Intent.FLAG_GRANT_READ_URI_PERMISSION);}catch(SecurityException ignored){}
            getPreferences(0).edit().putBoolean("mute",mute).putBoolean("remix",remix).putString("song",music==null?null:music.toString())
              .putInt("jump",jump).putInt("save",save).putInt("bgm",bgm).putBoolean("loop",loop).apply();
            soundButton.setText("声音 · "+soundMode());invalidateFilm();
            status.setText("已应用"+soundMode()+"  ·  点「预览成片」检查音画");
            dlg.dismiss();if(v==dlg.getButton(-3))render(true);
        };
        dlg.getButton(-1).setOnClickListener(apply);
        if(!clips.isEmpty())dlg.getButton(-3).setOnClickListener(apply);
    }
    LinearLayout tools,title,controls;
    Trim trimmer;
    String exact(double time){
        long t=Math.round(time*1000);
        return String.format(Locale.ROOT,"%02d:%02d.%03d",t/60000,t/1000%60,t%1000);
    }
    void trim(){
        if(current<0||job!=null||trimmer!=null)return;
        pause();
        trimmer=new Trim();trimmer.show();
    }
    final class Trim{
        final Clip clip=clips.get(current);
        final double oldStart=clip.start,oldEnd=clip.end;
        final int lower,upper;
        final LinearLayout pane=box(false);
        final TextView[] labels=new TextView[2];
        final SeekBar[] sliders=new SeekBar[2];
        final ScrollView scroll=new ScrollView(MainActivity.this);
        int left,right;
        Trim(){
            int i=current;
            lower=i>0&&clips.get(i-1).source==clip.source?ticks(clips.get(i-1).end):0;
            upper=i+1<clips.size()&&clips.get(i+1).source==clip.source?ticks(clips.get(i+1).start)
              :(int)Math.floor(sources.get(clip.source).duration*30/1e6+.0001);
            left=ticks(clip.start);right=ticks(clip.end);
        }
        int ticks(double t){return (int)Math.round(t*30);}
        void show(){
            if(upper-lower<3){trimmer=null;status.setText("片段可调整范围不足");return;}
            choose.setEnabled(false);options.setEnabled(false);
            for(View v:new View[]{title,rows,controls,tools})v.setVisibility(View.GONE);
            scroll.addView(pane);add(edit,scroll,-1,0,1.4f,6);
            for(int i=0;i<2;i++){
                final int n=i;
                LinearLayout line=box(true);add(pane,line,-1,40,0,6);
                add(line,labels[i]=label("",14,INK,true),0,-1,1,0);
                add(line,button("−1 格",false,v->move(n,(n==0?left:right)-1)),-2,38,0,4);
                add(line,button("+1 格",false,v->move(n,(n==0?left:right)+1)),-2,38,0,4);
                SeekBar s=sliders[i]=new SeekBar(MainActivity.this);
                s.setMax(upper-lower);s.setContentDescription(i==0?"起点":"终点");
                add(pane,s,-1,36,0,0);
                s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
                    public void onStartTrackingTouch(SeekBar v){pause();}
                    public void onStopTrackingTouch(SeekBar v){}
                    public void onProgressChanged(SeekBar v,int value,boolean user){if(user)move(n,lower+value);}
                });
            }
            LinearLayout line=box(true);add(pane,line,-1,46,0,8);
            add(line,button("撤销",false,v->finish(false)),0,44,1,0);
            add(line,button("还原识别",false,v->{left=Math.max(lower,Math.min(upper-3,ticks(clip.originalStart)));move(1,ticks(clip.originalEnd));}),0,44,1.4f,5);
            add(line,button("完成",true,v->finish(true)),0,44,1,5);
            move(0,left);
        }
        void move(int side,int value){
            pause();
            if(side==0)left=Math.max(lower,Math.min(value,right-3));
            else right=Math.min(upper,Math.max(left+3,value));
            clip.start=left/30d;clip.end=right/30d;
            labels[0].setText("起点  "+exact(clip.start));labels[1].setText("终点  "+exact(clip.end));
            sliders[0].setProgress(left-lower);sliders[1].setProgress(right-lower);
            int time=side==0?left:right-1;
            seek.setMax((int)Math.round((right-left)*1000d/30));seek.setProgress((int)Math.round((time-left)*1000d/30));
            range.setText(stamp(clip.end-clip.start));
            if(ready)player.seekTo(Math.round(time*1000d/30),android.media.MediaPlayer.SEEK_CLOSEST);
            status.setText("每格 1/30 秒  ·  最少 3 格  ·  播放检查本段原声");
        }
        void finish(boolean apply){
            pause();trimmer=null;edit.removeView(scroll);
            for(View v:new View[]{title,rows,controls,tools})v.setVisibility(View.VISIBLE);
            choose.setEnabled(true);options.setEnabled(true);
            if(!apply){clip.start=oldStart;clip.end=oldEnd;}else invalidateFilm();
            update();select(current,false);
            status.setText(apply?"已调整  "+exact(clip.start)+" – "+exact(clip.end)+(clip.keep?"":"  ·  此段未勾选"):"已撤销本次调整");
        }
    }
    @Override public void onBackPressed(){
        if(trimmer!=null){trimmer.finish(false);return;}
        if(job!=null){job.cancelled=true;return;}
        super.onBackPressed();
    }
    void settings(){
        pause();LinearLayout panel=box(false);panel.setPadding(dp(24),dp(8),dp(24),0);
        add(panel,button("声音与配乐  ·  "+soundMode(),false,v->sounds()),-1,44,0,6);
        CheckBox tail=new CheckBox(this),compact=new CheckBox(this);
        tail.setText("默认排除未确认的末轮");tail.setChecked(noTail);
        compact.setText("省电导出（宽度上限 960）");compact.setChecked(width==960);
        for(CheckBox b:new CheckBox[]{compact,tail})add(panel,b,-1,46,0,0);
        SeekBar shortest=slider(panel,"最短片段",minimum,25,200),after=slider(panel,"存档后保留",pad,0,120);
        add(panel,label("识别选项在重新导入或追加时生效。手动调整后追加可保留切点和勾选。原声导出支持相同规格的 AAC 音轨。",13,DIM,false),-1,-2,0,12);
        ScrollView sv=new ScrollView(this);sv.addView(panel);
        new AlertDialog.Builder(this).setTitle("剪辑设置").setView(sv).setNegativeButton("取消",null).setPositiveButton("保存",(d,i)->{
            if(width!=(compact.isChecked()?960:1280))invalidateFilm();noTail=tail.isChecked();width=compact.isChecked()?960:1280;
            minimum=shortest.getProgress()/100d;pad=after.getProgress()/100d;
            getPreferences(0).edit().putBoolean("tail",noTail).putInt("w",width).putFloat("min",(float)minimum).putFloat("pad",(float)pad).apply();
        }).show();
    }
    SeekBar slider(LinearLayout root,String name,double initial,int min,int max){
        TextView t=label("",14,INK,true);add(root,t,-1,32,0,8);SeekBar s=new SeekBar(this);s.setMin(min);s.setMax(max);s.setProgress((int)Math.round(initial*100));
        s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar b,int v,boolean u){t.setText(name+"   "+v/100d+" 秒");}
            public void onStartTrackingTouch(SeekBar b){}
            public void onStopTrackingTouch(SeekBar b){}
        });t.setText(name+"   "+s.getProgress()/100d+" 秒");add(root,s,-1,35,0,0);return s;
    }
    @Override protected void onPause(){pause();if(movie!=null)movie.pause();stopDemo();super.onPause();}
    @Override protected void onStop(){ready=false;super.onStop();}
    @Override protected void onStart(){super.onStart();if(job==null&&current>=0&&!ready){loaded=-1;select(current,false);}}
    @Override protected void onDestroy(){if(job!=null)job.cancelled=true;worker.shutdownNow();main.removeCallbacksAndMessages(null);video.stopPlayback();if(movie!=null)movie.stopPlayback();if(preview!=null)preview.delete();super.onDestroy();}
}
