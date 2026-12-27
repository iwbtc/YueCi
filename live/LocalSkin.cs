using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SpikeCut;

// Reader for local 612 x 354 PNG keyboard skins. JSON paths and executable settings are never used.
sealed class LocalSkin {
 const int W=612,H=354;
 sealed record Sprite(BitmapSource Pixels,Rect Area);
 readonly Dictionary<string,Lazy<Sprite>> layers=[];
 readonly Dictionary<string,Dictionary<int,string>> maps=[];
 public readonly string FileName;
 public int Count=>maps.Values.SelectMany(m=>m.Keys).Distinct().Count();
 static Sprite Decode(byte[] bytes){
  using var input=new MemoryStream(bytes,false);
  var png=new PngBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
  var bitmap=new FormatConvertedBitmap(png,PixelFormats.Pbgra32,null,0);
  var data=new byte[W*H*4];bitmap.CopyPixels(data,W*4,0);
  int x0=W,y0=H,x1=0,y1=0;
  for(int y=0;y<H;y++)for(int x=0;x<W;x++){
   if(data[4*(y*W+x)+3]==0)continue;
   x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=y;
  }
  if(x1<x0)throw new InvalidDataException("图层完全透明");
  int width=x1+1-x0,height=y1+1-y0;
  var cropped=new byte[width*height*4];
  for(int y=0;y<height;y++)Buffer.BlockCopy(data,((y+y0)*W+x0)*4,cropped,y*width*4,width*4);
  var image=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,cropped,width*4);image.Freeze();
  return new(image,new(x0,y0,width,height));
 }
 public LocalSkin(string path){
  FileName=Path.GetFullPath(path);
  if(!File.Exists(FileName)||new FileInfo(FileName).Length>1024*1024)throw new InvalidDataException("找不到可用的 config.json");
  using var doc=JsonDocument.Parse(File.ReadAllText(FileName),new(){AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});
  if(!doc.RootElement.TryGetProperty("keyboard",out var config))throw new InvalidDataException("缺少键盘配置");
  var root=Path.Combine(Path.GetDirectoryName(FileName)!,"img","keyboard");
  long remaining=24*1024*1024;
  void Add(string name,bool required){
   string file=Path.Combine(root,name+".png");
   if(!required&&!File.Exists(file))return;
   using var stream=File.OpenRead(file);
   if(stream.Length is <33 or >2097152||(remaining-=stream.Length)<0)throw new InvalidDataException("图层文件大小异常");
   var bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
   if(!bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||
      !bytes.AsSpan(12,4).SequenceEqual("IHDR"u8)||System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16))!=W||
      System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20))!=H)
    throw new InvalidDataException("需要 612 × 354 的 PNG 键盘图层");
   layers.Add(name,new(()=>Decode(bytes)));
   if(required)_=layers[name].Value;
  }
  foreach(var name in new[]{"cat","lefthand/leftup","righthand/rightup"})Add(name,true);
  foreach(string group in new[]{"lefthand","righthand"}){
   var map=maps[group]=new();int index=0;
   foreach(var keys in config.GetProperty(group).EnumerateArray()){
    if(index>=160)throw new InvalidDataException("键盘图层过多");
    string name=group+"/"+index++;Add(name,false);
    if(!layers.ContainsKey(name))continue;
    foreach(var value in keys.EnumerateArray()){
     if(!value.TryGetInt32(out var id))continue;
     if(id is 16 or 17 or 18){
      id=160+(id-16)*2;
      if(group=="righthand"||map.ContainsKey(id))id++;
     }
     if(Pad.ById.ContainsKey(id))map.TryAdd(id,name);
    }
   }
  }
  if(Count==0)throw new InvalidDataException("没有可识别的键盘图层");
 }
 public RenderTargetBitmap Draw(Pose pose,int width,int height,int desk=0){
  var visual=new DrawingVisual();
  RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
  using(var dc=visual.RenderOpen()){
   dc.PushTransform(new ScaleTransform(width/612d,height/360d));
   dc.PushTransform(new TranslateTransform(0,-11));
   bool Show(string name){
    try{
     var layer=layers[name].Value;dc.DrawImage(layer.Pixels,layer.Area);return true;
    }catch(Exception)when(name.Contains('/')&&!name.EndsWith("up")){return false;}
   }
   Show("cat");
   PawArt.DrawDesk(dc,desk,612,371,148,258);
   PawBoard.Draw(dc,pose.Lit);
   void Hand(string group,string up){
    var map=maps[group];
    foreach(int k in pose.Lit.OrderBy(k=>k==32))
     if(map.TryGetValue(k,out var img)&&Show(img))return;
    Show(group+"/"+up);
   }
   Hand("lefthand","leftup");Hand("righthand","rightup");
   dc.Pop();dc.Pop();
  }
  var frame=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
  frame.Render(visual);frame.Freeze();return frame;
 }
}
