package cn.chilimusic.remote;

import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.os.*;
import android.webkit.*;
import android.view.*;
import android.widget.*;
import android.net.Uri;
import android.media.AudioManager;
import android.Manifest;
import java.io.*;
import java.net.*;
import org.json.*;

public final class MainActivity extends Activity {
    private WebView web;
    private boolean visible;
    private static final String HOST="chili.invalid";
    @Override public void onCreate(Bundle saved){
        super.onCreate(saved);
        Link.restore(this);
        setVolumeControlStream(AudioManager.STREAM_MUSIC);
        web=new WebView(this);
        web.setBackgroundColor(0xfffcf5f7);
        web.setVisibility(View.INVISIBLE);
        web.setOverScrollMode(View.OVER_SCROLL_NEVER);
        FrameLayout frame=new FrameLayout(this);
        ProgressBar spinner=new ProgressBar(this);
        frame.addView(spinner,new FrameLayout.LayoutParams(-2,-2,Gravity.CENTER));
        frame.addView(web);
        if(Build.VERSION.SDK_INT>=35)frame.setOnApplyWindowInsetsListener((v,insets)->{
            android.graphics.Insets i=insets.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout()|WindowInsets.Type.ime());
            v.setPadding(i.left,i.top,i.right,i.bottom);
            return WindowInsets.CONSUMED;
        });
        setContentView(frame);
        WebSettings settings=web.getSettings();
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setDomStorageEnabled(true);
        settings.setJavaScriptEnabled(true);
        settings.setTextZoom(100);
        web.setWebViewClient(new WebViewClient(){
            @Override public void onPageFinished(WebView w,String url){
                spinner.setVisibility(View.GONE);
                w.setVisibility(View.VISIBLE);
            }
            @Override public boolean shouldOverrideUrlLoading(WebView w,WebResourceRequest request){return true;}
            @Override public WebResourceResponse shouldInterceptRequest(WebView w,WebResourceRequest request){
                Uri u=request.getUrl();
                if("https".equals(u.getScheme()) && HOST.equals(u.getAuthority()) && request.getMethod().equals("GET")){
                    String path=u.getEncodedPath();
                    try{
                        if(path.matches("/(index\\.html|app\\.js|style\\.css|pool\\.js|pool\\.css)")){
                            String type=path.endsWith("html")?"text/html":path.endsWith(".js")?"text/javascript":"text/css";
                            return new WebResourceResponse(type,"UTF-8",getAssets().open("web"+path));
                        }
                        Link link=Link.current;
                        if(link!=null && path.equals("/api/cover") && u.getEncodedQuery()!=null && u.getEncodedQuery().matches("key=[0-9a-fA-F]{32}")){
                            HttpURLConnection c=link.open(path+"?"+u.getEncodedQuery());
                            if(c.getResponseCode()==200)return new WebResourceResponse("image/png",null,c.getInputStream());
                            c.disconnect();
                        }
                    }catch(Exception ignored){}
                }
                return new WebResourceResponse("text/plain","UTF-8",403,"Denied",null,new ByteArrayInputStream(new byte[0]));
            }
        });
        web.addJavascriptInterface(new Bridge(),"ChiliAndroid");
        if(Build.VERSION.SDK_INT>=33)getOnBackInvokedDispatcher().registerOnBackInvokedCallback(0,this::onBackPressed);
        web.setWebChromeClient(new WebChromeClient(){
            @Override public boolean onJsConfirm(WebView w,String url,String message,JsResult result){
                new AlertDialog.Builder(MainActivity.this).setMessage(message)
                    .setPositiveButton("确定",(d,id)->result.confirm())
                    .setNegativeButton("取消",(d,id)->result.cancel())
                    .setOnCancelListener(d->result.cancel()).show();
                return true;
            }
        });
        web.loadUrl("https://"+HOST+"/index.html");
    }
    private void startPlayback(){
        if(Link.current==null || !visible)return;
        startForegroundService(new Intent(this, Playback.class));
        if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED &&
           !Link.prefs(this).getBoolean("asked",false)){
            Link.prefs(this).edit().putBoolean("asked",true).apply();
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},11);
        }
    }
    @Override protected void onResume(){ super.onResume(); visible=true; web.onResume(); startPlayback(); }
    @Override protected void onPause(){ visible=false; web.onPause(); super.onPause(); }
    @Override protected void onDestroy(){web.removeJavascriptInterface("ChiliAndroid");web.destroy();web=null;super.onDestroy();}
    @Override public void onBackPressed(){
        web.evaluateJavascript("if(window.chiliBack)chiliBack();else ChiliAndroid.background()",null);
    }
    private void scan(){
        if(checkSelfPermission(Manifest.permission.CAMERA)==PackageManager.PERMISSION_GRANTED)
            startActivityForResult(new Intent(this,ScanActivity.class),12);
        else requestPermissions(new String[]{Manifest.permission.CAMERA},12);
    }
    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results){
        super.onRequestPermissionsResult(request,permissions,results);
        if(request==12){
            if(results.length>0 && results[0]==PackageManager.PERMISSION_GRANTED)scan();
            else Toast.makeText(this,"未开启相机权限，可手动输入地址",Toast.LENGTH_SHORT).show();
        }
    }
    @Override protected void onActivityResult(int request,int result,Intent data){
        super.onActivityResult(request,result,data);
        if(request==12 && result==RESULT_OK && data!=null)
            web.evaluateJavascript("chiliScanned("+JSONObject.quote(data.getStringExtra("host"))+")",null);
    }
    public final class Bridge {
        @JavascriptInterface public void scan(){runOnUiThread(MainActivity.this::scan);}
        @JavascriptInterface public void pin(){
            runOnUiThread(()->{
                android.appwidget.AppWidgetManager manager=android.appwidget.AppWidgetManager.getInstance(MainActivity.this);
                if(!manager.isRequestPinAppWidgetSupported() ||
                   !manager.requestPinAppWidget(new ComponentName(MainActivity.this,MusicWidget.class),null,null))
                    Toast.makeText(MainActivity.this,"请长按桌面，在小组件中选择 ChiliMusic",Toast.LENGTH_LONG).show();
            });
        }
        @JavascriptInterface public void background(){runOnUiThread(()->moveTaskToBack(true));}
        @JavascriptInterface public boolean connected(){return Link.current!=null;}
        @JavascriptInterface public String address(){return Link.prefs(MainActivity.this).getString("host","");}
        @JavascriptInterface public String quality(){return Playback.quality;}
        @JavascriptInterface public void gain(double volume,boolean mute){
            int level=(int)Math.max(0,Math.min(100,Math.round(volume)));
            Link.prefs(MainActivity.this).edit().putInt("volume",level).putBoolean("mute",mute).apply();
            Link.main.post(()->{if(Playback.instance!=null)Playback.instance.applyVolume();});
        }
        @JavascriptInterface public void request(int id,String path,String body){
            (path.equals("/api/command") || path.equals("/api/state") || path.equals("/api/logout") ? Link.controls : Link.io).execute(()->{
                Link.Response result;
                try{ result=Link.call(getApplicationContext(),path,body); }
                catch(Exception e){
                    result=Link.Response.error(503,"连接失败，请检查手机遥控是否开启、两端是否在同一网络");
                    if(path.equals("/api/logout")) Link.disconnect(getApplicationContext(),Link.current);
                }
                Link.Response r=result;
                runOnUiThread(()->{
                    if(web==null)return;
                    if(r.status==200 && (path.equals("/api/pair") || path.equals("/api/state") && Playback.instance==null))startPlayback();
                    web.evaluateJavascript("chiliResult("+id+","+r.status+","+JSONObject.quote(r.data)+")",null);
                });
            });
        }
    }
}
