package cn.yueci.editor;
final class Clip {
    final int source; final String why;
    final double originalStart,originalEnd;
    double start,end;
    boolean keep,originalKeep;
    Clip(int s,double a,double b,String why,boolean chosen){source=s;originalStart=start=a;originalEnd=end=b;this.why=why;originalKeep=keep=chosen;}
}
