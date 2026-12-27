// Named brushes are shared by the editor and its modal windows.
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;



namespace SpikeCut;
internal enum Skin { Ink, Summer, Paper }
internal static class Palette
{
    public static Skin Current { get; private set; }
    public static bool Paper => Current==Skin.Paper;
    public static bool Summer => Current==Skin.Summer;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,BitmapImage> images=new();
    static readonly Dictionary<Skin,ResourceDictionary> palettes=new();
    static readonly string file=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SpikeCut","appearance.txt");
    static ResourceDictionary? installed;
    public static Skin Read()
    {
        try
        {
            if(File.Exists(file) && Enum.TryParse<Skin>(File.ReadAllText(file).Trim(),out var skin) && Enum.IsDefined(skin))return skin;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        return Skin.Summer;
    }
    public static bool Save()
    {
        try{
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file,Current.ToString());return true;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    public static void WarmImages()
    {
        _ = Task.Run(() => {
            try { foreach(var name in new[]{"Sakura","Skies","Valley","Chapters"}) Image(name); }
            catch(Exception ex) { System.Diagnostics.Debug.WriteLine(ex); } // Retry on demand.
        });
    }
    public static BitmapImage Image(string name) => images.GetOrAdd(name, static key =>
    {
        var assembly=typeof(Palette).Assembly.GetName().Name;
        using var data=Application.GetResourceStream(new Uri($"pack://application:,,,/{assembly};component/{key}.png")).Stream;
        var pic=new BitmapImage();
        pic.BeginInit();
        pic.CacheOption=BitmapCacheOption.OnLoad;
        pic.StreamSource=data;
        pic.EndInit();pic.Freeze();
        return pic;
    });
    public static Brush Get(string key) => (Brush)installed![key];
    public static void Apply(Skin next)
    {
        Current=next;
        var merged=Application.Current.Resources.MergedDictionaries;
        var built=Build(next);
        int index=installed==null?-1:merged.IndexOf(installed);
        installed=built;
        if(index<0) merged.Add(built); else merged[index]=built;
    }
    public static ResourceDictionary Build(Skin skin)
    {
        if(palettes.TryGetValue(skin,out var known))return known;
        bool summer=skin==Skin.Summer, paper=skin==Skin.Paper;
        var r=new ResourceDictionary();
        void Put(string key,object value)
        {
            if(value is Freezable f && f.CanFreeze) f.Freeze();
            r.Add(key,value);
        }
        static Color C(string hex)=>(Color)ColorConverter.ConvertFromString("#"+hex);
        static Brush B(string hex)=>new SolidColorBrush(C(hex));
        void Tone(string key,string ink,string sky,string light)=>Put(key,B(paper?light:summer?sky:ink));
        Tone("Accent","FF905F","FFAFDC","116E60");
        Tone("Dim","A2B2C5","B8BFDC","53615F");
        Tone("Line","283545","373F68","D7E1DE");
        Tone("Panel","101A26","1B2040","FFFFFF");
        Tone("Ink","101821","121630","F8FAF9");
        Tone("Base","0B111B","10132C","EEF2F1");
        Tone("Text","F3F6FB","F6F7FF","192622");
        Tone("Brand","FFF4E4","FFF3FB","172721");
        Tone("Subtle","8295AC","B5BADD","5E7069");
        Tone("Divider","394556","464976","D5DDDB");
        Tone("ButtonEdge","435267","485686","CAD7D1");
        Tone("ButtonDark","192433","272E56","FFFFFF");
        Tone("Hint","A8BACB","D1DCFB","566B64");
        Tone("ButtonText","E2E9F1","F1F2FF","20332F");
        Tone("Button","243243","353D66","E8EFEC");
        Tone("PrimaryText","33190F","2A163B","FFFFFF");
        Tone("PrimaryInk","221910","2A163B","FFFFFF");
        Tone("Tint","BECADA","C4CBEB","455653");
        Tone("CheckText","D4DEE9","DADFFF","253930");
        Tone("CheckEdge","66788E","939DCC","96ABA5");
        Tone("Field","101925","141936","FFFFFF");
        Tone("CheckMark","1D1D24","2F1746","FFFFFF");
        Tone("RowText","EEF4FA","F7F8FF","213432");
        Tone("Row","172332","212848","F5F8F7");
        Tone("RowOver","24354A","353D6B","ECF4F1");
        Tone("RowActive","322C2D","3D305D","E1F1EB");
        Tone("RowBorder","B57054","FF9DCA","40937D");
        Tone("Scroll","55657A","646F9E","A5B6B1");
        Tone("Selection","E5ECF5","E6E9FF","193E34");
        Tone("Field2","202E40","252C52","F8FAF9");
        Tone("FieldEdge","334459","455184","D6E1DD");
        Tone("Caret","BDD0DF","CED6FD","335048");
        Tone("Menu","1D293A","181F44","FFFFFF");
        Tone("MenuEdge","405268","455184","CAD7D1");
        Tone("MenuText","ECF3FA","E6EDFF","20342F");
        Tone("Hover","34465C","38406C","DEEAE5");
        Tone("Head","FFF3D9","FFF8FC","132923");
        Tone("HeadEdge","485368","434C7C","E4EBE8");
        Tone("HeadHover","FFE4B6","FFD7EA","75B4A0");
        Tone("HeadActive","D3A675","FFA9D3","88BDAB");
        Tone("ChapterShade","290B1019","24171947","00000000");
        Tone("ArrowBack","BF0D1722","BC202C65","E6F0ED");
        Tone("ArrowLine","FFF2D6","FFE6F3","375A50");
        Tone("TabText","A3B3C6","ACB8E2","61716D");
        Tone("TabDot","FFB574","FFB2DC","116E60");
        Tone("TabEdge","111A26","1A2143","FFFFFF");
        Tone("TabHover","FFEFCE","FFEAF3","0A483F");
        Tone("TabSelected","FFBC82","FFAFDA","116E60");
        Tone("SwitchText","E7ECF1","E9EDFF","21312C");
        Tone("SwitchBg","2E4056","3B4479","B6C6C0");
        Tone("SwitchLine","51627B","46518D","B6C6C0");
        Tone("SwitchLight","FFF6DE","FFFFFF","FFFFFF");
        Tone("SwitchOutline","FFB678","FFB1D8","116E60");
        Tone("SwitchWind","963F28","9E3875","D6ECE6");
        Tone("SwitchTint","FFD9A6","FFE3F7","18564B");
        Tone("Knob","FFE4AA","FFB9E4","116E60");
        Tone("Notch","A74D2D","63336A","FFFFFF");
        Tone("DemoWell","080F18","111532","EEF3F1");
        Tone("DemoSelect","394B5D","3D487A","FFFFFF");
        Tone("DemoInk","FFE5BB","FFE5FB","116E60");
        Tone("DemoOff","A6B4C2","BCC9F7","54625F");
        Tone("DemoGold","FFB782","FFABD7","196A60");
        Tone("DemoEdge","746353","535A97","DBE6E1");
        Tone("DemoBlank","1D2A39","21294E","F2F5F4");
        Tone("DemoBorder","384556","35416F","DCE5E1");
        Tone("Stripes","293644","313963","E1EAE6");
        Tone("TrimIcon","8B9BAD","B2BAE5","758D85");
        Tone("TrimText","A2B0BF","A9B4DE","4E645B");
        Tone("VideoIcon","9BAFC6","B1C1EB","39574D");
        Tone("Channel","29384B","303961","E1E9E6");
        Tone("PlayButton","36465B","373F68","E0E9E4");
        Tone("DurationPlate","60101B28","78121636","E4EFEA");
        Tone("DurationText","EFCC9B","FFC7EA","195A4B");
        Tone("Kept","80D0BA","8ADFF2","22745E");
        Tone("Source","99AFC7","A7BAE6","536E63");
        Tone("Note","B6C8DC","C4D2F7","50635E");
        Tone("Review","FFBA75","FFCDD4","994823");
        Tone("ReviewText","FFC98B","FFCAB7","924322");
        Tone("Headline","E2EAF4","EAF3FF","213D33");
        Tone("Footnote","ADBDCD","BDC6E8","586A63");
        Tone("IndexBg","B5402C","00000000","DFEDE9");
        Tone("IndexLine","F3885B","00000000","DFEDE9");
        Tone("Summary","E3E9E8","E2EAFF","536D62");
        Tone("Sheet","162532","20274B","FFFFFF");
        Tone("SheetBorder","796344","465287","E2EBE6");
        Tone("SettingIcon","F7B881","FFB1D4","24675A");
        Tone("SampleBg","0E1924","141C40","F4F8F6");
        Tone("SampleEdge","314357","404F81","D7E2DE");
        Tone("SampleAction","86D0C9","93DFFF","0D7363");
        Tone("SampleText","C6D5E3","C3D1FF","36514A");
        Tone("Readout","0C151F","171E40","F9FBFA");
        Tone("ReadoutEdge","354354","394778","D6E0DB");
        Tone("ReadoutText","FFCA99","FFC6E6","175949");
        Tone("ScaleNote","9BAEBE","AABAEA","52665E");
        Tone("State","BBCADA","C7CBED","465E56");
        Tone("Ready","85D5B5","84EBE6","147D64");
        Tone("GuideText","C5D1DF","C6D1EF","384F49");
        Tone("HelpHeading","F6EDDF","FFF3FC","142C24");
        Tone("QueueText","B7C3D0","C6D4ED","445D56");
        Tone("QueueIndex","FFBB87","FFC1E3","005E54");
        Tone("QueueFolder","A1ADBC","B8BFE3","5B7168");
        Tone("QueueFrame","0A1420","1A1F46","EEF4F1");
        Tone("QueuePrompt","FFDEB7","FFDCEC","0C594D");
        Tone("Remove","FFA7A7","FFADCB","A93245");
        Tone("HoverTint","19FFFFFF","21FFFFFF","120D604E");
        Tone("Mark","FFE1C4","FFDEF5","10554A");
        Tone("ClipNow","FFE4C4","84E7FF","1A302C");
        Tone("SoftLine","314052","3A4771","D9E5DF");
        Tone("SoftInk","9BAFC6","E6EFFF","47675F");
        Tone("ArrowAccent","FFBB82","FFA7D3","155848");
        Tone("TextGold","FFF2DB","FFDDEC","6EE0C0");
        Tone("LogoMark","FF8051","B497FF","218471");
        Tone("SmallHead","FFF2D7","FFFFFF","1A3731");
        Tone("SmallHeadBG","C60A121D","B01B2355","EEF7F2");
        Tone("TrackArt","536D7C","9491E5","667983");
        Tone("Pin","FF9757","FFA1DE","4A9983");
        Tone("PinBase","FFDE9A","FFC6ED","9FF3C3");
        Tone("TrackGold","FFE4CA","FFC6E6","116E60");
        Tone("SheetCut","101A24","10142B","FFFFFF");
        Tone("Subheader","FFAD72","FFC6EA","166151");
        Tone("AudioScale","62C8BB","87DFF3","1A7868");
        Tone("Ticks","45586D","506298","B0C5BD");
        Tone("Dots","1F4D52","355C89","D9EAE5");
        Tone("TintedGauge","FF9760","FFA6D8","116E60");
        Tone("PaperRing","FFDEA4","FFE1EE","304D45");
        Tone("Boost","445B70","44577C","597469");
        Tone("StatsShade","BD0A1320","C7131941","EFF5F2");
        Tone("StatsText","D5DFE8","E2E7FF","486459");
        Tone("ClipMark","FF9565","FFE3F9","DAFCF6");
        Put("DisplayFont",new FontFamily(skin==Skin.Ink ? "STKaiti, KaiTi, Microsoft YaHei UI":"Microsoft YaHei UI"));
        Put("HeaderFont",new FontFamily(skin==Skin.Ink ? "STXingkai, KaiTi, Microsoft YaHei UI":"Microsoft YaHei UI"));
        Put("RailWidth",new GridLength(summer?34:24));
        Put("Curve",new CornerRadius(paper?12:summer?17:4));
        Put("Chip",new CornerRadius(paper?8:summer?13:4));
        Put("CardFill",paper?B("FFFFFF"):summer?Gradient("232647","181D38","171D39","202643"):Gradient("192B36","101B28","101A26","162737"));
        Put("Sun",paper?B("116E60"):summer?Gradient("FFB5D6","FF8AC3","D89DFC"):Gradient("FFAE70","FF764A"));
        Put("TabLine",summer?Gradient("00E5BEFF","FFAFDF","00A4E1FF"):paper?B("116E60"):Gradient("00FCAB6E","FFD497","00FCAB6E"));
        Put("HeroShade",paper?Brushes.Transparent:summer?Gradient("DF10153A","A3151D48","00101D3F","0000101E"):Gradient("C706101C","98071320","000B1621","000B1621"));
        Put("BannerShade",paper?Brushes.Transparent:Gradient("DC070F19","AC071320","00091116","520B111B"));
        Put("HeroImage",paper?B("F5F8F7"):new ImageBrush(Image(summer?"Sakura":"Valley")){Stretch=Stretch.UniformToFill});
        Put("HeroCorner",new CornerRadius(summer?16:paper?11:4));
        Put("InkOnly",skin==Skin.Ink?Visibility.Visible:Visibility.Collapsed);
        Put("StandardMark",summer?Visibility.Collapsed:Visibility.Visible);
        Put("SummerOnly",summer?Visibility.Visible:Visibility.Collapsed);
        Put("PaperOnly",paper?Visibility.Visible:Visibility.Collapsed);
        Put("Illustrated",paper?Visibility.Collapsed:Visibility.Visible);
        Put("Flow",skin==Skin.Ink?"画卷":summer?"插画":"分组");
        Put("ChapterFontSize",skin==Skin.Ink?21d:summer?17d:15d);
        Put("DemoIcon",Geometry.Parse(skin==Skin.Ink?"M0 15 V0 Q4 -1 8 1 T16 1 Q14 10 8 7 T2 8 V15 Z":summer?"M8 0 L10 6 16 8 10 10 8 16 6 10 0 8 6 6 Z":"M2 1 L15 8 2 15 Z"));
        Put("RemoveIcon",Geometry.Parse(skin==Skin.Ink?"F0 M0 11 C0 -3 22 -3 22 11 Q22 16 17 16 V20 H14 V17 H12 V20 H10 V17 H8 V20 H5 V16 Q0 16 0 11 Z M4 9 A2.6 3 0 1 0 9 9 A2.6 3 0 1 0 4 9 Z M13 9 A2.6 3 0 1 0 18 9 A2.6 3 0 1 0 13 9 Z":"M3 5 L5 3 11 9 17 3 19 5 13 11 19 17 17 19 11 13 5 19 3 17 9 11 Z"));
        string[] names=["Cranes","Bridge","Moon"];
        double[] inkY=[.014,.386,.67], skyY=[.01,.341,.68];
        for(int i=0;i<3;i++)
        {
            Put("Index"+i,skin==Skin.Ink?"壹贰叁"[i].ToString():"0"+(i+1));
            Put("Scene"+i,skin==Skin.Ink?"存档 0"+(i+1):"片段 0"+(i+1));
            Brush Art(bool demo)
            {
                if(paper) return demo?new SolidColorBrush(C(new[]{"448177","457681","60788E"}[i])):B("F4F7F6");
                return new ImageBrush(Image(summer?"Skies":"Chapters")){
                    Stretch=Stretch.UniformToFill,
                    AlignmentX=demo?AlignmentX.Right:AlignmentX.Center,
                    AlignmentY=i==2?AlignmentY.Top:AlignmentY.Center,
                    Viewbox=demo?new Rect(.26,i/3d+.005,.73,.31):new Rect(0,summer?skyY[i]:inkY[i],1,.231)
                };
            }
            Put(names[i],Art(false)); Put("Demo"+names[i],Art(true));
        }
        Put("DialogArt",paper?B("193C38"):r["Bridge"]);
        Put("HelpArt",paper?B("193C38"):summer?r["Cranes"]:r["HeroImage"]);
        return palettes[skin]=r;
    }
    static LinearGradientBrush Gradient(params string[] colors)
    {
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        for(int i=0;i<colors.Length;i++) brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#"+colors[i]),i/(double)(colors.Length-1)));
        return brush;
    }
}
