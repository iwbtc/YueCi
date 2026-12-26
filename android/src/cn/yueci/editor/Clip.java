package cn.yueci.editor;
final class Clip {
    final int source; final String why;
    double start,end;
    boolean keep;
    Clip(int s,double a,double b,String why,boolean chosen){source=s;start=a;end=b;this.why=why;keep=chosen;}
}
