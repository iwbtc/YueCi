package cn.yueci.editor;

import android.media.*;
import android.net.Uri;
import java.io.*;
import java.nio.*;
import java.util.*;
import cn.yueci.editor.VideoEngine.Source;

// Original sound and replacement sound use separate paths into one continuous AAC encoder.
final class Mixer {
    static final int RATE=48000;
    static final class Options {
        final Uri music;final int jump,save,bgm;
        final boolean loop;
        Options(Uri u,int j,int s,int b,boolean l){music=u;jump=j;save=s;bgm=b;loop=l;}
        boolean song(){return music!=null&&bgm>0;}
    }
    final VideoEngine engine;final Options cfg;
    final ArrayList<Effects.Cue> events=new ArrayList<>();
    final float[][] sounds=new float[5][];
    long total;
    int jumps,saves;
    Mixer(VideoEngine e,Options options){
        engine=e;cfg=options;
        if(cfg!=null)for(int i=0;i<5;i++)sounds[i]=Effects.sound(i);
    }
    String counts(){return "跳跃 "+jumps+" 次  ·  存档 "+saves+" 次";}
    static float sample(ByteBuffer buf,int p,int bytes){
        return bytes==4?buf.getFloat(p):buf.getShort(p)/32768f;
    }
    static long length(Clip c){return Math.round(c.end*1e6)-Math.round(c.start*1e6);}
    interface Stereo {void put(float left,float right)throws Exception;}
    // Use each decoded buffer's own PTS, including buffers which straddle a cut.
    // Missing samples are silence, overlapping samples are discarded.
    static long originalBlock(ByteBuffer pcm,int offset,int size,int rate,int channels,int bytes,
                              long ptsUs,long cursor,long limit,Stereo output)throws Exception{
        if(rate<=0||channels<=0||(bytes!=2&&bytes!=4))throw new IOException("无效的原声音轨");
        int stride=channels*bytes,count=size/stride,other=channels>1?bytes:0;
        if(count==0)return cursor;
        double first=ptsUs*(double)RATE/1_000_000;
        long start=Math.round(first),end=Math.min(limit,Math.round(first+count*(double)RATE/rate));
        while(cursor<start&&cursor<end){output.put(0,0);cursor++;}
        for(;cursor<end;cursor++){
            double pos=Math.max(0,Math.min(count-1,(cursor-first)*rate/RATE));
            int a=offset+(int)pos*stride,b=(int)pos+1<count?a+stride:a;
            float k=(float)(pos-(int)pos);
            float gain=Math.min(1,Math.min(cursor/240f,(limit-cursor)/288f));
            float l=sample(pcm,a,bytes)*(1-k)+sample(pcm,b,bytes)*k;
            float r=sample(pcm,a+other,bytes)*(1-k)+sample(pcm,b+other,bytes)*k;
            output.put(l*gain,r*gain);
        }
        return cursor;
    }
    void original(File file,List<Source> sources,List<Clip> clips)throws Exception{
        long duration=0;
        for(Clip c:clips)duration+=length(c);
        total=ExportPlan.frame(duration,RATE);
        int delay=primingPackets();
        try(Encoder enc=new Encoder()){
            enc.skip=delay;enc.open(file);
            long timeline=0;
            int n=0;
            Stereo samples=enc::pcm;
            for(Clip c:clips){
                engine.check();
                engine.progress.update(n*23/clips.size(),"整理原声  "+(++n)+" / "+clips.size());
                Source source=sources.get(c.source);
                long start=Math.round(c.start*1e6),end=Math.round(c.end*1e6);
                timeline+=length(c);
                long from=enc.frame,until=ExportPlan.frame(timeline,RATE);
                if(source.audio!=null){
                    engine.decode(source,false,start-200000,end,(codec,i,b,f)->{
                        int encoding=VideoEngine.number(f,"pcm-encoding",2);
                        if(encoding!=2&&encoding!=4)throw new IOException("此设备无法转码该原声，请尝试静音导出");
                        originalBlock(codec.getOutputBuffer(i).order(ByteOrder.LITTLE_ENDIAN),b.offset,b.size,
                                f.getInteger("sample-rate"),f.getInteger("channel-count"),encoding==4?4:2,
                                b.presentationTimeUs-start,enc.frame-from,until-from,samples);
                    });
                }
                while(enc.frame<until)enc.pcm(0,0);
            }
            enc.finish();
        }
    }
    void detect(List<Source> sources,List<Clip> clips)throws Exception{
        Effects fx=new Effects(engine.context);
        long timeline=0;int number=0;
        for(Clip c:clips){
            engine.check();engine.progress.update(number*18/clips.size(),"匹配跳跃与存档  "+(++number)+" / "+clips.size());
            Source source=sources.get(c.source);
            long start=Math.round(c.start*1e6),end=Math.round(c.end*1e6);
            timeline+=length(c);
            long next=ExportPlan.frame(timeline,RATE);
            if(source.audio!=null){
                fx.reset();
                long[] cursor={0};
                engine.decode(source,false,start-100000,end+220000,(codec,i,b,f)->{
                    ByteBuffer buf=codec.getOutputBuffer(i).order(ByteOrder.LITTLE_ENDIAN);
                    int rate=f.getInteger("sample-rate"),ch=f.getInteger("channel-count");
                    int bytes=VideoEngine.number(f,"pcm-encoding",2)==4?4:2;
                    int stride=bytes*ch,count=b.size/stride;
                    double first=(b.presentationTimeUs-start)*.012;
                    long until=Math.min(Math.round((end-start+220000)*.012),(long)Math.ceil(first+count*12000d/rate-1e-5));
                    for(;cursor[0]<until;cursor[0]++){
                        int frame=(int)Math.round((cursor[0]-first)*rate/12000d);
                        if(frame<0||frame>=count){fx.push(0);continue;}
                        float sum=0;
                        int n=Math.min(count-frame,Math.max(1,rate/12000));
                        for(int j=0;j<n*ch;j++)sum+=sample(buf,b.offset+frame*stride+j*bytes,bytes);
                        fx.push(sum/(ch*n));
                    }
                });
                fx.finish(total,next-total,events);
            }
            total=next;
        }
        events.sort(Comparator.comparingLong(c->c.frame));
        for(Effects.Cue cue:events)if(cue.kind==Effects.SAVE)saves++;else jumps++;
        if(!cfg.song()&&(cfg.jump==0||jumps==0)&&(cfg.save==0||saves==0))
            throw new IOException("没有可播放的音效。请检查录屏原声、音量或添加配乐。");
    }

