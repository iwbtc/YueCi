using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using WPath=System.Windows.Shapes.Path;
namespace SpikeCut;

// All ambient layers live in the welcome panel, outside the video renderer.
public sealed class Breeze : Canvas
{
    static readonly Geometry Leaf=Geometry.Parse("M0 0 Q6 -3 11 -12 L10 -6 15 -8 13 -4 21 -3 15 0 18 3 11 3 10 8 7 5 6 10 Q5 3 0 0");
    static readonly Geometry Petal=Geometry.Parse("M0 0 Q1 -7 10 -8 L9 -4 13 -5 Q12 5 0 0 Z");
    static readonly Geometry Spark=Geometry.Parse("M-5 0 Q-1 0 0 -7 Q0 0 5 0 Q1 0 0 7 Q-1 0 -5 0");
    static readonly Geometry Seed=Geometry.Parse("M0 0 Q4 -6 12 -4 Q9 1 0 0");
    public Breeze() { ClipToBounds=true; IsHitTestVisible=false; }
    public void Run(bool run)
    {
        if(!run){Children.Clear();return;}
        if(Children.Count>0 || ActualWidth<1)return;
        var r=new Random(510);
        for(int i=0;i<27;i++)
        {
            bool leaf=i<7;
            bool star=i>=19;
            double scale=leaf?.37+.45*r.NextDouble():star?.24+.38*r.NextDouble():.18+.21*r.NextDouble();
            var size=new ScaleTransform(scale,scale);
            var spin=new RotateTransform();
            var move=new TranslateTransform();
            var group=new TransformGroup();group.Children.Add(size);group.Children.Add(spin);group.Children.Add(move);
            var petal=new WPath {Data=leaf?(Palette.Summer?Petal:Leaf):star?Spark:Seed, Fill=new SolidColorBrush(Palette.Summer?(star?Color.FromRgb(255,253,246):i%2==0?Color.FromRgb(255,174,211):Color.FromRgb(255,218,235)):leaf?
                (i%2==0?Color.FromRgb(255,132,49):Color.FromRgb(221,67,28)): Color.FromRgb(255,214,134)),
                RenderTransform=group,Opacity=0};
            double duration=leaf?10+r.NextDouble()*6:star?3.7+r.NextDouble()*3:7+r.NextDouble()*6;
            double phase=r.NextDouble();
            DoubleAnimationUsingKeyFrames Cycle(params double[] points)
            {
                var a=new DoubleAnimationUsingKeyFrames{RepeatBehavior=RepeatBehavior.Forever,
                    Duration=TimeSpan.FromSeconds(duration),BeginTime=TimeSpan.FromSeconds(-phase*duration)};
                for(int j=0;j<points.Length;j++)
                    a.KeyFrames.Add(new LinearDoubleKeyFrame(points[j],KeyTime.FromPercent(j/(double)(points.Length-1))));
                Timeline.SetDesiredFrameRate(a,30);
                return a;
            }
            SetLeft(petal,ActualWidth*(leaf?.54+.53*r.NextDouble():.04+.92*r.NextDouble()));
            SetTop(petal,ActualHeight*(leaf?-.05:star?.10+.8*r.NextDouble():.52+r.NextDouble()*.52));
            if(leaf){
                move.BeginAnimation(TranslateTransform.XProperty,Cycle(0,-68,-129,-113,-164,-229,-263));
                move.BeginAnimation(TranslateTransform.YProperty,Cycle(0,69,105,190,231,258,355));
                spin.BeginAnimation(RotateTransform.AngleProperty,Cycle(15,140,240,350,480));
                size.BeginAnimation(ScaleTransform.ScaleYProperty,Cycle(scale,-scale*.4,scale,-scale*.8,scale));
            }else{
                move.BeginAnimation(TranslateTransform.XProperty,Cycle(0,star?0:68));
                move.BeginAnimation(TranslateTransform.YProperty,Cycle(0,star?-9:-130));
                spin.BeginAnimation(RotateTransform.AngleProperty,star?Cycle(0,55):Cycle(-22,-52,-32));
            }
            petal.BeginAnimation(OpacityProperty,star?Cycle(0,.1,.8,.2,0,0,0):Cycle(0,.78,.93,.75,.54,0));
            Children.Add(petal);
        }
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        foreach(UIElement petal in Children)
        {
            SetLeft(petal,GetLeft(petal)*info.NewSize.Width/Math.Max(1,info.PreviousSize.Width));
            SetTop(petal,GetTop(petal)*info.NewSize.Height/Math.Max(1,info.PreviousSize.Height));
        }
    }
}
