package cn.yueci.editor;

import android.net.Uri;
import java.io.IOException;
import java.nio.ByteBuffer;

// Same defaults and layout order as the desktop scanner. The sample contains
// only the derived 15 x 56 spectrum and needs no persistent URI permission.
final class ScanRules {
    double threshold=.75,radius=.72,pad=.23,minimum=.65,menuSeconds=2;
    boolean tail=true,useAudio=true,useCoords=true,fast=true,cache=true;
    int layout;
    float[] effect;

    static float[] sample(VideoEngine engine,Uri uri)throws Exception{
        VideoEngine.Source source=new VideoEngine.Source(uri,"存档音效");
        SoundMatch.Sample sample=new SoundMatch.Sample();
        engine.decode(source,false,0,10_000_000,(codec,index,info,format)->{
            ByteBuffer buf=codec.getOutputBuffer(index);
            if(buf==null)throw new IOException("设备无法读取音效");
            buf.position(info.offset);buf.limit(info.offset+info.size);
            sample.push(buf,info.presentationTimeUs,format.getInteger("sample-rate"),
                    format.getInteger("channel-count"),VideoEngine.number(format,"pcm-encoding",2)==4);
        });
        return sample.template();
    }
}
