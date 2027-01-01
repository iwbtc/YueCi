package cn.yueci.editor;

import java.io.*;
import java.nio.file.Files;
import java.security.*;
import java.security.spec.ECGenParameterSpec;
import java.util.Arrays;
import java.util.zip.GZIPOutputStream;
import cn.yueci.editor.UpdateFiles.Asset;

// No network, Android runtime, release credentials or package installation.
public final class UpdateChecks {
    interface Attempt {void run()throws Exception;}
    static void require(boolean condition){if(!condition)throw new AssertionError();}
    static void reject(Attempt action)throws Exception{
        try{action.run();}
        catch(IOException|GeneralSecurityException expected){return;}
        throw new AssertionError("invalid update accepted");
    }
    static byte[] bytes(File path)throws IOException{return Files.readAllBytes(path.toPath());}
    static Asset expected(File file)throws IOException{
        return new Asset("YueCi.apk",file.length(),UpdateFiles.hash(file));
    }
    static void write(File file,int... data)throws IOException{
        try(OutputStream out=new GZIPOutputStream(new FileOutputStream(file))){
            out.write(new byte[]{'Y','C','D','1'});
            for(int b:data)out.write(b);
        }
    }
    static void patch(File old,File delta,File target)throws Exception{
        File result=File.createTempFile("yueci-test-",".apk");
        try{
            UpdateFiles.rebuild(old,delta,result,expected(target));
            require(Arrays.equals(bytes(result),bytes(target)));
            System.out.println("PASS exact APK reconstruction ("+delta.length()+" downloaded / "+target.length()+" total)");
        }finally{result.delete();}
    }
    public static void main(String[] args)throws Exception{
        if(args.length==4&&args[0].equals("--patch")){
            patch(new File(args[1]),new File(args[2]),new File(args[3]));return;
        }
        if(args.length==4&&args[0].equals("--signature")){
            UpdateFiles.verify(bytes(new File(args[1])),bytes(new File(args[2])),bytes(new File(args[3])));
            System.out.println("PASS release signature");return;
        }
        require(UpdateFiles.newer("2.4.10","2.4.9"));
        require(!UpdateFiles.newer("2.4.10","2.4.10"));
        require(!UpdateFiles.newer("2.4.99","2.5.0"));
        String sha=String.format("%064d",0);
        Asset apk=new Asset("YueCi-2.4.16-Android.apk",123,sha);
        require(apk.url("2.4.16").equals("https://github.com/iwbtc/YueCi/releases/download/v2.4.16/YueCi-2.4.16-Android.apk"));
        reject(()->apk.url("2.4.16/x"));
        reject(()->new Asset("../other",123,sha));
        reject(()->new Asset("test",1,"bad"));
        reject(()->new Asset("test",UpdateFiles.MAX_APK+1L,sha));
        reject(()->UpdateFiles.limited(new ByteArrayInputStream(new byte[11]),10));
        KeyPairGenerator gen=KeyPairGenerator.getInstance("EC");
        gen.initialize(new ECGenParameterSpec("secp256r1"));
        KeyPair pair=gen.generateKeyPair();
        byte[] message={1,2,3},key=pair.getPublic().getEncoded();
        Signature signer=Signature.getInstance("SHA256withECDSA");
        signer.initSign(pair.getPrivate());signer.update(message);
        byte[] signature=signer.sign();
        UpdateFiles.verify(key,message,signature);
        message[0]=0;
        reject(()->UpdateFiles.verify(key,message,signature));
        System.out.println("PASS version, bounds, release URL, manifest signature");
        File dir=Files.createTempDirectory("yueci-updates").toFile();
        File old=new File(dir,"old"),delta=new File(dir,"delta"),target=new File(dir,"target"),out=new File(dir,"out");
        try{
            byte[] original={5,6,7,8};
            Files.write(old.toPath(),original);
            Files.write(target.toPath(),new byte[]{6,7,8,9,10,5});
            Asset full=expected(target);
            write(delta,1,0,0,0,1,0,0,0,3,2,0,0,0,2,9,10,1,0,0,0,0,0,0,0,1,0);
            patch(old,delta,target);
            reject(()->UpdateFiles.rebuild(old,delta,old,full));
            reject(()->UpdateFiles.rebuild(old,delta,delta,full));
            reject(()->UpdateFiles.rebuild(old,delta,out,new Asset("bad",6,sha)));
            reject(()->UpdateFiles.rebuild(old,delta,out,new Asset("bad",5,full.sha)));
            Thread.currentThread().interrupt();
            try{reject(()->UpdateFiles.rebuild(old,delta,out,full));}
            finally{Thread.interrupted();}
            int[][] malformed={
                {1,0,0,0,2,0,0,0,3,0},{1,255,255,255,255,0,0,0,1,0},
                {2,0,0,0,0,0},{2,255,255,255,255,0},{2,0,0,0,7,0},
                {2,0,0,0,6,6,7},{2,0,0,0,6,6,7,8,9,10,5},
                {2,0,0,0,6,6,7,8,9,10,5,0,1},{0},{9}
            };
            Attempt rebuild=()->UpdateFiles.rebuild(old,delta,out,full);
            for(int[] data:malformed){
                write(delta,data);reject(rebuild);require(!out.exists());
            }
            Files.write(delta.toPath(),original);reject(rebuild);
            require(!out.exists()&&Arrays.equals(bytes(old),original));
            System.out.println("PASS malformed patches, output mismatch, cancellation and cleanup");
        }finally{
            old.delete();delta.delete();target.delete();out.delete();dir.delete();
        }
    }
}
