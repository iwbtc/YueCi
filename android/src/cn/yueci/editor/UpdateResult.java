package cn.yueci.editor;

import android.content.*;

// Only the explicit PendingIntent handed to PackageInstaller reaches here.
public final class UpdateResult extends BroadcastReceiver {
    @Override public void onReceive(Context context,Intent result){
        AppUpdates update=AppUpdates.installing.get();
        if(update!=null)update.status(result);
    }
}
