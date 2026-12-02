using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Media;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Yxrvis {
    internal sealed class NeuralVoice {
        readonly string root;
        internal NeuralVoice(string data) {root=Path.Combine(data,"voice");}
        string Engine {get{return Path.Combine(root,@"runtime\piper\piper.exe");}}
        string Model {get{return Path.Combine(root,"voice.onnx");}}
        internal bool Ready {get{return File.Exists(Engine)&&File.Exists(Model)&&File.Exists(Model+".json");}}
        internal async Task Install(IProgress<string> progress,CancellationToken token) {
            Directory.CreateDirectory(root);
            const string baseUrl="https://huggingface.co/rhasspy/piper-voices/resolve/217ddc7/en/en_US/lessac/medium/en_US-lessac-medium.onnx";
            using(var http=new HttpClient()) {
                if(!File.Exists(Engine)) {
                    string zip=Path.Combine(root,"engine.zip.part");
                    await Assets.Fetch(http,"https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip",zip,"f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea","Voice engine",progress,token);
                    string stage=Path.Combine(root,Guid.NewGuid().ToString("N"));
                    try {
                        await Task.Run(()=>ZipFile.ExtractToDirectory(zip,stage),token);
                        Directory.Move(stage,Path.Combine(root,"runtime"));
                        File.Delete(zip);
                    } finally {if(Directory.Exists(stage))Directory.Delete(stage,true);}
                }
                foreach(var suffix in new[]{"",".json"}) {
                    string file=Model+suffix;
                    if(File.Exists(file))continue;
                    await Assets.Fetch(http,baseUrl+suffix,file+".part",suffix==""?"5efe09e69902187827af646e1a6e9d269dee769f9877d17b16b1b46eeaaf019f":"efe19c417bed055f2d69908248c6ba650fa135bc868b0e6abb3da181dab690a0","English voice",progress,token);
                    File.Move(file+".part",file);
                }
            }
        }
        internal void Read(string text,CancellationToken token,string speaker=null) {
            string wav=Path.Combine(Path.GetTempPath(),"Yxrvis-"+Guid.NewGuid().ToString("N")+".wav");
            try {
                var info=new ProcessStartInfo(Engine,"--model \""+Model+"\" --output_file \""+wav+"\"") {
                    WorkingDirectory=Path.GetDirectoryName(Engine),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
                };
                token.ThrowIfCancellationRequested();
                using(var p=Process.Start(info))
                using(token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}})) {
                    byte[] bytes=System.Text.Encoding.UTF8.GetBytes(text.Replace("\r"," ").Replace("\n"," ")+"\n");
                    p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.Close();
                    p.WaitForExit();token.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0 || !File.Exists(wav))throw new IOException("The neural voice could not synthesize this reply.");
                }
                if(!String.IsNullOrEmpty(speaker)){
                    using(var stream=File.OpenRead(wav))AudioDevices.Play(stream,speaker,token,()=>{});
                } else using(var player=new SoundPlayer(wav)) {
                    player.Load();token.ThrowIfCancellationRequested();
                    using(token.Register(player.Stop))player.PlaySync();
                }
            } finally {if(File.Exists(wav))File.Delete(wav);}
        }
    }
}
