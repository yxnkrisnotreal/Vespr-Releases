using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;
namespace Yxrvis {
    static class WifiPeerTest {
        [STAThread] static int Main(string[] args) {
            var folder=args[0];
            var book=new Organizer(folder);
            var kinds=new[]{"Task","Note","Reminder"};
            foreach(var kind in kinds) book.Add(kind,"PC test "+kind,kind=="Reminder"?(DateTime?)DateTime.UtcNow.AddDays(1):null);
            book.Change(d=>d.Chats=new System.Collections.Generic.List<ChatExchange>{new ChatExchange {
                id=Guid.NewGuid().ToString("N"),thread=Guid.NewGuid().ToString("N"),created=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                question="PC test question",answer="PC test answer"}});
            var dispatcher=Dispatcher.CurrentDispatcher;
            var service=new WifiSync(book,dispatcher,folder);
            File.WriteAllText(Path.Combine(folder,"invite"),service.Invite());
            var stop=DateTime.UtcNow.AddMinutes(5);
            bool passed=false;
            var tick=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            tick.Tick+=(s,e)=>{
                passed=kinds.All(k=>book.Data.Items.Any(i=>i.Kind==k && i.Text=="iPhone test "+k))
                    && book.Data.Chats.Any(c=>c.question=="iPhone test question" && c.answer=="iPhone test answer");
                if(passed || DateTime.UtcNow>=stop)dispatcher.InvokeShutdown();
            };
            tick.Start(); Dispatcher.Run(); service.Stop();
            return passed?0:1;
        }
    }
}
