package cn.chilimusic.remote;

import android.app.*;
import android.appwidget.*;
import android.content.*;
import android.graphics.Bitmap;
import android.widget.RemoteViews;

public final class MusicWidget extends AppWidgetProvider {
    static PendingIntent open(Context c){
        return PendingIntent.getActivity(c,0,new Intent(c,MainActivity.class),PendingIntent.FLAG_IMMUTABLE);
    }
    static PendingIntent action(Context c,String action){
        return PendingIntent.getForegroundService(c,0,new Intent(c,Playback.class).setAction(action),PendingIntent.FLAG_IMMUTABLE);
    }
    @Override public void onUpdate(Context context,AppWidgetManager manager,int[] ids){
        Link.restore(context);
        if(Playback.instance!=null)Playback.instance.publish(true);
        else show(context,"ChiliMusic","轻点连接电脑",null,false);
    }
    @Override public void onAppWidgetOptionsChanged(Context c,AppWidgetManager m,int id,android.os.Bundle options){
        onUpdate(c,m,new int[]{id});
    }
    static void show(Context c,String title,String subtitle,Bitmap bitmap,boolean playing){
        AppWidgetManager manager=AppWidgetManager.getInstance(c);
        ComponentName component=new ComponentName(c,MusicWidget.class);
        for(int id:manager.getAppWidgetIds(component)){
            int height=manager.getAppWidgetOptions(id).getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT,50);
            int layout=height>=96?R.layout.widget:R.layout.compact;
            manager.updateAppWidget(id,render(c,layout,title,subtitle,bitmap,playing));
        }
    }
    private static RemoteViews render(Context c,int layout,String title,String subtitle,Bitmap bitmap,boolean playing){
        RemoteViews view=new RemoteViews(c.getPackageName(),layout);
        view.setTextViewText(R.id.title,title);
        view.setTextViewText(R.id.subtitle,subtitle);
        if(bitmap!=null)view.setImageViewBitmap(R.id.art,bitmap);
        view.setImageViewResource(R.id.play,playing?R.drawable.pause:R.drawable.play);
        view.setOnClickPendingIntent(R.id.open,open(c));
        view.setOnClickPendingIntent(R.id.art,open(c));
        view.setOnClickPendingIntent(R.id.previous,Link.current==null?open(c):action(c,"previous"));
        view.setOnClickPendingIntent(R.id.play,Link.current==null?open(c):action(c,"toggle"));
        view.setOnClickPendingIntent(R.id.next,Link.current==null?open(c):action(c,"next"));
        return view;
    }
}
