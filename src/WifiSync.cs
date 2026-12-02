using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Yxrvis {
    internal sealed class WifiSync {
        const int Port = 49327;
        readonly Organizer book;
        readonly Dispatcher dispatcher;
        readonly string peerFile;
        readonly object gate = new object();
        TcpListener listener;
        X509Certificate2 identity;
        string invitation, peer;
        DateTime expires;
        internal WifiSync(Organizer book, Dispatcher dispatcher, string root) {
            this.book = book;
            this.dispatcher = dispatcher;
            peerFile = Path.Combine(root,"wifi-peer.sha256");
            if (File.Exists(peerFile)) peer = File.ReadAllText(peerFile);
        }
        static byte[] Digest(byte[] bytes) { using(var sha=SHA256.Create()) return sha.ComputeHash(bytes); }
        static string Hash(string value) { return Convert.ToBase64String(Digest(Encoding.UTF8.GetBytes(value))); }
        static UnicastIPAddressInformation Wifi() {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)
                .SelectMany(n=>n.GetIPProperties().UnicastAddresses).FirstOrDefault(a=>a.Address.AddressFamily==AddressFamily.InterNetwork);
        }
        static X509Certificate2 Identity() {
            using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)) {
                store.Open(OpenFlags.ReadWrite);
                var found=store.Certificates.Find(X509FindType.FindBySubjectDistinguishedName,"CN=Vesper WiFi Sync",false)
                    .Cast<X509Certificate2>().FirstOrDefault(c=>c.HasPrivateKey && c.NotAfter>DateTime.Now);
                if(found!=null)return found;
                using(var key=new RSACng(2048)) {
                    var request=new CertificateRequest("CN=Vesper WiFi Sync",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                    using(var temporary=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddYears(5))) {
                        var cert=new X509Certificate2(temporary.Export(X509ContentType.Pfx),"",X509KeyStorageFlags.UserKeySet|X509KeyStorageFlags.PersistKeySet);
                        store.Add(cert);return cert;
                    }
                }
            }
        }
        internal string Invite() {
            Update(true);
            if(listener==null)throw new IOException("Connect this PC to Wi-Fi first.");
            var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            lock(gate){
                invitation=Convert.ToBase64String(bytes);expires=DateTime.UtcNow.AddMinutes(5);
                return Environment.MachineName.ToLowerInvariant()+".local|"+Convert.ToBase64String(Digest(identity.RawData))+"|"+invitation;
            }
        }
        internal event Action WorkspaceChanged;
        internal void Stop(){if(listener!=null)listener.Stop();listener=null;}
        internal void Update(bool force=false){
            if(!force && peer==null && DateTime.UtcNow>=expires){Stop();return;}
            var wifi=Wifi();
            if(listener!=null && wifi!=null && ((IPEndPoint)listener.LocalEndpoint).Address.Equals(wifi.Address))return;
            Stop();if(wifi==null)return;
            if(identity==null)identity=Identity();
            var next=new TcpListener(wifi.Address,Port); next.Start(4);listener=next;Serve(next);
        }
        async void Serve(TcpListener active){
            while(active==listener){
                try{
                    using(var client=await active.AcceptTcpClientAsync()){
                        await Task.Run(()=>Exchange(client));
                    }
                }catch(Exception){if(active!=listener)return;}
            }
        }
        static byte[] Read(Stream stream,int size){
            var buffer=new byte[size];int used=0;
            while(used<size){int count=stream.Read(buffer,used,size-used);if(count==0)throw new EndOfStreamException();used+=count;}
            return buffer;
        }
        void Exchange(TcpClient client){
            var wifi=Wifi();if(wifi==null)return;
            var local=((IPEndPoint)client.Client.LocalEndPoint).Address;
            var remote=((IPEndPoint)client.Client.RemoteEndPoint).Address.GetAddressBytes();
            if(!wifi.Address.Equals(local))return;
            var addr=local.GetAddressBytes();var mask=wifi.IPv4Mask.GetAddressBytes();
            for(int i=0;i<4;i++)if((remote[i]&mask[i])!=(addr[i]&mask[i]))return;
            client.ReceiveTimeout=10000;client.SendTimeout=10000;
            using(var tls=new SslStream(client.GetStream(),false)){
                tls.AuthenticateAsServer(identity,false,SslProtocols.Tls12,false);
                int op=tls.ReadByte();var credential=Convert.ToBase64String(Read(tls,32));
                lock(gate){
                    if(op==1){
                        if(invitation!=credential || DateTime.UtcNow>=expires)return;
                        var newPeer=Hash(Convert.ToBase64String(Read(tls,32)));
                        var temp=peerFile+".new";File.WriteAllText(temp,newPeer);
                        if(File.Exists(peerFile))File.Replace(temp,peerFile,null);else File.Move(temp,peerFile);
                        peer=newPeer;invitation=null;expires=DateTime.MinValue;tls.WriteByte(1);return;
                    }
                    if(op!=2 || Hash(credential)!=peer)return;
                }
                int count=IPAddress.NetworkToHostOrder(BitConverter.ToInt32(Read(tls,4),0));
                if(count<=0 || count>16*1024*1024)return;
                var snapshot=new UTF8Encoding(false,true).GetString(Read(tls,count));
                string reply=dispatcher.Invoke(new Func<string>(()=>{
                    var previous=book.Data;
                    var result=WorkspaceSync.MergeSnapshots(book,new[]{snapshot});
                    if(previous!=book.Data && WorkspaceChanged!=null)WorkspaceChanged();
                    return result;
                }));
                var data=Encoding.UTF8.GetBytes(reply);
                var prefix=BitConverter.GetBytes(IPAddress.HostToNetworkOrder(data.Length));
                tls.Write(prefix,0,4);tls.Write(data,0,data.Length);
            }
        }
    }
}