    // AAC encoders can output silent priming packets even with a zero first PTS.
    // Measure our encoder/muxer once, without playing or publishing the probe.
    private static volatile int priming=-1;
    int primingPackets()throws Exception{
        if(priming>=0)return priming;
        File probe=File.createTempFile("yueci-probe-", ".m4a",engine.context.getCacheDir());
        try{
            Mixer test=new Mixer(engine,null);
            test.total=16384;
            try(Encoder out=test.new Encoder()){
                out.open(probe);
                for(int i=0;i<test.total;i++){
                    float pulse=i>=4096&&i<5120?(float)(.5*Math.sin(i*.19)):0;
                    out.pcm(pulse,pulse);
                }
                out.finish();
            }
            double[] power=new double[16];
            Source source=new Source(Uri.fromFile(probe),"音频校准");
            engine.decode(source,false,0,500000,(codec,i,info,format)->{
                ByteBuffer buf=codec.getOutputBuffer(i).order(ByteOrder.LITTLE_ENDIAN);
                int bytes=VideoEngine.number(format,"pcm-encoding",2)==4?4:2;
                int stride=bytes*format.getInteger("channel-count");
                long frame=Math.round(info.presentationTimeUs*.048);
                for(int p=info.offset;p+stride<=info.size+info.offset;p+=stride,frame++){
                    int bin=(int)(frame/1024);
                    if(bin>=0&&bin<power.length){
                        float value=sample(buf,p,bytes);
                        power[bin]+=value*value;
                    }
                }
            });
            int peak=0;for(int i=1;i<power.length;i++)if(power[i]>power[peak])peak=i;
            if(power[peak]<1||peak<4||peak>10)throw new IOException("音频校准没有检测到有效信号");
            return priming=peak-4;
        }catch(java.util.concurrent.CancellationException ex){throw ex;}
        catch(Exception ex){engine.check();return 0;}
        finally{probe.delete();}
    }
    // Decode music along the assembled timeline, independent of the video cuts.
    void write(File file)throws Exception{
        engine.progress.update(18,"正在混音  ·  "+counts());
        int delay=primingPackets();
        try(Encoder enc=new Encoder()){
            enc.skip=delay;enc.open(file);
            if(cfg.song()){
                Source music=new Source(cfg.music,"背景音乐");
                do {
                    long from=enc.frame;
                    double[] phase={0};
                    long duration=(total-from)*1000000/RATE+500000;
                    engine.decode(music,false,0,duration,(codec,i,b,f)->{
                        ByteBuffer buf=codec.getOutputBuffer(i).order(ByteOrder.LITTLE_ENDIAN);
                        int rate=f.getInteger("sample-rate"),ch=f.getInteger("channel-count");
                        int bytes=VideoEngine.number(f,"pcm-encoding",2)==4?4:2;
                        int stride=bytes*ch,n=b.size/stride,other=ch>1?bytes:0;
                        double pos=phase[0],step=(double)rate/RATE;
                        while(pos<n&&enc.frame<total){
                            int a=b.offset+(int)pos*stride,after=(int)pos+1<n?a+stride:a;
                            float k=(float)(pos-(int)pos);
                            float l=sample(buf,a,bytes)*(1-k)+sample(buf,after,bytes)*k;
                            float r=sample(buf,a+other,bytes)*(1-k)+sample(buf,after+other,bytes)*k;
                            enc.put(l,r);pos+=step;
                        }
                        phase[0]=pos-n;
                    });
                    if(enc.frame==from || enc.frame<total&&enc.frame-from<RATE/10)
                        throw new IOException("配乐过短或无法读取，请重新选择");
                }while(cfg.loop&&enc.frame<total);
            }
            while(enc.frame<total)enc.put(0,0);
            enc.finish();
        }
    }
    final class Encoder implements AutoCloseable {
        MediaCodec codec;MediaMuxer mux;
        final MediaCodec.BufferInfo info=new MediaCodec.BufferInfo();
        int track=-1,first=0,used,skip;
        long packets;
        long frame;
        final short[] block=new short[2048];
        void open(File path)throws Exception{
            MediaFormat format=MediaFormat.createAudioFormat("audio/mp4a-latm",RATE,2);
            format.setInteger(MediaFormat.KEY_AAC_PROFILE,MediaCodecInfo.CodecProfileLevel.AACObjectLC);
            format.setInteger(MediaFormat.KEY_BIT_RATE,engine.audioKbps*1000);
            format.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE,4096);
            mux=new MediaMuxer(path.getPath(),MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            codec=MediaCodec.createEncoderByType("audio/mp4a-latm");
            codec.configure(format,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);
            codec.start();
        }
        void put(float left,float right)throws Exception{
            while(first<events.size()){
                Effects.Cue e=events.get(first);
                if(frame<e.frame+sounds[e.kind].length)break;
                first++;
            }
            float fx=0;
            for(int i=first;i<events.size();i++){
                Effects.Cue e=events.get(i);if(e.frame>frame)break;
                int k=(int)(frame-e.frame);
                if(k<sounds[e.kind].length)fx+=sounds[e.kind][k]*(e.kind==Effects.SAVE?cfg.save:cfg.jump)*.01f;
            }
            double fade=Math.min(1,Math.min(frame/Math.min(3840.,total*.08),(total-frame)/Math.min(57600.,total*.35)));
            float gain=(float)(cfg.bgm*.01*fade);
            float l=left*gain+fx,r=right*gain+fx;
            float scale=Math.min(1,(total-frame)/576f)*.94f/Math.max(.94f,Math.max(Math.abs(l),Math.abs(r)));
            pcm(l*scale,r*scale);
        }
        void pcm(float l,float r)throws Exception{
            block[used++]=(short)Math.round(Math.max(-1f,Math.min(1f,l))*32767f);
            block[used++]=(short)Math.round(Math.max(-1f,Math.min(1f,r))*32767f);
            frame++;
            if(used==block.length)submit(false);
        }
        void submit(boolean eos)throws Exception{
            long start=System.nanoTime();
            while(true){
                drain(false);
                int i=codec.dequeueInputBuffer(5000);
                if(i>=0){
                    if(used>0)codec.getInputBuffer(i).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer().put(block,0,used);
                    codec.queueInputBuffer(i,0,used*2,(frame-used/2)*1000000/RATE,eos?MediaCodec.BUFFER_FLAG_END_OF_STREAM:0);
                    used=0;return;
                }
                if(System.nanoTime()-start>15000000000L)throw new IOException("音频编码器没有响应");
            }
        }
        void drain(boolean end)throws Exception{
            long start=System.nanoTime();
            while(true){
                engine.check();
                int i=codec.dequeueOutputBuffer(info,end?10000:0);
                if(i==MediaCodec.INFO_TRY_AGAIN_LATER){
                    if(!end)return;
                    if(System.nanoTime()-start>15000000000L)throw new IOException("音轨写入超时");
                }else if(i==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED){
                    track=mux.addTrack(codec.getOutputFormat());mux.start();
                }else if(i>=0){
                    try{
                        if(info.size>0&&(info.flags&MediaCodec.BUFFER_FLAG_CODEC_CONFIG)==0&&info.presentationTimeUs>=0){
                            long packetFrame=(packets++-skip)*1024;
                            if(packetFrame>=0&&packetFrame<total){
                                info.presentationTimeUs=packetFrame*1000000/RATE;
                                mux.writeSampleData(track,codec.getOutputBuffer(i),info);
                            }
                        }
                    }finally{codec.releaseOutputBuffer(i,false);}
                    if((info.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0)return;
                    start=System.nanoTime();
                }
            }
        }
        void finish()throws Exception{
            for(int n=0;n<skip*1024;n++)pcm(0,0);
            if(used>0)submit(false);
            submit(true);drain(true);mux.stop();
        }
        public void close(){try{if(codec!=null)codec.release();}finally{if(mux!=null)mux.release();}}
    }
}
