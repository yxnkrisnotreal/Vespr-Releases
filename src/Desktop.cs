using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Yxrvis {
    internal static class Program {
        [STAThread] static void Main(string[] args) {
            if (args.Length == 4 && (args[0] == "--apply-update" || args[0] == "--update-on-exit")) {
                try { WindowsUpdate.Apply(args[3], Int32.Parse(args[1]), Int64.Parse(args[2]), args[0] == "--apply-update"); }
                catch (Exception error) { MessageBox.Show(error.GetBaseException().Message, "Vespr update failed", MessageBoxButton.OK, MessageBoxImage.Error); }
                return;
            }
            AudioLibrary.Register();
            bool first;
            using (var mutex = new Mutex(true, @"Local\Yxrvis-Assistant-" + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value, out first)) {
                if (!first) { MessageBox.Show("Vespr is already open. Select its window in the taskbar.", "Vespr"); return; }
                try {
                    System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
                    var app = new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                    string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Yxrvis");
                    var shell = new Desktop(root);
                    app.Run(shell.Window);
                    GC.KeepAlive(shell);
                } catch(Exception e) { MessageBox.Show(e.GetBaseException().Message, "Vespr could not start", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
        }
    }

    internal sealed class Message {
        internal string Who, Text;
        internal bool NeedsSetup;
        internal Message(string who, string text) { Who=who; Text=text; }
    }
    internal sealed partial class Desktop {
        internal Window Window { get; private set; }
        readonly WifiSync wifiSync;
        readonly Organizer book;
        readonly Commands commands;
        readonly Assets assets;
        readonly LocalAI ai;
        readonly StackPanel body;
        readonly TextBox input;
        readonly ScrollViewer scroll;
        readonly Button send, mic;
        readonly DispatcherTimer timer;
        readonly Dictionary<string,Button> nav=new Dictionary<string,Button>();
        readonly List<Message> messages=new List<Message>();
        string chatThread=Guid.NewGuid().ToString("N");
        readonly List<Turn> history=new List<Turn>();
        CancellationTokenSource chatCancel, setupCancel;
        SpeechRecognitionEngine recognizer;
        SpeechSynthesizer voice;
        TextBlock modelProgress;
        TextBox activeReply;
        Message streaming;
        string page, setupText="", pendingQuestion;
        bool closing, checking;
        T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        internal Desktop(string root,Action<SpeechRecognitionEngine,bool> voiceInput=null) {
            this.voiceInput=voiceInput??AttachMicrophone;
            book=new Organizer(root); commands=new Commands(book); assets=new Assets(root) { UseGpu=book.Data.UseGpuModel }; ai=new LocalAI(assets);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Shell.xaml")) Window=(Window)XamlReader.Load(stream);
            ConfigureTitleBar();
            body=Get<StackPanel>("Body"); input=Get<TextBox>("Input"); scroll=Get<ScrollViewer>("BodyScroll"); send=Get<Button>("Send"); mic=Get<Button>("Mic");
            wifiSync=new WifiSync(book,Window.Dispatcher,root);
            wifiSync.WorkspaceChanged+=()=>{if((page=="Assistant" && messages.Count==0) || page=="Tasks" || page=="Notes" || page=="Reminders")Show(page);};
            neural=new NeuralVoice(root);
            chatterbox=new Chatterbox(root);
            Get<Button>("Quiet").Click+=(s,e)=>StopVoice();
            foreach(string name in new[]{"Assistant","Summaries","Tasks","Notes","Reminders","Model"}) {
                var b=Get<Button>("Nav"+name); nav[name]=b;
                var row=new StackPanel { Orientation=Orientation.Horizontal };
                var icon=UI.Icon(name,UI.Mint,16); icon.Margin=new Thickness(0,0,11,0); row.Children.Add(icon);
                string label=name=="Model"?"Local AI":name;
                row.Children.Add(UI.Text(label,14,UI.Ink)); b.Content=row; UI.Name(b,label);
                string target=name; b.Click+=(s,e)=>Show(target);
            }
            UI.Name(input,"Message Vespr"); UI.Name(mic,"Dictate one message");
            mic.Content=UI.Icon("Mic",UI.Soft,16); mic.Click+=(s,e)=>Dictate();
            send.Click+=(s,e)=>SubmitOrStop();
            input.TextChanged+=(s,e)=>Get<TextBlock>("Placeholder").Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            input.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter && Keyboard.Modifiers!=ModifierKeys.Shift){e.Handled=true;if(chatCancel==null) SubmitOrStop();}};
            Get<Button>("NewChat").Click+=(s,e)=>{chatThread=Guid.NewGuid().ToString("N"); messages.Clear(); history.Clear(); pendingQuestion=null; input.Clear(); Show("Assistant"); input.Focus();};
            timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
            timer.Tick+=(s,e)=>{Tick();try{wifiSync.Update();}catch(System.Net.Sockets.SocketException){} catch(System.Security.Cryptography.CryptographicException){} };
            Window.Loaded+=(s,e)=>{timer.Start(); input.Focus(); WarmVoice();Tick();Speak("Hello, I'm Vespr. How can I help?");};
            Window.Loaded+=(s,e)=>CheckForUpdate();
            Window.Closed+=(s,e)=>ApplyPendingUpdate();
            Window.Closing+=(s,e)=>{
                closing=true; timer.Stop(); wifiSync.Stop();
                StopHandsFree();
                if(chatCancel!=null)chatCancel.Cancel(); if(setupCancel!=null)setupCancel.Cancel();
                if(voiceInstall!=null)voiceInstall.Cancel(); StopVoice();
                chatterbox.Close();
                EndDictation(); if(voice!=null)voice.Dispose(); ai.Dispose();
            };
            Show("Assistant");
        }
        void ConfigureTitleBar() {
            var toggle=Get<Button>("ToggleWindowSize");
            var glyph=Get<System.Windows.Shapes.Path>("WindowSizeGlyph");
            var maximize=Geometry.Parse("M 0,0 H 10 V 10 H 0 Z");
            var restore=Geometry.Parse("M 0,3 H 7 V 10 H 0 Z M 3,3 V 0 H 10 V 7 H 7");
            Action update=()=>{
                bool maximized=Window.WindowState==WindowState.Maximized;
                string label=maximized ? "Restore down" : "Maximize";
                glyph.Data=maximized ? restore : maximize;
                toggle.ToolTip=label;
                UI.Name(toggle,label);
            };
            Window.StateChanged+=(s,e)=>update();
            Get<Button>("MinimizeWindow").Click+=(s,e)=>SystemCommands.MinimizeWindow(Window);
            toggle.Click+=(s,e)=>{
                if(Window.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            };
            Get<Button>("CloseWindow").Click+=(s,e)=>SystemCommands.CloseWindow(Window);
            update();
        }

        void Show(string target) {
            if (page=="Assistant" && target!="Assistant") EndDictation();
            page=target; activeReply=null; modelProgress=null; body.Children.Clear();
            foreach (var pair in nav) pair.Value.Background=pair.Key==page?UI.Brush("#293A34"):Brushes.Transparent;
            Get<TextBlock>("PageName").Text=page=="Model"?"Local AI":page;
            Get<Border>("ComposeArea").Visibility=page=="Assistant"?Visibility.Visible:Visibility.Collapsed;
            Get<Button>("NewChat").Visibility=page=="Assistant" && messages.Count>0?Visibility.Visible:Visibility.Collapsed;
            scroll.ScrollToTop();
            if(page=="Assistant") {
                if(messages.Count==0) Home(); else { foreach(var m in messages) DrawMessage(m); Bottom(); }
            } else if(page=="Model") ModelPage();
            else if(page=="Summaries") SummaryPage();
            else CollectionPage();
            Controls();
        }
        static void Add(StackPanel to, FrameworkElement view, double bottom=0) {
            view.Margin=new Thickness(0,0,0,bottom); to.Children.Add(view);
        }
        void Home() {
            var hero=new Grid { MinHeight=202, ClipToBounds=true };
            hero.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.25,GridUnitType.Star)});
            hero.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var intro=new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(24,12,0,12) };
            Add(intro,UI.Text("Hello, I’m Vespr.",32,UI.Ink,true),7);
            Add(intro,UI.Text("Bring a document or a passage you want to understand.",15,UI.Soft),12);
            Add(intro,UI.Button("Summarize something",()=>Show("Summaries"),true));
            hero.Children.Add(intro); var orb=new Orb{MaxWidth=218,Height=192,Margin=new Thickness(1,0,6,0)}; Grid.SetColumn(orb,1); hero.Children.Add(orb);
            var heroCard=UI.Card(hero,new Thickness(0));
            heroCard.Background=new LinearGradientBrush(Color.FromRgb(27,40,40),Color.FromRgb(20,38,32),8); Add(body,heroCard,21);
            Add(body,UI.Text("Quick actions",16,UI.Ink,true),9);
            var actions=new UniformGrid {Columns=3};
            Quick(actions,"Tasks","Plan my day",()=>StartPrompt("Plan my day",true),0);
            Quick(actions,"Notes","Capture a note",()=>StartPrompt("Note: ",false),1);
            Quick(actions,"Reminders","Set a reminder",()=>StartPrompt("Remind me in 20 minutes to ",false),2);
            Add(body,actions,21);
            foreach(var group in (book.Data.Chats??new List<ChatExchange>()).GroupBy(c=>c.thread).Reverse()){
                var conversation=group.ToList();
                var first=conversation[0].question;
                Add(body,UI.Button("Resume: "+first.Substring(0,Math.Min(60,first.Length)),()=>{
                    if(chatCancel!=null)return;
                    chatThread=conversation[0].thread; messages.Clear();history.Clear();
                    foreach(var c in conversation){
                        messages.Add(new Message("You",c.question));messages.Add(new Message("Vespr",c.answer));
                        history.Add(new Turn("user",c.question));history.Add(new Turn("assistant",c.answer));
                    }
                    pendingQuestion=null;Show("Assistant");
                }),4);
            }
            Add(body,UI.Text("At a glance",16,UI.Ink,true),9);
            var stats=new UniformGrid {Columns=3};
            foreach(string kind in new[]{"Task","Note","Reminder"}) {
                int n=book.Data.Items.Count(x=>x.Kind==kind && !x.Done);
                var sp=new StackPanel(); Add(sp,UI.Text(n.ToString(),24,UI.Ink,true),2);
                Add(sp,UI.Text(kind=="Task"?"Open tasks":kind=="Note"?"Saved notes":"Reminders",12,UI.Soft));
                string dest=kind+"s"; var b=UI.Button("",()=>Show(dest)); b.Content=sp; b.Padding=new Thickness(10,2,10,2);
                b.Background=Brushes.Transparent; b.HorizontalContentAlignment=HorizontalAlignment.Left; b.HorizontalAlignment=HorizontalAlignment.Stretch; UI.Name(b,n+" "+dest); stats.Children.Add(b);
            }
            Add(body,UI.Card(stats,new Thickness(6,10,6,10)));
        }
        void Quick(UniformGrid g,string icon,string label,Action action,int index) {
            var sp=new StackPanel(); var glyph=UI.Icon(icon,UI.Mint,19); glyph.HorizontalAlignment=HorizontalAlignment.Left;
            Add(sp,glyph,9); Add(sp,UI.Text(label,13,UI.Ink,true));
            var b=UI.Button(label,action); b.Content=sp; b.HorizontalContentAlignment=HorizontalAlignment.Left; b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Margin=new Thickness(index==0?0:4,0,index==2?0:4,0); b.Padding=new Thickness(13,11,6,10); UI.Name(b,label); g.Children.Add(b);
        }
        void StartPrompt(string value,bool submit) {
            if(page!="Assistant") Show("Assistant");
            input.Text=value; input.CaretIndex=value.Length; input.Focus();
            if(submit && chatCancel==null) SubmitOrStop();
        }
        void Controls() {
            UpdateActivity();
            Get<Button>("NewChat").IsEnabled=chatCancel==null;
            send.Content=UI.Icon(chatCancel==null?"Send":"Stop",UI.Brush("#132D20"),15);
            string label=chatCancel==null?"Send message":"Stop reply"; UI.Name(send,label); send.ToolTip=label;
            mic.IsEnabled=chatCancel==null;
            Get<TextBlock>("RailStatus").Text=setupCancel!=null?"Downloading local AI":ai.Awake?"Model in memory":assets.Ready?"Model asleep":"Model setup available";
        }
        void Bottom() { Window.Dispatcher.BeginInvoke(new Action(()=>{if(page=="Assistant")scroll.ScrollToEnd();}),DispatcherPriority.Background); }
        void DrawMessage(Message m) {
            var box=new StackPanel();
            bool user=m.Who=="You";
            Add(box,UI.Text(m.Who,user?12:13,user?UI.Soft:UI.Mint,true),5);
            var content=new TextBox { Text=m.Text, IsReadOnly=true, IsTabStop=true, BorderThickness=new Thickness(0), Padding=new Thickness(0),
                Background=Brushes.Transparent,TextWrapping=TextWrapping.Wrap,FontSize=15,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled };
            UI.Name(content,m.Who+" message"); box.Children.Add(content);
            if(m==streaming) activeReply=content;
            if(m.NeedsSetup) { var setup=UI.Button("Set up local AI",()=>Show("Model"),true); setup.Margin=new Thickness(0,10,0,0); box.Children.Add(setup); }
            var outer=UI.Card(box,new Thickness(15,11,15,12));
            if(user){outer.Background=UI.Brush("#192121");outer.BorderBrush=UI.Brush("#2A3533");}
            Add(body,outer,10);
        }
        async void SubmitOrStop(string spoken=null) {
            if(chatCancel!=null){if(spoken==null)chatCancel.Cancel();return;}
            string q=(spoken??input.Text).Trim(); if(q.Length==0)return;
            StopHandsFree();
            EndDictation(); StopVoice();
            pendingQuestion=null; if(spoken==null)input.Clear(); messages.Add(new Message("You",q));
            var answer=new Message("Vespr","…"); messages.Add(answer);
            if(messages.Count>80)messages.RemoveRange(0,2);
            streaming=answer; Show("Assistant");
            Action<string> display=text=>{answer.Text=text;if(activeReply!=null){activeReply.Text=text;Bottom();}};
            try {
                string direct=commands.Run(q);
                if(direct!=null){
                    chatCancel=new CancellationTokenSource();Controls();
                    await VoicedReply(update=>Task.FromResult(direct),display,chatCancel.Token,spoken!=null);
                    Record(q,direct);
                }
                else if(!assets.Ready) {
                    answer.Text="For drafting and conversation, set up my local AI. I’ll keep your question here. Tasks, notes, and reminders are ready now.";
                    answer.NeedsSetup=true; pendingQuestion=q;
                    if(spoken!=null)Speak(answer.Text,true);
                } else {
                    if(q.Length>3200){answer.Text="Please split this into messages of up to 3,200 characters so it fits the local model.";return;}
                    chatCancel=new CancellationTokenSource(); Controls();
                    answer.Text=ai.Awake?"Thinking…":"Waking the local model…"; if(activeReply!=null)activeReply.Text=answer.Text;
                    string context=book.Brief()+"\nNotes:\n"+book.List("Note",3);
                    answer.Text=await VoicedReply(update=>ai.Reply(q,history,context.Substring(0,Math.Min(context.Length,1100)),update,chatCancel.Token),display,chatCancel.Token,spoken!=null);
                    Record(q,answer.Text);
                }
            } catch(Exception ex) {
                if(closing)return;
                if(chatCancel!=null && chatCancel.IsCancellationRequested)answer.Text="Reply stopped.";
                else if(ex is OperationCanceledException)answer.Text="The local model timed out. Try a shorter request.";
                else answer.Text="I couldn’t finish that request. "+ex.GetBaseException().Message;
            } finally {
                if(chatCancel!=null){chatCancel.Dispose();chatCancel=null;}
                streaming=null; activeReply=null;
                if(!closing){Show(page); if(page=="Assistant")input.Focus();}
            }
        }
        void Record(string q,string a) {
            var exchange=new ChatExchange{id=Guid.NewGuid().ToString("N"),thread=chatThread,created=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),question=q,answer=a};
            book.Change(d=>d.Chats=ChatExchange.Recent((d.Chats??new List<ChatExchange>()).Concat(new[]{exchange})));
            history.Add(new Turn("user",q)); history.Add(new Turn("assistant",a));
            if(history.Count>16)history.RemoveRange(0,2);
        }
        void CollectionPage() {
            string kind=page=="Tasks"?"Task":page=="Notes"?"Note":"Reminder";
            var header=new DockPanel(); var add=UI.Button("＋  Add "+kind.ToLowerInvariant(),()=>{
                StartPrompt(kind=="Task"?"Add a task to ":kind=="Note"?"Note: ":"Remind me in 20 minutes to ",false);
            },true); DockPanel.SetDock(add,Dock.Right); header.Children.Add(add);
            header.Children.Add(UI.Text(page,28,UI.Ink,true)); Add(body,header,16);
            if(kind=="Reminder") Add(body,UI.Text("Alerts appear while Vespr is open. Missed reminders appear the next time you launch it.",13,UI.Soft),15);
            var rows=book.Data.Items.Where(e=>e.Kind==kind).OrderBy(e=>e.Done).ThenBy(e=>kind=="Reminder"?e.DueUtc:-e.CreatedUtc).ToList();
            if(rows.Count==0){Add(body,UI.Card(UI.Text("No "+page.ToLowerInvariant()+" yet.",15,UI.Soft),new Thickness(18)));return;}
            foreach(var e in rows) {
                var dock=new DockPanel();
                var del=UI.Button("Remove",()=>{if(MessageBox.Show(Window,"Remove this "+kind.ToLowerInvariant()+"?","Vespr",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                    Edit(()=>book.Remove(e.Id));}); del.FontSize=12; DockPanel.SetDock(del,Dock.Right);dock.Children.Add(del);
                if(kind=="Task"){
                    var check=new CheckBox { IsChecked=e.Done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0),ToolTip="Mark task complete or reopen" };
                    UI.Name(check,"Completed: "+e.Text); check.Click+=(s,a)=>Edit(()=>book.Done(e.Id,check.IsChecked==true));dock.Children.Add(check);
                }
                var details=new StackPanel {Margin=new Thickness(0,0,10,0)};
                Add(details,UI.Text(e.Text,15,e.Done?UI.Soft:UI.Ink),3);
                Add(details,UI.Text(kind=="Reminder"?(e.Done?"Delivered  ·  ":"Due  ·  ")+Organizer.When(e.DueUtc):kind=="Task"&&e.Done?"Completed":Organizer.When(e.CreatedUtc),12,UI.Soft));dock.Children.Add(details);
                Add(body,UI.Card(dock,new Thickness(14)),8);
            }
        }
        void Edit(Action change) {
            try{change();}catch(Exception ex){MessageBox.Show(Window,ex.Message,"Could not save");} Show(page);
        }
        void ModelPage() {
            Add(body,UI.Text("Local AI",28,UI.Ink,true),4);
            Add(body,UI.Text("Private drafting, planning, and conversation on this PC.",14,UI.Soft),19);
            var panel=new StackPanel();
            var profiles=new ComboBox {
                ItemsSource=new[]{"Qwen2.5 1.5B · CPU", "Qwen3 4B Instruct · Vulkan GPU"},
                SelectedIndex=assets.UseGpu ? 1 : 0,
                IsEnabled=setupCancel==null && chatCancel==null && !summarizing && !ai.Busy
            };
            UI.Name(profiles,"Local AI model");
            profiles.SelectionChanged+=(s,e)=>{
                bool gpu=profiles.SelectedIndex==1;
                if(gpu==assets.UseGpu || setupCancel!=null || chatCancel!=null || summarizing || ai.Busy)return;
                Edit(()=>{
                    book.Change(d=>d.UseGpuModel=gpu);
                    ai.Stop();
                    assets.UseGpu=gpu;
                    setupText="";
                });
            };
            Add(panel,profiles,12);
            Add(panel,UI.Text(assets.UseGpu
                ? "2.50 GB model  /  Vulkan GPU inference  /  8,192-token context"
                : "1.12 GB model  /  CPU inference  /  3,072-token context",13,UI.Mint),14);
            Add(panel,UI.Text(assets.UseGpu
                ? "Uses the first Vulkan GPU. On the RX 9070 XT, keep your Radeon driver current. Both profiles can stay installed."
                : "Vespr loads the model when you ask and releases it after one idle minute.",14,UI.Soft),13);
            modelProgress=UI.Text(setupText.Length>0?setupText:assets.Ready?"Installed on this PC.":"Ready to download.",13,UI.Ink,true);
            Add(panel,modelProgress,12);
            if(setupCancel!=null) Add(panel,UI.Button("Pause download",()=>setupCancel.Cancel()));
            else if(!assets.Ready) Add(panel,UI.Button("Download local AI",()=>Install(),true));
            else {
                if(pendingQuestion!=null)Add(panel,UI.Button("Continue with my question",()=>StartPrompt(pendingQuestion,true),true));
                else Add(panel,UI.Button("Open assistant",()=>Show("Assistant"),true));
                if(ai.Awake && !ai.Busy){var sleep=UI.Button("Unload model now",()=>{ai.Stop();Show("Model");});sleep.Margin=new Thickness(0,8,0,0);panel.Children.Add(sleep);}
            }
            Add(body,UI.Card(panel,new Thickness(18)),16);
            UpdateSettings();
            var v=new StackPanel();Add(v,UI.Text("Voice",16,UI.Ink,true),6);
            Add(v,UI.Text("Dictate a message with the microphone button. Windows listens once, then puts the words in the message box for review.",13,UI.Soft),12);
            var toggle=new CheckBox {Content="Read replies aloud",Foreground=UI.Ink,IsChecked=book.Data.ReadAloud,VerticalContentAlignment=VerticalAlignment.Center};
            toggle.Click+=(s,e)=>{Edit(()=>book.Change(d=>d.ReadAloud=toggle.IsChecked==true));if(!book.Data.ReadAloud)StopVoice();WarmVoice();};
            Add(v,toggle,12);DevicePicker(v,true);DevicePicker(v,false);AudioTests(v);VoiceSettings(v);Add(body,UI.Card(v,new Thickness(18)));
            HandsFreeSettings(v);
            var sync=new StackPanel();Add(sync,UI.Text("Workspace sync",16,UI.Ink,true),6);
            Add(sync,UI.Text("Pair your iPhone to share tasks, notes, reminders, and recent conversations over Wi-Fi.",13,UI.Soft),8);
            var status=UI.Text("",13,UI.Soft);
            Add(sync,UI.Button("Pair iPhone over Wi-Fi",()=>{
                try{
                    var invite=wifiSync.Invite();
                    var code=new TextBox{Text=invite,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12)};
                    new Window{Owner=Window,Title="Enter in Vespr on iPhone within five minutes",Width=440,Height=135,Content=code}.ShowDialog();
                }catch(Exception ex){status.Text=ex.GetBaseException().Message;}
            }),6);
            Add(sync,status);Add(body,UI.Card(sync,new Thickness(18)));
        }
        async void Install() {
            if(setupCancel!=null)return; setupCancel=new CancellationTokenSource();
            setupText="Starting download…"; Show("Model");
            var progress=new Progress<string>(s=>{if(!closing && setupCancel!=null){setupText=s;if(modelProgress!=null)modelProgress.Text=s;}});
            try{
                await assets.Install(progress,setupCancel.Token); setupText="Installed and ready for offline use.";
            }catch(Exception ex){setupText=setupCancel.IsCancellationRequested?"Download paused. Choose Download to resume.":"Setup paused. "+ex.GetBaseException().Message+" Choose Download to retry.";}
            finally{setupCancel.Dispose();setupCancel=null;if(!closing){if(page=="Model")Show(page);else Controls();}}
        }
        void Dictate() {
            if(recognizer!=null){EndDictation();return;}
            try{
                StopHandsFree();
                StopVoice();
                recognizer=EnglishRecognizer();
                recognizer.LoadGrammar(new DictationGrammar());voiceInput(recognizer,true);
                recognizer.InitialSilenceTimeout=TimeSpan.FromSeconds(7);
                var session=recognizer;
                recognizer.RecognizeCompleted+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(closing || recognizer!=session)return;
                    try {
                        if(e.Error!=null)throw e.Error;
                        if(e.Result!=null){input.AppendText((input.Text.Length==0?"":" ")+e.Result.Text);input.CaretIndex=input.Text.Length;}
                    }catch(Exception ex){MessageBox.Show(Window,ex.Message,"Voice input");}
                    EndDictation();input.Focus();
                }));
                recognizer.RecognizeAsync(RecognizeMode.Single);mic.Content=UI.Icon("Stop",UI.Mint,16);mic.ToolTip="Stop listening";UI.Name(mic,"Stop listening");
                Get<TextBlock>("Placeholder").Text="Listening…";
                UpdateActivity();
            }catch(Exception ex){EndDictation();MessageBox.Show(Window,"Voice input is unavailable. "+ex.GetBaseException().Message,"Vespr voice");}
        }
        void EndDictation(){
            if(recognizer!=null){var r=recognizer;recognizer=null;ReleaseMicrophone();try{r.RecognizeAsyncCancel();}catch(InvalidOperationException){}r.Dispose();}
            mic.Content=UI.Icon("Mic",UI.Soft,16);mic.ToolTip="Dictate one message";UI.Name(mic,"Dictate one message");Get<TextBlock>("Placeholder").Text="Ask Vespr, or give a command…";
            UpdateActivity();
        }
        void Tick() {
            if(checking || closing)return;
            ArmHandsFree();
            checking=true;
            try{
                bool awake=ai.Awake; ai.CheckIdle(); if(awake!=ai.Awake){if(page=="Model")Show(page);else Controls();}
                var due=book.Data.Items.Where(e=>e.Kind=="Reminder" && !e.Done && e.DueUtc<=DateTime.UtcNow.Ticks).ToList();
                if(due.Count==0)return;
                var text=String.Join("\n\n",due.Select(e=>e.Text+"\n"+Organizer.When(e.DueUtc)));
                System.Media.SystemSounds.Asterisk.Play();
                MessageBox.Show(Window,text,due.Count==1?"Vespr reminder":"Vespr reminders",MessageBoxButton.OK,MessageBoxImage.Information);
                var ids=new HashSet<string>(due.Select(e=>e.Id)); book.Change(d=>d.Items.Where(e=>ids.Contains(e.Id)).ToList().ForEach(e=>e.Done=true));
                Show(page);
            }catch(Exception ex){timer.Stop();MessageBox.Show(Window,"Reminders paused. Reopen Vespr after resolving this issue. "+ex.GetBaseException().Message,"Vespr");}
            finally{checking=false;}
        }
    }
}
