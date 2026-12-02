using System;
using System.Linq;
using System.Speech.Recognition;
using System.Windows;
using System.Windows.Controls;

namespace Yxrvis {
    internal sealed partial class Desktop {
        SpeechRecognitionEngine handsFree;
        bool wakeFault;
        readonly Action<SpeechRecognitionEngine,bool> voiceInput;

        static SpeechRecognitionEngine EnglishRecognizer() {
            var info=SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(x=>x.Culture.TwoLetterISOLanguageName=="en");
            if(info==null)throw new InvalidOperationException("Install English speech recognition in Windows language settings.");
            return new SpeechRecognitionEngine(info);
        }
        void WakeStatus(string text) {
            var status=Get<TextBlock>("WakeStatus");
            status.Text=text;
            status.Visibility=book.Data.HandsFree?Visibility.Visible:Visibility.Collapsed;
        }
        void HandsFreeSettings(StackPanel panel) {
            var toggle=new CheckBox { Content="Listen for “Hey Vespr”",Foreground=UI.Ink,IsChecked=book.Data.HandsFree };
            toggle.Click+=(s,e)=>{
                try {book.Change(d=>d.HandsFree=toggle.IsChecked==true);}
                catch(Exception ex){toggle.IsChecked=book.Data.HandsFree;MessageBox.Show(Window,ex.Message,"Voice settings");return;}
                StopHandsFree();wakeFault=false;WarmVoice();WakeStatus("Hands-free paused");ArmHandsFree();
            };
            Add(panel,toggle,5);
            Add(panel,UI.Text("While Vespr is open, say “Hey Vespr”, wait for the tone, then ask your question. He sends it after you pause and answers aloud.",13,UI.Soft));
        }
        bool CanListen {get{return book.Data.HandsFree && !closing && !wakeFault && meterMic==null && recognizer==null && speech==null && chatCancel==null;}}
        void ArmHandsFree() {
            if(CanListen && handsFree==null)StartHandsFree(false);
        }
        void StopHandsFree() {
            var current=handsFree;
            if(current==null)return;
            handsFree=null;
            ReleaseMicrophone();
            try {current.RecognizeAsyncCancel();}catch(InvalidOperationException){}
            current.Dispose();WakeStatus("Hands-free paused");
        }
        void HandsFreeError(Exception ex) {
            wakeFault=true;StopHandsFree();
            WakeStatus("Microphone unavailable. "+ex.GetBaseException().Message+" Toggle hands-free to retry.");
        }
        void StartHandsFree(bool question) {
            if(!CanListen)return;
            try {
                var engine=EnglishRecognizer();handsFree=engine;
                if(question) {
                    engine.LoadGrammar(new DictationGrammar());
                    var commands=new GrammarBuilder {Culture=engine.RecognizerInfo.Culture};
                    commands.Append(new Choices("what time is it","plan my day","show my tasks","show my notes","show my reminders","what is your name"));
                    engine.LoadGrammar(new Grammar(commands));
                    engine.InitialSilenceTimeout=TimeSpan.FromSeconds(8);
                    engine.BabbleTimeout=TimeSpan.FromSeconds(8);
                    engine.EndSilenceTimeout=TimeSpan.FromMilliseconds(750);
                    engine.EndSilenceTimeoutAmbiguous=TimeSpan.FromSeconds(1);
                } else {
                    var grammar=new GrammarBuilder {Culture=engine.RecognizerInfo.Culture};
                    grammar.Append(new Choices("Hey Vespr","Hey Vesper"));engine.LoadGrammar(new Grammar(grammar));
                    engine.SpeechRecognized+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                        if(engine!=handsFree || !CanListen || e.Result.Confidence<0.70f)return;
                        StopHandsFree();WarmVoice();StartHandsFree(true);
                    }));
                }
                voiceInput(engine,question);
                engine.RecognizeCompleted+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(engine!=handsFree)return;
                    if(e.Error!=null){HandsFreeError(e.Error);return;}
                    string text=question && !e.Cancelled && e.Result!=null && e.Result.Confidence>=0.3f?e.Result.Text:null;
                    StopHandsFree();
                    if(!CanListen)return;
                    if(!String.IsNullOrWhiteSpace(text))SubmitOrStop(text);
                    else WakeStatus("Waiting for “Hey Vespr”…");
                }));
                engine.RecognizeAsync(question?RecognizeMode.Single:RecognizeMode.Multiple);
                WakeStatus(question?"Listening for your question…":"Listening for “Hey Vespr”");
                if(question)PlayListeningTone();
            } catch(Exception ex){HandsFreeError(ex);}
        }
    }
}
