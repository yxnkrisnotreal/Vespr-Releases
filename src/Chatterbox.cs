using System;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.IO;
using System.IO.Compression;
using System.Media;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Yxrvis {
    internal sealed class SpeechPhrases : BlockingCollection<KeyValuePair<int,string>> {
        int queued;
        internal void Append(string text,bool final) {
            while(queued<text.Length) {
                string rest=text.Substring(queued);
                var boundary=Regex.Match(rest,@"(?<!\bDr)(?<!\bMr)(?<!\bMrs)(?<!\bMs)[.!?][”""')\]]*(?=\s)|\n|(?<=.{20})[,;:](?=\s)",RegexOptions.IgnoreCase);
                int length=boundary.Success?boundary.Index+boundary.Length:final?rest.Length:0;
                if((length==0 && rest.Length>150) || length>150) {
                    int space=rest.LastIndexOf(' ',149,100);
                    length=space<0?150:space+1;
                    if(Char.IsHighSurrogate(rest[length-1]))length--;
                }
                if(length==0)break;
                queued+=length;
                string phrase=rest.Substring(0,length).Trim();
                phrase=Regex.Replace(phrase,@"^(?:#{1,6}|[-*•])\s+","").Replace("**","").Replace("`","");
                if(phrase.Length>0)Add(new KeyValuePair<int,string>(queued,Regex.Replace(phrase,@"\bYxrvis\b","Yarvis",RegexOptions.IgnoreCase)));
            }
            if(final)CompleteAdding();
        }
    }

    internal sealed class Chatterbox {
        readonly string root;
        string Python { get { return Path.Combine(root,@"python\python.exe"); } }
        internal Chatterbox(string data) { root=Path.Combine(data,"chatterbox-turbo-v1"); }
        internal bool Ready { get { return File.Exists(Path.Combine(root,"ready")) && File.Exists(Python); } }

        internal async Task Install(IProgress<string> progress,CancellationToken token) {
            Directory.CreateDirectory(root);
            var assembly=Assembly.GetExecutingAssembly();
            using(var http=new HttpClient())
            using(var manifest=new StreamReader(assembly.GetManifestResourceStream("Chatterbox.assets"))) {
                string line;
                while((line=manifest.ReadLine())!=null) {
                    token.ThrowIfCancellationRequested();
                    var fields=line.Split(' ');
                    string name=fields[0];
                    bool extract=name.EndsWith(".whl") || name=="python.zip";
                    string target=Path.Combine(root,extract?Path.GetFileNameWithoutExtension(name):name);
                    if(extract?Directory.Exists(target):File.Exists(target))continue;
                    string part=Path.Combine(root,name+".part");
                    await Assets.Fetch(http,fields[2],part,fields[1],name,progress,token);
                    if(!extract){File.Move(part,target);continue;}
                    string stage=Path.Combine(root,Guid.NewGuid().ToString("N"));
                    try {
                        await Task.Run(()=>ZipFile.ExtractToDirectory(part,stage),token);
                        token.ThrowIfCancellationRequested();
                        Directory.Move(stage,target);
                        File.Delete(part);
                    } finally {if(Directory.Exists(stage))Directory.Delete(stage,true);}
                }
            }
            PrepareVoice();
            File.WriteAllText(Path.Combine(root,"ready"),"1");
        }

        internal void Read(string words,CancellationToken token,Action<byte[]> onPhrase,bool american=false,int pace=0) {
            using(var phrases=new SpeechPhrases()){
                phrases.Append(words,true);
                Read(phrases,token,(end,audio)=>onPhrase(audio),american,pace);
            }
        }
        readonly object prepareLock=new object();
        void PrepareVoice() {
            lock(prepareLock) {
                foreach(var name in new[]{"british_voice.npz","american_voice.npz","chatterbox_voice.py"}) {
                    string path=Path.Combine(root,name=="chatterbox_voice.py"?"voice_stream_v4.py":name);
                    if(File.Exists(path))continue;
                    string tmp=path+"."+Guid.NewGuid().ToString("N");
                    try {
                        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                        using(var output=File.Create(tmp))input.CopyTo(output);
                        File.Move(tmp,path);
                    } finally {if(File.Exists(tmp))File.Delete(tmp);}
                }
            }
        }
        readonly SemaphoreSlim workerGate=new SemaphoreSlim(1,1);
        Process worker;
        ProcessJob workerJob;
        Task<string> diagnostics;
        string workerOptions;
        volatile bool closed;

        void StartWorker(bool american,int pace) {
            if(closed)throw new ObjectDisposedException("Chatterbox");
            string options=(american?"us":"gb")+" "+(pace<0?"slow":pace>0?"quick":"normal");
            if(worker!=null && !worker.HasExited && workerOptions==options)return;
            ReleaseWorker();
            PrepareVoice();
            var start=new ProcessStartInfo(Python,"-I voice_stream_v4.py "+options) {
                WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            try {
                workerJob=new ProcessJob();
                worker=Process.Start(start);
                workerJob.Add(worker);
                diagnostics=worker.StandardError.ReadToEndAsync();
                workerOptions=options;
            } catch {ReleaseWorker();throw;}
        }
        void ReleaseWorker() {
            if(worker!=null){Stop(worker);worker.Dispose();worker=null;}
            if(workerJob!=null){workerJob.Dispose();workerJob=null;}
        }
        internal void Warm(bool american,int pace) {
            if(closed || !Ready)return;
            Task.Run(()=>{
                if(!workerGate.Wait(0))return;
                try {if(!closed)StartWorker(american,pace);}
                catch(Exception){ReleaseWorker();} // A foreground request retries and reports setup errors.
                finally {workerGate.Release();}
            });
        }
        internal void Close() {
            closed=true;
            if(workerGate.Wait(0)){
                try {ReleaseWorker();} finally {workerGate.Release();}
            }
        }
        internal void Read(SpeechPhrases phrases,CancellationToken token,Action<int,byte[]> onPhrase,bool american=false,int pace=0) {
            workerGate.Wait(token);
            bool complete=false;
            try {
                token.ThrowIfCancellationRequested();
                StartWorker(american,pace);
                var process=worker;
                using(var writers=CancellationTokenSource.CreateLinkedTokenSource(token))
                using(token.Register(()=>Stop(process))) {
                    var writer=Task.Run(()=>{
                        try {
                            using(var pipe=new StreamWriter(process.StandardInput.BaseStream,Encoding.ASCII,1024,true)){
                                pipe.AutoFlush=true;
                                foreach(var pair in phrases.GetConsumingEnumerable(writers.Token))
                                    pipe.WriteLine(pair.Key+" "+Convert.ToBase64String(Encoding.UTF8.GetBytes(pair.Value)));
                                pipe.WriteLine("end");
                            }
                        } catch {Stop(process);throw;}
                    });
                    try {
                        bool spoken=false;
                        using(var reader=new BinaryReader(process.StandardOutput.BaseStream,Encoding.ASCII,true)){
                            while(true) {
                                token.ThrowIfCancellationRequested();
                                int size;
                                try {size=reader.ReadInt32();} catch(EndOfStreamException){
                                    token.ThrowIfCancellationRequested();
                                    throw new IOException("Chatterbox stopped. "+LastLine(diagnostics.GetAwaiter().GetResult()));
                                }
                                if(size==0)break;
                                if(size<44 || size>16000000)throw new IOException("Chatterbox returned invalid audio.");
                                int end=reader.ReadInt32();
                                byte[] audio=reader.ReadBytes(size);
                                if(audio.Length!=size)throw new IOException("Incomplete Chatterbox audio.");
                                token.ThrowIfCancellationRequested();onPhrase(end,audio);spoken=true;
                            }
                        }
                        if(!spoken)throw new IOException("No speakable text in this reply.");
                        complete=true;
                    } finally {
                        if(!complete){writers.Cancel();Stop(process);}
                        try {writer.GetAwaiter().GetResult();} catch(OperationCanceledException){} catch(IOException){if(complete)throw;}
                    }
                }
            } finally {
                if(!complete || closed || token.IsCancellationRequested)ReleaseWorker();
                workerGate.Release();
            }
        }
        static string LastLine(string error) {
            string[] lines=error.Trim().Split('\n');
            return lines[lines.Length-1].Trim();
        }
        static void Stop(Process process) {
            try {if(!process.HasExited)process.Kill();} catch(InvalidOperationException){}
        }
        internal void Speak(string words,CancellationToken token,bool american,int pace,string speaker=null) {
            Read(words,token,audio=>Play(audio,token,()=>{},speaker),american,pace);
        }
        internal static void Play(byte[] audio,CancellationToken token,Action started,string speaker=null) {
                if(!String.IsNullOrEmpty(speaker)){
                    using(var wav=new MemoryStream(audio,false))AudioDevices.Play(wav,speaker,token,started);
                    return;
                }
                using(var stream=new MemoryStream(audio,false))
                using(var player=new SoundPlayer(stream))
                using(token.Register(player.Stop)) {
                    player.Load();token.ThrowIfCancellationRequested();started();token.ThrowIfCancellationRequested();player.PlaySync();
                }
        }
    }
}
