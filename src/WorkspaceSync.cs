using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Yxrvis {
    public sealed class SyncRow {
        public string id {get;set;}
        public long revision {get;set;}
        public string writer {get;set;}
        public string kind {get;set;}
        public string text {get;set;}
        public bool done {get;set;}
        public long created {get;set;}
        public long due {get;set;}
        internal bool Same(SyncRow b){return kind==b.kind && text==b.text && done==b.done && created==b.created && due==b.due;}
    }
    public sealed class ChatExchange {
        public string id {get;set;}
        public string thread {get;set;}
        public long created {get;set;}
        public string question {get;set;}
        public string answer {get;set;}

        internal static List<ChatExchange> Recent(IEnumerable<ChatExchange> records){
            return records.OrderByDescending(x=>x.created).ThenByDescending(x=>x.id,StringComparer.Ordinal)
                .Take(100).Reverse().ToList();
        }
    }
    public sealed class SyncFile {
        public List<ChatExchange> chats {get;set;}
        public int version {get;set;}
        public List<SyncRow> rows {get;set;}
    }
    internal static class WorkspaceSync {
        const long Epoch=621355968000000000L;
        static string Key(string id){return Guid.Parse(id).ToString("N");}
        static long Millis(long ticks){return ticks==0?0:(ticks-Epoch)/10000;}
        static long Ticks(long ms){return ms==0?0:new DateTime(checked(ms*10000+Epoch),DateTimeKind.Utc).Ticks;}
        internal static void Run(Organizer book,string folder){
            var paths=Directory.GetFiles(folder,"vesper-sync-*.json");
            string json=MergeSnapshots(book,paths.Select(ReadSnapshot),false);
            string device=book.Data.SyncDevice;
            string output=Path.Combine(folder,"vesper-sync-"+device+".json"),temp=output+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,json);if(File.Exists(output))File.Replace(temp,output,null);else File.Move(temp,output);}
            finally{if(File.Exists(temp))File.Delete(temp);}

        }

        static string ReadSnapshot(string path){
            if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException("Sync file too large.");
            return File.ReadAllText(path);
        }

        internal static string MergeSnapshots(Organizer book,IEnumerable<string> snapshots,bool paired=true){
            var saved=book.Data.Chats??new List<ChatExchange>();
            var chats=saved.ToDictionary(c=>c.id);
            var serializer=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
            string device=book.Data.SyncDevice??Guid.NewGuid().ToString("N");
            var rows=(book.Data.SyncRows??new List<SyncRow>()).ToDictionary(r=>r.id);
            var ids=book.Data.Items.ToDictionary(e=>Key(e.Id));
            foreach(var id in ids.Keys.Union(rows.Keys).ToList()){
                Entry e;var row=new SyncRow{id=id,writer=device};
                if(ids.TryGetValue(id,out e)){row.kind=e.Kind;row.text=e.Text;row.done=e.Done;row.created=Millis(e.CreatedUtc);row.due=Millis(e.DueUtc);}
                SyncRow old;
                if(!rows.TryGetValue(id,out old) || !row.Same(old)){row.revision=old==null?1:checked(old.revision+1);rows[id]=row;}
            }
            foreach(var snapshot in snapshots){
                var file=serializer.Deserialize<SyncFile>(snapshot);
                if(file==null || file.version!=1 || file.rows==null)throw new InvalidDataException("Unsupported sync file.");
                if(paired && file.chats!=null)foreach(var c in file.chats){
                    if(c==null || c.id!=Key(c.id) || c.thread!=Key(c.thread) || c.created<=0 ||
                       String.IsNullOrEmpty(c.question) || String.IsNullOrEmpty(c.answer))throw new InvalidDataException("Invalid chat exchange.");
                    if(!chats.ContainsKey(c.id))chats.Add(c.id,c);
                }
                foreach(var r in file.rows){
                    if(r==null || r.id!=Key(r.id) || r.writer!=Key(r.writer) || r.revision<=0 || r.revision>=long.MaxValue ||
                       (r.kind!=null && (!(new[]{"Task","Note","Reminder"}).Contains(r.kind) || r.text==null || r.created<=0 || (r.kind=="Reminder" && r.due<=0))))
                        throw new InvalidDataException("Invalid workspace record.");
                    Ticks(r.created);Ticks(r.due);
                    SyncRow old;
                    if(!rows.TryGetValue(r.id,out old) || r.revision>old.revision || (r.revision==old.revision && String.CompareOrdinal(r.writer,old.writer)>0))rows[r.id]=r;
                }
            }
            var merged=rows.Values.OrderBy(r=>r.id,StringComparer.Ordinal).ToList();
            var items=merged.Where(r=>r.kind!=null).OrderBy(r=>r.created).Select(r=>new Entry{Id=ids.ContainsKey(r.id)?ids[r.id].Id:r.id,Kind=r.kind,Text=r.text,Done=r.done,CreatedUtc=Ticks(r.created),DueUtc=Ticks(r.due)}).ToList();
            var recent=ChatExchange.Recent(chats.Values);
            string json=serializer.Serialize(new SyncFile{version=1,rows=merged,chats=paired?recent:null});
            if(System.Text.Encoding.UTF8.GetByteCount(json)>16*1024*1024)throw new InvalidDataException("Workspace exceeds sync size limit.");
            if(book.Data.SyncDevice!=device || book.Data.SyncRows==null ||
               !book.Data.SyncRows.SequenceEqual(merged) || !saved.SequenceEqual(recent))
                book.Change(d=>{d.Chats=recent;d.SyncDevice=device;d.SyncRows=merged;d.Items=items;});
            return json;
        }
    }
}
