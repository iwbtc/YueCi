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
    int BG,INK,DIM,GREEN,PALE,skin;
    static final int WHITE=Color.WHITE;
    final EditSession doc=new EditSession();
    final ArrayList<VideoEngine.Source> sources=new ArrayList<>();
    final ArrayList<Clip> clips=doc.clips;
    final ExecutorService worker=Executors.newSingleThreadExecutor();
    final Handler main=new Handler(Looper.getMainLooper());
    OptionsPanel prefs;
    AppUpdates updates;
    VideoEngine job;
    LinearLayout root,edit,empty,transport,title,controls;
    HorizontalScrollView tools;
    TextView jobTitle,jobHint,status,summary,range;
    Button choose,action,more,options,open,review,params,continuous,material,undo,redo;
    ListView rows; Rows adapter;VideoView video;ProgressBar progress;
    CutTrack track;
    int loaded=-1;
    boolean ready,playing,chain,mute,started;
    Uri result;
    List<Effects.Cue> markers=Collections.emptyList();
    void hint(String s){Toast.makeText(this,s,Toast.LENGTH_SHORT).show();}
    void enable(View v,boolean on){v.setEnabled(on);v.setAlpha(on?1:.45f);}
    int dp(float v){return Math.round(v*getResources().getDisplayMetrics().density);}
    GradientDrawable card(int color,int radius){
        GradientDrawable bg=new GradientDrawable();bg.setCornerRadius(dp(radius));bg.setColor(color);return bg;
    }
    TextView label(String text,int size,int color,boolean bold){
        TextView t=new TextView(this);t.setText(text);t.setTextSize(size);t.setTextColor(color);
        if(bold)t.setTypeface(Typeface.DEFAULT_BOLD);t.setGravity(Gravity.CENTER_VERTICAL);return t;
    }
    Button button(String text,boolean primary,View.OnClickListener fn){
        Button b=new Button(this);b.setText(text);b.setTextSize(14);b.setMaxLines(1);b.setEllipsize(android.text.TextUtils.TruncateAt.END);b.setAllCaps(false);b.setMinWidth(0);b.setMinimumWidth(0);
        b.setStateListAnimator(null);b.setLetterSpacing(0);b.setPadding(dp(8),0,dp(8),0);b.setTextColor(primary?WHITE:GREEN);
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
        super.onCreate(state);Effects.init(this);prefs=new OptionsPanel(this);updates=new AppUpdates(this);
        SharedPreferences sp=getPreferences(0);
        mute=sp.getBoolean("mute",false);remix=sp.getBoolean("remix",false);
        loop=sp.getBoolean("loop",true);jump=sp.getInt("jump",85);save=sp.getInt("save",85);bgm=sp.getInt("bgm",26);
        String song=sp.getString("song",null);music=song==null?null:Uri.parse(song);
        build(sp.getInt("skin",0));
    }
    void theme(int mode){
        if(mode==skin)return;
        pause();releasePlayer();build(mode);
        if(!sources.isEmpty()){workspace();update();load(false);}
        if(getPreferences(0).getBoolean("motion",true)){
            root.setAlpha(.4f);root.setTranslationY(dp(7));
            root.animate().alpha(1).translationY(0).setDuration(240).start();
        }
    }
    void build(int mode){
        skin=mode;
        setTheme(getResources().getIdentifier(mode==1?"YueInk":mode==2?"YueSummer":"Theme","style",getPackageName()));
        int[] palette=mode==1?new int[]{0xfffaf5ed,0xff342722,0xff7a5543,0xffa34623,0xfff5e6d9}:
            mode==2?new int[]{0xfff7f5ff,0xff2a244c,0xff65568c,0xff6545ad,0xffece5fd}:
            new int[]{0xfff4f8f6,0xff142e2a,0xff526d65,0xff076e60,0xffe2f2ec};
        BG=palette[0];INK=palette[1];DIM=palette[2];GREEN=palette[3];PALE=palette[4];
        boolean small=getResources().getConfiguration().screenHeightDp<700;
        int pad=small?9:14;
        root=box(false);root.setBackgroundColor(BG);root.setPadding(dp(pad),dp(6),dp(pad),dp(8));
        if(Build.VERSION.SDK_INT>=30){
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((v,in)->{
                android.graphics.Insets p=in.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
                v.setPadding(dp(pad)+p.left,dp(6)+p.top,dp(pad)+p.right,dp(8)+p.bottom);return in;
            });
        }
        LinearLayout bar=box(true);add(root,bar,-1,46,0,0);
        add(bar,label("越刺",25,INK,true),0,-1,1,0);
        add(bar,params=button("剪辑参数",false,v->prefs.cuts()),-2,38,0,4);
        add(bar,options=button("设置",false,v->prefs.settings()),-2,38,0,6);
        add(bar,choose=button("＋ 导入",true,v->pick(false)),-2,38,0,6);
        empty=box(false);empty.setGravity(Gravity.CENTER);add(root,empty,-1,0,1,0);
        if(skin==0)add(empty,new Art(),-1,small?130:200,0,0);
        else{
            ImageView art=new ImageView(this);art.setBackground(card(PALE,22));art.setClipToOutline(true);
            art.setScaleType(ImageView.ScaleType.CENTER_CROP);
            try(java.io.InputStream in=getAssets().open(skin==1?"Valley.png":"Sakura.png")){
                art.setImageBitmap(BitmapFactory.decodeStream(in));
            }catch(java.io.IOException ignored){}
            add(empty,art,-1,small?148:226,0,0);
        }
        add(empty,jobTitle=label(headline(),24,INK,true),-2,-2,0,18);
        jobHint=label(tip(),14,DIM,false);jobHint.setGravity(Gravity.CENTER);jobHint.setLineSpacing(dp(4),1);add(empty,jobHint,-1,-2,0,12);
        more=button("选择视频",true,v->pick(false));add(empty,more,184,52,0,24);
        edit=box(false);edit.setVisibility(View.GONE);add(root,edit,-1,0,1,6);
        FrameLayout stage=new FrameLayout(this);stage.setBackground(card(0xff101821,14));stage.setClipToOutline(true);
        video=new VideoView(this){
            @Override protected void onMeasure(int widthSpec,int heightSpec){
                super.onMeasure(widthSpec,heightSpec);
                // The rendered remix is already corrected. Only fit raw sources.
                if(loaded<0||loaded>=sources.size()||!sources.get(loaded).stretched)return;
                int maxW=MeasureSpec.getSize(widthSpec),maxH=MeasureSpec.getSize(heightSpec);
                int w=Math.min(maxW,(int)Math.round(maxH*1.6));
                if(w>0)setMeasuredDimension(w,Math.min(maxH,(int)Math.round(w/1.6)));
            }
        };
        stage.addView(video,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        add(edit,stage,-1,0,small?1:1.1f,0);
        stage.setOnClickListener(v->toggle());video.setOnClickListener(v->toggle());
        video.setOnPreparedListener(mp->{
            player=mp;ready=true;mp.setVolume(mute?0f:1f,mute?0f:1f);
            mp.setOnSeekCompleteListener(done->{if(done==player&&ready&&playing&&started)start();});position();
        });
        video.setOnCompletionListener(mp->{if(mp==player)advance();});
        video.setOnErrorListener((mp,a,b)->{ready=false;loaded=-1;pause();status.setText("系统播放器无法预览此文件，可尝试转为 H.264");return true;});
        transport=box(true);add(edit,transport,-1,41,0,4);
        add(transport,review=button("播放",false,v->toggle()),-2,37,0,0);
        range=label("",12,INK,true);range.setGravity(Gravity.CENTER);range.setSingleLine();range.setAutoSizeTextTypeUniformWithConfiguration(9,13,1,2);
        add(transport,range,0,39,1,3);
        add(transport,continuous=button("连播",false,v->sequence()),-2,37,0,3);
        add(transport,material=button("素材",false,v->queue(new ArrayList<>(sources))),-2,37,0,4);
        track=new CutTrack(this,new CutTrack.Listener(){
            public void seek(int i,double seconds){
                if(trimmer!=null||job!=null)return;
                pause();int old=doc.row;doc.row=i;doc.time=seconds;
                if(old!=i){adapter.notifyDataSetChanged();bindTrack();}
                load(false);
            }
            public void trim(int i,double left,double right){
                pause();if(doc.trim(i,left,right,duration()))edited("已调整切点");else bindTrack();
            }
        });
        track.setOnTouchListener((view,event)->{if(event.getActionMasked()==MotionEvent.ACTION_DOWN)pause();return false;});
        track.colors(WHITE,INK,DIM,GREEN,PALE);add(edit,track,-1,small?82:96,0,3);
        tools=new HorizontalScrollView(this);tools.setHorizontalScrollBarEnabled(false);
        LinearLayout rail=box(true);tools.addView(rail);add(edit,tools,-1,44,0,3);
        add(rail,button("分割",false,v->{pause();if(doc.split())edited("已分割片段");else hint("请将播放头移入片段，两侧各留至少 0.1 秒");}),-2,39,0,0);
        add(rail,button("删除",false,v->{pause();if(doc.row>=0){doc.remove();edited("已移除片段，可撤销");}else hint("先选中要删除的片段");}),-2,39,0,5);
        add(rail,button("补入",false,v->{pause();if(doc.insert(duration()))edited("已补入片段，拖动两端可调整");else hint("请先点时间轴上的空白处");}),-2,39,0,5);
        add(rail,undo=button("撤销",false,v->history(true)),-2,39,0,5);
        add(rail,redo=button("重做",false,v->history(false)),-2,39,0,5);
        add(rail,button("调切点",false,v->trim()),-2,39,0,5);
        add(rail,button("定起点",false,v->edge(true)),-2,39,0,5);
        add(rail,button("定终点",false,v->edge(false)),-2,39,0,5);
        add(rail,button("放大",false,v->track.zoom(2)),-2,39,0,5);
        add(rail,button("缩小",false,v->track.zoom(.5)),-2,39,0,5);
        add(rail,button("全览",false,v->track.fit()),-2,39,0,5);
        title=box(true);add(edit,title,-1,41,0,4);
        summary=label("",14,INK,true);summary.setSingleLine();summary.setAutoSizeTextTypeUniformWithConfiguration(10,15,1,2);
        add(title,summary,0,-1,1,0);
        add(title,soundButton=button("声音 · "+soundMode(),false,v->sounds()),-2,37,0,4);
        add(title,button("追加",false,v->pick(true)),-2,37,0,5);
        rows=new ListView(this);rows.setDivider(null);rows.setDividerHeight(dp(5));rows.setAdapter(adapter=new Rows());
        rows.setOnItemClickListener((p,v,i,id)->playRow(i));add(edit,rows,-1,0,1,4);
        progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(100);progress.setVisibility(View.GONE);add(root,progress,-1,10,0,5);
        status=label("仅在本机处理  ·  不上传录屏  ·  保留原文件",12,DIM,false);status.setGravity(Gravity.CENTER);
        status.setOnClickListener(v->hint(status.getText().toString()));add(root,status,-1,-2,0,5);
        controls=box(true);add(root,controls,-1,-2,0,7);
        open=button("打开",false,v->reveal());
        action=button("导出 MP4",true,v->{if(job!=null){job.cancelled=true;status.setText("正在取消…");}else render(false);});
        action.setOnLongClickListener(v->{if(job==null)prefs.exports(prefs.output);return true;});
        add(controls,open,-2,46,0,0);
        add(controls,previewButton=button("预览成片",false,v->render(true)),0,46,1,0);
        add(controls,action,0,46,1.3f,6);
        for(View v:new View[]{action,open,previewButton})v.setVisibility(View.GONE);
        setContentView(root);
    }
    String headline(){return skin==1?"千次起跳，留一跃":skin==2?"夏日放映室":"把成功的跳跃留下";}
    String tip(){return "选择一段或多段横屏录屏\n保留左上角的死亡计数和 X、Y 坐标";}
    void reveal(){
        try{startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(result,"video/mp4").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));}
        catch(Exception e){hint("请从导出目录打开成片");}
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
                tick.setButtonTintList(android.content.res.ColorStateList.valueOf(GREEN));
                add(l,tick,43,42,0,0);add(l,label("",13,INK,true),0,-2,1,4);
                add(l,label("",12,GREEN,false),-2,-2,0,4);
            }else l=(LinearLayout)view;
            Clip c=clips.get(i);l.setBackground(card(i==doc.row?PALE:WHITE,13));
            CheckBox tick=(CheckBox)l.getChildAt(0);tick.setOnCheckedChangeListener(null);tick.setChecked(c.keep);
            tick.setContentDescription("保留片段 "+(i+1));tick.setOnCheckedChangeListener((v,on)->{pause();doc.remember();c.keep=on;edited("已更新保留片段");});
            ((TextView)l.getChildAt(1)).setText("▶  "+stamp(c.start)+" – "+stamp(c.end));
            ((TextView)l.getChildAt(2)).setText((sources.size()>1?(c.source+1)+" · ":"")+(c.start==c.originalStart&&c.end==c.originalEnd?c.why:"已微调"));
            return l;
        }
    }

    android.media.MediaPlayer player;
    double duration(){return sources.isEmpty()?0:sources.get(doc.source).duration/1e6;}
    void bindTrack(){track.bind(clips,doc.source,duration(),doc.row,doc.time);clock();}
    void clock(){
        track.playhead(doc.time);
        range.setText(stamp(doc.time)+" / "+stamp(duration()));
    }
    void list(){
        adapter.notifyDataSetChanged();
        if(doc.row<0)return;
        View cell=rows.getChildAt(doc.row-rows.getFirstVisiblePosition());
        if(cell==null||cell.getTop()<0||cell.getBottom()>rows.getHeight())rows.setSelection(doc.row);
    }
    void update(){
        int n=0;double sec=0;for(Clip c:clips)if(c.keep){n++;sec+=c.end-c.start;}
        summary.setText("保留 "+n+" 段 · "+stamp(sec));
        enable(action,n>0||job!=null);enable(previewButton,n>0);enable(continuous,n>0);
        enable(undo,!doc.undo.isEmpty());enable(redo,!doc.redo.isEmpty());
        continuous.setText(remix?"重配连播":"连播");
        material.setText(sources.size()>1?"素材 "+(doc.source+1)+"/"+sources.size():"素材");
        list();bindTrack();
    }
    void history(boolean back){
        pause();if((back?doc.undo:doc.redo).isEmpty())return;
        doc.history(back);edited(back?"已撤销":"已重做");
    }
    void edge(boolean left){
        pause();if(doc.row<0){hint("请选择片段后拖动上方刻度定位");return;}
        Clip c=clips.get(doc.row);double t=Math.rint(doc.time*30)/30;
        if(doc.trim(doc.row,left?t:c.start,left?c.end:t,duration()))edited("已调整切点");
        else hint("不能与相邻片段重叠，最短 0.1 秒");
    }
    void edited(String message){invalidateFilm();update();load(false);status.setText(message);}
    void releasePlayer(){
        main.removeCallbacks(pulse);ready=false;player=null;loaded=-1;
        video.stopPlayback();
    }
    void pause(){
        main.removeCallbacks(pulse);playing=chain=false;video.pause();review.setText("播放");
    }
    int next(int from){return doc.next(from);}
    void load(boolean film){
        if(sources.isEmpty()||job!=null||movie!=null)return;
        int which=film?-2:doc.source;
        main.removeCallbacks(pulse);video.pause();clock();
        review.setText(playing?"暂停":"播放");
        if(loaded!=which){
            releasePlayer();loaded=which;
            video.requestLayout();
            video.setVideoURI(film?Uri.fromFile(preview):sources.get(which).uri);
        }else if(ready)position();
    }
    void position(){
        if(!ready)return;
        double t=loaded==-2?doc.offset(doc.row)+doc.time-clips.get(doc.row).start:doc.time;
        player.seekTo(Math.max(0,Math.round(t*1000)),android.media.MediaPlayer.SEEK_CLOSEST);
    }
    void start(){
        if(!started||!playing||!ready)return;
        video.start();review.setText("暂停");main.removeCallbacks(pulse);main.postDelayed(pulse,25);
    }
    void playRow(int i){
        pause();doc.select(i);update();
        if(remix&&clips.get(i).keep&&trimmer==null)playMix(false);
        else{playing=true;load(false);}
    }
    void sequence(){
        if(trimmer!=null||job!=null)return;
        pause();int i=doc.continuation();if(i<0)return;
        double t=doc.time;int src=doc.source;Clip c=clips.get(i);doc.select(i);
        if(src==c.source&&t>=c.start&&t<c.end-.001)doc.time=t;
        update();
        if(remix)playMix(true);else{chain=playing=true;load(false);}
    }
    void toggle(){
        if(playing){pause();return;}
        if(job!=null||sources.isEmpty())return;
        if(trimmer!=null){doc.time=clips.get(doc.row).start;}
        else if(doc.row>=0){
            Clip c=clips.get(doc.row);
            if(doc.time<c.start||doc.time>=c.end-.025)doc.time=c.start;
            if(remix&&c.keep){playMix(false);return;}
        }else if(doc.time>=duration()-.025)doc.time=0;
        playing=true;load(false);
    }
    void playMix(boolean sequence){
        if(preview==null||!preview.exists()){renderPreview(sequence?2:1);return;}
        chain=sequence;playing=true;load(true);
    }
    void advance(){
        if(!playing)return;
        if(chain&&loaded!=-2){
            int i=next(doc.row+1);
            if(i>=0){doc.select(i);update();load(false);return;}
        }
        pause();
        if(doc.row>=0)doc.time=clips.get(doc.row).end;
        else doc.time=duration();
        clock();
    }
    final Runnable pulse=new Runnable(){public void run(){
        if(!playing||!ready)return;
        double position=video.getCurrentPosition()/1000d;
        if(loaded==-2){
            if(chain){
                int i=doc.row;doc.fromFilm(position);
                if(i!=doc.row)update();
            }else{
                Clip c=clips.get(doc.row);
                doc.time=c.start+Math.max(0,position-doc.offset(doc.row));
            }
        }else doc.time=position;
        if(doc.row>=0&&!(loaded==-2&&chain)&&doc.time>=clips.get(doc.row).end-.018){advance();return;}
        clock();main.postDelayed(this,30);
    }};
    boolean append;
    void pick(boolean add){
        if(job!=null||trimmer!=null)return;pause();append=add;
        Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("video/*").addCategory(Intent.CATEGORY_OPENABLE);
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);startActivityForResult(i,12);
    }
    void pickSound(int request){
        startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("audio/*").addCategory(Intent.CATEGORY_OPENABLE),request);
    }
    String display(Uri uri,String fallback){
        try(Cursor r=getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){
            if(r!=null&&r.moveToFirst()&&r.getString(0)!=null)return r.getString(0);
        }catch(Exception ignored){}
        return fallback;
    }
    @Override protected void onActivityResult(int code,int resultCode,Intent data){
        super.onActivityResult(code,resultCode,data);
        if(resultCode!=RESULT_OK||data==null)return;
        Uri u=data.getData();
        if(u!=null&&"content".equals(u.getScheme())){
            if(code==31&&songPick!=null){pendingMusic=u;songPick.setText(musicName(u));return;}
            if(code==32){prefs.receiveSample(u);return;}
            if(code==33){prefs.receiveTree(u);return;}
        }
        if(code!=12)return;
        LinkedHashSet<Uri> list=new LinkedHashSet<>();
        if(data.getClipData()!=null)for(int i=0;i<data.getClipData().getItemCount();i++)list.add(data.getClipData().getItemAt(i).getUri());
        else if(u!=null)list.add(u);
        ArrayList<VideoEngine.Source> all=new ArrayList<>();if(append)all.addAll(sources);
        for(Uri uri:list){
            if(uri==null||!"content".equals(uri.getScheme()))continue;
            boolean has=false;for(VideoEngine.Source s:all)if(s.uri.equals(uri))has=true;if(has)continue;
            all.add(new VideoEngine.Source(uri,display(uri,"录屏 "+(all.size()+1))));
        }
        if(append&&all.size()==sources.size()){status.setText("所选录屏已在列表中");return;}
        if(all.size()>1)queue(all);else if(!all.isEmpty())confirmAnalyze(all,false);
    }
    void queue(ArrayList<VideoEngine.Source> all){
        if(trimmer!=null||job!=null)return;
        pause();LinearLayout p=prefs.page();
        prefs.note(p,"按游玩顺序排列。点已导入的文件名可切换时间轴。移除不会删除原视频。");
        LinearLayout list=box(false);add(p,list,-1,-2,0,6);
        AlertDialog d=prefs.dialog("多段合剪",p).setPositiveButton("应用顺序",null).create();
        Runnable refresh=new Runnable(){public void run(){
            list.removeAllViews();
            for(int i=0;i<all.size();i++){
                VideoEngine.Source s=all.get(i);int at=i;
                LinearLayout line=box(false);add(list,line,-1,-2,0,10);
                TextView name=label((i+1)+"    "+s.name,15,INK,true);add(line,name,-1,-2,0,0);
                int old=sources.indexOf(s);
                if(old>=0)name.setOnClickListener(v->{
                    d.dismiss();doc.source=old;doc.row=-1;doc.time=0;
                    for(int j=0;j<clips.size();j++)if(clips.get(j).source==old){doc.select(j);break;}
                    update();load(false);
                });
                LinearLayout line2=box(true);add(line,line2,-1,41,0,6);
                for(int dir:new int[]{-1,1,0}){
                    Button b=button(dir<0?"上移":dir>0?"下移":"移除",false,v->{
                        if(dir==0)all.remove(at);else Collections.swap(all,at,at+dir);run();
                    });
                    add(line2,b,0,38,1,dir<0?0:5);enable(b,dir==0?all.size()>1:at+dir>=0&&at+dir<all.size());
                }
            }
        }};
        refresh.run();d.show();
        d.getButton(-1).setOnClickListener(v->{
            d.dismiss();if(all.equals(sources))return;
            boolean existing=false;for(VideoEngine.Source s:all)if(sources.contains(s))existing=true;
            confirmAnalyze(all,existing);
        });
    }
    void confirmAnalyze(ArrayList<VideoEngine.Source> all,boolean canKeep){
        if(!doc.changed){analyze(all,false);return;}
        AlertDialog.Builder b=new AlertDialog.Builder(this).setTitle(canKeep?"保留现有调整？":"重新计算片段？")
          .setMessage(canKeep?"可保留原素材的切点和勾选，只分析新素材。":"将替换已有切点和勾选，原视频不受影响。")
          .setNegativeButton("取消",null).setPositiveButton(canKeep?"保留调整":"继续",(d,i)->analyze(all,canKeep));
        if(canKeep)b.setNeutralButton("全部重算",(d,i)->analyze(all,false));b.show();
    }
    void workspace(){
        boolean any=!sources.isEmpty();
        empty.setVisibility(any?View.GONE:View.VISIBLE);edit.setVisibility(any?View.VISIBLE:View.GONE);
        action.setVisibility(any?View.VISIBLE:View.GONE);previewButton.setVisibility(any?View.VISIBLE:View.GONE);
        open.setVisibility(result==null?View.GONE:View.VISIBLE);action.setText("导出 MP4");
        status.setMaxLines(any?2:6);status.setEllipsize(android.text.TextUtils.TruncateAt.END);
    }

    interface Job{Runnable run(VideoEngine engine)throws Exception;}
    void runJob(String text,Job task){
        if(job!=null)return;
        pause();releasePlayer();getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        for(View v:new View[]{choose,options,params})enable(v,false);
        empty.setVisibility(View.VISIBLE);edit.setVisibility(View.GONE);
        jobTitle.setText(text);jobHint.setText("请保持应用在前台，完成后会自动返回");more.setVisibility(View.GONE);
        status.setText(text);progress.setProgress(0);progress.setVisibility(View.VISIBLE);
        action.setText("取消任务");enable(action,true);action.setVisibility(View.VISIBLE);
        previewButton.setVisibility(View.GONE);open.setVisibility(View.GONE);
        VideoEngine engine=job=new VideoEngine(this,(n,msg)->main.post(()->{
            if(job!=null&&!job.cancelled){progress.setProgress(n);status.setText(msg+"  ·  "+n+"%");}
        }));
        worker.submit(()->{
            Runnable resultUI;
            try{resultUI=task.run(engine);}
            catch(Exception e){
                String msg=engine.cancelled?"已取消，原视频未修改":e.getMessage()==null?"无法处理该录屏":e.getMessage();
                resultUI=()->{status.setText(msg);if(!engine.cancelled)new AlertDialog.Builder(this)
                  .setTitle("未完成"+text.replace("正在","")).setMessage(msg).setPositiveButton("知道了",null).show();};
            }
            Runnable done=resultUI;
            main.post(()->{
                if(isDestroyed()||isFinishing()){if(engine.pendingPreview!=null)engine.pendingPreview.delete();return;}
                job=null;getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
                for(View v:new View[]{choose,options,params})enable(v,true);
                more.setVisibility(View.VISIBLE);jobTitle.setText(headline());jobHint.setText(tip());
                progress.setVisibility(View.GONE);done.run();workspace();update();
                if(!sources.isEmpty()&&loaded==-1&&movie==null)load(false);
            });
        });
    }
    final Map<Uri,Integer> deaths=new HashMap<>();
    final Map<Uri,Detector.Point> openings=new HashMap<>();
    void analyze(ArrayList<VideoEngine.Source> all,boolean preserve){
        ScanRules cfg=prefs.rules;
        runJob("正在分析录屏",engine->{
            ArrayDeque<List<Clip>> batches=new ArrayDeque<>();int total=0;
            Map<Uri,Integer> stats=new HashMap<>();
            Map<Uri,Detector.Point> starts=new HashMap<>();
            ArrayList<VideoEngine.Source> scanned=new ArrayList<>(all);
            // Work backwards so only the opening coordinate of the next file
            // survives across scans, even for multi-hour recording sessions.
            Detector.Point next=null;
            for(int i=all.size()-1;i>=0;i--){
                ArrayList<Clip> batch=new ArrayList<>();
                VideoEngine.Source original=all.get(i);
                int old=sources.indexOf(original),n;
                if(preserve&&old>=0){
                    n=deaths.getOrDefault(original.uri,0);
                    next=openings.get(original.uri);
                    for(Clip c:clips)if(c.source==old)batch.add(EditSession.copy(c,i));
                }else{
                    VideoEngine.Source s=new VideoEngine.Source(original.uri,original.name);
                    if(all.size()>1){
                        String hint=s.name+"\n从后往前检查接续，成片按清单顺序排列";
                        main.post(()->{if(job==engine&&!engine.cancelled)jobHint.setText(hint);});
                    }
                    try{
                        Detector d=engine.analyze(s,all.size()-1-i,all.size(),cfg);
                        n=new Planner(d.frames,d.saves,i,cfg).build(i==all.size()-1,batch,next);
                        next=Planner.firstPosition(d.frames);
                    }catch(Exception ex){throw new java.io.IOException("第 "+(i+1)+" 份 · "+s.name+"\n"+(ex.getMessage()==null?"读取失败":ex.getMessage()),ex);}
                    scanned.set(i,s);
                }
                batches.addFirst(batch);starts.put(original.uri,next);
                stats.put(original.uri,n);total+=n;engine.check();
            }
            ArrayList<Clip> out=new ArrayList<>();
            for(List<Clip> batch:batches)out.addAll(batch);
            boolean corrected=false;
            for(VideoEngine.Source s:scanned)if(s.stretched){corrected=true;break;}
            String msg=out.isEmpty()?"未识别到通过片段，可在空白处补入":all.size()+" 份录屏  ·  "+total+" 次死亡  ·  "+
                    (corrected?"已还原 16∶10":"拖动边缘调切点");
            return ()->{
                openings.clear();openings.putAll(starts);
                deaths.clear();deaths.putAll(stats);sources.clear();sources.addAll(scanned);doc.reset(out,preserve);
                track.fit();invalidateFilm();status.setText(msg);
                if(prefs.output.automatic&&doc.next(0)>=0&&!preserve)main.post(()->{if(!isDestroyed())render(false);});
            };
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
        if(loaded==-2){pause();releasePlayer();}
        if(preview!=null)preview.delete();
        preview=null;counts="";markers=Collections.emptyList();result=null;open.setVisibility(View.GONE);
    }
    void render(boolean watch){renderPreview(watch?3:0);}
    // 0 exports, 1 auditions one selected cut, 2 continues from the source playhead,
    // 3 opens the full movie with effect markers and a shortcut to save.
    void renderPreview(int mode){
        if(job!=null||trimmer!=null||movie!=null)return;
        pause();ArrayList<Clip> selected=new ArrayList<>();for(Clip c:clips)if(c.keep)selected.add(c);
        if(selected.isEmpty()){status.setText("请先勾选要保留的片段");return;}
        if(mode==3&&preview!=null&&preview.exists()){playFilm();return;}
        Mixer.Options cfg=remix?new Mixer.Options(music,jump,save,bgm,loop):null;
        java.io.File cached=preview;
        OutputProfile profile=prefs.output;
        runJob(mode==0?"正在导出":"正在准备预览",engine->{
            profile.apply(engine);
            boolean reuse=cached!=null&&cached.exists();
            java.io.File file=reuse?cached:engine.render(sources,selected,mute,1280,cfg);
            if(mode!=0){
                if(engine.cancelled){if(!reuse)file.delete();engine.check();}
                engine.pendingPreview=file;
                return ()->{
                    preview=file;counts=engine.mixCounts;markers=engine.markers;
                    status.setText(counts.isEmpty()?"成片预览已就绪":counts);
                    if(started){if(mode==3)playFilm();else playMix(mode==2);}
                };
            }
            try{
                String name=profile.name(sources.get(0).name,sources.size()>1);
                Uri uri=engine.publish(file,profile.tree,name);
                return ()->{result=uri;status.setText("已保存  ·  "+profile.folder());if(profile.reveal&&started)reveal();};
            }finally{if(!reuse)file.delete();}
        });
    }
    void playFilm(){
        if(isDestroyed()||isFinishing()||preview==null||job!=null||movie!=null)return;
        pause();releasePlayer();
        double where=doc.filmTime();
        VideoView v=new VideoView(this);movie=v;
        LinearLayout p=prefs.page();
        FrameLayout holder=new FrameLayout(this);holder.setBackgroundColor(0xff0d1922);
        holder.addView(v,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        add(p,holder,-1,Math.min(218,getResources().getConfiguration().screenWidthDp/2),0,6);
        SeekBar s=new SeekBar(this);s.setContentDescription("成片播放位置");add(p,s,-1,39,0,5);
        LinearLayout tools=box(true);add(p,tools,-1,40,0,3);
        TextView now=label("",13,INK,true);add(tools,now,0,-1,1,0);
        Button play=button("暂停",true,q->{if(v.isPlaying())v.pause();else v.start();});add(tools,play,-2,38,0,5);
        add(tools,button("从头",false,q->{v.seekTo(0);v.start();}),-2,38,0,5);
        v.setOnClickListener(q->play.performClick());
        android.media.MediaPlayer[] filmPlayer={null};
        java.util.function.IntConsumer jumpTo=ms->{
            if(filmPlayer[0]!=null)filmPlayer[0].seekTo(ms,android.media.MediaPlayer.SEEK_CLOSEST);
        };
        if(!markers.isEmpty()){
            prefs.note(p,counts+"  ·  点标记从音效前 0.35 秒回放");
            ListView stamps=new ListView(this);
            List<Effects.Cue> events=markers;
            stamps.setAdapter(new BaseAdapter(){
                public int getCount(){return events.size();}
                public Object getItem(int i){return events.get(i);}
                public long getItemId(int i){return i;}
                public View getView(int i,View recycled,ViewGroup parent){
                    Effects.Cue cue=events.get(i);
                    TextView line=recycled==null?label("",14,INK,false):(TextView)recycled;
                    line.setMinHeight(dp(41));line.setTextColor(cue.kind==Effects.SAVE?GREEN:INK);
                    line.setText("▶   "+exact(cue.frame/48000d)+"     "+new String[]{"跳跃","IW 跳","二段跳","蹬墙跳","存档"}[cue.kind]);return line;
                }
            });
            stamps.setOnItemClickListener((parent,view,i,id)->{
                jumpTo.accept((int)Math.max(0,events.get(i).frame/48-350));v.start();
            });
            add(p,stamps,-1,getResources().getConfiguration().screenHeightDp<680?76:128,0,5);
        }
        final boolean[] saveMovie={false};
        AlertDialog d=new AlertDialog.Builder(this).setTitle(remix?"重配音预览":"成片预览").setView(p)
          .setNegativeButton("返回剪辑",null).setPositiveButton("保存成片",(q,w)->saveMovie[0]=true).create();
        final boolean[] prepared={false};
        Runnable refresh=new Runnable(){public void run(){
            if(movie!=v||!prepared[0])return;
            if(!s.isPressed())s.setProgress(v.getCurrentPosition());
            now.setText(stamp(s.getProgress()/1000d)+" / "+stamp(s.getMax()/1000d));
            play.setText(v.isPlaying()?"暂停":"播放");main.postDelayed(this,100);
        }};
        s.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar b){}
            public void onStopTrackingTouch(SeekBar b){}
            public void onProgressChanged(SeekBar b,int val,boolean user){if(user)jumpTo.accept(val);}
        });
        d.setOnDismissListener(q->{
            main.removeCallbacks(refresh);
            // VideoView may already have detached its surface when the dialog closes.
            if(prepared[0]&&!clips.isEmpty())doc.fromFilm(s.getProgress()/1000d);
            v.stopPlayback();movie=null;
            if(!isDestroyed()&&!isFinishing()){update();if(saveMovie[0])render(false);else load(false);}
        });
        d.show();
        v.setOnErrorListener((mp,x,y)->{d.dismiss();status.setText("预览失败，请尝试省电导出");invalidateFilm();return true;});
        v.setOnPreparedListener(mp->{
            if(movie!=v)return;
            prepared[0]=true;filmPlayer[0]=mp;s.setMax(mp.getDuration());
            mp.seekTo(Math.round(where*1000),android.media.MediaPlayer.SEEK_CLOSEST);
            if(started)v.start();refresh.run();
        });
        v.setVideoPath(preview.getAbsolutePath());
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
            soundButton.setText("声音 · "+soundMode());invalidateFilm();update();releasePlayer();load(false);
            status.setText("已应用"+soundMode()+"  ·  点「预览成片」检查音画");
            dlg.dismiss();if(v==dlg.getButton(-3))render(true);
        };
        dlg.getButton(-1).setOnClickListener(apply);
        if(!clips.isEmpty())dlg.getButton(-3).setOnClickListener(apply);
    }
    Trim trimmer;
    String exact(double time){
        long t=Math.round(time*1000);
        return String.format(Locale.ROOT,"%02d:%02d.%03d",t/60000,t/1000%60,t%1000);
    }
    void trim(){
        if(doc.row<0){hint("请先选择片段");return;}if(job!=null||trimmer!=null)return;
        pause();
        trimmer=new Trim();trimmer.show();
    }
    final class Trim{
        final Clip clip=clips.get(doc.row);
        final double oldStart=clip.start,oldEnd=clip.end;
        final int lower,upper;
        final LinearLayout pane=box(false);
        final TextView[] labels=new TextView[2];
        final SeekBar[] sliders=new SeekBar[2];
        final ScrollView scroll=new ScrollView(MainActivity.this);
        int left,right;
        Trim(){
            int i=doc.row;
            lower=i>0&&clips.get(i-1).source==clip.source?(int)Math.ceil(clips.get(i-1).end*30-1e-6):0;
            upper=i+1<clips.size()&&clips.get(i+1).source==clip.source?(int)Math.floor(clips.get(i+1).start*30+1e-6)
              :(int)Math.floor(sources.get(clip.source).duration*30/1e6+.0001);
            left=Math.max(lower,Math.min(upper-3,ticks(clip.start)));right=Math.min(upper,Math.max(left+3,ticks(clip.end)));
        }
        int ticks(double t){return (int)Math.round(t*30);}
        void show(){
            if(upper-lower<3){trimmer=null;status.setText("片段可调整范围不足");return;}
            choose.setEnabled(false);options.setEnabled(false);params.setEnabled(false);enable(continuous,false);enable(material,false);track.setVisibility(View.GONE);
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
            doc.time=time/30d;load(false);
            status.setText("每格 1/30 秒  ·  最少 3 格  ·  播放检查本段原声");
        }
        void finish(boolean apply){
            pause();trimmer=null;edit.removeView(scroll);
            for(View v:new View[]{title,rows,controls,tools})v.setVisibility(View.VISIBLE);
            choose.setEnabled(true);options.setEnabled(true);params.setEnabled(true);enable(material,true);track.setVisibility(View.VISIBLE);
            clip.start=oldStart;clip.end=oldEnd;
            if(apply){apply=doc.trim(doc.row,left/30d,right/30d,duration());if(apply)invalidateFilm();else hint("请检查切点是否超出边界");}
            doc.select(doc.row);update();load(false);
            status.setText(apply?"已调整  "+exact(clip.start)+" – "+exact(clip.end)+(clip.keep?"":"  ·  此段未勾选"):"已撤销本次调整");
        }
    }
    @Override public void onBackPressed(){
        if(trimmer!=null){trimmer.finish(false);return;}
        if(job!=null){job.cancelled=true;return;}
        super.onBackPressed();
    }
    @Override protected void onPause(){updates.pause();pause();if(movie!=null)movie.pause();stopDemo();started=false;super.onPause();}
    @Override protected void onStop(){releasePlayer();super.onStop();}
    @Override protected void onStart(){super.onStart();started=true;if(job==null&&!sources.isEmpty()&&movie==null&&!ready)load(false);}
    @Override protected void onResume(){super.onResume();started=true;updates.resume();}
    @Override protected void onDestroy(){updates.close();if(job!=null)job.cancelled=true;worker.shutdownNow();main.removeCallbacksAndMessages(null);video.stopPlayback();if(movie!=null)movie.stopPlayback();if(preview!=null)preview.delete();super.onDestroy();}
}
