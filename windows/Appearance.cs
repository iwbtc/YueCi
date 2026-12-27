using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
namespace SpikeCut;

public partial class MainWindow
{
    int revealId;
    void ChangeSkin(object sender, RoutedEventArgs e)
    {
        var next=sender==InkButton ? Skin.Ink : sender==SummerButton ? Skin.Summer : Skin.Paper;
        if(next==Palette.Current)return;
        SwitchTo(next);
        if(!Palette.Save()) StatusText("已切换风格。无法写入本机偏好，下次启动时可能恢复默认风格。");
    }
    void FitTitle()
    {
        var room=Shell.ActualWidth+(InLive?195:movies.Length>1?-60:0);
        VersionText.Visibility=room<1330?Visibility.Collapsed:Visibility.Visible;
        Subtitle.Visibility=SubtitleLine.Visibility=room<1250?Visibility.Collapsed:Visibility.Visible;
        SettingsLabel.Visibility=room<1070?Visibility.Collapsed:Visibility.Visible;
        HelpLabel.Visibility=room<1140?Visibility.Collapsed:Visibility.Visible;
        BatchLabel.Visibility=room<1050?Visibility.Collapsed:Visibility.Visible;
        MotionText.Visibility=room<990?Visibility.Collapsed:Visibility.Visible;
    }
    void SwitchTo(Skin skin)
    {
        Palette.Build(skin);
        int id=++revealId;
        bool animate=Motion.Enabled && IsLoaded && Shell.ActualWidth>0 && Shell.ActualHeight>0 && WindowState!=WindowState.Minimized;
        if (animate)
        {
            // One local frame only, no player seeking or reparenting. The movie is cut out of the transition.
            double width=Shell.ActualWidth, height=Shell.ActualHeight;
            double scale=Math.Min(1, Math.Min(1480/width,1024/height));
            var frame = new RenderTargetBitmap((int)Math.Ceiling(width*scale),(int)Math.Ceiling(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            frame.Render(Shell);
            frame.Freeze();
            Transition.Source=frame;
            Transition.Clip=null;
            if(video!=null && !Welcome.IsVisible && !InLive)
            {
                var bounds=new Rect(Stage.TranslatePoint(new Point(),Shell),Stage.RenderSize);
                Transition.Clip=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(new Rect(0,0,width,height)),new RectangleGeometry(bounds));
            }
            Transition.OpacityMask=null;
            Transition.Visibility=Visibility.Visible;
        }
        Palette.Apply(skin);
        Restyle();
        if (!animate){EndTransition();return;}
        Shell.UpdateLayout();
        // A soft diagonal edge reveals the live interface underneath.
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(.84,.46)};
        brush.GradientStops.Add(new GradientStop(Colors.Transparent,0));
        brush.GradientStops.Add(new GradientStop(Colors.White,.34));
        brush.GradientStops.Add(new GradientStop(Colors.White,1));
        var slide=new TranslateTransform(-.55,0);
        brush.RelativeTransform=slide;
        Transition.OpacityMask=brush;
        var move=new DoubleAnimation(-.55,1.65,TimeSpan.FromMilliseconds(650)){
            EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseInOut}};
        move.Completed+=(_,_)=>{if(id==revealId) EndTransition();};
        slide.BeginAnimation(TranslateTransform.XProperty,move);
        if(Welcome.IsVisible && !Busy) Motion.Reveal(Poem,0,21,460,95);
        if(InLive)Motion.Reveal(LiveHost,0,9,350);
        else Motion.Reveal(Params.IsVisible ? Params : Results,0,13,405,240);
    }
    void EndTransition()
    {
        Transition.Visibility=Visibility.Collapsed;
        Transition.Source=null;
        Transition.Clip=null;
        Transition.OpacityMask=null;
    }
    void Restyle()
    {
        Air.Run(false);
        Button[] choices=[InkButton,SummerButton,PaperButton];
        for (int i=0;i<choices.Length;i++)
        {
            bool selected=i==(int)Palette.Current;
            choices[i].Background=selected?Palette.Get("DemoSelect"):Brushes.Transparent;
            choices[i].Foreground=Palette.Get(selected?"DemoInk":"Dim");
            choices[i].FontWeight=selected?FontWeights.Bold:FontWeights.Normal;
        }
        Subtitle.Text=Palette.Current==Skin.Ink?"跳刺自动剪辑":"自动剪辑";
        Welcome.Background=Palette.Get("HeroImage");
        FitCover();
        StyleExample();
        Button[] shortcuts=[Short0,Short1,Short2];
        for(int i=0;i<3;i++)shortcuts[i].BorderBrush=Palette.Get(chapterIndex==i?"Accent":"Line");
        if(!Busy && Signal.Fill!=Brushes.Salmon)Signal.Fill=Palette.Get("Ready");
        if(Busy)Signal.Fill=Accent;
        DrawTrack(); PlotMix();
        RefreshDrawings(Shell);
        if(IsLoaded)Dispatcher.InvokeAsync(()=>PositionBeacon(false),System.Windows.Threading.DispatcherPriority.Loaded);
        UpdateMotion();
    }
    static void RefreshDrawings(DependencyObject node)
    {
        if (node is Inlay or Gauge) ((UIElement)node).InvalidateVisual();
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++) RefreshDrawings(VisualTreeHelper.GetChild(node,i));
    }
    void FitCover()
    {
        if(Welcome.Background is not ImageBrush art || Welcome.ActualWidth<=0 || Welcome.ActualHeight<=0)return;
        double ratio=Welcome.ActualWidth/Welcome.ActualHeight*art.ImageSource.Height/art.ImageSource.Width;
        double width=Math.Min(1,ratio),height=Math.Min(1,1/ratio);
        var brush=art.IsFrozen?art.Clone():art;
        brush.Viewbox=new Rect(.7*(1-width),(Palette.Summer?.43:.5)*(1-height),width,height);
        Welcome.Background=brush;
    }
    void StyleExample()
    {
        ExampleInfo.Text=Palette.Current==Skin.Ink
            ? (exampleCut?"3 段成功，按顺序拼接":"5 次尝试，2 次失败")
            : (exampleCut?"3 段画面，按顺序拼接":"5 个片段，跳过 2 个");
        Example0.Background=Example1.Background=Brushes.Transparent;
        Example0.Foreground=Example1.Foreground=Palette.Get("Dim");
        var selected=exampleCut?Example1:Example0;
        selected.Background=Palette.Get("DemoSelect");
        selected.Foreground=Palette.Get("DemoInk");
    }
}
