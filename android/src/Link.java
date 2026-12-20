package cn.chilimusic.remote;

import android.content.*;
import android.os.*;
import org.json.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;
import java.util.regex.*;

final class Link {
    static final ExecutorService io = Executors.newFixedThreadPool(5);
    static final ExecutorService controls = Executors.newSingleThreadExecutor();
    static final Handler main = new Handler(Looper.getMainLooper());
    static volatile Link current;
    final String base, token;

    Link(String base, String token) { this.base=base; this.token=token; }
    static SharedPreferences prefs(Context c) { return c.getSharedPreferences("device", Context.MODE_PRIVATE); }
    static synchronized void restore(Context c) {
        if(current!=null) return;
        SharedPreferences p=prefs(c);
        String base=address(p.getString("host","")), token=p.getString("token","");
        if(base!=null && token.matches("[A-Fa-f0-9]{64}")) current=new Link(base,token);
    }
    static synchronized void set(Context c, Link link) {
        current=link;
        SharedPreferences.Editor e=prefs(c).edit();
        if(link==null) e.remove("token");
        else e.putString("host",link.base).putString("token",link.token);
        e.apply();
    }

    // QR codes may contain only a LAN IPv4 address and an optional port.
    static String address(String input) {
        Matcher m=Pattern.compile("^(?:http://)?([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3})(?::([0-9]{1,5}))?/?$").matcher(input.trim());
        if(!m.matches()) return null;
        int a=Integer.parseInt(m.group(1)), b=Integer.parseInt(m.group(2)),
            c=Integer.parseInt(m.group(3)), d=Integer.parseInt(m.group(4)),
            port=m.group(5)==null ? 47831 : Integer.parseInt(m.group(5));
        if(b>255 || c>255 || d>255 || port<1 || port>65535) return null;
        if(!(a==10 || a==172 && b>=16 && b<=31 || a==192 && b==168 ||
             a==100 && b>=64 && b<=127 || a==169 && b==254)) return null;
        return "http://"+a+"."+b+"."+c+"."+d+":"+port;
    }
    HttpURLConnection open(String path) throws IOException {
        if(!path.startsWith("/api/") || path.contains("..") || path.contains("\\") ||
           path.contains("\r") || path.contains("\n") || path.contains("#")) throw new IOException("path");
        HttpURLConnection con=(HttpURLConnection)new URL(base+path).openConnection();
        con.setInstanceFollowRedirects(false);
        con.setConnectTimeout(4000);
        con.setReadTimeout(path.equals("/api/state")?5000:32000);
        con.setUseCaches(false);
        con.setRequestProperty("Accept-Encoding","identity");
        if(!token.isEmpty()) con.setRequestProperty("X-Chili-Token",token);
        return con;
    }
    static final class Response {
        int status; String data;
        Response(int status,String data){this.status=status;this.data=data;}
        static Response error(int code,String msg){return new Response(code,"{\"error\":"+JSONObject.quote(msg)+"}");}
    }
    Response request(String path,String body) throws Exception {
        HttpURLConnection con=open(path);
        try {
            if(!body.isEmpty()){
                con.setDoOutput(true);
                con.setRequestProperty("Content-Type","application/json");
                byte[] bytes=body.getBytes(StandardCharsets.UTF_8);
                con.setFixedLengthStreamingMode(bytes.length);
                try(OutputStream out=con.getOutputStream()){out.write(bytes);}
            }
            int code=con.getResponseCode();
            try(InputStream in=code==200?con.getInputStream():con.getErrorStream()){
                if(in==null) return Response.error(code,"连接失败，请重新配对");
                ByteArrayOutputStream bytes=new ByteArrayOutputStream();
                byte[] b=new byte[16384];
                for(int n;(n=in.read(b))!=-1;) {
                    if(bytes.size()+n>8388608) throw new IOException("response too large");
                    bytes.write(b,0,n);
                }
                return new Response(code,bytes.toString("UTF-8"));
            }
        }finally{con.disconnect();}
    }
    static Response call(Context ctx,String path,String body) throws Exception {
        if(path.equals("/api/pair")){
            JSONObject data=new JSONObject(body);
            String host=address(data.optString("host"));
            if(host==null) return Response.error(400,"请输入同一局域网的电脑地址");
            Response response=new Link(host,"").request(path,new JSONObject().put("code",data.getString("code")).toString());
            if(response.status==200){
                String id=new JSONObject(response.data).getString("token");
                if(!id.matches("[A-Fa-f0-9]{64}")) throw new IOException("pair");
                set(ctx,new Link(host,id));
                return new Response(200,"{\"token\":\"app\"}");
            }
            return response;
        }
        Link link=current;
        if(link==null) return Response.error(401,"请重新配对");
        Response r=link.request(path,body);
        if(current!=link) return Response.error(409,"连接已更换");
        if(r.status==401 || path.equals("/api/logout")) disconnect(ctx,link);
        else if(r.status==200 && (path.equals("/api/state")||path.equals("/api/command"))){
            JSONObject state=new JSONObject(r.data);
            if(state.has("output")) main.post(()->{
                if(current==link && Playback.instance!=null) Playback.instance.sync(link,state);
            });
        }
        return r;
    }
    static synchronized void disconnect(Context ctx,Link link){
        if(current==link){
            set(ctx,null);
            ctx.stopService(new Intent(ctx,Playback.class));
        }
    }
}
