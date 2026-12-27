package cn.yueci.editor;

import android.graphics.Rect;
import android.media.Image;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.Arrays;

// A single I420 frame survives the decoder callback. It can be emitted multiple
// times when a variable-rate recording pauses or the output rate is higher.
final class FrameBuffer {
    final int dw,dh;
    final byte[] packed;
    final int[] index;
    byte[] row=new byte[0];
    FrameBuffer(int w,int h){
        dw=w;dh=h;packed=new byte[w*h*3/2];index=new int[w];
    }
    void read(Image input,boolean stretched)throws IOException{
        if(input==null)throw new IOException("此设备不支持读取 YUV 画面");
        Rect bounds=input.getCropRect();
        int sw=bounds.width(),sh=bounds.height();
        Image.Plane[] planes=input.getPlanes();
        if(planes.length!=3||sw<2||sh<2)throw new IOException("解码器没有提供有效的 YUV 画面");
        // Scale the decoded pixels directly into the corrected display area.
        // Source strides and row addresses must still use the original height.
        int display=ExportPlan.displayHeight(sw,sh,stretched);
        double scale=Math.min(dw/(double)sw,dh/(double)display);
        int width=Math.max(2,(int)Math.round(sw*scale/2)*2),height=Math.max(2,(int)Math.round(display*scale/2)*2);
        int pos=0;
        for(Image.Plane plane:planes){
            int sub=pos==0?1:2;
            ByteBuffer src=plane.getBuffer();
            int u=plane.getPixelStride(),stride=plane.getRowStride();
            int base=src.position()+bounds.top/sub*stride+bounds.left/sub*u;
            int left=((dw-width)/4*2)/sub,top=((dh-height)/4*2)/sub;
            int w=width/sub,h=height/sub,pitch=dw/sub;
            int span=(sw/sub-1)*u+1;
            boolean direct=sw/sub==w&&u==1;
            if(!direct){
                if(row.length<span)row=new byte[span];
                for(int x=0;x<w;x++)index[x]=x*(sw/sub)/w*u;
            }
            if(w!=pitch||h!=dh/sub)Arrays.fill(packed,pos,pos+pitch*(dh/sub),(byte)(sub==1?16:128));
            if(direct&&stride==pitch&&w==pitch&&sh/sub==h){
                src.position(base);src.get(packed,pos+top*pitch,h*pitch);
            }else for(int y=0;y<h;y++){
                int dst=pos+(y+top)*pitch+left;
                src.position(base+y*(sh/sub)/h*stride);
                if(direct)src.get(packed,dst,w);
                else{
                    src.get(row,0,span);
                    for(int x=0;x<w;x++)packed[dst+x]=row[index[x]];
                }
            }
            pos+=pitch*(dh/sub);
        }
    }
    void write(Image output)throws IOException{
        if(output==null)throw new IOException("此设备不支持 YUV 视频编码");
        int pos=0;
        Image.Plane[] planes=output.getPlanes();
        if(planes.length!=3)throw new IOException("编码器不支持 YUV 画面，请尝试其他导出规格");
        for(Image.Plane plane:planes){
            int sub=pos==0?1:2,pitch=dw/sub,rows=dh/sub;
            ByteBuffer dst=plane.getBuffer();
            int stride=plane.getRowStride(),step=plane.getPixelStride(),base=dst.position();
            if(step==1&&stride==pitch){
                dst.put(packed,pos,rows*pitch);pos+=rows*pitch;
            }else for(int y=0;y<rows;y++){
                int offset=base+y*stride;
                if(step==1){dst.position(offset);dst.put(packed,pos,pitch);}
                else for(int x=0;x<pitch;x++)dst.put(offset+x*step,packed[pos+x]);
                pos+=pitch;
            }
        }
    }
}
