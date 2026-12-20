package cn.chilimusic.remote;

import android.app.*;
import android.content.*;
import android.media.*;
import android.media.session.MediaSession;
import android.media.session.PlaybackState;
import android.graphics.*;
import android.net.Uri;
import android.os.*;
import org.json.*;
import org.videolan.libvlc.LibVLC;
import org.videolan.libvlc.Media;
import org.videolan.libvlc.MediaPlayer;
import org.videolan.libvlc.interfaces.IMedia;
import java.util.*;
import java.net.*;
import java.io.*;

public final class Playback extends Service {
    static volatile Playback instance;
    static volatile String quality="原始音频流 · 手机解码";
    private MediaSession session;
    private AudioFocusRequest focus;
    private AudioManager manager;
    private PowerManager.WakeLock playbackLock;
    private boolean focused,phone,playing,waiting,endSent,prepared,finished;
    private LibVLC engine;
    private MediaPlayer player;
    private AudioPipe pipe;
    private Bitmap art;
    private Link lastLink;
    private String key="",title="ChiliMusic",artist="正在连接电脑",last="",format="";
    private long revision=-1,pos,duration,start,end,stamp,received;
    private final Handler handler=new Handler(Looper.getMainLooper());
    private final BroadcastReceiver noisy=new BroadcastReceiver(){
        public void onReceive(Context c,Intent i){if(phone && playing)pauseLocal();}
    };
    @Override public IBinder onBind(Intent i){return null;}
    @Override public void onCreate(){
        super.onCreate();
        instance=this;
        Link.restore(this);
        manager=getSystemService(AudioManager.class);
        playbackLock=getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK,"ChiliMusic:Playback");
        playbackLock.setReferenceCounted(false);
        focus=new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
            .setOnAudioFocusChangeListener(change->{if(change<0 && phone && playing)pauseLocal();},handler).build();
        if(Build.VERSION.SDK_INT>=33)registerReceiver(noisy,new IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY),RECEIVER_NOT_EXPORTED);
        else registerReceiver(noisy,new IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY));
        session=new MediaSession(this,"ChiliMusic");
        session.setCallback(new MediaSession.Callback(){
            public void onPlay(){send("play");}
            public void onPause(){pauseLocal();}
            public void onStop(){pauseLocal();}
            public void onSkipToNext(){send("next");}
            public void onSkipToPrevious(){send("previous");}
            public void onSeekTo(long value){send("seek",value/1000.0);}
        });
        session.setSessionActivity(MusicWidget.open(this));
        session.setActive(true);
        getSystemService(NotificationManager.class).createNotificationChannel(new NotificationChannel("playback","播放控制",NotificationManager.IMPORTANCE_LOW));
        startForeground(31,notification());
        received=SystemClock.elapsedRealtime();
        handler.post(tick);
    }
    @Override public int onStartCommand(Intent i,int flags,int id){
        if(Link.current==null){stopSelf();return START_NOT_STICKY;}
        if(i!=null && i.getAction()!=null)send(i.getAction());
        return START_NOT_STICKY;
    }
    private Notification notification(){
        return new Notification.Builder(this,"playback").setSmallIcon(R.drawable.note)
            .setContentTitle(title).setContentText(artist).setContentIntent(MusicWidget.open(this))
            .setCategory(Notification.CATEGORY_TRANSPORT).setOnlyAlertOnce(true)
            .setLargeIcon(art).setVisibility(Notification.VISIBILITY_PUBLIC)
            .setStyle(new Notification.MediaStyle().setMediaSession(session.getSessionToken()).setShowActionsInCompactView(0,1,2))
            .addAction(R.drawable.previous,"上一首",MusicWidget.action(this,"previous"))
            .addAction(playing?R.drawable.pause:R.drawable.play,playing?"暂停":"播放",MusicWidget.action(this,"toggle"))
            .addAction(R.drawable.next,"下一首",MusicWidget.action(this,"next")).build();
    }
    void publish(boolean force){
        if(instance!=this)return;
        long actions=PlaybackState.ACTION_PLAY|PlaybackState.ACTION_PAUSE|PlaybackState.ACTION_PLAY_PAUSE|
            PlaybackState.ACTION_SKIP_TO_PREVIOUS|PlaybackState.ACTION_SKIP_TO_NEXT|PlaybackState.ACTION_SEEK_TO;
        session.setPlaybackState(new PlaybackState.Builder().setActions(actions)
            .setState(playing?PlaybackState.STATE_PLAYING:PlaybackState.STATE_PAUSED,Math.max(0,pos),playing?1f:0f).build());
        String tag=key+playing+phone+title+artist+duration;
        if(!force && last.equals(tag))return;
        last=tag;
        MediaMetadata.Builder md=new MediaMetadata.Builder().putString(MediaMetadata.METADATA_KEY_TITLE,title)
            .putString(MediaMetadata.METADATA_KEY_ARTIST,artist).putLong(MediaMetadata.METADATA_KEY_DURATION,duration);
        if(art!=null)md.putBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART,art);
        session.setMetadata(md.build());
        getSystemService(NotificationManager.class).notify(31,notification());
        MusicWidget.show(this,title,(phone?"手机":"电脑")+(artist.isEmpty()?"":" · "+artist),art,playing);
    }
    private void fetchArt(Link link,String id){
        Link.io.execute(()->{
            try{
                HttpURLConnection c=link.open("/api/cover?key="+id);
                try(InputStream in=c.getInputStream()){
                    Bitmap bitmap=BitmapFactory.decodeStream(in);
                    if(bitmap==null)return;
                    Bitmap scaled=Bitmap.createScaledBitmap(bitmap,224,224,true);
                    handler.post(()->{if(instance==this && link==Link.current && key.equals(id)){art=scaled;publish(true);}});
                }finally{c.disconnect();}
            }catch(IOException ignored){}
        });
    }
    private void send(String action){send(action,-1);}
    private void send(String action,double value){
        Link link=Link.current;
        String id=key;
        Link.controls.execute(()->{
            if(link==null || Link.current!=link || instance!=this)return;
            try{
                JSONObject body=new JSONObject().put("action",action).put("key",id);
                if(value>=0)body.put("value",value);
                Link.call(this,"/api/command",body.toString());
            }catch(Exception ignored){}
        });
    }
    private void pauseLocal(){
        if(player!=null && player.isPlaying())player.pause();
        if(phone && prepared)send("phone-position",Math.max(0,player.getTime()-start)/1000.0);
        send("pause");
    }
    private final Runnable tick=new Runnable(){
        public void run(){
            if(instance!=Playback.this || Link.current==null)return;
            long now=SystemClock.elapsedRealtime();
            if(now-received>16000){
                stopDecoder();
                playing=false;
                artist="与电脑的连接已中断";
                publish(false);
                if(now-received>60000){stopSelf();return;}
            }else if(phone && playing && prepared && player!=null && player.isPlaying()){
                long current=player.getTime();
                if(end>start && current>=end){ended();}
                else if(current>=start && now-stamp>1350){
                    stamp=now;pos=current-start;
                    send("phone-position",pos/1000.0);
                }
            }
            if(!waiting && now-received>1050){
                waiting=true;
                Link.controls.execute(()->{
                    try{if(instance==Playback.this && Link.current!=null)Link.call(Playback.this,"/api/state","");}
                    catch(Exception ignored){}
                    finally{handler.post(()->waiting=false);}
                });
            }
            handler.postDelayed(this,phone && playing?200:650);
        }
    };
    void sync(Link link,JSONObject state){
        if(instance!=this || link!=Link.current)return;
        received=SystemClock.elapsedRealtime();
        JSONObject song=state.optJSONObject("current");
        String id=song==null?"":song.optString("key");
        boolean changed=!id.equals(key)||link!=lastLink;
        long rev=state.optLong("seekRevision");
        boolean seek=rev!=revision;
        if(changed){
            stopDecoder();
            key=id; art=null; lastLink=link;
            if(song!=null && song.optBoolean("cover"))fetchArt(link,id);
        }
        phone=state.optBoolean("phoneOwner") && state.optString("output").equals("phone");
        playing=state.optBoolean("playing") && song!=null;
        title=song==null?"ChiliMusic":song.optString("title");
        artist=song==null?"从曲库选择歌曲":song.optString("artist");
        format=song==null?"":song.optString("format");
        duration=(long)(state.optDouble("duration",0)*1000);
        start=song==null?0:(long)(song.optDouble("startOffset",0)*1000);
        end=song==null?0:(long)(song.optDouble("endOffset",0)*1000);
        pos=(long)(state.optDouble("position",0)*1000);
        revision=rev;
        if(!phone || song==null)stopDecoder();
        else {
            if(finished && (seek || !playing))stopDecoder();
            if(seek || !playing)endSent=false;
            if(playing && !endSent && !focused){
                focused=manager.requestAudioFocus(focus)==AudioManager.AUDIOFOCUS_REQUEST_GRANTED;
                if(!focused){quality="未获得手机音频焦点，请稍后重试";send("pause");return;}
                playbackLock.acquire();
            }
            if(player==null && playing && !endSent)startDecoder(link);
            else if(player!=null){
                if(seek && prepared){player.setTime(start+pos);stamp=received;}
                if(playing && prepared && !player.isPlaying() && !endSent)player.play();
                if(!playing && player.isPlaying())player.pause();
                if(prepared && !seek && player.getTime()>=start)pos=player.getTime()-start;
            }
            if(!playing)dropFocus();
        }
        publish(false);
    }
    private void dropFocus(){
        if(playbackLock.isHeld())playbackLock.release();
        if(focused){focused=false;manager.abandonAudioFocusRequest(focus);}
    }
    private void startDecoder(Link link){
        try{
            quality="正在读取原始音频流…";
            if(engine==null)engine=new LibVLC(this,new ArrayList<>(Arrays.asList("--no-video","--no-spu","--network-caching=1100","--no-audio-time-stretch","--no-metadata-network-access")));
            pipe=new AudioPipe(link,key);
            MediaPlayer active=player=new MediaPlayer(engine);
            Media media=new Media(engine,Uri.parse(pipe.source()));
            media.addOption(":no-video");
            if(pos+start>0)media.addOption(":start-time="+((start+pos)/1000.0));
            active.setMedia(media);
            media.release();
            active.setEventListener(event->{
                if(active!=player)return;
                switch(event.type){
                    case MediaPlayer.Event.Playing:
                        prepared=true;applyVolume();
                        if(!playing)active.pause();
                        else if(Math.abs(active.getTime()-(start+pos))>1500)active.setTime(start+pos);
                        describe(active);
                        break;
                    case MediaPlayer.Event.EndReached:finished=true;ended();break;
                    case MediaPlayer.Event.EncounteredError:failed();break;
                }
            });
            applyVolume();active.play();
        }catch(Exception|LinkageError e){failed();}
    }
    private void describe(MediaPlayer p){
        String info=format;
        IMedia media=p.getMedia();
        if(media!=null)try{
            for(int i=0;i<media.getTrackCount();i++){
                IMedia.Track t=media.getTrack(i);
                if(t instanceof IMedia.AudioTrack){
                    IMedia.AudioTrack track=(IMedia.AudioTrack)t;
                    if(track.codec!=null && !track.codec.trim().isEmpty())info=track.codec.trim().toUpperCase(Locale.ROOT);
                    switch(info){
                        case "MPGA":info="MP3";break;
                        case "MP4A":info="AAC";break;
                        case "ARAW":info="PCM";break;
                        case "VORB":info="Vorbis";break;
                    }
                    if(track.rate>0)info+=" · "+(track.rate/1000.0)+" kHz";
                    if(track.bitrate>0)info+=" · "+(track.bitrate/1000)+" kbps";
                    break;
                }
            }
        }finally{media.release();}
        quality="原始音频流 · 手机解码 · "+info;
    }
    void applyVolume(){
        SharedPreferences p=Link.prefs(this);
        if(player!=null)player.setVolume(p.getBoolean("mute",false)?0:p.getInt("volume",80));
    }
    private void failed(){
        stopDecoder();endSent=true;send("pause");
        quality="无法读取或解码原始音频，请检查音源与网络";
    }
    private void ended(){
        if(endSent || !playing)return;
        endSent=true;
        if(player!=null && player.isPlaying())player.pause();
        send("phone-ended");
    }
    private void stopDecoder(){
        prepared=false;endSent=false;finished=false;quality="原始音频流 · 手机解码";
        MediaPlayer old=player;player=null;
        if(pipe!=null){pipe.close();pipe=null;}
        if(old!=null){old.setEventListener(null);Link.io.execute(()->{old.stop();old.release();});}
        dropFocus();
    }
    @Override public void onDestroy(){
        instance=null;handler.removeCallbacksAndMessages(null);
        unregisterReceiver(noisy);
        stopDecoder();
        if(engine!=null)engine.release();
        session.release();stopForeground(STOP_FOREGROUND_REMOVE);
        MusicWidget.show(this,"ChiliMusic","轻点重新连接",null,false);
        super.onDestroy();
    }
}
