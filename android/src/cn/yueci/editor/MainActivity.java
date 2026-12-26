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
        super.onCreate(state);root=box(false);root.setBackgroundColor(BG);root.setPadding(dp(18),dp(12),dp(18),dp(12));
        if(Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,in)->{
                android.graphics.Insets p=in.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
                v.setPadding(dp(18)+p.left,dp(12)+p.top,dp(18)+p.right,dp(12)+p.bottom);return in;
            });
        }
        SharedPreferences sp=getPreferences(0);
        mute=sp.getBoolean("mute",false);noTail=sp.getBoolean("tail",false);minimum=sp.getFloat("min",.65f);pad=sp.getFloat("pad",.23f);width=sp.getInt("w",1280);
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
        LinearLayout title=box(true);add(edit,title,-1,48,0,6);
        summary=label("",16,INK,true);add(title,summary,0,-1,1,0);
        add(title,button("连播",false,v->{int i=next(0);if(i>=0){chain=true;select(i,true);}}),-2,36,0,5);
        add(title,button("追加",false,v->pick(true)),-2,36,0,6);
        rows=new ListView(this);rows.setDivider(null);rows.setDividerHeight(dp(7));rows.setAdapter(adapter=new Rows());
        rows.setOnItemClickListener((p,v,i,id)->{chain=false;select(i,true);});add(edit,rows,-1,0,1,3);
        progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(100);progress.setVisibility(View.GONE);add(root,progress,-1,10,0,8);
        status=label("本机处理  ·  不上传录屏  ·  不改动原文件",13,DIM,false);status.setGravity(Gravity.CENTER);
        add(root,status,-1,-2,0,10);
        LinearLayout controls=box(true);add(root,controls,-1,-2,0,10);
        open=button("查看成片",false,v->{try{startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(result,"video/mp4").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));}catch(Exception ex){status.setText("请在相册中打开成片");}});
        action=button("导出 MP4",true,v->{if(job!=null){job.cancelled=true;status.setText("正在取消…");}else export();});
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
                add(l,tick,43,42,0,0);add(l,label("",14,INK,true),0,-2,1,4);
                add(l,label("",12,GREEN,false),-2,-2,0,4);
            }else l=(LinearLayout)view;
            Clip c=clips.get(i);l.setBackground(card(i==current?0xffdaf1e8:WHITE,13));
            CheckBox tick=(CheckBox)l.getChildAt(0);tick.setOnCheckedChangeListener(null);tick.setChecked(c.keep);
            tick.setContentDescription("保留片段 "+(i+1));tick.setOnCheckedChangeListener((v,on)->{c.keep=on;update();});
            ((TextView)l.getChildAt(1)).setText(stamp(c.start)+"  –  "+stamp(c.end));
            ((TextView)l.getChildAt(2)).setText((sources.size()>1?(c.source+1)+" · ":"")+c.why);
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
        if(job!=null)return;pause();append=add;
        Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("video/*").addCategory(Intent.CATEGORY_OPENABLE);
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);startActivityForResult(i,12);
    }
    @Override protected void onActivityResult(int code,int resultCode,Intent data){
        super.onActivityResult(code,resultCode,data);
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
        if(all.size()>0)analyze(all);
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
                if(isDestroyed())return;
                job=null;getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);choose.setEnabled(true);options.setEnabled(true);more.setEnabled(true);
                more.setVisibility(View.VISIBLE);jobTitle.setText("把成功的跳跃留下");
                jobHint.setText("选择一段或多段横屏录屏\n保留左上角的死亡计数和 X、Y 坐标");
                progress.setVisibility(View.GONE);done.run();boolean any=!clips.isEmpty();
                empty.setVisibility(any?View.GONE:View.VISIBLE);edit.setVisibility(any?View.VISIBLE:View.GONE);
                action.setVisibility(any?View.VISIBLE:View.GONE);open.setVisibility(result==null?View.GONE:View.VISIBLE);
                action.setText("导出 MP4");update();if(any&&loaded<0)select(Math.max(0,next(0)),false);
            });
        });
    }
    void analyze(ArrayList<VideoEngine.Source> all){
        runJob("正在读取录屏",engine->{
            ArrayList<Clip> out=new ArrayList<>();int deaths=0;
            for(int i=0;i<all.size();i++){
                Detector d=engine.analyze(all.get(i),i,all.size());
                d.plan(i,i==all.size()-1,minimum,pad,out);deaths+=d.deaths;
            }
            if(out.isEmpty())throw new java.io.IOException("未识别到通过片段，可尝试调低最短时长");
            if(noTail)for(Clip c:out)if(c.why.equals("末轮待确认"))c.keep=false;
            String msg=all.size()+" 份录屏  ·  "+deaths+" 次死亡  ·  点片段预览";
            return ()->{video.stopPlayback();loaded=current=-1;ready=false;sources.clear();sources.addAll(all);clips.clear();clips.addAll(out);adapter.notifyDataSetChanged();result=null;status.setText(msg);};
        });
    }
    void export(){
        ArrayList<Clip> selected=new ArrayList<>();for(Clip c:clips)if(c.keep)selected.add(c);
        if(selected.size()==0)return;
        if(!mute&&!VideoEngine.canCopyAudio(sources,selected)){
            status.setText("音轨格式不兼容，请在设置中选择静音导出");return;
        }
        runJob("准备导出",engine->{Uri uri=engine.export(sources,selected,mute,width);return ()->{result=uri;status.setText("已保存到相册  ·  Movies / 越刺");};});
    }
    void settings(){
        pause();LinearLayout panel=box(false);panel.setPadding(dp(24),dp(8),dp(24),0);
        CheckBox silent=new CheckBox(this),tail=new CheckBox(this),compact=new CheckBox(this);
        silent.setText("静音导出");silent.setChecked(mute);tail.setText("默认排除未确认的末轮");tail.setChecked(noTail);
        compact.setText("省电导出（宽度上限 960）");compact.setChecked(width==960);
        for(CheckBox b:new CheckBox[]{silent,compact,tail})add(panel,b,-1,46,0,0);
        SeekBar shortest=slider(panel,"最短片段",minimum,5,40),after=slider(panel,"存档后保留",pad,0,24);
        add(panel,label("识别选项在重新导入或追加时生效。追加会按列表顺序重新识别全部素材。原声导出支持相同规格的 AAC 音轨。",13,DIM,false),-1,-2,0,12);
        ScrollView sv=new ScrollView(this);sv.addView(panel);
        new AlertDialog.Builder(this).setTitle("剪辑设置").setView(sv).setNegativeButton("取消",null).setPositiveButton("保存",(d,i)->{
            mute=silent.isChecked();noTail=tail.isChecked();width=compact.isChecked()?960:1280;
            minimum=shortest.getProgress()/20d;pad=after.getProgress()/20d;
            getPreferences(0).edit().putBoolean("mute",mute).putBoolean("tail",noTail).putInt("w",width).putFloat("min",(float)minimum).putFloat("pad",(float)pad).apply();
        }).show();
    }
    SeekBar slider(LinearLayout root,String name,double initial,int min,int max){
        TextView t=label("",14,INK,true);add(root,t,-1,32,0,8);SeekBar s=new SeekBar(this);s.setMin(min);s.setMax(max);s.setProgress((int)Math.round(initial*20));
        s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar b,int v,boolean u){t.setText(name+"   "+v/20d+" 秒");}
            public void onStartTrackingTouch(SeekBar b){}
            public void onStopTrackingTouch(SeekBar b){}
        });t.setText(name+"   "+s.getProgress()/20d+" 秒");add(root,s,-1,35,0,0);return s;
    }
    @Override protected void onPause(){pause();super.onPause();}
    @Override protected void onStop(){ready=false;super.onStop();}
    @Override protected void onStart(){super.onStart();if(job==null&&current>=0&&!ready){loaded=-1;select(current,false);}}
    @Override protected void onDestroy(){if(job!=null)job.cancelled=true;worker.shutdownNow();main.removeCallbacksAndMessages(null);video.stopPlayback();super.onDestroy();}
}
