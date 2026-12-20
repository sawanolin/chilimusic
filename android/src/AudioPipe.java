package cn.chilimusic.remote;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;

// LibVLC reads a single temporary loopback URL. The pairing token never
// enters a media URI, playback metadata, or the decoder's logs.
final class AudioPipe implements Closeable {
    private final ServerSocket server;
    private final Link link;
    private final String key;
    private final String path="/"+UUID.randomUUID();
    private final ExecutorService workers=Executors.newFixedThreadPool(3);
    private final Set<Socket> sockets=ConcurrentHashMap.newKeySet();
    private final Set<HttpURLConnection> streams=ConcurrentHashMap.newKeySet();
    AudioPipe(Link link,String key) throws IOException {
        this.link=link; this.key=key;
        if(!key.matches("[0-9a-fA-F]{32}"))throw new IOException("bad key");
        server=new ServerSocket(0,4,InetAddress.getByName("127.0.0.1"));
        new Thread(()->{
            try {
                while(!server.isClosed()){
                    Socket socket=server.accept();
                    if(server.isClosed()||sockets.size()>=6){socket.close();continue;}
                    sockets.add(socket);
                    workers.execute(()->serve(socket));
                }
            }catch(IOException|RejectedExecutionException ignored){}
        },"ChiliAudio").start();
    }
    String source(){return "http://127.0.0.1:"+server.getLocalPort()+path;}
    private void serve(Socket socket){
        HttpURLConnection c=null;
        try(Socket client=socket){
            client.setSoTimeout(5000);
            BufferedInputStream reader=new BufferedInputStream(client.getInputStream());
            StringBuilder header=new StringBuilder();
            while(header.length()<8192){
                int ch=reader.read();
                if(ch<0)return;
                header.append((char)ch);
                if(ch==10 && header.length()>=4 && header.substring(header.length()-4).equals("\r\n\r\n")) break;
            }
            String[] lines=header.toString().split("\r\n");
            boolean head=lines[0].startsWith("HEAD ");
            if(!lines[0].startsWith((head?"HEAD ":"GET ")+path+" HTTP/1.") || Link.current!=link)return;
            c=link.open("/api/audio?key="+key+"&format=original");
            streams.add(c);
            for(String line:lines){
                if(line.regionMatches(true,0,"Range:",0,6)){
                    String range=line.substring(6).trim();
                    if(!range.matches("bytes=[0-9]*-[0-9]*"))return;
                    c.setRequestProperty("Range",range);
                }
            }
            int status=c.getResponseCode();
            OutputStream out=client.getOutputStream();
            if(status!=200 && status!=206){
                out.write("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n".getBytes(StandardCharsets.US_ASCII));return;
            }
            StringBuilder reply=new StringBuilder(status==206?"HTTP/1.1 206 Partial Content\r\n":"HTTP/1.1 200 OK\r\n");
            for(String name:new String[]{"Accept-Ranges","Content-Range","Content-Length","Content-Type"}){
                String value=c.getHeaderField(name);
                if(value!=null)reply.append(name).append(": ").append(value).append("\r\n");
            }
            reply.append("Connection: close\r\n\r\n");
            out.write(reply.toString().getBytes(StandardCharsets.US_ASCII));
            if(!head)try(InputStream audio=c.getInputStream()){
                byte[] buffer=new byte[65536];
                for(int n;!server.isClosed() && (n=audio.read(buffer))!=-1;)out.write(buffer,0,n);
            }
        }catch(IOException ignored){}
        finally{
            sockets.remove(socket);
            if(c!=null){streams.remove(c);c.disconnect();}
        }
    }
    public void close(){
        try{server.close();}catch(IOException ignored){}
        workers.shutdownNow();
        for(Socket s:sockets)try{s.close();}catch(IOException ignored){}
        Link.io.execute(()->{for(HttpURLConnection c:streams)c.disconnect();});
    }
}
