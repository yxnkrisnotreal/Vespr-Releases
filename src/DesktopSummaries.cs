using System;
using System.Collections.Generic;
using System.IO;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Yxrvis {
    internal sealed partial class Desktop {
        readonly NeuralVoice neural;
        readonly Chatterbox chatterbox;
        CancellationTokenSource speech, voiceInstall;
        string voiceStatus="", source="", sourceName="Source text", summary="", summaryStatus="";
        bool summarizing, animating;
        TextBlock voiceProgress, summaryProgress;
        void WarmVoice() {
            var prefs=book.Data;
            if(!closing && !prefs.UsePreviousVoice && (prefs.ReadAloud || prefs.HandsFree))
                chatterbox.Warm(prefs.AmericanVoice,prefs.VoicePace);
        }

        void UpdateActivity() {
            if(closing || chatCancel!=null || speech!=null || recognizer!=null)StopHandsFree();
            bool active=(chatCancel!=null || recognizer!=null || speech!=null) && SystemParameters.ClientAreaAnimation && !closing;
            if(active!=animating) {
                var ring=(RotateTransform)Get<System.Windows.Shapes.Path>("Rotor").RenderTransform;
                var spin=new DoubleAnimation(0,360,TimeSpan.FromSeconds(2.8)) { RepeatBehavior=RepeatBehavior.Forever };
                ring.BeginAnimation(RotateTransform.AngleProperty,active?spin:null);
                animating=active;
            }
            Get<Button>("Quiet").Visibility=speech!=null?Visibility.Visible:Visibility.Collapsed;
        }
        void StopVoice() {
            if(speech!=null)speech.Cancel();
            if(voice!=null)voice.SpeakAsyncCancelAll();
        }
        async Task<string> VoicedReply(Func<Action<string>,Task<string>> generate,Action<string> display,CancellationToken cancel,bool forceSpeech=false) {
            if((!forceSpeech && !book.Data.ReadAloud) || book.Data.UsePreviousVoice || !chatterbox.Ready) {
                string plain=await generate(display);display(plain);Speak(plain,forceSpeech);return plain;
            }
            string latest="";
            using(var session=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(var phrases=new SpeechPhrases()) {
                speech=session;UpdateActivity();
                using(session.Token.Register(()=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(!closing && speech==session && latest.Length>0)display(latest);
                })))) {
                    var settings=book.Data;
                    var playback=Task.Run(()=>chatterbox.Read(phrases,session.Token,(end,audio)=>
                        Chatterbox.Play(audio,session.Token,()=>Window.Dispatcher.Invoke(new Action(()=>{
                            if(!closing && !session.IsCancellationRequested)display(latest.Substring(0,Math.Min(end,latest.Length)));
                        })),settings.SpeakerId),settings.AmericanVoice,settings.VoicePace));
                    try {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo failure=null;
                        try {
                            latest=await generate(partial=>{
                                latest=partial.TrimStart();
                                if(session.IsCancellationRequested || playback.IsCompleted)display(latest);
                                else phrases.Append(latest,false);
                            });
                            phrases.Append(latest,true);
                        } catch(Exception ex){
                            failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                            session.Cancel();phrases.CompleteAdding();
                        }
                        try {await playback;}
                        catch(Exception ex){if(!session.IsCancellationRequested && !closing)MessageBox.Show(Window,ex.GetBaseException().Message,"Vespr voice");}
                        if(failure!=null)failure.Throw();
                        cancel.ThrowIfCancellationRequested();
                        display(latest);return latest;
                    } finally {
                        session.Cancel();
                        if(!phrases.IsAddingCompleted)phrases.CompleteAdding();
                        if(speech==session)speech=null;
                        if(!closing)UpdateActivity();
                    }
                }
            }
        }
        async void Speak(string text,bool preview=false) {
            if((!preview && !book.Data.ReadAloud) || closing)return;
            StopVoice();
            var session=new CancellationTokenSource();speech=session;UpdateActivity();
            try {
                string words=text;
                var settings=book.Data;
                if(chatterbox.Ready && !settings.UsePreviousVoice)await Task.Run(()=>chatterbox.Speak(words,session.Token,settings.AmericanVoice,settings.VoicePace,settings.SpeakerId));
                else if(neural.Ready)await Task.Run(()=>neural.Read(words,session.Token,settings.SpeakerId));
                else if(!String.IsNullOrEmpty(settings.SpeakerId))await Task.Run(()=>{
                    using(var wav=new MemoryStream()){
                        using(var synth=new SpeechSynthesizer()){
                            synth.SetOutputToWaveStream(wav);synth.Speak(words);synth.SetOutputToNull();
                        }
                        session.Token.ThrowIfCancellationRequested();wav.Position=0;
                        AudioDevices.Play(wav,settings.SpeakerId,session.Token,()=>{});
                    }
                });
                else {
                    if(voice==null)voice=new SpeechSynthesizer();
                    var done=new TaskCompletionSource<bool>();
                    var prompt=new Prompt(words);
                    EventHandler<SpeakCompletedEventArgs> handler=(s,e)=>{
                        if(e.Prompt!=prompt)return;
                        if(e.Error!=null)done.TrySetException(e.Error);else done.TrySetResult(true);
                    };
                    voice.SpeakCompleted+=handler;
                    try {voice.SpeakAsync(prompt);await done.Task;}
                    finally {voice.SpeakCompleted-=handler;}
                }
            } catch(Exception ex){if(!closing && !session.IsCancellationRequested)MessageBox.Show(Window,ex.GetBaseException().Message,"Vespr voice");}
            finally {if(speech==session)speech=null;session.Dispose();if(!closing)UpdateActivity();}
        }
        void VoiceSettings(StackPanel panel) {
            string previous=neural.Ready?"Lessac":"Windows voice";
            voiceProgress=UI.Text(voiceStatus.Length>0?voiceStatus:chatterbox.Ready && !book.Data.UsePreviousVoice?"Chatterbox Turbo":previous,13,UI.Soft);
            Add(panel,voiceProgress,8);
            if(voiceInstall!=null)Add(panel,UI.Button("Pause voice download",()=>voiceInstall.Cancel()),8);
            else if(!chatterbox.Ready)Add(panel,UI.Button("Download Chatterbox Turbo · 540 MB",()=>InstallVoice(true),true),8);
            else {
                var toggle=new CheckBox {Content="Use Chatterbox Turbo",Foreground=UI.Ink,IsChecked=!book.Data.UsePreviousVoice};
                toggle.Click+=(s,e)=>{StopVoice();voiceStatus="";Edit(()=>book.Change(d=>d.UsePreviousVoice=toggle.IsChecked!=true));WarmVoice();};
                Add(panel,toggle,8);
                if(!book.Data.UsePreviousVoice) {
                    VoiceChoice(panel,"Voice",new[]{"British English · Alan","American English · Lessac"},book.Data.AmericanVoice?1:0,(d,i)=>d.AmericanVoice=i==1);
                    VoiceChoice(panel,"Playback speed",new[]{"Relaxed · 92%","Natural · 100%","Brisk · 108%"},Math.Sign(book.Data.VoicePace)+1,(d,i)=>d.VoicePace=i-1);
                }
            }
            if(!neural.Ready && voiceInstall==null && (!chatterbox.Ready || book.Data.UsePreviousVoice))
                Add(panel,UI.Button("Download lightweight Lessac voice",()=>InstallVoice(false)),8);
            Add(panel,UI.Button("Preview voice",()=>Speak("Hello, I'm Vespr, your desktop companion.",true)));
        }
        void VoiceChoice(StackPanel panel,string label,string[] choices,int selected,Action<Notebook,int> save) {
            Add(panel,UI.Text(label,13,UI.Soft),4);
            var picker=new ComboBox { ItemsSource=choices, SelectedIndex=selected, MinWidth=200, HorizontalAlignment=HorizontalAlignment.Left };
            UI.Name(picker,label);
            picker.SelectionChanged+=(s,e)=>{
                int index=picker.SelectedIndex;
                if(index<0)return;
                StopVoice();
                try { book.Change(d=>save(d,index)); WarmVoice(); }
                catch(Exception ex){MessageBox.Show(Window,ex.Message,"Could not save voice settings");Show("Model");}
            };
            Add(panel,picker,10);
        }
        async void InstallVoice(bool useChatterbox) {
            if(voiceInstall!=null)return;
            voiceInstall=new CancellationTokenSource();Show("Model");
            var progress=new Progress<string>(status=>{
                if(closing || voiceInstall==null)return;
                voiceStatus=status;if(page=="Model")voiceProgress.Text=status;
            });
            try {
                if(useChatterbox){await chatterbox.Install(progress,voiceInstall.Token);book.Change(d=>d.UsePreviousVoice=false);WarmVoice();voiceStatus="Chatterbox Turbo · Ready to preview";}
                else {await neural.Install(progress,voiceInstall.Token);voiceStatus="Lessac · English neural voice ready";}
            }
            catch(Exception ex){voiceStatus=voiceInstall.IsCancellationRequested?"Voice download paused.":ex.GetBaseException().Message;}
            finally {voiceInstall.Dispose();voiceInstall=null;if(!closing && page=="Model")Show(page);}
        }
        void SummaryPage() {
            Add(body,UI.Text("Summarize a source",28,UI.Ink,true),5);
            Add(body,UI.Text("Choose a document or paste text from another app. Vespr summarizes it on this PC.",14,UI.Soft),18);
            var panel=new StackPanel();
            var pick=UI.Button("Open file…",PickSource);pick.IsEnabled=!summarizing;Add(panel,pick,6);
            Add(panel,UI.Text("Word (.docx), text, Markdown, CSV and logs",12,UI.Soft),16);
            var title=UI.Text(sourceName,14,UI.Mint,true);Add(panel,title,6);
            var editor=new TextBox {Text=source,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=135,Padding=new Thickness(9),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,IsReadOnly=summarizing};
            UI.Name(editor,"Source text to summarize");Add(panel,editor,10);
            var run=UI.Button(summarizing?"Stop summary":assets.Ready?"Summarize":"Set up local AI",()=>{
                if(summarizing){chatCancel.Cancel();return;}
                if(!assets.Ready){Show("Model");return;}
                RunSummary();
            },true);
            run.IsEnabled=summarizing || (chatCancel==null && (!assets.Ready || !String.IsNullOrWhiteSpace(source)));
            editor.TextChanged+=(s,e)=>{
                source=editor.Text;sourceName="Source text";title.Text=sourceName;summary="";summaryStatus="";
                summaryProgress.Text="";summaryResult.Visibility=Visibility.Collapsed;
                run.IsEnabled=chatCancel==null && (!assets.Ready || !String.IsNullOrWhiteSpace(source));
            };
            Add(panel,run);Add(body,UI.Card(panel,new Thickness(18)),12);
            summaryProgress=UI.Text(summaryStatus,13,UI.Soft);Add(body,summaryProgress,8);
            var result=new StackPanel();Add(result,UI.Text("Summary",18,UI.Mint,true),8);
            var output=new TextBox {Text=summary,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
            UI.Name(output,"Summary result");Add(result,output,12);
            var read=UI.Button("Read aloud",()=>Speak(summary,true));read.IsEnabled=!summarizing;Add(result,read);
            summaryOutput=output;
            summaryResult=UI.Card(result,new Thickness(18));summaryResult.Visibility=summary.Length>0?Visibility.Visible:Visibility.Collapsed;Add(body,summaryResult);
        }
        Border summaryResult;
        TextBox summaryOutput;
        void PickSource() {
            var picker=new OpenFileDialog {Filter="Supported documents|*.docx;*.txt;*.md;*.csv;*.log"};
            if(picker.ShowDialog(Window)!=true)return;
            try {source=SourceText.Read(picker.FileName);sourceName=Path.GetFileName(picker.FileName);summary="";summaryStatus="";Show(page);}
            catch(Exception ex){MessageBox.Show(Window,ex.GetBaseException().Message,"Open source");}
        }
        async void RunSummary() {
            if(chatCancel!=null)return;
            try {SourceText.Validate(source);}
            catch(IOException ex){summaryProgress.Text=ex.Message;return;}
            StopVoice();summarizing=true;chatCancel=new CancellationTokenSource();summary="";Show(page);
            try {
                var parts=SourceText.Sections(source);
                var results=new List<string>();
                summary=await VoicedReply(async update=>{
                  for(int i=0;i<parts.Count;i++) {
                    summaryStatus=parts.Count==1?"Summarizing…":"Summarizing section "+(i+1)+" of "+parts.Count+"…";
                    if(page=="Summaries")summaryProgress.Text=summaryStatus;
                    string heading=parts.Count==1?"":"Section "+(i+1)+"\n";
                    string prefix=(i==0?"":String.Join("\n\n",results)+"\n\n")+heading;
                    string result=await ai.Reply(parts[i],new List<Turn>(),"",s=>update(prefix+s.TrimStart()),chatCancel.Token,true);
                    results.Add(heading+result);
                  }
                  return String.Join("\n\n",results);
                },value=>{
                    summary=value;
                    if(page=="Summaries"){summaryOutput.Text=value;summaryResult.Visibility=Visibility.Visible;}
                },chatCancel.Token);summaryStatus="";
            } catch(Exception ex){summaryStatus=chatCancel.IsCancellationRequested?"Summary stopped.":ex.GetBaseException().Message;}
            finally {chatCancel.Dispose();chatCancel=null;summarizing=false;if(!closing)Show(page);}
        }
    }
}
