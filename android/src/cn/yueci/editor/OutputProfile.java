package cn.yueci.editor;
import android.content.SharedPreferences;
import android.net.Uri;
import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.util.regex.*;

final class OutputProfile {
    static final int[] HEIGHT={0,540,720,800,1080,1440,2160}, RATE={0,24,25,30,50,60}, KBPS={128,192,256,320};
    int height=800,fps=30,quality=1,kbps=192;
    boolean automatic,reveal;
    String pattern="{原名}_{类型}";
    Uri tree;
    OutputProfile(){}
    OutputProfile(SharedPreferences p){
        height=p.getInt("height",p.getInt("w",1280)==960?540:800);
        fps=p.getInt("fps",30);quality=p.getInt("quality",1);kbps=p.getInt("kbps",192);
        automatic=p.getBoolean("automatic",false);reveal=p.getBoolean("reveal",false);
        pattern=p.getString("pattern",pattern);
        String dir=p.getString("folder",null);if(dir!=null)tree=Uri.parse(dir);
    }
    void save(SharedPreferences p){
        p.edit().putInt("height",height).putInt("fps",fps).putInt("quality",quality).putInt("kbps",kbps)
          .putBoolean("automatic",automatic).putBoolean("reveal",reveal).putString("pattern",pattern)
          .putString("folder",tree==null?null:tree.toString()).apply();
    }
    void apply(VideoEngine e){e.height=height;e.fps=fps;e.quality=quality;e.audioKbps=kbps;}
    boolean sameFormat(OutputProfile p){return height==p.height&&fps==p.fps&&quality==p.quality&&kbps==p.kbps;}
    String folder(){
        if(tree==null)return "相册 · Movies / 越刺";
        String name=tree.getLastPathSegment();
        return name==null?"已选文件夹":name.replaceFirst("^primary:","内部存储 / ");
    }
    String name(String input,boolean multi){
        String stem=pattern.trim().replaceFirst("(?i)\\.mp4$","").trim();
        String illegal="[\\\\/:*?\"<>|\\p{Cntrl}]";
        if(stem.isEmpty()||Pattern.compile(illegal).matcher(stem).find())
            throw new IllegalArgumentException("请输入有效文件名，不能含斜杠或特殊符号");
        String original=input.replaceFirst("\\.[^.]+$","").replaceAll(illegal,"_");
        Matcher matcher=Pattern.compile("\\{[^{}]*\\}|[{}]").matcher(stem);
        StringBuffer buf=new StringBuffer();
        LocalDateTime now=LocalDateTime.now();
        while(matcher.find()){
            String value;
            switch(matcher.group()){
                case "{原名}":value=original;break;
                case "{类型}":value=multi?"越刺合剪":"越刺";break;
                case "{日期}":value=now.format(DateTimeFormatter.ofPattern("yyyy-MM-dd"));break;
                case "{时间}":value=now.format(DateTimeFormatter.ofPattern("HH-mm-ss"));break;
                default:throw new IllegalArgumentException("可使用 {原名}、{类型}、{日期}、{时间}");
            }
            matcher.appendReplacement(buf,Matcher.quoteReplacement(value));
        }
        String n=matcher.appendTail(buf).toString().trim();
        if(n.isEmpty()||n.endsWith(".")||n.getBytes(java.nio.charset.StandardCharsets.UTF_8).length>238)
            throw new IllegalArgumentException("请缩短文件名并避免以句点结尾");
        return n+".mp4";
    }
}
