using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Yxrvis {
    internal sealed partial class Desktop {
        MicrophoneStream selectedMic;
        MicrophoneStream meterMic;
        void AudioTests(StackPanel panel){
            var level=new ProgressBar{Minimum=0,Maximum=60,Height=9,Foreground=UI.Mint};
            UI.Name(level,"Microphone level");Add(panel,level,4);
            var status=UI.Text("Microphone test off",12,UI.Soft);Add(panel,status,6);
            var clock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
            var test=UI.Button("Test microphone",()=>{});
            Action stop=()=>{
                clock.Stop();
                if(meterMic!=null){meterMic.Dispose();meterMic=null;}
                level.Value=0;test.Content="Test microphone";status.Text="Microphone test off";
            };
            clock.Tick+=(s,e)=>{
                if(meterMic==null)return;
                double db=Math.Max(-60,20*Math.Log10(Math.Max(0.001,meterMic.Peak)));
                level.Value=db+60;status.Text=db<=-60?"Quiet":db.ToString("0")+" dBFS";
            };
            test.Click+=(s,e)=>{
                if(meterMic!=null){stop();ArmHandsFree();return;}
                try{StopHandsFree();EndDictation();meterMic=new MicrophoneStream(book.Data.MicrophoneId,null);clock.Start();test.Content="Stop microphone test";}
                catch(Exception ex){stop();status.Text=ex.GetBaseException().Message;}
            };
            level.Unloaded+=(s,e)=>stop();
            Add(panel,test,6);
            var sound=UI.Button("Play test sound",()=>{});
            sound.Click+=async(s,e)=>{
                sound.IsEnabled=false;
                try {string id=book.Data.SpeakerId;await Task.Run(()=>Chatterbox.Play(MakeTone(6400),CancellationToken.None,()=>{},id));}
                catch(Exception ex){MessageBox.Show(Window,ex.GetBaseException().Message,"Speaker test");}
                finally{sound.IsEnabled=true;}
            };
            Add(panel,sound,12);
        }
        void AttachMicrophone(SpeechRecognitionEngine engine,bool question){
            string id=book.Data.MicrophoneId;
            if(String.IsNullOrEmpty(id))engine.SetInputToDefaultAudioDevice();
            else selectedMic=new MicrophoneStream(id,engine);
        }
        void ReleaseMicrophone(){
            var stream=selectedMic;selectedMic=null;if(stream!=null)stream.Dispose();
        }
        void DevicePicker(StackPanel panel,bool capture){
            string label=capture?"Microphone":"Audio output";
            string saved=capture?book.Data.MicrophoneId:book.Data.SpeakerId;
            Add(panel,UI.Text(label,13,UI.Soft),4);
            List<AudioChoice> choices;
            try {choices=AudioDevices.List(capture);}
            catch(Exception){choices=new List<AudioChoice>{new AudioChoice{Label="Windows default"}};}
            var current=choices.FirstOrDefault(c=>c.Id==saved);
            if(current==null){
                current=new AudioChoice{Id=saved,Label="Previously selected device (unavailable)"};choices.Add(current);
            }
            var picker=new ComboBox {ItemsSource=choices,SelectedItem=current,MinWidth=210,MaxWidth=420,HorizontalAlignment=HorizontalAlignment.Left};
            UI.Name(picker,label);
            picker.SelectionChanged+=(s,e)=>{
                var choice=picker.SelectedItem as AudioChoice;if(choice==null)return;
                try {book.Change(d=>{if(capture)d.MicrophoneId=choice.Id;else d.SpeakerId=choice.Id;});}
                catch(Exception ex){MessageBox.Show(Window,ex.Message,"Audio settings");Show("Model");return;}
                if(capture){StopHandsFree();EndDictation();wakeFault=false;if(meterMic!=null)Show("Model");ArmHandsFree();}
                else StopVoice();
            };
            Add(panel,picker,10);
        }
        async void PlayListeningTone(){
            string output=book.Data.SpeakerId;
            if(String.IsNullOrEmpty(output)){System.Media.SystemSounds.Asterisk.Play();return;}
            try {
                await Task.Run(()=>{
                    using(var wav=new MemoryStream(ListeningTone,false))AudioDevices.Play(wav,output,CancellationToken.None,()=>{});
                });
            } catch(Exception ex){if(!closing)WakeStatus("Check your audio output. "+ex.GetBaseException().Message);}
        }
        static readonly byte[] ListeningTone=MakeTone();
        static byte[] MakeTone(int count=1600){
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream)){
                writer.Write("RIFF".ToCharArray());writer.Write(36+count*2);writer.Write("WAVEfmt ".ToCharArray());
                writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(16000);writer.Write(32000);
                writer.Write((short)2);writer.Write((short)16);writer.Write("data".ToCharArray());writer.Write(count*2);
                for(int i=0;i<count;i++)writer.Write((short)(3500*Math.Sin(2*Math.PI*720*i/16000)*Math.Sin(Math.PI*i/count)));
                return stream.ToArray();
            }
        }
    }
}
