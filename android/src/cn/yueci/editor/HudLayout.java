package cn.yueci.editor;

import java.io.IOException;
import java.nio.ByteBuffer;

// Search the desktop layout candidates on the decoded luminance plane.
// Sample only icon and X/Y strokes. Each candidate tracks its own recent row.
final class HudLayout {
    final int w,h,mode;
    final Detector.RowTracker tracker=new Detector.RowTracker();
    int x,y,cw,ch;
    double score,wide=1;
    HudLayout(int w,int h,int mode){this.w=w;this.h=h;this.mode=mode;}
    static int even(double n){return Math.max(0,2*(int)Math.rint(n/2));}
    boolean set(int left,int top,double scale,double confidence,double stretch){
        int width=even(scale*stretch*Detector.WIDTH),height=even(scale*Detector.HEIGHT);
        if(width<2||height<2||left+width>w||top+height>h)return false;
        x=left;y=top;cw=width;ch=height;score=confidence;wide=stretch;
        return true;
    }
    static HudLayout find(ByteBuffer data,int origin,int pitch,int step,int w,int h,int mode)throws IOException{
        HudLayout result=new HudLayout(w,h,mode);
        double unit=h/800d;
        if(!result.set(mode==2?even((w-h*1.6)/2):0,0,mode==3?w/1280d:unit,0,1))
            throw new IOException("这个画面比例无法按当前布局识别，请调整游戏布局。");
        int width=even(w/unit);
        if(mode!=0||width<400||width>3200)return result;
        int yPad=Math.max(0,(int)Math.rint((800-width*9d/16)/2));
        int[] xs={0,Math.max(0,(width-1280)/2),Math.max(0,(width-1422)/2)};
        double candidate=w/(h*1.6);
        for(int y0:new int[]{0,yPad}){
            for(int k=0;k<xs.length;k++){
                int x0=xs[k];
                if(k>0 && x0==0)continue;
                double[] zooms={1,(800-2*y0)/800d,width/1280d,width/1422d,.75,.8,.9,1.2,1.25};
                nextZoom: for(int z=0;z<zooms.length;z++){
                    final double zoom=zooms[z];
                    for(int j=0;j<z;j++)if(zoom==zooms[j])continue nextZoom;
                    if(zoom<.65||zoom>1.55)continue;
                    final int left=even(x0*unit),top=even(y0*unit);
                    double scale=zoom*unit;
                    if(top+even(Detector.HEIGHT*scale)>h||left+even(Detector.WIDTH*scale)>w)continue;
                    // Score the stretched shape only when the unpadded HUD
                    // is the correct height. Normal widescreen gets priority.
                    boolean compare=x0==0&&y0==0&&zoom==1&&candidate>1.045&&candidate<1.3;
                    for(int pass=0;pass<=(compare?1:0);pass++){
                        final double stretch=pass==0?1:candidate;
                        class Probe {
                            int p(double x,int y){
                                double px=(Math.rint(x0+x*zoom*stretch)+.5)*w/width-.5;
                                double py=(Math.rint(y0+y*zoom)+.5)*unit-.5;
                                px=Math.max(0,Math.min(px,w-1));py=Math.max(0,Math.min(py,h-1));
                                int ix=(int)px,iy=(int)py;
                                int a=origin+pitch*iy+step*ix;
                                int b=ix+1<w?a+step:a,dy=iy+1<h?pitch:0;
                                double dx=px-ix,fy=py-iy;
                                double v=((data.get(a)&255)*(1-dx)+(data.get(b)&255)*dx)*(1-fy)
                                        +((data.get(a+dy)&255)*(1-dx)+(data.get(b+dy)&255)*dx)*fy;
                                return Detector.gray[(int)Math.round(v)];
                            }
                        }
                        Probe q=new Probe();
                        for(int shift=-Detector.ROW;shift<=Detector.MAX_SHIFT*Detector.ROW;shift+=Detector.ROW){
                            int skull=shift<0?0:q.p(30,22+shift)+q.p(44,22+shift)-q.p(30,34+shift)-q.p(45,34+shift);
                            double score=0;
                            for(int i=0;i<14;i++){
                                int x=22+(7*Math.min(i,13-i)+5)/10,xx=54-x;
                                int y=126+i+shift;
                                score+=q.p(x,y)+q.p(xx,y)-q.p(x-2,y)-q.p(xx+2,y);
                            }
                            for(int i=184+shift;i<=189+shift;i++)score+=2*q.p(27,i)-q.p(25,i)-q.p(29,i);
                            score=score/40+Math.max(0,skull)*.22-(pass==0?0:18);
                            if(score>=45&&score>result.score)result.set(left,top,scale,score,stretch);
                        }
                    }
                }
            }
            if(yPad==0)break;
        }
        return result;
    }
}
