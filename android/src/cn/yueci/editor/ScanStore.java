package cn.yueci.editor;

import android.content.Context;
import android.content.res.AssetFileDescriptor;
import android.system.Os;
import android.system.StructStat;
import java.io.*;
import java.security.*;
import java.util.*;

// Independent, versioned records. Never write source bytes, URIs or audio
// templates to disk. An unseekable or unstable document is simply rescanned.
final class ScanStore {
    static final int VERSION=0x59430101;
    static final long MAX=48L*1024*1024;
    final File dir,visual,audio;
    final byte[] identity;
    final int ticks;
    ScanStore(File dir,byte[] identity,int ticks,ScanRules cfg)throws IOException{
        this.dir=dir;this.identity=identity;this.ticks=ticks;
        // Keep the independent audio cache, replace the older visual records.
        visual=path("frames-progress-v3-"+cfg.layout+"-"+cfg.fast,null);
        audio=path("sound",cfg.effect);
    }
    static MessageDigest digest(){
        try{return MessageDigest.getInstance("SHA-256");}
        catch(NoSuchAlgorithmException ex){throw new AssertionError(ex);}
    }
    File path(String kind,float[] effect)throws IOException{
        MessageDigest sha=digest();
        sha.update(identity);
        ByteArrayOutputStream bytes=new ByteArrayOutputStream();
        try(DataOutputStream out=new DataOutputStream(bytes)){
            out.writeInt(VERSION);out.writeUTF(kind);out.writeInt(ticks);
            if(effect!=null)for(float v:effect)out.writeFloat(v);
        }
        StringBuilder hex=new StringBuilder();
        for(byte b:sha.digest(bytes.toByteArray()))hex.append(Integer.toHexString((b&255)+256),1,3);
        return new File(dir,hex+".scn");
    }
    static byte[] identify(Context ctx,VideoEngine.Source src){
        try(AssetFileDescriptor asset=ctx.getContentResolver().openAssetFileDescriptor(src.uri,"r")){
            if(asset==null)return null;
            FileDescriptor fd=asset.getFileDescriptor();
            StructStat stat=Os.fstat(fd);
            long start=asset.getStartOffset(),size=asset.getLength();
            if(stat.st_mtime<=0||size<=0||start<0||size>stat.st_size-start)return null;
            ByteArrayOutputStream bytes=new ByteArrayOutputStream();
            try(DataOutputStream out=new DataOutputStream(bytes)){
                out.writeUTF(src.uri.toString());
                out.writeLong(src.duration);out.writeLong(stat.st_mtime);out.writeLong(stat.st_mtim.tv_nsec);
                out.writeLong(start);out.writeLong(size);
                byte[] part=new byte[(int)Math.min(size,4096)];
                long end=size-part.length;
                for(long offset:new long[]{0,end/2,end}){
                    if(Os.pread(fd,part,0,part.length,start+offset)!=part.length)return null;
                    out.write(part);
                }
            }
            return digest().digest(bytes.toByteArray());
        }catch(Exception unavailable){return null;}
    }
    static ScanStore open(Context ctx,VideoEngine.Source src,int ticks,ScanRules cfg){
        if(!cfg.cache)return null;
        byte[] id=identify(ctx,src);
        if(id==null)return null;
        try{return new ScanStore(new File(ctx.getCacheDir(),"scan"),id,ticks,cfg);}
        catch(IOException|SecurityException ex){return null;}
    }
    boolean unchanged(Context ctx,VideoEngine.Source src){
        return Arrays.equals(identity,identify(ctx,src));
    }
    boolean load(Detector d,boolean sound){
        File file=sound?audio:visual;
        if(sound)d.hits.clear();else{d.frames.clear();d.stretched=false;}
        try{
            long size=file.length();
            if(size<40||size>MAX)return false;
            MessageDigest hash=digest();
            try(DataInputStream in=new DataInputStream(new DigestInputStream(
                    new BufferedInputStream(new FileInputStream(file),65536),hash))){
                if(in.readInt()!=VERSION)return false;
                int n=in.readInt();
                if(n<0||n>(sound?ticks/4+2:ticks)||size!=recordSize(n,sound))return false;
                boolean stretched=!sound&&in.readBoolean();
                for(int i=0;i<n;i++){
                    if(sound){
                        double time=in.readDouble(),score=in.readDouble();
                        if(!(time>=0&&time<=ticks/30d+1&&score>=.619&&score<=2))throw new IOException();
                        d.hits.add(new SoundMatch.Hit(time,score));
                    }else{
                        int count=in.readInt();
                        double x=in.readDouble(),y=in.readDouble();
                        int dim=in.readUnsignedByte(),result=in.readUnsignedByte();
                        int item1=in.readShort(),item2=in.readShort();
                        if(count< -2||count>999999||!(x>=-1&&x<1000&&y>=-1&&y<1000)||dim>167||result>1||
                            item1< -1||item1>999||item2< -1||item2>999)throw new IOException();
                        d.frames.add(count==-1&&dim==0&&result==0&&item1<0&&item2<0?
                            Detector.MISS:new Detector.Point(count,x,y,dim,result!=0,item1,item2));
                    }
                }
                byte[] actual=hash.digest(),expected=new byte[32];
                in.readFully(expected);
                if(!MessageDigest.isEqual(actual,expected)||in.read()!=-1)throw new IOException();
                if(!sound){d.validate(ticks);d.stretched=stretched;}
                return true;
            }
        }catch(IOException|SecurityException invalid){
            if(sound)d.hits.clear();else d.frames.clear();
            return false;
        }
    }
    static long recordSize(int n,boolean sound){return sound?40L+16L*n:41L+26L*n;}
    void store(Detector d,boolean sound){
        File temp=null;
        int n=sound?d.hits.size():d.frames.size();
        if(recordSize(n,sound)>MAX)return;
        try{
            if(!dir.isDirectory()&&!dir.mkdirs())return;
            temp=File.createTempFile("scan-",".tmp",dir);
            MessageDigest hash=digest();
            try(DataOutputStream out=new DataOutputStream(new DigestOutputStream(
                    new BufferedOutputStream(new FileOutputStream(temp),65536),hash))){
                out.writeInt(VERSION);out.writeInt(n);
                if(sound){
                    for(SoundMatch.Hit hit:d.hits){out.writeDouble(hit.time);out.writeDouble(hit.score);}
                }else{
                    out.writeBoolean(d.stretched);
                    for(Detector.Point p:d.frames){
                        out.writeInt(p.count);out.writeDouble(p.x);out.writeDouble(p.y);out.writeByte(p.dimLevel);
                        out.writeBoolean(p.result);out.writeShort(p.item1);out.writeShort(p.item2);
                    }
                }
                out.write(hash.digest());
            }
            if(!temp.renameTo(sound?audio:visual))return;
            temp=null;
            File[] files=dir.listFiles((dir,name)->name.matches("[0-9a-f]{64}\\.scn"));
            if(files==null)return;
            Arrays.sort(files,Comparator.comparingLong(File::lastModified).reversed());
            long total=0,old=System.currentTimeMillis()-14L*86400000;
            for(File f:files){
                total+=f.length();
                if(total>2*MAX||f.lastModified()<old)f.delete();
            }
        }catch(IOException|SecurityException ignored){
            // Cache availability must not affect editing.
        }finally{if(temp!=null)temp.delete();}
    }
}
