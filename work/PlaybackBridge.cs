using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

sealed class PlaybackBridge : IDisposable {
 const string Key="934ab6bf7858424ea402dbfb0dc5e7179";
 readonly TcpListener listener=new TcpListener(IPAddress.Loopback,47362);
 public PlaybackBridge(Action<string,string> watched,Action<int> selectedDay) {
  listener.Start();
  Task.Run(async ()=>{
   while(true){
    TcpClient client;
    try {client=await listener.AcceptTcpClientAsync();}
    catch(SocketException){return;}
    catch(ObjectDisposedException){return;}
    using(client) {
     try {
      client.ReceiveTimeout=2500;
      client.SendTimeout=2500;
      using(var stream=client.GetStream()){
       var header=new StringBuilder();
       while(header.Length<16000 && !header.ToString().EndsWith("\r\n\r\n")){
        int next=stream.ReadByte();
        if(next<0)break;
        header.Append((char)next);
       }
       var parts=header.ToString().Split(' ');
       Uri endpoint;
       bool valid=parts.Length>=3 && parts[0]=="GET" &&
           Uri.TryCreate("http://127.0.0.1"+parts[1],UriKind.Absolute,out endpoint);
       int code=400;
       if(valid){
        endpoint=new Uri("http://127.0.0.1"+parts[1]);
        var values=System.Web.HttpUtility.ParseQueryString(endpoint.Query);
        Uri page;
        if(endpoint.AbsolutePath=="/watched" && values["key"]==Key &&
            Uri.TryCreate(values["url"],UriKind.Absolute,out page) && page.Scheme=="https" &&
            (page.Host=="yanhh3d.ee"||page.Host=="www.yanhh3d.ee")){
         watched(page.AbsoluteUri,values["title"]??"");
         code=204;
        }else if(endpoint.AbsolutePath=="/day" && values["key"]==Key){
         int day=Array.IndexOf(WebSchedule.DayIds,values["day"])+1;
         if(day>0){selectedDay(day);code=204;}
        }
       }
       byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 "+(code==204?"204 No Content":"400 Bad Request")+"\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
       stream.Write(reply,0,reply.Length);
      }
     } catch(IOException) {} catch(InvalidOperationException) {} catch(SocketException) {}
    }
   }
  });
 }
 public void Dispose(){listener.Stop();}
}

