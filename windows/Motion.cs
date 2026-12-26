using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SpikeCut;
internal static class Motion
{
    public static bool Enabled { get; set; } = SystemParameters.ClientAreaAnimation;
    static bool attached;
    internal static void Install()
    {
        if(attached) return;
        attached=true;
        foreach(Type type in new[]{typeof(Button), typeof(CheckBox), typeof(ListBoxItem), typeof(ComboBox), typeof(Thumb)})
        {
            EventManager.RegisterClassHandler(type, Mouse.MouseEnterEvent, new MouseEventHandler((s,e)=>Hover((Control)s,true)));
            EventManager.RegisterClassHandler(type, Mouse.MouseLeaveEvent, new MouseEventHandler((s,e)=>Hover((Control)s,false)));
        }
        EventManager.RegisterClassHandler(typeof(ButtonBase),ButtonBase.ClickEvent,new RoutedEventHandler((s,e)=>{
            if(Enabled && s is ButtonBase b) Press(b);
        }),true);
        EventManager.RegisterClassHandler(typeof(ListBoxItem),ListBoxItem.SelectedEvent,new RoutedEventHandler((s,e)=>{
            if(s is ListBoxItem b && b.IsVisible) Slide(b,12,0,330);
        }),true);
    }
    public static DoubleAnimation Ease(double from,double to,int ms,int delay=0) => new(from,to,TimeSpan.FromMilliseconds(ms))
    {
        BeginTime=TimeSpan.FromMilliseconds(delay), EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
    };
    static FrameworkElement Surface(Control c) => VisualTreeHelper.GetChildrenCount(c)>0 && VisualTreeHelper.GetChild(c,0) is FrameworkElement f ? f : c;
    public static void Hover(Control c,bool active)
    {
        if(active && (!c.IsEnabled || !Enabled)) return;
        FrameworkElement target=Surface(c);
        if(target==c) return;
        target.RenderTransformOrigin=new Point(.5,.5);
        if(target.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
        {
            scale=new ScaleTransform();
            target.RenderTransform=scale;
        }
        var amount=!active?1 : c is Thumb ? 1.22 : c is Button {ActualHeight:>50}?1.012 : c is ListBoxItem or CheckBox?1.012:1.045;
        foreach(var p in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})
        {
            var from=(double)scale.GetValue(p);
            scale.SetValue(p,amount); scale.BeginAnimation(p,Ease(from,amount,active?195:240));
        }
        if(active) Glint(c);
    }
    internal static void Glint(Control c)
    {
        if(!Enabled || c.ActualWidth<55 || c.Template?.FindName("Sweep",c) is not FrameworkElement streak) return;
        streak.RenderTransform=new TranslateTransform();
        streak.RenderTransform.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-c.ActualWidth-25,c.ActualWidth+25,TimeSpan.FromMilliseconds(620)){FillBehavior=FillBehavior.Stop});
        var show=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        foreach(var (ms,value) in new[]{(0,0d),(100,1d),(435,1d),(620,0d)})
            show.KeyFrames.Add(new LinearDoubleKeyFrame(value,TimeSpan.FromMilliseconds(ms)));
        streak.BeginAnimation(UIElement.OpacityProperty,show);
    }
    public static void Press(Control c)
    {
        if(c is CheckBox toggle && c.Template?.FindName("SunDisc",c) is FrameworkElement knob)
        {
            knob.RenderTransform=new TranslateTransform();
            knob.RenderTransform.BeginAnimation(TranslateTransform.XProperty,Ease(toggle.IsChecked==true?-17:17,0,220));
        }
        var f=Surface(c);
        if(f==c)return;
        if(f.RenderTransform is not ScaleTransform t || t.IsFrozen) { t=new ScaleTransform(); f.RenderTransform=t; }
        f.RenderTransformOrigin=new Point(.5,.5);
        foreach(var p in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})
            t.BeginAnimation(p,Ease(c is CheckBox ? .96 : .94,(double)t.GetAnimationBaseValue(p),255));
    }
    public static void Slide(UIElement f,double x,double y,int ms=350,int delay=0)
    {
        if(!Enabled)return;
        var translate=new TranslateTransform(); f.RenderTransform=translate;
        translate.BeginAnimation(TranslateTransform.XProperty,Ease(x,0,ms,delay));
        translate.BeginAnimation(TranslateTransform.YProperty,Ease(y,0,ms,delay));
    }
    public static void Reveal(UIElement f,double x,double y,int ms,int delay=0)
    {
        if(!Enabled)return;
        Slide(f,x,y,ms,delay);
        var fade=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.Zero));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.FromMilliseconds(delay)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1,TimeSpan.FromMilliseconds(delay+ms*.82)));
        f.BeginAnimation(UIElement.OpacityProperty,fade);
    }
    public static void Unroll(FrameworkElement f)
    {
        if(!Enabled||f.ActualHeight<1) return;
        var clip=new RectangleGeometry(new Rect(-2,-2,f.ActualWidth+5,f.ActualHeight+5));
        var open=new RectAnimation(new Rect(-2,-2,f.ActualWidth+5,0),clip.Rect,TimeSpan.FromMilliseconds(390)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
        open.Completed+=(_,_)=>{ if(f.Clip==clip) f.Clip=null; };
        f.Clip=clip;
        clip.BeginAnimation(RectangleGeometry.RectProperty,open);
        Reveal(f,0,-8,335);
    }
}
