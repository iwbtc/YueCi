package cn.yueci.editor;

import android.content.*;
import android.database.Cursor;
import android.media.*;
import android.net.Uri;
import android.os.Environment;
import android.provider.MediaStore;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import java.io.*;
import java.nio.*;
import java.util.*;
import java.util.concurrent.CancellationException;
import static android.media.MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible;

final class VideoEngine {
    interface Progress {void update(int percent,String message);}
    final Context context; final Progress progress;
    volatile boolean cancelled;
    int height=800,fps=30,quality=1,audioKbps=192;
    List<Effects.Cue> markers=Collections.emptyList();
    VideoEngine(Context c,Progress p){context=c.getApplicationContext();progress=p;}
    void check(){if(cancelled || Thread.currentThread().isInterrupted())throw new CancellationException();}
    static int number(MediaFormat f,String key,int fallback){
        if(!f.containsKey(key))return fallback;
        try{return f.getInteger(key);}
        catch(ClassCastException ex){return Math.round(f.getFloat(key));}
    }
    static double frameRate(MediaFormat f){
        if(!f.containsKey(MediaFormat.KEY_FRAME_RATE))return 30;
        double hz;
        try{hz=f.getInteger(MediaFormat.KEY_FRAME_RATE);}
        catch(ClassCastException ex){hz=f.getFloat(MediaFormat.KEY_FRAME_RATE);}
        return hz>0&&Double.isFinite(hz)?hz:30;
    }
    static int track(MediaExtractor e,String prefix){
        for(int i=0;i<e.getTrackCount();i++)if(e.getTrackFormat(i).getString("mime").startsWith(prefix))return i;
        return -1;
    }
    static final class Source {
        final Uri uri; final String name; MediaFormat video,audio; long duration;
        boolean stretched;
        Source(Uri u,String n){uri=u;name=n;}
    }
    MediaExtractor open(Source s)throws IOException{
        MediaExtractor e=new MediaExtractor();
        try{e.setDataSource(context,s.uri,null);return e;}
        catch(Exception err){e.release();throw new IOException("无法读取「"+s.name+"」，请先将视频保存到手机。",err);}
    }
    void inspect(Source s)throws IOException{
        MediaExtractor e=open(s);
        try{
            int v=track(e,"video/"),a=track(e,"audio/");
            if(v<0)throw new IOException("没有找到视频轨道");
            s.video=e.getTrackFormat(v);s.duration=s.video.getLong("durationUs");s.audio=a<0?null:e.getTrackFormat(a);
            if(s.duration<=0 || s.duration>86400_000000L)throw new IOException("视频时长无效或超过 24 小时");
            if(number(s.video,"rotation-degrees",0)!=0)throw new IOException("请先将带旋转标记的录屏转成横屏视频");
        }finally{e.release();}
    }
    interface Output { void frame(MediaCodec codec,int index,MediaCodec.BufferInfo b,MediaFormat f)throws Exception; }
    void decode(Source source,boolean video,long start,long end,Output output)throws Exception{
        MediaExtractor e=open(source);MediaCodec codec=null;
        try{
            int ti=track(e,video?"video/":"audio/");
            if(ti<0)throw new IOException("缺少所需音视频轨道");
            MediaFormat fmt=e.getTrackFormat(ti);
            e.selectTrack(ti);if(start>0)e.seekTo(start,MediaExtractor.SEEK_TO_PREVIOUS_SYNC);
            codec=MediaCodec.createDecoderByType(fmt.getString("mime"));
            if(video)fmt.setInteger(MediaFormat.KEY_COLOR_FORMAT,COLOR_FormatYUV420Flexible);
            codec.configure(fmt,null,null,0);codec.start();
            boolean eos=false;MediaCodec.BufferInfo b=new MediaCodec.BufferInfo();MediaFormat out=fmt;
            long last=System.nanoTime();
            while(true){
                check();
                if(!eos){
                    int in=codec.dequeueInputBuffer(3000);
                    if(in>=0){
                        long pts=e.getSampleTime();
                        // AAC priming packets can have negative timestamps. Only a missing track means EOF.
                        if(e.getSampleTrackIndex()<0 || pts>end+500000){
                            codec.queueInputBuffer(in,0,0,0,MediaCodec.BUFFER_FLAG_END_OF_STREAM);eos=true;
                        }else{
                            int size=e.readSampleData(codec.getInputBuffer(in),0);
                            if(size<0)throw new IOException("读帧失败");
                            codec.queueInputBuffer(in,0,size,pts,0);e.advance();
                        }
                    }
                }
                int idx=codec.dequeueOutputBuffer(b,5000);
                if(idx==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED)out=codec.getOutputFormat();
                if(idx>=0){
                    boolean done=(b.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0;
                    try{
                        if(b.size>0 && b.presentationTimeUs>=end)done=true;
                        else if(b.size>0&&b.presentationTimeUs>=start)output.frame(codec,idx,b,out);
                    }finally{codec.releaseOutputBuffer(idx,false);}
                    if(done)break;
                    last=System.nanoTime();
                }else if(System.nanoTime()-last>20_000_000_000L)throw new IOException("手机解码器长时间无响应，请尝试其他录屏");
            }
        }finally{if(codec!=null)codec.release();e.release();}
    }
    // Match the desktop fps filter: the last input rounded to each 30 Hz
    // slot wins. On a stable high-rate stream, avoid mapping earlier images.
    static int sampleTick(long pts){
        return (int)(((pts+1)*Detector.HZ+500000L)/1000000L);
    }
    static boolean skipEarly(long pts,long interval,long previousInterval,long end){
        return interval>0&&interval<=20200&&Math.abs(interval-previousInterval)<=2
                &&pts+interval<end&&sampleTick(pts+interval)==sampleTick(pts);
    }
    Detector analyze(Source s,int index,int total)throws Exception{
        return analyze(s,index,total,new ScanRules());
    }
    Detector analyze(Source s,int index,int total,ScanRules rules)throws Exception{
        check();inspect(s);
        Detector d=new Detector(context);
        int ticks=(int)Math.round(s.duration*Detector.HZ/1e6);
        d.totalTicks=ticks;
        ScanStore store=ScanStore.open(context,s,ticks,rules);
        String sequence="  "+(index+1)+" / "+total;
        if(store!=null&&store.load(d,false)){
            progress.update((index*100+85)/total,"复用本地画面识别结果"+sequence);
        }else{
            String status=(rules.fast?"快速识别画面":"识别画面")+sequence;
            long[] last={-1,-1,-1};
            boolean highRate=rules.fast&&number(s.video,MediaFormat.KEY_FRAME_RATE,0)>=50;
            decode(s,true,0,s.duration,(c,i,b,f)->{
                long pts=b.presentationTimeUs;
                int tick=sampleTick(pts);
                long interval=last[1]<0?-1:pts-last[1],previousInterval=last[2];
                last[1]=pts;last[2]=interval;
                if(tick>=ticks||tick<d.frames.size()-1)return;
                if(highRate&&skipEarly(pts,interval,previousInterval,s.duration))return;
                try(Image img=c.getOutputImage(i)){
                    if(img==null)throw new IOException("设备解码器不支持读取画面");
                    d.frame(img,tick,rules.layout);
                }
                long value=pts*85/s.duration;
                if(last[0]!=value){progress.update((int)((index*100+value)/total),status);last[0]=value;}
            });
            d.validate(ticks);
            check();
            if(store!=null&&store.unchanged(context,s))store.store(d,false);
        }
        s.stretched=d.stretched;
        check();
        if(rules.useAudio&&s.audio!=null&&(store==null||!store.load(d,true))){
            progress.update((index*100+85)/total,"匹配存档音"+sequence);
            SoundMatch matcher=new SoundMatch(context,d.hits,rules.effect);
            try{
                int[] last={-1};
                decode(s,false,0,s.duration,(c,i,b,f)->{
                    ByteBuffer buf=c.getOutputBuffer(i);
                    if(buf==null)throw new IOException("设备无法读取音频");
                    buf.position(b.offset);buf.limit(b.offset+b.size);
                    matcher.push(buf,b.presentationTimeUs,f.getInteger("sample-rate"),f.getInteger("channel-count"),number(f,"pcm-encoding",2)==4);
                    int value=85+(int)(b.presentationTimeUs*14/s.duration);
                    if(last[0]!=value){progress.update((index*100+value)/total,"匹配存档音"+sequence);last[0]=value;}
                });
                check();
                if(store!=null&&store.unchanged(context,s))store.store(d,true);
            }catch(CancellationException ex){throw ex;}
            catch(Exception ex){
                check();
                if(rules.effect!=null||!rules.useCoords)throw new IOException("无法读取录屏音频以匹配存档音。",ex);
                android.util.Log.w("YueCi","Audio scan unavailable",ex);d.hits.clear();
            }
        }
        check();
        d.selectSaves(rules);
        progress.update((index*100+99)/total,"正在选取成功片段"+sequence);
        return d;
    }
    static boolean canCopyAudio(List<Source> sources,List<Clip> clips){
        MediaFormat fmt=null;
        for(Clip cut:clips){
            MediaFormat f=sources.get(cut.source).audio;if(f==null)continue;
            if(!"audio/mp4a-latm".equals(f.getString("mime")))return false;
            if(f.getByteBuffer("csd-0")==null)return false;
            if(fmt!=null&&(!fmt.getByteBuffer("csd-0").equals(f.getByteBuffer("csd-0"))))return false;
            fmt=f;
        }return true;
    }
    final class Writer implements AutoCloseable{
        MediaMuxer mux;MediaCodec enc;MediaExtractor bus;
        int video=-1,audio=-1,w,h;
        double rate;boolean originalTiming,loaded;
        final MediaCodec.BufferInfo b=new MediaCodec.BufferInfo();
        final ByteBuffer audioBuf=ByteBuffer.allocateDirect(64*1024);
        final MediaCodec.BufferInfo ab=new MediaCodec.BufferInfo();
        long videoPts=-1,audioPts=-1,nextFrame,duration;
        int base,reported=-1;
        String message;
        FrameBuffer frame;
        void init(File path,Source first,Source sound,boolean single,long length)throws Exception{
            duration=length;
            base=sound==null?0:24;
            rate=fps>0?fps:frameRate(first.video);
            originalTiming=single&&fps==0;
            mux=new MediaMuxer(path.getPath(),MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            if(sound!=null){
                bus=open(sound);
                int idx=track(bus,"audio/");
                if(idx<0)throw new IOException("未能写入音轨");
                bus.selectTrack(idx);
                audio=mux.addTrack(bus.getTrackFormat(idx));
            }
            int sw=first.video.getInteger("width"),sh=first.video.getInteger("height");
            sh=ExportPlan.displayHeight(sw,sh,first.stretched);
            Exception failure=null;
            // Try system encoders in platform preference order. For each, align
            // only as required by the codec (1080p must not always become 1072p).
            for(MediaCodecInfo info:new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos()){
                check();
                if(!info.isEncoder()||!Arrays.asList(info.getSupportedTypes()).contains("video/avc"))continue;
                MediaCodec trial=null;
                try{
                    MediaCodecInfo.CodecCapabilities caps=info.getCapabilitiesForType("video/avc");
                    boolean yuv=false;
                    for(int color:caps.colorFormats)if(color==COLOR_FormatYUV420Flexible)yuv=true;
                    if(!yuv)continue;
                    MediaCodecInfo.VideoCapabilities vc=caps.getVideoCapabilities();
                    int[] size=ExportPlan.size(sw,sh,height,vc.getWidthAlignment(),vc.getHeightAlignment());
                    w=size[0];h=size[1];
                    if(!vc.areSizeAndRateSupported(w,h,rate))continue;
                    MediaFormat format=MediaFormat.createVideoFormat("video/avc",w,h);
                    format.setInteger(MediaFormat.KEY_COLOR_FORMAT,COLOR_FormatYUV420Flexible);
                    format.setInteger(MediaFormat.KEY_BIT_RATE,vc.getBitrateRange().clamp(ExportPlan.bitrate(w,h,rate,quality)));
                    format.setInteger(MediaFormat.KEY_FRAME_RATE,Math.max(1,(int)Math.round(rate)));
                    format.setInteger(MediaFormat.KEY_I_FRAME_INTERVAL,1);
                    trial=MediaCodec.createByCodecName(info.getName());
                    trial.configure(format,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);
                    trial.start();
                    enc=trial;break;
                }catch(IOException|RuntimeException ex){
                    if(trial!=null)trial.release();
                    failure=ex;
                }
            }
            if(enc==null)throw new IOException("设备不支持所选 H.264 导出规格，请降低分辨率或帧率。",failure);
            frame=new FrameBuffer(w,h);
        }
        void drain(boolean finish)throws IOException{
            long last=System.nanoTime();
            while(true){
                check();int i=enc.dequeueOutputBuffer(b,finish?10000:0);
                if(i==MediaCodec.INFO_TRY_AGAIN_LATER){
                    if(!finish)return;
                    if(System.nanoTime()-last>15_000_000_000L)throw new IOException("编码器超时");
                }else if(i==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED){
                    video=mux.addTrack(enc.getOutputFormat());mux.start();
                }else if(i>=0){
                    try{
                        if(b.size>0&&(b.flags&MediaCodec.BUFFER_FLAG_CODEC_CONFIG)==0){
                            mux.writeSampleData(video,enc.getOutputBuffer(i),b);
                            soundUntil(Math.min(duration,b.presentationTimeUs+200000));
                        }
                    }finally{enc.releaseOutputBuffer(i,false);}
                    last=System.nanoTime();
                    if((b.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0)return;
                }
            }
        }
        int input()throws IOException{
            long start=System.nanoTime();
            while(true){drain(false);int i=enc.dequeueInputBuffer(5000);if(i>=0)return i;
                if(System.nanoTime()-start>15_000_000_000L)throw new IOException("编码器输入超时");}
        }
        void emit(long pts)throws IOException{
            int in=input();
            try(Image out=enc.getInputImage(in)){frame.write(out);}
            enc.queueInputBuffer(in,0,frame.packed.length,pts,0);
            videoPts=pts;
            int percent=base+(int)(pts*(91-base)/duration);
            if(percent>reported){
                reported=percent;progress.update(percent,message);
            }
        }
        void fill(long until)throws IOException{
            while(nextFrame<until){
                emit(ExportPlan.time(nextFrame,rate));
                nextFrame++;
            }
        }
        void append(Source source,Clip cut,long offset)throws Exception{
            long start=Math.round(cut.start*1e6),end=Math.round(cut.end*1e6);
            long stop=Math.max(1,ExportPlan.frame(offset+end-start,rate));
            if(!originalTiming&&nextFrame>=stop)return;
            loaded=false;
            // Keep one frame until the next timestamp is known. Snap each cut
            // to the shared output clock so even 24 -> 60 fps duplicates correctly.
            decode(source,true,Math.max(0,start-1000),end-1000,(codec,i,info,fmt)->{
                long pts=offset+Math.max(0,info.presentationTimeUs-start);
                if(originalTiming){
                    if(!loaded)pts=offset;
                    if(pts<=videoPts)return;
                }else if(loaded){
                    // Compensate for extractor timestamps floored to microseconds.
                    fill(Math.min(stop,ExportPlan.frame(pts+2,rate)));
                    if(nextFrame>=stop)return;
                }
                try(Image src=codec.getOutputImage(i)){frame.read(src,source.stretched);}
                loaded=true;
                if(originalTiming)emit(pts);
            });
            if(!loaded)throw new IOException("片段没有可导出的画面，请检查切点");
            if(!originalTiming)fill(stop);
        }
        void soundUntil(long limit)throws IOException{
            if(bus==null)return;
            while(bus.getSampleTrackIndex()>=0&&bus.getSampleTime()<limit){
                check();
                long pts=bus.getSampleTime();
                if(pts>audioPts){
                    audioBuf.clear();
                    int size=bus.readSampleData(audioBuf,0);
                    if(size<0)throw new IOException("无法读取合成音轨");
                    ab.set(0,size,pts,0);
                    mux.writeSampleData(audio,audioBuf,ab);
                    audioPts=pts;
                }
                bus.advance();
            }
        }
        void finish()throws IOException{
            enc.queueInputBuffer(input(),0,0,duration,MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            drain(true);
            if(video<0||videoPts<0)throw new IOException("没有可用的编码画面");
            soundUntil(duration);
            if(audio>=0&&audioPts<0)throw new IOException("音轨编码失败，请检查视频格式");
            // MP4's final sample normally inherits the previous sample duration.
            // Explicit end times retain short tails and paused VFR recordings.
            ab.set(0,0,duration,MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            audioBuf.clear();
            mux.writeSampleData(video,audioBuf,ab);
            if(audio>=0)mux.writeSampleData(audio,audioBuf,ab);
            mux.stop();
        }
        public void close(){
            try{if(enc!=null)enc.release();}
            finally{try{if(bus!=null)bus.release();}finally{if(mux!=null)mux.release();}}
        }
    }
    File pendingPreview;
    String mixCounts="";
    File render(List<Source> sources,List<Clip> clips,boolean mute,int width,Mixer.Options remix)throws Exception{
        check();
        if(clips.isEmpty())throw new IOException("请先勾选要导出的片段");
        markers=Collections.emptyList();mixCounts="";
        Source first=sources.get(clips.get(0).source);
        boolean original=false,single=true;
        long length=0;
        for(Clip cut:clips){
            Source s=sources.get(cut.source);
            if(s!=first)single=false;
            if(!mute&&s.audio!=null)original=true;
            if(!Double.isFinite(cut.start)||!Double.isFinite(cut.end)||cut.start<0||Mixer.length(cut)<=0)
                throw new IOException("片段切点无效");
            length+=Mixer.length(cut);
        }
        File tmp=File.createTempFile("yueci-", ".mp4",context.getCacheDir());
        File bus=null;
        boolean ready=false;
        try{
            Source mixed=null;
            if(remix!=null||original){
                Mixer mixer=new Mixer(this,remix);
                bus=File.createTempFile("yueci-", ".m4a",context.getCacheDir());
                if(remix!=null){
                    mixer.detect(sources,clips);
                    mixer.write(bus);
                    mixCounts=mixer.counts();
                    markers=Collections.unmodifiableList(new ArrayList<>(mixer.events));
                }else mixer.original(bus,sources,clips);
                mixed=new Source(Uri.fromFile(bus),"成片音轨");
            }
            try(Writer w=new Writer()){
                w.init(tmp,first,mixed,single,length);
                long offset=0;int n=0;
                for(Clip c:clips){
                    check();
                    w.message="合成画面  "+(++n)+" / "+clips.size();
                    w.reported=-1;
                    w.append(sources.get(c.source),c,offset);
                    offset+=Mixer.length(c);
                }
                progress.update(92,"封装 MP4");
                w.finish();
            }
            check();
            progress.update(95,"检查成片");
            verify(tmp,length,mixed!=null);
            check();ready=true;return tmp;
        }finally{if(bus!=null)bus.delete();if(!ready)tmp.delete();}
    }
    void verify(File tmp,long duration,boolean withAudio)throws IOException{
        MediaExtractor e=open(new Source(Uri.fromFile(tmp),"成片"));
        try{
            int video=track(e,"video/"),audio=track(e,"audio/");
            if(video<0||(audio>=0)!=withAudio)throw new IOException("成片缺少音视频轨道，请尝试其他导出规格");
            for(int idx:new int[]{video,audio}){
                if(idx<0)continue;
                MediaFormat f=e.getTrackFormat(idx);
                if(f.containsKey(MediaFormat.KEY_DURATION)){
                    long actual=f.getLong(MediaFormat.KEY_DURATION);
                    if(actual<=0||Math.abs(actual-duration)>1_000_000L)
                        throw new IOException("成片时长与剪辑列表不一致，请尝试其他导出规格");
                }
            }
        }finally{e.release();}
    }
    Uri publish(File tmp)throws Exception{
        return publish(tmp,null,"越刺_"+System.currentTimeMillis()+".mp4");
    }
    Uri publish(File tmp,Uri tree,String name)throws Exception{
        check();
        if(!tmp.isFile()||tmp.length()==0)throw new IOException("成片文件为空，请重新导出");
        if(name==null||name.length()<=4||!name.toLowerCase(Locale.ROOT).endsWith(".mp4")||
                name.indexOf('/')>=0||name.indexOf('\\')>=0||name.indexOf('\0')>=0)
            throw new IOException("请检查成片文件名");
        progress.update(97,tree==null?"保存到相册":"保存到指定目录");
        ContentResolver cr=context.getContentResolver();
        Uri collection=MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
        String folder=Environment.DIRECTORY_MOVIES+"/越刺/";
        String parent=tree==null?null:DocumentsContract.getTreeDocumentId(tree);
        Set<String> names=new TreeSet<>(String.CASE_INSENSITIVE_ORDER);
        Set<String> ids=new HashSet<>();
        try(Cursor rows=tree==null?
                cr.query(collection,new String[]{MediaStore.Video.Media.DISPLAY_NAME,MediaStore.Video.Media._ID},
                    MediaStore.Video.Media.RELATIVE_PATH+"=?",new String[]{folder},null):
                cr.query(DocumentsContract.buildChildDocumentsUriUsingTree(tree,parent),
                    new String[]{Document.COLUMN_DISPLAY_NAME,Document.COLUMN_DOCUMENT_ID},null,null,null)){
            if(rows==null)throw new IOException("无法访问导出目录，请重新选择");
            while(rows.moveToNext()){
                check();
                if(!rows.isNull(0))names.add(rows.getString(0));
                ids.add(rows.getString(1));
            }
        }
        check();
        String target=ExportPlan.uniqueName(name,names);
        ContentValues v=new ContentValues();
        Uri uri;
        if(tree==null){
            v.put(MediaStore.Video.Media.DISPLAY_NAME,target);
            v.put(MediaStore.Video.Media.MIME_TYPE,"video/mp4");
            v.put(MediaStore.Video.Media.RELATIVE_PATH,folder);
            v.put(MediaStore.Video.Media.IS_PENDING,1);
            uri=cr.insert(collection,v);
        }else{
            Uri dir=DocumentsContract.buildDocumentUriUsingTree(tree,parent);
            uri=DocumentsContract.createDocument(cr,dir,"video/mp4",target);
        }
        if(uri==null)throw new IOException("无法创建文件，请检查剩余空间和目录权限");
        // Only write or clean up the newly allocated document, never an old
        // document accidentally returned by a provider on a name collision.
        String id=tree==null?uri.getLastPathSegment():DocumentsContract.getDocumentId(uri);
        if(id==null||id.equals(parent)||ids.contains(id))throw new IOException("目录返回了已有文件，请更换文件名");
        try{
            try(OutputStream out=cr.openOutputStream(uri,"w");InputStream in=new FileInputStream(tmp)){
                if(out==null)throw new IOException("无法写入导出目录");
                byte[] buf=new byte[262144];int n;
                while((n=in.read(buf))!=-1){check();out.write(buf,0,n);}
                out.flush();
            }
            check();
            if(tree==null){
                v.clear();v.put(MediaStore.Video.Media.IS_PENDING,0);
                if(cr.update(uri,v,null,null)<=0)throw new IOException("未能写入相册");
            }
            return uri;
        }catch(Exception ex){
            try{
                if(tree==null)cr.delete(uri,null,null);
                else DocumentsContract.deleteDocument(cr,uri);
            }catch(Exception cleanup){ex.addSuppressed(cleanup);}
            throw ex;
        }
    }
}
