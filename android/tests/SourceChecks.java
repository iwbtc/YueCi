package cn.yueci.editor;

import java.io.*;
import java.net.*;
import java.nio.file.Files;
import java.security.*;
import java.security.cert.Certificate;
import java.security.spec.ECGenParameterSpec;
import java.util.*;
import javax.net.ssl.HttpsURLConnection;
import cn.yueci.editor.UpdateSources.Source;
import cn.yueci.editor.UpdateFiles.Asset;

// Runs against an in-memory scripted HTTPS connection. Never contacts a server.
public final class SourceChecks {
    static final byte[] OK={1,2,3,4},BAD={4,3,2,1};
    static int count;
    static void test(boolean ok,String label){
        if(!ok)throw new AssertionError(label);
        System.out.println("PASS "+label);count++;
    }
    interface Action {void run()throws Exception;}
    static void rejected(Action action)throws Exception{
        try{action.run();}catch(IOException expected){return;}
        throw new AssertionError("unexpected success");
    }
    static String validate(byte[] content)throws IOException{
        if(!Arrays.equals(content,OK))throw new IOException("bad manifest");
        return "ok";
    }
    static class Response extends HttpsURLConnection {
        final int code;
        final byte[] bytes;
        final String location;
        final long size;
        boolean closed;
        Response(URL url,int code,byte[] bytes,long size,String location){
            super(url);this.code=code;this.bytes=bytes;this.size=size;this.location=location;
        }
        public void connect(){}
        public void disconnect(){closed=true;}
        public boolean usingProxy(){return false;}
        public int getResponseCode()throws IOException{
            if(getInstanceFollowRedirects()||getConnectTimeout()<=0||getReadTimeout()<=0||
                getRequestProperty("Authorization")!=null||getRequestProperty("Cookie")!=null)
                throw new AssertionError("unsafe connection");
            if(code==-1)throw new SocketTimeoutException();
            if(code==-2)throw new UnknownHostException();
            return code;
        }
        public InputStream getInputStream(){return new ByteArrayInputStream(bytes);}
        public String getHeaderField(String key){return "Location".equals(key)?location:null;}
        public long getContentLengthLong(){return size;}
        public String getCipherSuite(){return null;}
        public Certificate[] getLocalCertificates(){return null;}
        public Certificate[] getServerCertificates(){return null;}
    }
    static final class Script implements UpdateSources.Connector {
        final List<Response> queue=new ArrayList<>();
        final List<String> switches=new ArrayList<>();
        int used;
        Script give(String url,int code,byte[] data,long size,String location)throws Exception{
            queue.add(new Response(new URL(url),code,data,size,location));return this;
        }
        Script give(String url,int code)throws Exception{return give(url,code,OK,OK.length,null);}
        Script redirect(String url,String to)throws Exception{return give(url,302,null,0,to);}
        public HttpsURLConnection open(URL url){
            if(used==queue.size())throw new AssertionError("unexpected connection to "+url);
            Response result=queue.get(used++);
            if(!result.getURL().toString().equals(url.toString()))throw new AssertionError("wrong URL "+url);
            return result;
        }
        UpdateSources routes(boolean backup,Source source){
            return new UpdateSources(backup,source,(s,retry)->switches.add(s.name()+(retry?"*":"")),this);
        }
        UpdateSources routes(){return routes(true,Source.DIRECT);}
        boolean complete(){
            for(Response r:queue)if(!r.closed)return false;
            return used==queue.size();
        }
    }
    public static void main(String[] args)throws Exception{
        String index=UpdateFiles.INDEX,proxy="https://gh-proxy.com/",mirror=proxy+index;
        Script normal=new Script().give(index,200);
        test("ok".equals(normal.routes().check(SourceChecks::validate))&&normal.complete(),"direct check avoids mirror");
        Script missing=new Script().give(index,404);
        test(missing.routes().check(SourceChecks::validate)==null&&missing.complete(),"direct 404 means not yet published");
        Script mirrorMissing=new Script().give(index,-1).give(mirror,404);
        rejected(()->mirrorMissing.routes().check(SourceChecks::validate));
        test(mirrorMissing.complete(),"mirror 404 cannot hide a failed primary");
        for(int code:new int[]{-1,-2,403,429,503}){
            Script errors=new Script().give(index,code).give(mirror,200);
            UpdateSources access=errors.routes();
            test("ok".equals(access.check(SourceChecks::validate))&&errors.complete()&&access.source()==Source.BACKUP
                &&errors.switches.equals(Arrays.asList("DIRECT","BACKUP*")),"check failover on "+code);
        }
        Script off=new Script().give(index,502);
        rejected(()->off.routes(false,Source.BACKUP).check(SourceChecks::validate));
        test(off.complete(),"disabled fallback only uses direct connection");
        Script html=new Script().give(index,200,BAD,4,null).give(mirror,200);
        test("ok".equals(html.routes().check(SourceChecks::validate))&&html.complete(),"invalid page does not block retry");
        Script truncated=new Script().give(index,200,OK,55,null).give(mirror,200);
        test("ok".equals(truncated.routes().check(SourceChecks::validate))&&truncated.complete(),"truncated metadata");
        KeyPairGenerator gen=KeyPairGenerator.getInstance("EC");
        gen.initialize(new ECGenParameterSpec("secp256r1"));
        KeyPair keys=gen.generateKeyPair();
        Signature sign=Signature.getInstance("SHA256withECDSA");
        sign.initSign(keys.getPrivate());sign.update(OK);
        byte[] signature=sign.sign();
        UpdateSources.Verify<String> verify=content->{
            UpdateFiles.verify(keys.getPublic().getEncoded(),content,signature);
            return "verified";
        };
        Script badMirror=new Script().give(index,-1).give(mirror,200,BAD,4,null);
        rejected(()->badMirror.routes().check(verify));
        test(badMirror.complete(),"unsigned or corrupt mirror cannot supply release data");
        String cdn="https://release-assets.githubusercontent.com/release?private=token";
        Script cdnDown=new Script().redirect(index,cdn).give(cdn,502).give(mirror,200);
        test("verified".equals(cdnDown.routes().check(verify))&&cdnDown.complete(),"retry never forwards GitHub redirect query");
        for(String unsafe:new String[]{"http://github.com/file","https://github.com.fake.test/file",
                "https://user@github.com/file","https://github.com:8888/file",mirror}){
            Script redirect=new Script().redirect(index,unsafe);
            rejected(()->redirect.routes(false,Source.DIRECT).check(SourceChecks::validate));
            test(redirect.complete(),"direct untrusted or cross-source redirect rejected "+unsafe);
        }
        Script evil=new Script().give(index,-1).redirect(mirror,"https://gh-proxy.com.example.com/");
        rejected(()->evil.routes().check(SourceChecks::validate));
        test(evil.complete(),"mirror redirect host must match exactly");
        File output=File.createTempFile("updater-source-test-",".bin");
        try{
            Files.write(output.toPath(),OK);
            Asset patch=new Asset("fix.ycd",OK.length,UpdateFiles.hash(output));
            String version="2.4.17",url=patch.url(version),alternate=proxy+url;
            Script chosen=new Script().give(index,-1).give(mirror,200).give(alternate,200);
            UpdateSources session=chosen.routes();
            session.check(SourceChecks::validate);
            chosen.routes(true,session.source()).download(version,patch,output,(s,n)->{});
            test(chosen.complete()&&Arrays.equals(Files.readAllBytes(output.toPath()),OK),"first mirror check selects mirror for attachment");
            Script reverse=new Script().give(alternate,404).give(url,200);
            reverse.routes(true,Source.BACKUP).download(version,patch,output,(s,n)->{});
            test(reverse.complete(),"attachment 404 retries only that asset via direct");
            for(byte[] data:new byte[][]{BAD,new byte[]{0},new byte[]{1,2,3,4,5}}){
                Script wrong=new Script().give(url,200,data,-1,null).give(alternate,200);
                wrong.routes().download(version,patch,output,(s,n)->{});
                test(wrong.complete()&&Arrays.equals(Files.readAllBytes(output.toPath()),OK),
                    "bad payload of length "+data.length+" retried with original expected SHA-256");
            }
            Script both=new Script().give(url,200,BAD,4,null).give(alternate,200,BAD,4,null);
            rejected(()->both.routes().download(version,patch,output,(s,n)->{}));
            test(both.complete(),"reject corrupt payloads from both sources");
            Script cancelled=new Script().give(url,200,BAD,4,null);
            UpdateSources stopping=cancelled.routes();
            rejected(()->stopping.download(version,patch,output,(s,n)->stopping.cancel()));
            test(cancelled.complete(),"cancelled download never retries");
            Script interrupted=new Script().give(index,200);
            try{
                rejected(()->interrupted.routes().check(content->{Thread.currentThread().interrupt();throw new IOException();}));
                test(interrupted.complete(),"interrupted check never retries");
            }finally{Thread.interrupted();}
        }finally{output.delete();}
        System.out.println(count+" source checks passed");
    }
}
