package cn.yueci.editor;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.json.*;
import cn.yueci.editor.UpdateFiles.Asset;

final class UpdateFeed {
    final String version,notes;
    final Asset full,patch;
    UpdateFeed(String version,String notes,Asset full,Asset patch){
        this.version=version;this.notes=notes;this.full=full;this.patch=patch;
    }
    static Asset asset(JSONObject obj) throws IOException,JSONException {
        return new Asset(obj.getString("asset"),obj.getLong("size"),obj.getString("sha256"));
    }
    static UpdateFeed parse(byte[] response,byte[] key,String installed,File base) throws Exception {
        JSONObject envelope=new JSONObject(new String(response,StandardCharsets.UTF_8));
        byte[] signed=Base64.getDecoder().decode(envelope.getString("data"));
        UpdateFiles.verify(key,signed,Base64.getDecoder().decode(envelope.getString("signature")));
        JSONObject body=new JSONObject(new String(signed,StandardCharsets.UTF_8));
        if(body.getInt("format")!=1)throw new IOException("unsupported feed");
        String version=body.getString("version");
        if(!UpdateFiles.newer(version,installed))return null;
        JSONArray targets=body.getJSONObject("targets").optJSONArray("android");
        if(targets==null||targets.length()==0)return null;
        if(targets.length()!=1)throw new IOException("ambiguous target");
        JSONObject target=targets.getJSONObject(0);
        Asset full=asset(target.getJSONObject("full"));
        if(!"YueCi.apk".equals(target.getString("name"))||!full.name.endsWith(".apk")||
           full.size!=target.getLong("size")||!full.sha.equals(target.getString("sha256")))
            throw new IOException("invalid target");
        JSONArray patches=target.optJSONArray("patches");
        Asset patch=null;
        if(patches!=null&&patches.length()>0&&base.isFile()&&base.canRead()){
            String sha=UpdateFiles.hash(base);
            for(int i=0;i<patches.length();i++){
                JSONObject candidate=patches.getJSONObject(i);
                if(!sha.equals(candidate.getString("from")))continue;
                Asset file=asset(candidate);
                if(file.name.endsWith(".ycd")&&file.size<full.size&&(patch==null||file.size<patch.size))patch=file;
            }
        }
        String notes=body.optString("notes","").trim();
        return new UpdateFeed(version,notes.length()>480?notes.substring(0,480)+"…":notes,full,patch);
    }
}
