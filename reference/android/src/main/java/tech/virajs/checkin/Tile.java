package tech.virajs.checkin;

import android.app.*;
import android.appwidget.*;
import android.content.*;
import android.widget.RemoteViews;
import java.time.LocalDateTime;

public class Tile extends AppWidgetProvider {
    static PendingIntent open(Context c){return PendingIntent.getActivity(c,0,new Intent(c,Home.class)
        .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP),PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT);}
    static void display(Context c,Store s){
        RemoteViews v=new RemoteViews(c.getPackageName(),R.layout.widget);
        v.setTextViewText(R.id.status,s.summary());v.setOnClickPendingIntent(R.id.card,open(c));
        AppWidgetManager.getInstance(c).updateAppWidget(new ComponentName(c,Tile.class),v);
        NotificationManager nm=c.getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel("prompts","Check-in reminders",NotificationManager.IMPORTANCE_DEFAULT));
        if(!s.pending.contains(s.latest))nm.cancel(42);
        else if(nm.areNotificationsEnabled() && !s.latest.equals(s.prefs.getString("alert",""))){
            nm.notify(42,new Notification.Builder(c,"prompts").setSmallIcon(R.drawable.check)
                .setContentTitle("Time to check in").setContentText(s.latest.replace('T',' ')+" · What were you doing?")
                .setContentIntent(open(c)).setAutoCancel(true).build());
            s.prefs.edit().putString("alert",s.latest).apply();
        }
        if(!s.next.isEmpty()){
            long next=LocalDateTime.parse(s.next).atZone(Store.IST).toInstant().toEpochMilli();
            // Poll for incoming Syncthing changes even between prompts.
            long when=Math.min(next,System.currentTimeMillis()+15*60_000L);
            PendingIntent tick=PendingIntent.getBroadcast(c,1,new Intent(c,Tile.class).setAction("tech.virajs.checkin.TICK"),PendingIntent.FLAG_IMMUTABLE);
            c.getSystemService(AlarmManager.class).setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP,when,tick);
        }
    }
    @Override public void onReceive(Context c,Intent i){
        super.onReceive(c,i);
        PendingResult r=goAsync();Store.worker.execute(()->{
            try{Store s=new Store(c);s.refresh();display(c,s);}catch(Exception e){android.util.Log.w("CheckIn","Refresh failed",e);}
            finally{r.finish();}
        });
    }
}
