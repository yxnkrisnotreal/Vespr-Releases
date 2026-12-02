using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Collections.Generic;

namespace Yxrvis {
    internal static class SourceText {
        internal const int Limit = 32000;
        internal static string Read(string path) {
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("Choose a file smaller than 8 MB.");
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string text;
            if (ext == ".docx") {
                using (var zip = ZipFile.OpenRead(path)) {
                    var entry = zip.GetEntry("word/document.xml");
                    if (entry == null || entry.Length > 8000000) throw new IOException("This Word document cannot be opened.");
                    var xml = new XmlDocument { XmlResolver = null };
                    using (var stream = entry.Open())
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8000000 }))
                        xml.Load(reader);
                    var ns = new XmlNamespaceManager(xml.NameTable);
                    ns.AddNamespace("w","http://schemas.openxmlformats.org/wordprocessingml/2006/main");
                    text = String.Join("\n",xml.SelectNodes("//w:p",ns).Cast<XmlNode>().Select(p=>String.Concat(p.SelectNodes(".//w:t",ns).Cast<XmlNode>().Select(t=>t.InnerText))));
                }
            } else {
                if (!new[]{".txt",".md",".csv",".log"}.Contains(ext)) throw new IOException("Choose a text, Markdown, CSV, log, or Word file.");
                using (var reader = new StreamReader(path,new UTF8Encoding(false,true),true)) {
                    var buffer = new char[Limit+1];
                    text = new string(buffer,0,reader.ReadBlock(buffer,0,buffer.Length));
                }
            }
            Validate(text);
            return text;
        }
        internal static void Validate(string text) {
            if (text.Length > Limit) throw new IOException("Choose an excerpt of up to 32,000 characters.");
            if (String.IsNullOrWhiteSpace(text) || text.Contains('\0')) throw new IOException("Choose a source containing readable text.");
        }
        internal static List<string> Sections(string text) {
            var sections = new List<string>();
            char[] chars=text.ToCharArray();
            for (int start=0;start<text.Length;) {
                int end=start, bytes=0;
                while(end<text.Length) {
                    int n=Char.IsSurrogatePair(text,end)?2:1;
                    int cost=Encoding.UTF8.GetByteCount(chars,end,n);
                    if(bytes+cost>2000) break;
                    bytes+=cost; end+=n;
                }
                if(end<text.Length) {
                    int split=text.LastIndexOfAny(new[]{' ','\n','\t'},end-1,(end-start)/2);
                    if(split>=start) end=split+1;
                }
                sections.Add(text.Substring(start,end-start)); start=end;
            }
            return sections;
        }
    }
}
