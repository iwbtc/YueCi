package cn.yueci.editor;

import android.content.*;
import android.graphics.Rect;
import android.media.*;
import android.net.Uri;
import android.os.Environment;
import android.provider.MediaStore;
import java.io.*;
import java.nio.*;
import java.util.*;
import java.util.concurrent.CancellationException;
import static android.media.MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible;

final class VideoEngine {
    interface Progress {void update(int percent,String message);}
    final Context context; final Progress progress;
    volatile boolean cancelled;
    VideoEngine(Context c,Progress p){context=c.getApplicationContext();progress=p;}
    void check(){if(cancelled || Thread.currentThread().isInterrupted())throw new CancellationException();}
    static int number(MediaFormat f,String key,int fallback){return f.containsKey(key)?f.getInteger(key):fallback;}
    static int track(MediaExtractor e,String prefix){
        for(int i=0;i<e.getTrackCount();i++)if(e.getTrackFormat(i).getString("mime").startsWith(prefix))return i;
        return -1;
    }
    static final class Source {
        final Uri uri; final String name; MediaFormat video,audio; long duration;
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
    Detector analyze(Source s,int index,int total)throws Exception{
        inspect(s);
        Detector d=new Detector(context);
        String status="识别画面  "+(index+1)+" / "+total;
        long[] last={-1};
        final boolean sixty=number(s.video,MediaFormat.KEY_FRAME_RATE,0)==60;
        decode(s,true,0,s.duration,(c,i,b,f)->{
            // For exact 60 Hz, only the frame on the 30 Hz grid survives the fps filter.
            if(sixty&&Math.abs(b.presentationTimeUs*30%1000000-500000)<=30)return;
            if(Math.round((b.presentationTimeUs+1)*Detector.HZ/1e6)<d.frames.size()-1)return;
            try(Image img=c.getOutputImage(i)){
                if(img==null)throw new IOException("设备解码器不支持读取画面");
                d.frame(img,b.presentationTimeUs+1);
            }
            long value=b.presentationTimeUs*85/s.duration;
            if(last[0]!=value){progress.update((int)((index*100+value)/total),status);last[0]=value;}
        });
        // The final half-tick of a 60 fps file can round up to the exact end time.
        int ticks=(int)Math.round(s.duration*Detector.HZ/1e6);
        while(d.frames.size()>ticks)d.frames.remove(d.frames.size()-1);
        if(d.confidence<Math.min(12,d.frames.size()*.35) || d.confidence<4)
            throw new IOException("没有识别到死亡计数和坐标。请使用左上角显示这些信息的横屏录屏。");
        if(s.audio!=null){
            progress.update((index*100+85)/total,"匹配存档音  "+(index+1)+" / "+total);
            SoundMatch matcher=new SoundMatch(context,d.saves);
            try{
                decode(s,false,0,s.duration,(c,i,b,f)->{
                    ByteBuffer buf=c.getOutputBuffer(i);buf.position(b.offset);buf.limit(b.offset+b.size);
                    matcher.push(buf,b.presentationTimeUs,f.getInteger("sample-rate"),f.getInteger("channel-count"),number(f,"pcm-encoding",2)==4);
                });
            }catch(CancellationException ex){throw ex;}
            catch(Exception ex){android.util.Log.w("YueCi","Audio scan unavailable",ex);d.saves.clear();}
        }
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
    // Copy a cropped 4:2:0 image respecting separate planes and interleaved chroma layouts.
    static void copy(Image input,Image output,byte[] row,byte[] dest,int[] index){
        Rect bounds=input.getCropRect();
        int sw=bounds.width(),sh=bounds.height(),dw=output.getWidth(),dh=output.getHeight();
        double scale=Math.min(dw/(double)sw,dh/(double)sh);
        int width=Math.max(2,(int)Math.round(sw*scale/2)*2),height=Math.max(2,(int)Math.round(sh*scale/2)*2);
        Image.Plane[] from=input.getPlanes(),to=output.getPlanes();
        for(int p=0;p<3;p++){
            int sub=p==0?1:2;
            Image.Plane a=from[p],b=to[p];ByteBuffer src=a.getBuffer(),dst=b.getBuffer();
            int u=a.getPixelStride(),v=b.getPixelStride(),base=src.position()+bounds.top/sub*a.getRowStride()+bounds.left/sub*u;
            int target=dst.position(),left=((dw-width)/4*2)/sub,top=((dh-height)/4*2)/sub;
            int w=width/sub,h=height/sub;
            boolean direct=sw/sub==w && u==1;
            if(!direct)for(int x=0;x<w;x++)index[x]=x*(sw/sub)/w*u;
            for(int y=0;y<dh/sub;y++){
                int offset=target+y*b.getRowStride();
                if(y>=top&&y<top+h){
                    int sy=(y-top)*(sh/sub)/h;
                    src.position(base+sy*a.getRowStride());src.get(row,0,(sw/sub-1)*u+1);
                    if(left!=0 || w!=dw/sub)Arrays.fill(dest,(byte)(p==0?16:128));
                    if(direct)System.arraycopy(row,0,dest,left,w);
                    else for(int x=0;x<w;x++)dest[left+x]=row[index[x]];
                }else Arrays.fill(dest,(byte)(p==0?16:128));
                if(v==1){dst.position(offset);dst.put(dest,0,dw/sub);}
                else for(int x=0;x<dw/sub;x++)dst.put(offset+x*v,dest[x]);
            }
        }
    }
    final class Writer implements AutoCloseable{
        MediaMuxer mux;MediaCodec enc;int video=-1,audio=-1,w,h;boolean started=false;
        final MediaCodec.BufferInfo b=new MediaCodec.BufferInfo();
        final ByteBuffer audioBuf=ByteBuffer.allocateDirect(512*1024);
        final MediaCodec.BufferInfo ab=new MediaCodec.BufferInfo();
        long videoPts=-1,audioPts=-1,nextFrame;byte[] row,dest;int[] index;
        void init(File path,Source first,MediaFormat sound,int maxWidth)throws Exception{
            int width=first.video.getInteger("width"),height=first.video.getInteger("height");
            double scale=Math.min(1,Math.min(maxWidth/(double)width,maxWidth*.625/height));
            w=Math.max(16,(int)(width*scale/16)*16);h=Math.max(16,(int)(height*scale/16)*16);
            mux=new MediaMuxer(path.getPath(),MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            if(sound!=null)audio=mux.addTrack(sound);
            MediaFormat format=MediaFormat.createVideoFormat("video/avc",w,h);
            format.setInteger("color-format",COLOR_FormatYUV420Flexible);
            format.setInteger("bitrate",maxWidth==1280?5200000:3000000);
            format.setInteger("frame-rate",30);format.setInteger("i-frame-interval",1);
            enc=MediaCodec.createEncoderByType("video/avc");
            enc.configure(format,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);enc.start();
            dest=new byte[w];index=new int[w];
        }
        void drain(boolean finish)throws IOException{
            long last=System.nanoTime();
            while(true){
                check();int i=enc.dequeueOutputBuffer(b,finish?10000:0);
                if(i==MediaCodec.INFO_TRY_AGAIN_LATER){
                    if(!finish)return;
                    if(System.nanoTime()-last>15_000_000_000L)throw new IOException("编码器超时");
                }else if(i==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED){
                    video=mux.addTrack(enc.getOutputFormat());mux.start();started=true;
                }else if(i>=0){
                    if(b.size>0&&(b.flags&MediaCodec.BUFFER_FLAG_CODEC_CONFIG)==0)mux.writeSampleData(video,enc.getOutputBuffer(i),b);
                    enc.releaseOutputBuffer(i,false);last=System.nanoTime();
                    if((b.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0)return;
                }
            }
        }
        int input()throws IOException{
            long start=System.nanoTime();
            while(true){drain(false);int i=enc.dequeueInputBuffer(5000);if(i>=0)return i;
                if(System.nanoTime()-start>15_000_000_000L)throw new IOException("编码器输入超时");}
        }
        void append(Source source,Clip cut,long offset)throws Exception{
            long start=Math.round(cut.start*1e6),end=Math.round(cut.end*1e6);
            long before=videoPts;nextFrame=offset;
            row=new byte[source.video.getInteger("width")*2+8];
            // Extractors can floor 1/30 s while the editor rounds it. Treat a sample
            // within 1 ms of a boundary as belonging to the clip on its right.
            decode(source,true,Math.max(0,start-1000),end-1000,(codec,i,info,fmt)->{
                long delta=info.presentationTimeUs-start;
                long grid=Math.round(Math.round(delta*30d/1000000)*1000000d/30);
                if(Math.abs(delta-grid)<=1000)delta=grid;
                long pts=offset+Math.max(0,delta);
                if(pts+1000<nextFrame && videoPts!=before)return;
                if(videoPts==before)pts=offset;
                if(pts-videoPts<1000&&videoPts>=0)return;
                int in=input();
                try(Image src=codec.getOutputImage(i);Image out=enc.getInputImage(in)){
                    if(src==null||out==null)throw new IOException("此设备不支持 YUV 视频编码");
                    copy(src,out,row,dest,index);
                }
                enc.queueInputBuffer(in,0,w*h*3/2,pts,0);nextFrame=Math.max(pts-16000,nextFrame)+33333;videoPts=pts;
            });
            if(before==videoPts)throw new IOException("片段没有可导出的画面，请检查切点");
        }
        void sound(Source s,long begin,long end,long pos)throws Exception{
            if(audio<0||s.audio==null)return;
            MediaExtractor e=open(s);
            try{
                e.selectTrack(track(e,"audio/"));e.seekTo(begin,MediaExtractor.SEEK_TO_PREVIOUS_SYNC);
                while(e.getSampleTrackIndex()>=0 && e.getSampleTime()<end){
                    check();long t=e.getSampleTime(),pts=pos+t-begin;
                    if(t>=begin&&pts>audioPts){
                        audioBuf.clear();int size=e.readSampleData(audioBuf,0);if(size<0)break;
                        ab.set(0,size,pts,0);mux.writeSampleData(audio,audioBuf,ab);audioPts=pts;
                    }
                    e.advance();
                }
            }finally{e.release();}
        }
        public void close(){
            if(enc!=null)enc.release();
            if(mux!=null)mux.release();
        }
    }
    File pendingPreview;
    String mixCounts="";
    File render(List<Source> sources,List<Clip> clips,boolean mute,int width,Mixer.Options remix)throws Exception{
        File tmp=File.createTempFile("yueci-", ".mp4",context.getCacheDir());
        File bus=null;
        boolean ready=false;
        try{
            Source mixed=null;
            if(remix!=null){
                Mixer mixer=new Mixer(this,remix);
                mixer.detect(sources,clips);
                bus=File.createTempFile("yueci-", ".m4a",context.getCacheDir());
                mixer.write(bus);
                mixCounts=mixer.counts();
                mixed=new Source(Uri.fromFile(bus),"重配音");
                MediaExtractor e=open(mixed);
                try{
                    int idx=track(e,"audio/");
                    if(idx<0)throw new IOException("未能写入重配音轨");
                    mixed.audio=e.getTrackFormat(idx);
                }finally{e.release();}
            }
            try(Writer w=new Writer()){
                MediaFormat audio=mixed==null?null:mixed.audio;
                if(!mute&&mixed==null)for(Clip c:clips)if(sources.get(c.source).audio!=null){audio=sources.get(c.source).audio;break;}
                w.init(tmp,sources.get(clips.get(0).source),audio,width);
                long offset=0;int n=0,base=mixed==null?0:24;
                for(Clip c:clips){
                    check();progress.update(base+n*(91-base)/clips.size(),"合成画面  "+(++n)+" / "+clips.size());
                    w.append(sources.get(c.source),c,offset);
                    offset+=Mixer.length(c);
                }
                w.enc.queueInputBuffer(w.input(),0,0,offset,MediaCodec.BUFFER_FLAG_END_OF_STREAM);w.drain(true);
                progress.update(92,"整理音轨");
                if(mixed!=null)w.sound(mixed,0,offset,0);
                else{
                    offset=0;
                    for(Clip c:clips){
                        long start=Math.round(c.start*1e6),end=Math.round(c.end*1e6);
                        w.sound(sources.get(c.source),start,end,offset);offset+=end-start;
                    }
                }
                w.mux.stop();
            }
            check();ready=true;return tmp;
        }finally{if(bus!=null)bus.delete();if(!ready)tmp.delete();}
    }
    Uri publish(File tmp)throws Exception{
            check();progress.update(97,"保存到相册");
            ContentResolver cr=context.getContentResolver();ContentValues v=new ContentValues();
            v.put(MediaStore.Video.Media.DISPLAY_NAME,"越刺_"+System.currentTimeMillis()+".mp4");
            v.put(MediaStore.Video.Media.MIME_TYPE,"video/mp4");
            v.put(MediaStore.Video.Media.RELATIVE_PATH,Environment.DIRECTORY_MOVIES+"/越刺");
            v.put(MediaStore.Video.Media.IS_PENDING,1);
            Uri uri=cr.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI,v);
            if(uri==null)throw new IOException("无法创建文件，请检查剩余空间");
            try{
                try(OutputStream out=cr.openOutputStream(uri,"w");InputStream in=new FileInputStream(tmp)){
                    byte[] buf=new byte[262144];int n;
                    while((n=in.read(buf))!=-1){check();out.write(buf,0,n);}
                }
                v.clear();v.put(MediaStore.Video.Media.IS_PENDING,0);
                if(cr.update(uri,v,null,null)<=0)throw new IOException("未能写入相册");
                return uri;
            }catch(Exception ex){cr.delete(uri,null,null);throw ex;}
    }
}
