using System.Windows;
using System.Windows.Media;
namespace SpikeCut;

// Illustrative scales. Each thumb is positioned by the native slider's track.
public sealed class Gauge : FrameworkElement
{
    public static readonly DependencyProperty ReadingProperty = Number(nameof(Reading));
    public static readonly DependencyProperty LowProperty = Number(nameof(Low));
    public static readonly DependencyProperty HighProperty = Number(nameof(High));
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(nameof(Mode), typeof(object), typeof(Gauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    static DependencyProperty Number(string name) => DependencyProperty.Register(name, typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Reading { get => (double)GetValue(ReadingProperty); set => SetValue(ReadingProperty,value); }
    public double Low { get => (double)GetValue(LowProperty); set => SetValue(LowProperty,value); }
    public double High { get => (double)GetValue(HighProperty); set => SetValue(HighProperty,value); }
    public object Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty,value); }
    protected override void OnRender(DrawingContext d)
    {
        Brush hot=Palette.Get("TintedGauge"), cool=Palette.Get("AudioScale"),stone=Palette.Get("Ticks"),
            pale=Palette.Get("PaperRing"),teal=Palette.Get("Dots");
        double w=ActualWidth-16;
        if(w<=0 || High<=Low) return;
        double f = Math.Clamp((Reading-Low)/(High-Low),0,1);
        double x=8+w*f;
        void Bar(Brush b,double left,double y,double width,double h,double radius=1.2)
        {
            if(width>0)d.DrawRoundedRectangle(b,null,new Rect(left,y,width,h),radius,radius);
        }
        if(Palette.Paper) { Bar(stone,8,15,w,3); Bar(cool,8,15,x-8,3); return; }
        switch(Mode as string)
        {
            case "Score":
                for(int i=0; i<=66; i++){
                    double t=i/66d, at=8+t*w;
                    double h=3+(6+10*Math.Pow(Math.Sin(t*12),2))*(.35+.65*Math.Pow(Math.Sin(i*2.04),2));
                    Bar(at>=x?cool:stone,at-1.25,16-h/2,2.5,h);
                }
                break;
            case "Radius":
                Bar(stone,8,15,w,2); Bar(cool,8,15,x-8,2);
                for(int i=0;i<=20;i++){
                    double at=8+w*i/20;
                    if(i%4==0){
                        d.DrawEllipse(at<=x?teal:stone,null,new Point(at,16),6,6);
                        d.DrawEllipse(at<=x?cool:pale,null,new Point(at,16),2.4,2.4);
                    }else Bar(at<=x?cool:stone,at-.7,12,1.4,8);
                }
                break;
            case "Menu":
                Bar(stone,8,15,w,2); Bar(cool,8,15,x-8,2);
                for(int i=1; i<50; i++){
                    double at=8+w*i/50;
                    var ink=at<=x?cool:stone;
                    if(i%10==0){
                        // A pause mark on every full second.
                        Bar(ink,at-3.5,9,2.5,14); Bar(ink,at+1,9,2.5,14);
                    }else if(i%5==0) Bar(ink,at-.75,12,1.5,8);
                    else Bar(ink,at-.5,14,1,4);
                }
                break;
            case "Pad":
                Bar(stone,8,12,w,9);Bar(hot,8,12,x-8,9);
                for(int i=0;i<=30;i++) Bar(i/30d<=f?pale:stone,8+w*i/30, i%5==0?7:10,1,i%5==0?17:13);
                break;
            default:
                for(int i=0;i<14;i++){
                    double a=8+w*i/14, b=8+w*(i+1)/14-3, h=4+i*.95;
                    Bar(b<x?stone:hot,a,16-h/2,b-a,h,2);
                }
                break;
        }
    }
}
