using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Yxrvis {
    internal static class AudioLibrary {
        internal static void Register() {
            AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
                if(new AssemblyName(e.Name).Name!="NAudio")return null;
                using(var resource=typeof(AudioLibrary).Assembly.GetManifestResourceStream("NAudio.dll"))
                using(var bytes=new MemoryStream()){resource.CopyTo(bytes);return Assembly.Load(bytes.ToArray());}
            };
        }
    }
    internal sealed class AudioChoice {
        internal string Id,Label;
        public override string ToString(){return Label;}
    }
    internal static class AudioDevices {
        internal static List<AudioChoice> List(bool input) {
            var choices=new List<AudioChoice>{new AudioChoice {Label="Windows default"}};
            using(var devices=new MMDeviceEnumerator())
                foreach(var entry in devices.EnumerateAudioEndPoints(input?DataFlow.Capture:DataFlow.Render,DeviceState.Active))
                    using(entry)choices.Add(new AudioChoice {Id=entry.ID,Label=entry.FriendlyName});
            return choices;
        }
        internal static void Play(Stream wav,string id,CancellationToken token,Action started) {
            using(var devices=new MMDeviceEnumerator())
            using(var device=devices.GetDevice(id))
            using(var player=new WasapiOut(device,AudioClientShareMode.Shared,true,50))
            using(var reader=new WaveFileReader(wav))
            using(var done=new ManualResetEvent(false)){
                Exception error=null;
                player.PlaybackStopped+=(s,e)=>{error=e.Exception;done.Set();};
                player.Init(reader);token.ThrowIfCancellationRequested();started();token.ThrowIfCancellationRequested();player.Play();
                if(WaitHandle.WaitAny(new[]{done,token.WaitHandle})==1){player.Stop();done.WaitOne();token.ThrowIfCancellationRequested();}
                if(error!=null)throw new IOException("Audio output stopped.",error);
            }
        }
    }
    // WASAPI supplies short interleaved packets. SAPI pulls a continuous mono PCM stream.
    internal sealed class MicrophoneStream : Stream {
        readonly Queue<byte[]> packets=new Queue<byte[]>();
        MMDevice device;
        WasapiCapture capture;
        int offset;
        long bytesRead;
        internal volatile float Peak;
        bool ended;
        internal MicrophoneStream(string id,SpeechRecognitionEngine engine) {
            try {
                using(var devices=new MMDeviceEnumerator())device=String.IsNullOrEmpty(id)?devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Multimedia):devices.GetDevice(id);
                capture=new WasapiCapture(device);
                var format=capture.WaveFormat;
                bool floating=format.Encoding==WaveFormatEncoding.IeeeFloat && format.BitsPerSample==32;
                int width=format.BitsPerSample/8;
                if(!floating && (format.Encoding!=WaveFormatEncoding.Pcm || width<2 || width>4))
                    throw new IOException("Unsupported microphone format. Choose Windows default or another microphone.");
                capture.DataAvailable+=(s,e)=>{
                    int frames=e.BytesRecorded/format.BlockAlign;
                    if(frames==0)return;
                    var pcm=engine==null?null:new byte[frames*2];var b=e.Buffer;int peak=0;
                    for(int i=0;i<frames;i++){
                        double total=0;
                        for(int c=0;c<format.Channels;c++){
                            int j=i*format.BlockAlign+c*width;
                            if(floating)total+=BitConverter.ToSingle(b,j)*32768;
                            else if(width==2)total+=BitConverter.ToInt16(b,j);
                            else if(width==3)total+=(short)(b[j+1]|b[j+2]<<8);
                            else total+=BitConverter.ToInt32(b,j)>>16;
                        }
                        int value=(int)Math.Max(-32768,Math.Min(32767,total/format.Channels));
                        peak=Math.Max(peak,Math.Abs(value));
                        if(pcm!=null){pcm[2*i]=(byte)value;pcm[2*i+1]=(byte)(value>>8);}
                    }
                    Peak=peak/32768f;
                    if(pcm==null)return;
                    lock(packets){
                        if(ended)return;
                        if(packets.Count>=64){packets.Dequeue();offset=0;}
                        packets.Enqueue(pcm);Monitor.PulseAll(packets);
                    }
                };
                capture.RecordingStopped+=(s,e)=>{Peak=0;Finish();};
                capture.StartRecording();
                if(engine!=null)engine.SetInputToAudioStream(this,new SpeechAudioFormatInfo(format.SampleRate,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            } catch {Dispose();throw;}
        }
        void Finish(){lock(packets){ended=true;Monitor.PulseAll(packets);}}
        public override int Read(byte[] b,int at,int count){
            if(count==0)return 0;
            lock(packets){
                int total=0;
                while(total<count){
                    while(!ended && packets.Count==0)Monitor.Wait(packets);
                    if(ended)break;
                    var head=packets.Peek();int n=Math.Min(count-total,head.Length-offset);
                    Buffer.BlockCopy(head,offset,b,at+total,n);offset+=n;total+=n;
                    if(offset==head.Length){packets.Dequeue();offset=0;}
                }
                bytesRead+=total;return total;
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){Finish();if(capture!=null){capture.Dispose();capture=null;}if(device!=null){device.Dispose();device=null;}}
            base.Dispose(disposing);
        }
        public override bool CanRead{get{return true;}}
        public override bool CanSeek{get{return false;}}
        public override bool CanWrite{get{return false;}}
        // SAPI queries Length and Position even for an open-ended input.
        public override long Length{get{return long.MaxValue;}}
        public override long Position{get{lock(packets)return bytesRead;}set{Seek(value,SeekOrigin.Begin);}}
        public override long Seek(long n,SeekOrigin o){
            if((n==0 && o==SeekOrigin.Current) || (o==SeekOrigin.Begin && n==Position))return Position;
            throw new NotSupportedException();
        }
        public override void SetLength(long n){throw new NotSupportedException();}
        public override void Write(byte[] b,int o,int n){throw new NotSupportedException();}
        public override void Flush(){}
    }
}
