package cn.yueci.editor;

import java.io.*;
import java.security.*;
import java.security.spec.X509EncodedKeySpec;
import java.util.*;
import java.util.zip.GZIPInputStream;

// No Android dependencies. Work on the signed APK as opaque bytes, including
// compressed resources, zip alignment and the APK signing block.
final class UpdateFiles {
    static final int BUFFER=64*1024, MAX_APK=128*1024*1024;
    static final String HOST="https://github.com/iwbtc/YueCi/releases/";
    static final String INDEX=HOST+"latest/download/YueCi-Update-v1.json";
    static final class Asset {
        final String name,sha;
        final long size;
        Asset(String name,long size,String sha) throws IOException {
            if(!name.matches("[a-zA-Z0-9][a-zA-Z0-9._-]{0,160}")||size<=0||size>MAX_APK||
               !sha.matches("[0-9a-f]{64}"))throw new IOException("invalid asset");
            this.name=name;this.size=size;this.sha=sha;
        }
        String url(String version) throws IOException {
            components(version);return HOST+"download/v"+version+"/"+name;
        }
        void check(File file) throws IOException {
            if(file.length()!=size||!sha.equals(hash(file)))throw new IOException("file mismatch");
        }
    }
    static int[] components(String value) throws IOException {
        if(!value.matches("[0-9]{1,6}\\.[0-9]{1,6}\\.[0-9]{1,6}"))throw new IOException("invalid version");
        String[] p=value.split("\\.");
        return new int[]{Integer.parseInt(p[0]),Integer.parseInt(p[1]),Integer.parseInt(p[2])};
    }
    static boolean newer(String version,String installed) throws IOException {
        int[] a=components(version),b=components(installed);
        for(int i=0;i<a.length;i++)if(a[i]!=b[i])return a[i]>b[i];
        return false;
    }
    static void verify(byte[] publicKey,byte[] message,byte[] signature) throws GeneralSecurityException {
        Signature check=Signature.getInstance("SHA256withECDSA");
        check.initVerify(KeyFactory.getInstance("EC").generatePublic(new X509EncodedKeySpec(publicKey)));
        check.update(message);
        if(!check.verify(signature))throw new SignatureException("update signature");
    }
    static void active() throws InterruptedIOException {
        if(Thread.currentThread().isInterrupted())throw new InterruptedIOException("cancelled");
    }
    static String hash(File file) throws IOException {
        MessageDigest digest;
        try{digest=MessageDigest.getInstance("SHA-256");}
        catch(NoSuchAlgorithmException e){throw new IOException(e);}
        byte[] buf=new byte[BUFFER];
        try(InputStream in=new FileInputStream(file)){
            for(int n;(n=in.read(buf))!=-1;){active();digest.update(buf,0,n);}
        }
        StringBuilder text=new StringBuilder(64);
        for(byte b:digest.digest())text.append(String.format(Locale.ROOT,"%02x",b&255));
        return text.toString();
    }
    static byte[] limited(InputStream in,int limit) throws IOException {
        ByteArrayOutputStream out=new ByteArrayOutputStream();
        byte[] buf=new byte[8192];
        for(int n;(n=in.read(buf))!=-1;){
            active();
            if(n>limit-out.size())throw new IOException("oversized metadata");
            out.write(buf,0,n);
        }
        return out.toByteArray();
    }
    // The caller supplies a new, private temporary output. Never modify the
    // installed copy. Bounds are checked before reading any instruction data.
    static void rebuild(File base,File patch,File output,Asset expected) throws IOException {
        if(base.getCanonicalFile().equals(output.getCanonicalFile())||
           patch.getCanonicalFile().equals(output.getCanonicalFile()))throw new IOException("invalid output");
        boolean ok=false;
        try{
            try(RandomAccessFile old=new RandomAccessFile(base,"r");
                DataInputStream delta=new DataInputStream(new BufferedInputStream(
                    new GZIPInputStream(new BufferedInputStream(new FileInputStream(patch)))));
                OutputStream out=new BufferedOutputStream(new FileOutputStream(output))){
                if(delta.readInt()!=0x59434431)throw new IOException("invalid YCD1 header");
                long remaining=expected.size;
                byte[] buf=new byte[BUFFER];
                for(int ops=0;;ops++){
                    active();
                    int op=delta.readUnsignedByte();
                    if(op==0)break;
                    if(ops>=65536||(op!=1&&op!=2))throw new IOException("invalid instruction");
                    int offset=op==1?delta.readInt():0;
                    int length=delta.readInt();
                    if(length<=0||length>remaining||offset<0||(op==1&&(long)offset+length>old.length()))
                        throw new IOException("invalid range");
                    if(op==1)old.seek(offset);
                    remaining-=length;
                    while(length>0){
                        active();
                        int n=Math.min(length,buf.length);
                        if(op==1)old.readFully(buf,0,n);else delta.readFully(buf,0,n);
                        out.write(buf,0,n);length-=n;
                    }
                }
                if(remaining!=0||delta.read()!=-1)throw new IOException("incomplete patch");
            }
            expected.check(output);ok=true;
        }finally{if(!ok)output.delete();}
    }
}
