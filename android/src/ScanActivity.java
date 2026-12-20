package cn.chilimusic.remote;

import android.app.*;
import android.content.*;
import android.os.*;
import android.hardware.Camera;
import android.view.*;
import android.widget.*;
import android.graphics.Color;
import com.google.zxing.*;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.util.concurrent.atomic.AtomicBoolean;

@SuppressWarnings("deprecation")
public final class ScanActivity extends Activity implements SurfaceHolder.Callback {
    private Camera camera;
    private SurfaceView view;
    private TextView hint;
    private boolean ready;
    private final AtomicBoolean decoding=new AtomicBoolean();
    private int dp(int size){return (int)(size*getResources().getDisplayMetrics().density);}
    @Override protected void onCreate(Bundle saved){
        super.onCreate(saved);
        FrameLayout root=new FrameLayout(this);
        root.setBackgroundColor(0xff16131a);
        view=new SurfaceView(this);
        root.addView(view);
        view.getHolder().addCallback(this);
        hint=new TextView(this);
        hint.setText("对准电脑「手机遥控」中的二维码");
        hint.setTextSize(17);hint.setTextColor(Color.WHITE);hint.setGravity(Gravity.CENTER);
        hint.setBackgroundColor(0x99000000);
        root.addView(hint,new FrameLayout.LayoutParams(-1,dp(130),Gravity.TOP));
        Button cancel=new Button(this);
        cancel.setText("返回手动连接");cancel.setOnClickListener(v->finish());
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(dp(180),dp(56),Gravity.CENTER_HORIZONTAL|Gravity.BOTTOM);
        lp.bottomMargin=dp(52);root.addView(cancel,lp);setContentView(root);
    }
    public void surfaceCreated(SurfaceHolder h){ready=true;open();}
    public void surfaceChanged(SurfaceHolder h,int format,int w,int height){}
    public void surfaceDestroyed(SurfaceHolder h){ready=false;close();}
    @Override protected void onResume(){super.onResume();open();}
    @Override protected void onPause(){close();super.onPause();}
    private void close(){
        if(camera!=null){camera.setPreviewCallback(null);camera.stopPreview();camera.release();camera=null;}
    }
    private void open(){
        if(camera!=null || !ready)return;
        try{
            camera=Camera.open();
            Camera.Parameters p=camera.getParameters();
            Camera.Size best=null;
            for(Camera.Size size:p.getSupportedPreviewSizes())
                if(best==null||Math.abs(size.width-1280)<Math.abs(best.width-1280))best=size;
            p.setPreviewSize(best.width,best.height);
            if(p.getSupportedFocusModes().contains("continuous-picture"))p.setFocusMode("continuous-picture");
            camera.setParameters(p);
            camera.setDisplayOrientation(90);
            int w=getResources().getDisplayMetrics().widthPixels;
            view.setLayoutParams(new FrameLayout.LayoutParams(w,w*best.width/best.height,Gravity.CENTER));
            camera.setPreviewDisplay(view.getHolder());
            camera.setPreviewCallback((data,cam)->{
                if(!decoding.compareAndSet(false,true))return;
                Camera.Size s=cam.getParameters().getPreviewSize();
                byte[] y=java.util.Arrays.copyOf(data,s.width*s.height);
                Link.io.execute(()->{
                    try{
                        PlanarYUVLuminanceSource src=new PlanarYUVLuminanceSource(y,s.width,s.height,0,0,s.width,s.height,false);
                        String host=Link.address(new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(src))).getText());
                        runOnUiThread(()->{
                            if(host==null)hint.setText("请扫描播放器的局域网二维码");
                            else if(camera==cam){setResult(RESULT_OK,new Intent().putExtra("host",host));finish();}
                        });
                    }catch(ReaderException ignored){}
                    finally{Link.main.postDelayed(()->decoding.set(false),120);}
                });
            });
            camera.startPreview();
        }catch(Exception e){hint.setText("无法打开相机，请返回手动输入地址");close();}
    }
}
