package cn.yueci.editor;

import java.io.*;
import java.net.*;
import javax.net.ssl.HttpsURLConnection;
import cn.yueci.editor.UpdateFiles.Asset;

// One check or download, no Android dependencies. Only a canonical public
// release URL may be sent to the fallback, never a redirect's signed URL.
final class UpdateSources {
    static final String PROXY_HOST="gh-proxy.com";
    enum Source {
        DIRECT("GitHub"), BACKUP("GH-Proxy");
        final String label;
        Source(String label){this.label=label;}
        URL start(String canonical)throws IOException {
            if(!canonical.startsWith(UpdateFiles.HOST)||canonical.indexOf('?')>=0||canonical.indexOf('#')>=0)
                throw new IOException("unexpected update URL");
            return new URL(this==DIRECT?canonical:"https://"+PROXY_HOST+"/"+canonical);
        }
        boolean allowed(URL url){
            String host=url.getHost();
            if(!"https".equalsIgnoreCase(url.getProtocol())||url.getUserInfo()!=null||
                (url.getPort()!=-1&&url.getPort()!=443))return false;
            if(this==BACKUP)return host.equalsIgnoreCase(PROXY_HOST);
            return host.equalsIgnoreCase("github.com")||host.equalsIgnoreCase("release-assets.githubusercontent.com")
                ||host.equalsIgnoreCase("objects.githubusercontent.com")||host.equalsIgnoreCase("github-releases.githubusercontent.com");
        }
    }
    interface Connector {HttpsURLConnection open(URL url)throws IOException;}
    interface Status {void connecting(Source source,boolean retry);}
    interface Progress {void changed(Source source,int percent);}
    interface Verify<T> {T parse(byte[] manifest)throws Exception;}
    private interface Read<T> {T read(HttpsURLConnection response)throws IOException;}
    private final boolean backup;
    private final Status status;
    private final Connector transport;
    private volatile boolean cancelled;
    private Source preferred;
    UpdateSources(boolean backup,Source first,Status status){
        this(backup,first,status,url->(HttpsURLConnection)url.openConnection());
    }
    UpdateSources(boolean backup,Source first,Status status,Connector transport){
        this.backup=backup;this.preferred=backup?first:Source.DIRECT;
        this.status=status;this.transport=transport;
    }
    Source source(){return preferred;}
    void cancel(){cancelled=true;}
    private void active()throws InterruptedIOException {
        if(cancelled)throw new InterruptedIOException("cancelled");
        UpdateFiles.active();
    }
    private HttpsURLConnection open(Source route,String canonical,boolean index)throws IOException {
        URL next=route.start(canonical);
        for(int i=0;i<6;i++){
            active();
            if(!route.allowed(next))throw new IOException("unexpected redirect");
            HttpsURLConnection c=transport.open(next);
            boolean ready=false;
            try{
                c.setInstanceFollowRedirects(false);
                c.setConnectTimeout(backup&&route==Source.DIRECT?5000:9000);
                c.setReadTimeout(index?7500:15000);c.setUseCaches(false);
                c.setRequestProperty("User-Agent","YueCi-Android-Update");
                c.setRequestProperty("Accept-Encoding","identity");
                int code=c.getResponseCode();
                active();
                // Only GitHub itself can report a not-yet-published feed.
                if(index&&route==Source.DIRECT&&code==404)return null;
                if(code==200){ready=true;return c;}
                String loc=c.getHeaderField("Location");
                if((code!=301&&code!=302&&code!=303&&code!=307&&code!=308)||loc==null)
                    throw new IOException("HTTP "+code);
                next=new URL(next,loc);
            }finally{if(!ready)c.disconnect();}
        }
        throw new IOException("excessive redirects");
    }
    private <T>T get(String canonical,boolean index,Read<T> read)throws IOException {
        for(int attempt=0;;attempt++){
            active();
            status.connecting(preferred,attempt!=0);
            try{
                HttpsURLConnection connection=open(preferred,canonical,index);
                if(connection==null)return null;
                try{
                    T result=read.read(connection);
                    active();
                    return result;
                }finally{connection.disconnect();}
            }catch(IOException e){
                active();
                if(!backup||attempt!=0)throw e;
                preferred=preferred==Source.DIRECT?Source.BACKUP:Source.DIRECT;
            }
        }
    }
    <T>T check(Verify<T> verify)throws IOException {
        return get(UpdateFiles.INDEX,true,c->{
            long length=c.getContentLengthLong();
            int limit=512*1024;
            if(length>limit)throw new IOException("oversized metadata");
            byte[] response;
            try(InputStream in=c.getInputStream()){response=UpdateFiles.limited(in,limit);}
            if(length>=0&&response.length!=length)throw new IOException("incomplete metadata");
            active();
            try{return verify.parse(response);}
            catch(Exception e){throw new IOException("invalid metadata",e);}
        });
    }
    void download(String version,Asset selected,File output,Progress progress)throws IOException {
        get(selected.url(version),false,c->{
            // A retry truncates only this private temporary file. Previously
            // verified data and the installed APK are never touched.
            try(InputStream in=c.getInputStream();OutputStream out=new FileOutputStream(output)){
                long length=c.getContentLengthLong(),total=0;
                if(length>=0&&length!=selected.size)throw new IOException("size mismatch");
                byte[] buf=new byte[UpdateFiles.BUFFER];
                int percent=-1;
                for(int n;(n=in.read(buf))!=-1;){
                    active();
                    if((total+=n)>selected.size)throw new IOException("oversized update");
                    out.write(buf,0,n);
                    int value=(int)(100*total/selected.size);
                    if(value!=percent){percent=value;progress.changed(preferred,value);}
                }
                if(total!=selected.size)throw new IOException("incomplete download");
            }
            selected.check(output);
            return null;
        });
    }
}
