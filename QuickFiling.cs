using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Reflection;
using Microsoft.VisualBasic.FileIO;

namespace QuickFiling {

    static class L {
        static Dictionary<string,string> fallback=new Dictionary<string,string>();
        static Dictionary<string,string> strings=new Dictionary<string,string>();
        public static string Current {get;private set;}
        public static readonly string[] Supported={"en","zh-TW","zh-CN","ja","ko","es","fr","de","it"};
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetUserPreferredUILanguages(uint flags,out uint count,[Out] char[] buffer,ref uint size);
        public static string FirstLanguage(){
            try{uint count,size=0;GetUserPreferredUILanguages(8,out count,null,ref size);if(size>0&&size<65536){char[] buf=new char[size];if(GetUserPreferredUILanguages(8,out count,buf,ref size)){string first=new string(buf).Split('\0')[0];if(first.Length>0)return first;}}}catch{}
            return CultureInfo.CurrentUICulture.Name;
        }
        public static string Match(string name){
            string n=(name??"").ToLowerInvariant();
            if(n=="zh"||n.StartsWith("zh-")){
                if(n.Contains("hant")||n=="zh-tw"||n=="zh-hk"||n=="zh-mo")return "zh-TW";
                return "zh-CN";
            }
            string primary=n.Split('-')[0];return Supported.Contains(primary)?primary:"en";
        }
        static Dictionary<string,string> Read(string language){
            var d=new Dictionary<string,string>(StringComparer.Ordinal);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("lang."+language+".tsv")){
                if(stream==null)throw new IOException("Missing embedded language "+language);
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true))){
                    string line;while((line=reader.ReadLine())!=null){int tab=line.IndexOf('\t');if(tab>0)d.Add(line.Substring(0,tab),line.Substring(tab+1).Replace("\\n","\n"));}
                }
            }
            return d;
        }
        public static void Init(string language=null){
            Current=Match(language??FirstLanguage());fallback=Read("en");strings=Current=="en"?fallback:Read(Current);
        }
        public static string T(string key){
            string value;if(strings.TryGetValue(key,out value))return value;if(fallback.TryGetValue(key,out value))return value;return key;
        }
        public static bool Validate(){
            var en=Read("en");if(en.Count!=94)return false;
            foreach(var lang in Supported){
                var d=Read(lang);if(d.Count!=en.Count||en.Keys.Any(k=>!d.ContainsKey(k)||String.IsNullOrEmpty(d[k])))return false;
                foreach(var k in en.Keys){
                    var a=System.Text.RegularExpressions.Regex.Matches(en[k],@"\{\d+\}").Cast<System.Text.RegularExpressions.Match>().Select(x=>x.Value).OrderBy(x=>x).ToArray();
                    var b=System.Text.RegularExpressions.Regex.Matches(d[k],@"\{\d+\}").Cast<System.Text.RegularExpressions.Match>().Select(x=>x.Value).OrderBy(x=>x).ToArray();
                    if(!a.SequenceEqual(b))return false;
                }
            }
            return Match("zh-Hant-HK")=="zh-TW"&&Match("zh-SG")=="zh-CN"&&Match("ja-JP")=="ja"&&Match("ru-RU")=="en";
        }
    }

    enum Choice { Cancel, KeepBoth, Replace }
    sealed class MoveRecord {
        public string Source, Destination, Backup;
        public long Length;
        public DateTime WriteTime;
        public MoveRecord(string s,string d,string b) {
            Source=s; Destination=d; Backup=b;
            var info=new FileInfo(d); Length=info.Length; WriteTime=info.LastWriteTimeUtc;
        }
    }
    static class Moves {
        public static bool SamePath(string a,string b) {
            return String.Equals(Path.GetFullPath(a).TrimEnd('\\','/'),Path.GetFullPath(b).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase);
        }
        public static bool Eligible(string path) {
            try {
                var a=File.GetAttributes(path);
                if ((a & (FileAttributes.Directory|FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReparsePoint))!=0) return false;
                string e=Path.GetExtension(path).ToLowerInvariant();
                return !Path.GetFileName(path).StartsWith(".quickfiling-undo-",StringComparison.OrdinalIgnoreCase) && e!=".lnk" && e!=".url" && e!=".website" && e!=".appref-ms" && e!=".scf";
            } catch { return false; }
        }
        public static string[] Files(string folder) {
            return Directory.GetFiles(folder,"*",System.IO.SearchOption.TopDirectoryOnly)
                .Where(Eligible).OrderByDescending(p=>File.GetLastWriteTimeUtc(p)).ThenBy(p=>Path.GetFileName(p),StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        static bool Exists(string path) { return File.Exists(path)||Directory.Exists(path); }
        public static string UniqueName(string target) {
            string folder=Path.GetDirectoryName(target), stem=Path.GetFileNameWithoutExtension(target), ext=Path.GetExtension(target);
            for(int i=1;i<100000;i++) {
                string next=Path.Combine(folder,stem+" ("+i+")"+ext);
                if(!Exists(next)) return next;
            }
            throw new IOException(L.T("s000"));
        }
        [StructLayout(LayoutKind.Sequential)] struct FileIdentity {
            public uint Attributes, CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,out FileIdentity info);
        static bool SameFile(string a,string b){
            using(var x=CreateFile(a,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero))
            using(var y=CreateFile(b,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                FileIdentity i,j;
                if(x.IsInvalid||y.IsInvalid||!GetFileInformationByHandle(x,out i)||!GetFileInformationByHandle(y,out j))throw new IOException(L.T("s004"));
                return i.Volume==j.Volume&&i.IndexHigh==j.IndexHigh&&i.IndexLow==j.IndexLow;
            }
        }
        public static MoveRecord Move(string source,string folder,Choice choice) {
            if(!Eligible(source)) throw new IOException(L.T("s001"));
            if(!Directory.Exists(folder)) throw new DirectoryNotFoundException(L.T("s002"));
            string target=Path.Combine(folder,Path.GetFileName(source));
            if(SamePath(source,target)) throw new IOException(L.T("s003"));
            long len=new FileInfo(source).Length;
            string backup=null;
            if(Exists(target)) {
                if(choice==Choice.Cancel) return null;
                if(File.Exists(target)&&SameFile(source,target))throw new IOException(L.T("s003"));
                if(choice==Choice.KeepBoth) target=UniqueName(target);
                else {
                    if(!File.Exists(target) || Directory.Exists(target) || (File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException(L.T("s004"));
                    backup=Path.Combine(folder,".quickfiling-undo-"+Guid.NewGuid().ToString("N")+".tmp");
                    File.Move(target,backup);
                }
            }
            try {
                File.Move(source,target);
                if(File.Exists(source)||!File.Exists(target)||new FileInfo(target).Length!=len)
                    throw new IOException(L.T("s005"));
                return new MoveRecord(source,target,backup);
            } catch(Exception ex) {
                if(backup!=null && File.Exists(backup)) {
                    if(!Exists(target)) {
                        try { File.Move(backup,target); backup=null; }
                        catch { }
                    }
                }
                throw new IOException(ex.Message+(backup!=null?L.T("s006")+backup:""),ex);
            }
        }
        public static void Undo(MoveRecord r) {
            if(r==null) return;
            if(Exists(r.Source)) throw new IOException(L.T("s007"));
            if(!File.Exists(r.Destination)) throw new IOException(L.T("s008"));
            var info=new FileInfo(r.Destination);
            if(info.Length!=r.Length || info.LastWriteTimeUtc!=r.WriteTime)
                throw new IOException(L.T("s009"));
            if(r.Backup!=null && !File.Exists(r.Backup)) throw new IOException(L.T("s010"));
            File.Move(r.Destination,r.Source);
            if(File.Exists(r.Destination)||!File.Exists(r.Source)) throw new IOException(L.T("s011"));
            if(r.Backup!=null) {
                try { File.Move(r.Backup,r.Destination); }
                catch(Exception ex) {
                    try { if(!Exists(r.Destination) && File.Exists(r.Source)) File.Move(r.Source,r.Destination); }
                    catch { }
                    throw new IOException(L.T("s012")+r.Backup+"\n"+ex.Message,ex);
                }
            }
        }
        // The user already explicitly selected Replace. Keep its old file until the
        // next successful move/exit so Undo can restore both. Prefer recycling;
        // if it fails, never silently discard the backup.
        public static string FinalizeUndo(MoveRecord r) {
            if(r==null || r.Backup==null || !File.Exists(r.Backup)) return null;
            try {
                if(Recycler.Recycle(r.Backup,IntPtr.Zero,true)&&!File.Exists(r.Backup))return null;
            } catch { }
            return L.T("s013")+r.Backup;
        }
    }
    // Windows Shell IFileOperation: ask specifically for recycling, never permanent removal.
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface IRecycleOperation {
        [System.Runtime.InteropServices.PreserveSig] int Advise(IntPtr sink,out uint cookie);
        [System.Runtime.InteropServices.PreserveSig] int Unadvise(uint cookie);
        [System.Runtime.InteropServices.PreserveSig] int SetOperationFlags(uint flags);
        [System.Runtime.InteropServices.PreserveSig] int SetProgressMessage(IntPtr text);
        [System.Runtime.InteropServices.PreserveSig] int SetProgressDialog(IntPtr dialog);
        [System.Runtime.InteropServices.PreserveSig] int SetProperties(IntPtr props);
        [System.Runtime.InteropServices.PreserveSig] int SetOwnerWindow(IntPtr owner);
        [System.Runtime.InteropServices.PreserveSig] int ApplyPropertiesToItem(IntPtr item);
        [System.Runtime.InteropServices.PreserveSig] int ApplyPropertiesToItems(IntPtr items);
        [System.Runtime.InteropServices.PreserveSig] int RenameItem(IntPtr item,IntPtr name,IntPtr sink);
        [System.Runtime.InteropServices.PreserveSig] int RenameItems(IntPtr items,IntPtr name);
        [System.Runtime.InteropServices.PreserveSig] int MoveItem(IntPtr item,IntPtr dest,IntPtr name,IntPtr sink);
        [System.Runtime.InteropServices.PreserveSig] int MoveItems(IntPtr items,IntPtr dest);
        [System.Runtime.InteropServices.PreserveSig] int CopyItem(IntPtr item,IntPtr dest,IntPtr name,IntPtr sink);
        [System.Runtime.InteropServices.PreserveSig] int CopyItems(IntPtr items,IntPtr dest);
        [System.Runtime.InteropServices.PreserveSig] int DeleteItem(IntPtr item,IntPtr sink);
        [System.Runtime.InteropServices.PreserveSig] int DeleteItems(IntPtr items);
        [System.Runtime.InteropServices.PreserveSig] int NewItem(IntPtr dest,uint attrs,IntPtr name,IntPtr template,IntPtr sink);
        [System.Runtime.InteropServices.PreserveSig] int PerformOperations();
        [System.Runtime.InteropServices.PreserveSig] int GetAnyOperationsAborted([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] out bool aborted);
    }
    [System.Runtime.InteropServices.ComVisible(true), System.Runtime.InteropServices.Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRecycleSink {
        [System.Runtime.InteropServices.PreserveSig] int StartOperations();
        [System.Runtime.InteropServices.PreserveSig] int FinishOperations(int hr);
        [System.Runtime.InteropServices.PreserveSig] int PreRenameItem(uint flags,IntPtr item,IntPtr name);
        [System.Runtime.InteropServices.PreserveSig] int PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr created);
        [System.Runtime.InteropServices.PreserveSig] int PreMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name);
        [System.Runtime.InteropServices.PreserveSig] int PostMoveItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr created);
        [System.Runtime.InteropServices.PreserveSig] int PreCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name);
        [System.Runtime.InteropServices.PreserveSig] int PostCopyItem(uint flags,IntPtr item,IntPtr dest,IntPtr name,int hr,IntPtr created);
        [System.Runtime.InteropServices.PreserveSig] int PreDeleteItem(uint flags,IntPtr item);
        [System.Runtime.InteropServices.PreserveSig] int PostDeleteItem(uint flags,IntPtr item,int hr,IntPtr created);
        [System.Runtime.InteropServices.PreserveSig] int PreNewItem(uint flags,IntPtr dest,IntPtr name);
        [System.Runtime.InteropServices.PreserveSig] int PostNewItem(uint flags,IntPtr dest,IntPtr name,IntPtr template,uint attrs,int hr,IntPtr created);
        [System.Runtime.InteropServices.PreserveSig] int UpdateProgress(uint total,uint done);
        [System.Runtime.InteropServices.PreserveSig] int ResetTimer();
        [System.Runtime.InteropServices.PreserveSig] int PauseTimer();
        [System.Runtime.InteropServices.PreserveSig] int ResumeTimer();
    }
    [System.Runtime.InteropServices.ComVisible(true),System.Runtime.InteropServices.ClassInterface(System.Runtime.InteropServices.ClassInterfaceType.None)]
    public sealed class RecycleSink:IRecycleSink {
        public uint PreFlags=0xffffffff; public bool Recycled;public int Result=unchecked((int)0x80004005);
        public int StartOperations(){return 0;} public int FinishOperations(int hr){return 0;}
        public int PreRenameItem(uint f,IntPtr i,IntPtr n){return 0;} public int PostRenameItem(uint f,IntPtr i,IntPtr n,int h,IntPtr c){return 0;}
        public int PreMoveItem(uint f,IntPtr i,IntPtr d,IntPtr n){return 0;} public int PostMoveItem(uint f,IntPtr i,IntPtr d,IntPtr n,int h,IntPtr c){return 0;}
        public int PreCopyItem(uint f,IntPtr i,IntPtr d,IntPtr n){return 0;} public int PostCopyItem(uint f,IntPtr i,IntPtr d,IntPtr n,int h,IntPtr c){return 0;}
        // Refuse the operation if Shell is not proposing recycle.
        public int PreDeleteItem(uint f,IntPtr i){PreFlags=f;return (f&0x80)!=0?0:unchecked((int)0x800704C7);}
        public int PostDeleteItem(uint f,IntPtr i,int hr,IntPtr c){Result=hr;Recycled=hr>=0&&c!=IntPtr.Zero;return 0;}
        public int PreNewItem(uint f,IntPtr d,IntPtr n){return 0;} public int PostNewItem(uint f,IntPtr d,IntPtr n,IntPtr t,uint a,int h,IntPtr c){return 0;}
        public int UpdateProgress(uint t,uint d){return 0;} public int ResetTimer(){return 0;} public int PauseTimer(){return 0;} public int ResumeTimer(){return 0;}
    }
    static class Recycler {
        [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,PreserveSig=true)]
        static extern int SHCreateItemFromParsingName(string path,IntPtr bc,ref Guid iid,out IntPtr item);
        static void Check(int hr){if(hr<0)System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);}
        public static bool Recycle(string source,IntPtr owner,bool internalBackup=false) {
            bool allowed=Moves.Eligible(source);
            if(internalBackup){
                var name=Path.GetFileName(source);
                allowed=System.Text.RegularExpressions.Regex.IsMatch(name,@"^\.quickfiling-undo-[a-f0-9]{32}\.tmp$") && File.Exists(source) && (File.GetAttributes(source)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0;
            }
            if(!allowed)throw new IOException(L.T("s014"));
            if(new DriveInfo(Path.GetPathRoot(source)).DriveType!=DriveType.Fixed)throw new IOException(L.T("s015"));
            Guid iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            IntPtr item=IntPtr.Zero,sinkPtr=IntPtr.Zero;object raw=null;
            var sink=new RecycleSink();
            try {
                Check(SHCreateItemFromParsingName(Path.GetFullPath(source),IntPtr.Zero,ref iid,out item));
                raw=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
                var op=(IRecycleOperation)raw;
                // FOFX_RECYCLEONDELETE | FOF_ALLOWUNDO | FOF_NO_CONNECTED_ELEMENTS |
                // FOF_NOERRORUI | FOFX_EARLYFAILURE | FOF_WANTNUKEWARNING
                Check(op.SetOperationFlags(0x00080000|0x0040|0x2000|0x0400|0x00100000|0x4000));
                if(owner!=IntPtr.Zero)Check(op.SetOwnerWindow(owner));
                sinkPtr=System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(sink,typeof(IRecycleSink));
                Check(op.DeleteItem(item,sinkPtr));int perform=op.PerformOperations();if(perform<0)throw new IOException("Shell perform=0x"+perform.ToString("X")+" flags=0x"+sink.PreFlags.ToString("X")+" result=0x"+sink.Result.ToString("X"));bool aborted;Check(op.GetAnyOperationsAborted(out aborted));
                if(sink.Recycled && !File.Exists(source))return true;
                if(aborted && File.Exists(source))return false;
                if(File.Exists(source))throw new IOException(L.T("s016"));
                throw new IOException(L.T("s017"));
            }finally{
                if(raw!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(raw);
                if(sinkPtr!=IntPtr.Zero)System.Runtime.InteropServices.Marshal.Release(sinkPtr);
                if(item!=IntPtr.Zero)System.Runtime.InteropServices.Marshal.Release(item);
                GC.KeepAlive(sink);
            }
        }
    }

    static class AtomicSettings {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool MoveFileEx(string existing,string replacement,uint flags);
        public static void Replace(string temp,string target){
            for(int attempt=0;attempt<5;attempt++){
                if(MoveFileEx(temp,target,0x1|0x8))return;
                int err=Marshal.GetLastWin32Error();
                if(attempt==4||!File.Exists(temp)||(err!=5&&err!=32&&err!=33))throw new System.ComponentModel.Win32Exception(err);
                System.Threading.Thread.Sleep(100);
            }
        }
    }
    sealed class Destinations {
        readonly string file;
        public readonly List<string> Paths=new List<string>();
        public Destinations(string file) {
            this.file=file;
            if(File.Exists(file)) {
                foreach(string s in File.ReadAllLines(file,Encoding.UTF8)) {
                    if(!String.IsNullOrWhiteSpace(s) && Path.IsPathRooted(s) && !Paths.Any(p=>Moves.SamePath(p,s))) Paths.Add(s);
                }
            }
        }
        public bool Add(string path) {
            var p=Path.GetFullPath(path);
            if(Paths.Any(x=>Moves.SamePath(x,p))) return false;
            Paths.Add(p);
            try { Save(); } catch { Paths.RemoveAt(Paths.Count-1); throw; }
            return true;
        }
        public void ReplaceList(IEnumerable<string> list) {
            var old=Paths.ToArray();
            Paths.Clear();Paths.AddRange(list);
            try { Save(); } catch {Paths.Clear();Paths.AddRange(old);throw;}
        }
        public void Save() {
            var folder=Path.GetDirectoryName(file);Directory.CreateDirectory(folder);
            string temp=Path.Combine(folder,".dest-"+Guid.NewGuid().ToString("N")+".tmp");
            try {
                File.WriteAllLines(temp,Paths,new UTF8Encoding(false));
                AtomicSettings.Replace(temp,file);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }

    static class SourcePreference {
        public static string Load(string settings,string fallback) {
            try { if(File.Exists(settings)){string p=File.ReadAllText(settings,Encoding.UTF8).Trim();if(Path.IsPathRooted(p))return Path.GetFullPath(p);} }catch{}
            return fallback;
        }
        public static void Save(string settings,string folder) {
            Directory.CreateDirectory(Path.GetDirectoryName(settings));string temp=settings+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {File.WriteAllText(temp,folder,new UTF8Encoding(false));AtomicSettings.Replace(temp,settings);}
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
    static class FileIcons {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ShellInfo {
            public IntPtr Icon;public int Index;public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string TypeName;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attrs,out ShellInfo info,uint size,uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        public static Bitmap Get(string path){
            string ext=Path.GetExtension(path).ToLowerInvariant();
            try {
                bool associated=false;
                if(ext.Length>0)using(var key=Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(ext)){associated=key!=null&&!String.IsNullOrWhiteSpace(key.GetValue(null) as string);}
                if(!associated)return Fallback(ext);
                ShellInfo info; IntPtr result=SHGetFileInfo(ext,0x80,out info,(uint)Marshal.SizeOf(typeof(ShellInfo)),0x100|0x10);
                if(result!=IntPtr.Zero&&info.Icon!=IntPtr.Zero){
                    try{using(var icon=(Icon)Icon.FromHandle(info.Icon).Clone())return icon.ToBitmap();}
                    finally{DestroyIcon(info.Icon);}
                }
            }catch{}
            return Fallback(ext);
        }
        public static Bitmap Fallback(string ext){
            var bmp=new Bitmap(40,40);
            string tag=ext.TrimStart('.').ToUpperInvariant();
            Color shade=Color.FromArgb(108,117,132);
            if(new[]{".doc",".docx",".rtf"}.Contains(ext)){shade=Color.FromArgb(42,91,169);tag="DOC";}
            else if(new[]{".xlsx",".xls",".csv"}.Contains(ext)){shade=Color.FromArgb(36,128,76);tag="XLS";}
            else if(new[]{".ppt",".pptx"}.Contains(ext)){shade=Color.FromArgb(186,74,37);tag="PPT";}
            else if(ext==".pdf"){shade=Color.FromArgb(184,47,51);tag="PDF";}
            else if(new[]{".png",".jpg",".jpeg",".webp",".gif",".bmp"}.Contains(ext)){shade=Color.FromArgb(96,79,177);tag="IMG";}
            else if(new[]{".zip",".7z",".rar"}.Contains(ext)){shade=Color.FromArgb(157,112,32);tag="ZIP";}
            else if(ext=="files")tag="...";
            else if(tag.Length==0)tag="FILE";
            if(tag.Length>4)tag=tag.Substring(0,4);
            using(var g=Graphics.FromImage(bmp)){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var brush=new SolidBrush(shade))g.FillPolygon(brush,new[]{new Point(5,2),new Point(26,2),new Point(35,11),new Point(35,38),new Point(5,38)});
                using(var brush=new SolidBrush(Color.FromArgb(130,Color.White)))g.FillPolygon(brush,new[]{new Point(26,2),new Point(26,11),new Point(35,11)});
                using(var font=new Font("Segoe UI",8,FontStyle.Bold))TextRenderer.DrawText(g,tag,font,new Rectangle(3,15,34,17),Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
            return bmp;
        }
    }

    sealed class CollisionDialog : Form {
        public Choice Selected=Choice.Cancel;
        readonly ToolTip tips=new ToolTip();
        public readonly string SourceDetails, TargetDetails;
        public CollisionDialog(string src,string target) {
            Text=L.T("s018");StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(764,340);Font=new Font("Microsoft JhengHei",10);BackColor=Color.FromArgb(250,248,241);
            var heading=new Label{Text=L.T("s019"),Font=new Font("Microsoft JhengHei",15,FontStyle.Bold),Location=new Point(18,15),Size=new Size(728,31)};
            var desc=new Label{Text=Path.GetFileName(src),Font=new Font(Font,FontStyle.Bold),Location=new Point(18,49),Size=new Size(728,28),AutoEllipsis=true};
            SourceDetails=Describe(src);TargetDetails=Describe(target);
            Card(L.T("s020"),src,SourceDetails,18,84);
            Card(L.T("s021"),target,TargetDetails,390,84);
            var flow=new FlowLayoutPanel{Location=new Point(18,280),Size=new Size(728,52),FlowDirection=FlowDirection.LeftToRight};
            var replace=Make(flow,L.T("s022"),Choice.Replace);Make(flow,L.T("s023"),Choice.KeepBoth);var cancel=Make(flow,L.T("s024"),Choice.Cancel);
            try {replace.Enabled=File.Exists(target)&&!Directory.Exists(target)&&(File.GetAttributes(target)&FileAttributes.ReparsePoint)==0;}catch{replace.Enabled=false;}
            CancelButton=cancel;AcceptButton=cancel;Shown+=delegate{cancel.Focus();};Controls.Add(heading);Controls.Add(desc);Controls.Add(flow);
        }
        static string Human(long n) {
            if(n<1024)return n.ToString("N0")+" B";
            if(n<1048576)return (n/1024.0).ToString("0.0")+" KB";
            if(n<1073741824)return (n/1048576.0).ToString("0.0")+" MB";
            return (n/1073741824.0).ToString("0.0")+" GB";
        }
        public static string Describe(string path) {
            try {
                if(Directory.Exists(path))return L.T("s025")+Directory.GetLastWriteTime(path).ToString("yyyy/MM/dd HH:mm:ss")+L.T("s026");
                var f=new FileInfo(path);if(!f.Exists)return L.T("s027");
                return L.T("s025")+f.LastWriteTime.ToString("yyyy/MM/dd HH:mm:ss")+L.T("s028")+Human(f.Length)+(f.Length>=1024?"（"+f.Length.ToString("N0")+" bytes）":"");
            }catch{return L.T("s027");}
        }
        void Card(string title,string path,string info,int x,int y) {
            var panel=new Panel{Location=new Point(x,y),Size=new Size(354,184),BackColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
            var head=new Label{Text=title,Font=new Font(Font,FontStyle.Bold),Location=new Point(13,10),Size=new Size(325,25),ForeColor=Color.FromArgb(114,77,22)};
            var location=new Label{Text=path,Location=new Point(13,41),Size=new Size(325,65),AutoEllipsis=true};tips.SetToolTip(location,path);
            var metadata=new Label{Text=info,Location=new Point(13,113),Size=new Size(325,62),Font=new Font("Microsoft JhengHei",10.5F,FontStyle.Bold)};
            panel.Controls.Add(head);panel.Controls.Add(location);panel.Controls.Add(metadata);Controls.Add(panel);
        }
        Button Make(FlowLayoutPanel parent,string s,Choice c) {
            var b=new Button{Text=s,Size=new Size(232,42),Margin=new Padding(3)};
            b.Click+=delegate{Selected=c;DialogResult=DialogResult.OK;Close();};
            parent.Controls.Add(b);return b;
        }
    }

    sealed class PathDialog : Form {
        readonly TextBox pathBox = new TextBox();
        readonly Label error = new Label();
        public string SelectedPath { get; private set; }
        public PathDialog(bool hasFile,bool source=false,string initial=null) {
            Text=source?L.T("s029"):L.T("s030"); StartPosition=FormStartPosition.CenterParent; FormBorderStyle=FormBorderStyle.FixedDialog;
            ClientSize=new Size(710,190); Font=new Font("Microsoft JhengHei",10F); MaximizeBox=false; MinimizeBox=false; ShowInTaskbar=false;
            var title=new Label { Text=source?L.T("s031"):hasFile?L.T("s032"):L.T("s033"), Location=new Point(16,15), Size=new Size(675,32) };
            var label=new Label { Text=L.T("s034"), Location=new Point(16,53), AutoSize=true };
            pathBox.Location=new Point(16,76); pathBox.Size=new Size(560,28); pathBox.Font=new Font("Microsoft JhengHei",11F);pathBox.Text=initial??"";
            var browse=new Button { Text=L.T("s035"), Location=new Point(586,74), Size=new Size(106,32) };
            browse.Click+=delegate {
                using(var d=new FolderBrowserDialog()){
                    d.Description=source?L.T("s029"):L.T("s030"); d.ShowNewFolderButton=!source;
                    string current; if(TryPath(pathBox.Text,out current))d.SelectedPath=current;
                    if(d.ShowDialog(this)==DialogResult.OK){pathBox.Text=d.SelectedPath;error.Text="";}
                }
            };
            error.Location=new Point(16,111); error.Size=new Size(680,25); error.ForeColor=Color.Firebrick;
            var ok=new Button { Text=source?L.T("s036"):hasFile?L.T("s037"):L.T("s038"), Location=new Point(457,145), Size=new Size(125,32), BackColor=Color.FromArgb(255,220,102), FlatStyle=FlatStyle.Flat };
            ok.Click+=delegate { string p;if(TryPath(pathBox.Text,out p)){SelectedPath=p;DialogResult=DialogResult.OK;Close();}else{error.Text=L.T("s039");pathBox.Focus();} };
            var cancel=new Button { Text=L.T("s024"), Location=new Point(587,145), Size=new Size(105,32), DialogResult=DialogResult.Cancel };
            AcceptButton=ok; CancelButton=cancel;
            Controls.AddRange(new Control[]{title,label,pathBox,browse,error,ok,cancel}); Shown+=delegate { pathBox.Focus(); };
        }
        public static bool TryPath(string input,out string result) {
            result=null; try {
                string p=(input??"").Trim();
                if(p.Length>=2 && p[0]=='"' && p[p.Length-1]=='"')p=p.Substring(1,p.Length-2).Trim();
                bool drive=p.Length>=3 && Char.IsLetter(p[0]) && p[1]==':' && (p[2]=='\\'||p[2]=='/');
                bool unc=p.StartsWith(@"\\") && p.Length>2;
                if(!drive&&!unc)return false;
                p=Path.GetFullPath(p);
                if(!Directory.Exists(p))return false;
                result=p; return true;
            } catch { return false; }
        }
    }

    sealed class ManageDialog : Form {
        readonly ListBox list=new ListBox();
        public List<string> Result=new List<string>();
        public ManageDialog(IEnumerable<string> paths) {
            Text=L.T("s040");StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(700,350);MinimizeBox=false;MaximizeBox=false;
            Font=new Font("Microsoft JhengHei",10);
            list.Location=new Point(12,12);list.Size=new Size(675,245);list.HorizontalScrollbar=true;
            list.Items.AddRange(paths.Cast<object>().ToArray());Controls.Add(list);
            var bar=new FlowLayoutPanel{Location=new Point(12,272),Size=new Size(680,45)};
            Add(bar,L.T("s041"),delegate{Shift(-1);});Add(bar,L.T("s042"),delegate{Shift(1);});
            Add(bar,L.T("s043"),delegate{int i=list.SelectedIndex;if(i>=0){list.Items.RemoveAt(i);if(list.Items.Count>0)list.SelectedIndex=Math.Min(i,list.Items.Count-1);}});
            Add(bar,L.T("s044"),delegate{Result=list.Items.Cast<string>().ToList();DialogResult=DialogResult.OK;Close();});
            var cancel=Add(bar,L.T("s024"),delegate{DialogResult=DialogResult.Cancel;Close();});CancelButton=cancel;Controls.Add(bar);
        }
        Button Add(FlowLayoutPanel bar,string t,EventHandler h){var b=new Button{Text=t,Width=120,Height=34};b.Click+=h;bar.Controls.Add(b);return b;}
        void Shift(int d){int i=list.SelectedIndex,j=i+d;if(i<0||j<0||j>=list.Items.Count)return;object o=list.Items[i];list.Items.RemoveAt(i);list.Items.Insert(j,o);list.SelectedIndex=j;}
    }
    sealed class SortForm : Form {
        string desktop; readonly string defaultDesktop, sourceSetting; readonly Destinations destinations;
        readonly ListView files=new ListView(); readonly FlowLayoutPanel targetButtons=new FlowLayoutPanel();
        readonly SplitContainer split=new SplitContainer();readonly TableLayoutPanel rightPanel=new TableLayoutPanel();readonly FlowLayoutPanel actionBar=new FlowLayoutPanel(),toolBar=new FlowLayoutPanel();bool fitting;
        readonly Label selectedName=new Label(),selectedInfo=new Label(),counter=new Label(),status=new Label(),empty=new Label(), title=new Label();
        readonly LinkLabel sourceFolderLink=new LinkLabel();
        string testSourceChoice; readonly TableLayoutPanel infoPanel=new TableLayoutPanel();
        readonly PictureBox typeIcon=new PictureBox(); string iconKey;
        readonly Button open,delete,skip,undo,browse,manage,refresh;
        readonly ToolTip tips=new ToolTip();
        readonly Color ink=Color.FromArgb(43,43,47),yellow=Color.FromArgb(255,220,102),paper=Color.FromArgb(250,248,241);
        readonly List<MoveRecord> last=new List<MoveRecord>(); bool moving, testMode;
        public SortForm(string desktop,string config,bool testMode) {
            defaultDesktop=desktop; sourceSetting=Path.Combine(Path.GetDirectoryName(config),"source.txt"); this.desktop=SourcePreference.Load(sourceSetting,desktop);this.testMode=testMode;destinations=new Destinations(config);
            Text="QuickFiling";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);Font=new Font("Microsoft JhengHei",10F);
            BackColor=paper;ForeColor=ink;StartPosition=FormStartPosition.CenterScreen;Size=new Size(1000,670);
            MinimumSize=new Size(890,510);AutoScaleMode=AutoScaleMode.Dpi;
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16,8,16,4),ColumnCount=1,RowCount=3,BackColor=paper};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,24));
            Controls.Add(root);
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0,0,0,4)};
            title.Dock=DockStyle.Fill;title.Margin=new Padding(0);title.Font=new Font("Microsoft JhengHei",18,FontStyle.Bold);title.TextAlign=ContentAlignment.MiddleLeft;title.Text="QuickFiling";
            sourceFolderLink.Dock=DockStyle.Fill;sourceFolderLink.Margin=new Padding(0);sourceFolderLink.Font=new Font("Microsoft JhengHei",18,FontStyle.Regular);
            sourceFolderLink.TextAlign=ContentAlignment.MiddleLeft;sourceFolderLink.AutoEllipsis=true;sourceFolderLink.LinkColor=Color.FromArgb(7,91,188);sourceFolderLink.ActiveLinkColor=Color.FromArgb(6,66,145);sourceFolderLink.VisitedLinkColor=sourceFolderLink.LinkColor;
            sourceFolderLink.LinkBehavior=LinkBehavior.AlwaysUnderline;sourceFolderLink.TabStop=true;sourceFolderLink.AccessibleName=L.T("s062");sourceFolderLink.LinkClicked+=SourceLinkClicked;
            counter.Dock=DockStyle.Fill;counter.Margin=new Padding(0);counter.TextAlign=ContentAlignment.MiddleRight;counter.Font=new Font(Font,FontStyle.Regular);counter.AutoEllipsis=true;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,TextRenderer.MeasureText(title.Text,title.Font).Width+18));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Math.Max(180,TextRenderer.MeasureText(String.Format(L.T("s066"),99999),counter.Font).Width+18)));
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.Controls.Add(title,0,0);header.Controls.Add(sourceFolderLink,1,0);header.Controls.Add(counter,2,0);
            root.Controls.Add(header,0,0);UpdateSourceHeader();
            var main=split;main.Size=new Size(940,500);main.Dock=DockStyle.Fill;main.Margin=new Padding(0);main.Orientation=Orientation.Vertical;
            main.BackColor=Color.FromArgb(214,209,195);main.SplitterWidth=5;main.Panel1MinSize=220;main.Panel2MinSize=300;main.SplitterDistance=410;
            main.Panel1.BackColor=paper;main.Panel2.BackColor=paper;main.Panel1.Padding=new Padding(0,0,5,0);main.Panel2.Padding=new Padding(5,0,0,0);
            files.Dock=DockStyle.Fill;files.Margin=new Padding(0);files.View=View.Details;files.FullRowSelect=true;files.HideSelection=false;files.MultiSelect=true;files.GridLines=false;
            files.Columns.Add(L.T("s048"),260);files.Columns.Add(L.T("s049"),86);
            files.OwnerDraw=true;
            files.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e){e.DrawDefault=true;};
            files.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e){if(files.View!=View.Details)e.DrawDefault=true;};
            files.DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e){
                Color bg=e.Item.Selected?Color.FromArgb(255,211,71):Color.White;
                using(var brush=new SolidBrush(bg))e.Graphics.FillRectangle(brush,e.Bounds);
                var area=new Rectangle(e.Bounds.Left+4,e.Bounds.Top,e.Bounds.Width-8,e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics,e.SubItem.Text,files.Font,area,ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            };
            files.Resize+=delegate{if(files.Columns.Count==2)files.Columns[0].Width=Math.Max(100,files.ClientSize.Width-files.Columns[1].Width-SystemInformation.VerticalScrollBarWidth-2);};
files.SelectedIndexChanged+=delegate{UpdateSelected();};
            files.DoubleClick+=delegate{OpenSelected();};
            main.Panel1.Controls.Add(files);
            var right=rightPanel;right.Dock=DockStyle.Fill;right.ColumnCount=1;right.RowCount=5;right.Margin=new Padding(0);
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));right.RowStyles.Add(new RowStyle(SizeType.Absolute,42));right.RowStyles.Add(new RowStyle(SizeType.Absolute,36));right.RowStyles.Add(new RowStyle(SizeType.Absolute,49));right.RowStyles.Add(new RowStyle(SizeType.Percent,100));right.RowStyles.Add(new RowStyle(SizeType.Absolute,53));
            selectedName.Dock=DockStyle.Fill;selectedName.TextAlign=ContentAlignment.MiddleLeft;selectedName.Font=new Font("Microsoft JhengHei",13,FontStyle.Bold);selectedName.BackColor=Color.White;selectedName.Padding=new Padding(2,0,8,0);selectedName.AutoEllipsis=true;
            selectedInfo.Dock=DockStyle.Fill;selectedInfo.Padding=new Padding(50,0,8,0);selectedInfo.TextAlign=ContentAlignment.MiddleLeft;selectedInfo.AutoEllipsis=true;selectedInfo.BackColor=Color.White;
            var namePanel=infoPanel;namePanel.Dock=DockStyle.Fill;namePanel.BackColor=Color.White;namePanel.Margin=new Padding(0);namePanel.ColumnCount=2;namePanel.RowCount=1;
            namePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,50));namePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            typeIcon.Dock=DockStyle.Fill;typeIcon.Margin=new Padding(4,0,4,0);typeIcon.SizeMode=PictureBoxSizeMode.CenterImage;
            namePanel.Controls.Add(typeIcon,0,0);namePanel.Controls.Add(selectedName,1,0);
            right.Controls.Add(namePanel,0,0);right.Controls.Add(selectedInfo,0,1);
            var actions=actionBar;actions.Dock=DockStyle.Fill;actions.WrapContents=true;actions.Margin=new Padding(0,4,0,0);
            open=Btn(L.T("s050"),83,false);open.Click+=delegate{OpenSelected();};actions.Controls.Add(open);
            skip=Btn(L.T("s051"),83,false);skip.Click+=delegate{Skip();};actions.Controls.Add(skip);
            delete=Btn(L.T("s052"),83,false);delete.BackColor=Color.FromArgb(253,226,219);delete.Click+=delegate{DeleteSelected();};tips.SetToolTip(delete,L.T("s053"));actions.Controls.Add(delete);
            undo=Btn(L.T("s054"),83,false);undo.Click+=delegate{Undo();};actions.Controls.Add(undo);
            right.Controls.Add(actions,0,2);
            targetButtons.Dock=DockStyle.Fill;targetButtons.AutoScroll=true;targetButtons.WrapContents=true;targetButtons.Margin=new Padding(0,7,0,4);
            empty.Text=L.T("s055");empty.Size=new Size(440,66);empty.ForeColor=Color.DimGray;
            right.Controls.Add(targetButtons,0,3);
            var tools=toolBar;tools.Dock=DockStyle.Fill;tools.WrapContents=true;tools.Margin=new Padding(0);tools.Padding=new Padding(0,4,0,0);
            browse=Btn(L.T("s056"),122,true);browse.Click+=delegate{Browse();};tools.Controls.Add(browse);
            manage=Btn(L.T("s057"),108,false);manage.Click+=delegate{Manage();};tools.Controls.Add(manage);
            refresh=Btn(L.T("s058"),108,false);refresh.Click+=delegate{if(LoadFiles(SelectedPath))SetStatus(L.T("s059"));};tools.Controls.Add(refresh);
            right.Controls.Add(tools,0,4);main.Panel2.Controls.Add(right);root.Controls.Add(main,0,1);
            status.Dock=DockStyle.Fill;status.Margin=new Padding(0,2,0,0);status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;status.Text=L.T("s060");
            root.Controls.Add(status,0,2);
            LoadFiles(null);RenderDestinations();UpdateSelected();
            split.SplitterMoved+=delegate{FitRight();};split.Panel2.SizeChanged+=delegate{FitRight();};Shown+=delegate{FitRight();};
            FormClosing+=delegate{string warning=FinalizeBatch();if(warning!=null&&!testMode)MessageBox.Show(this,warning,L.T("s061"));};
        }
        Button Btn(string text,int width,bool accent) {
            var b=new Button{Text=text,Width=Math.Max(width,TextRenderer.MeasureText(text,Font).Width+16),Height=36,AutoEllipsis=true,FlatStyle=FlatStyle.Flat,BackColor=accent?yellow:Color.White,ForeColor=ink,Margin=new Padding(0,4,8,4)};
            b.Tag=width;b.FlatAppearance.BorderColor=Color.FromArgb(199,191,167);tips.SetToolTip(b,text);return b;
        }
        string SelectedPath { get { return files.SelectedItems.Count==1 ? (string)files.SelectedItems[0].Tag : null; } }
        string[] SelectedPaths {get{return files.SelectedItems.Cast<ListViewItem>().Select(x=>(string)x.Tag).ToArray();}}
        void UpdateSourceHeader(){
            string name=Path.GetFileName(desktop.TrimEnd('\\','/')); if(String.IsNullOrEmpty(name))name=desktop;
            sourceFolderLink.Text=Moves.SamePath(defaultDesktop,desktop)?L.T("s045"):name;
            sourceFolderLink.LinkArea=new LinkArea(0,sourceFolderLink.Text.Length);
            tips.SetToolTip(sourceFolderLink,desktop+"\n"+L.T("s062"));
        }
        void SourceLinkClicked(object sender,LinkLabelLinkClickedEventArgs e){
            if(moving)return;
            if(testMode){if(testSourceChoice!=null)ChangeSource(testSourceChoice);return;}
            using(var d=new PathDialog(false,true,desktop)){if(d.ShowDialog(this)==DialogResult.OK)ChangeSource(d.SelectedPath);}
        }
        void ChangeSource(string path){
            if(moving)return;
            try {
                string validated;if(!PathDialog.TryPath(path,out validated))throw new IOException(L.T("s063"));
                Moves.Files(validated); // Validate access before changing remembered location.
                SourcePreference.Save(sourceSetting,validated);
                desktop=validated;UpdateSourceHeader();if(LoadFiles(null))SetStatus(L.T("s064")+desktop);
            }catch(Exception ex){Fail(ex.Message);}
        }
        string FinalizeBatch(){
            var warnings=new List<string>();
            foreach(var record in last){string warning=Moves.FinalizeUndo(record);if(warning!=null)warnings.Add(warning);}
            last.Clear();return warnings.Count==0?null:String.Join("\n",warnings);
        }
        void SetFileIcon(string path,int count){
            string key=count==0?"none":count==1?Path.GetExtension(path).ToLowerInvariant():"multiple";if(iconKey==key)return;iconKey=key;
            var previous=typeIcon.Image;
            typeIcon.Image=count==0?null:(count==1?FileIcons.Get(path):FileIcons.Fallback("files"));
            if(previous!=null)previous.Dispose();
        }
        string SizeText(long b){if(b<1024)return b+" B";if(b<1048576)return (b/1024.0).ToString("0.0")+" KB";if(b<1073741824)return (b/1048576.0).ToString("0.0")+" MB";return (b/1073741824.0).ToString("0.0")+" GB";}
        bool LoadFiles(string selected) {
            bool loaded=true;
            files.BeginUpdate();try {
                files.Items.Clear();string[] paths;try{paths=Moves.Files(desktop);}catch(Exception ex){SetStatus(L.T("s065")+ex.Message);paths=new string[0];loaded=false;}foreach(var p in paths) {
                    try {var info=new FileInfo(p);var i=new ListViewItem(info.Name);i.SubItems.Add(SizeText(info.Length));i.Tag=p;files.Items.Add(i);}catch{}
                }
                int index=0;if(selected!=null){for(int i=0;i<files.Items.Count;i++)if(Moves.SamePath((string)files.Items[i].Tag,selected)){index=i;break;}}
                SelectIndex(index);
            } finally {files.EndUpdate();}UpdateSelected();return loaded;
        }
        void SelectIndex(int i){if(files.Items.Count==0)return;foreach(ListViewItem x in files.SelectedItems.Cast<ListViewItem>().ToArray())x.Selected=false;var next=files.Items[Math.Max(0,Math.Min(i,files.Items.Count-1))];next.Selected=true;next.Focused=true;next.EnsureVisible();}
        void UpdateSelected() {
            string[] paths=SelectedPaths;bool has=paths.Length>0;string p=has?paths[0]:null;
            files.Invalidate();counter.Text=String.Format(L.T("s066"),files.Items.Count);tips.SetToolTip(counter,counter.Text);
            if(paths.Length==1){try{var i=new FileInfo(p);selectedName.Text=i.Name;tips.SetToolTip(selectedName,p);selectedInfo.Text=(String.IsNullOrEmpty(i.Extension)?L.T("s067"):i.Extension)+"  ｜  "+SizeText(i.Length)+"  ｜  "+L.T("s068")+i.LastWriteTime.ToString("yyyy/MM/dd HH:mm");}catch{selectedName.Text=Path.GetFileName(p);selectedInfo.Text=L.T("s069");}}
            else if(has){selectedName.Text=String.Format(L.T("s070"),paths.Length);long total=0;foreach(var x in paths)try{total+=new FileInfo(x).Length;}catch{}selectedInfo.Text=L.T("s071")+SizeText(total);tips.SetToolTip(selectedName,String.Join("\n",paths));}
            else{selectedName.Text=L.T("s072");selectedInfo.Text=L.T("s073");tips.SetToolTip(selectedName,"");}
            SetFileIcon(p,paths.Length);
            if(open!=null){open.Enabled=has&&!moving;delete.Enabled=has&&!moving;skip.Enabled=has&&!moving;undo.Enabled=last.Count>0&&!moving;}
            if(browse!=null)browse.Enabled=!moving; if(manage!=null)manage.Enabled=destinations.Paths.Count>0&&!moving;
            sourceFolderLink.Enabled=!moving;
            foreach(Control b in targetButtons.Controls)if(b is Button)b.Enabled=has&&!moving;
        }
        void RenderDestinations() {
            targetButtons.SuspendLayout();
            foreach(Control c in targetButtons.Controls.Cast<Control>().ToArray()){targetButtons.Controls.Remove(c);if(c!=empty)c.Dispose();}
            if(destinations.Paths.Count==0)targetButtons.Controls.Add(empty);
            for(int i=0;i<destinations.Paths.Count;i++){
                string path=destinations.Paths[i];string name=Path.GetFileName(path.TrimEnd('\\','/'));if(String.IsNullOrEmpty(name))name=path;
                var b=Btn((i<9?(i+1)+"  ·  ":"")+name,208,true);b.Width=208;b.Height=54;b.AutoEllipsis=true;b.TextAlign=ContentAlignment.MiddleLeft;b.Padding=new Padding(8,0,0,0);
                tips.SetToolTip(b,path);b.Click+=delegate{MoveSelected(path,null);};targetButtons.Controls.Add(b);
            }
            targetButtons.ResumeLayout();FitRight();UpdateSelected();
        }
        static int TextMinimum(Button b){return TextRenderer.MeasureText(b.Text,b.Font).Width+b.Padding.Horizontal+16;}
        static int Desired(Button b){return Math.Max((int)b.Tag,TextMinimum(b));}
        static void PairWidths(Button[] bs,int available){
            for(int i=0;i<bs.Length;i+=2){
                Button a=bs[i];int am=TextMinimum(a),ad=Desired(a),aa=Math.Max(1,available-a.Margin.Horizontal);
                if(i+1>=bs.Length){a.Width=Math.Min(ad,aa);break;}
                Button b=bs[i+1];int bm=TextMinimum(b),bd=Desired(b),ba=Math.Max(1,available-b.Margin.Horizontal);
                int budget=Math.Max(2,available-a.Margin.Horizontal-b.Margin.Horizontal);
                if(am+bm<=budget){
                    int spare=budget-am-bm;int wa=am+Math.Min(ad-am,spare/2);int wb=bm+Math.Min(bd-bm,spare-(wa-am));
                    wa+=Math.Min(ad-wa,budget-wa-wb);a.Width=wa;b.Width=wb;
                }else{a.Width=Math.Min(ad,aa);b.Width=Math.Min(bd,ba);}
            }
        }
        static int FitBar(FlowLayoutPanel bar,int available){
            var bs=bar.Controls.OfType<Button>().ToArray();if(bs.Length==0)return 0;
            available=Math.Max(1,available-bar.Padding.Horizontal);
            int minTotal=bs.Sum(b=>TextMinimum(b)+b.Margin.Horizontal);
            if(minTotal<=available){
                int spare=available-minTotal;
                foreach(var b in bs){int m=TextMinimum(b),extra=Math.Min(Desired(b)-m,spare);b.Width=m+extra;spare-=extra;}
            }else PairWidths(bs,available);
            int rows=1,used=0,maxHeight=bs.Max(b=>b.Height+b.Margin.Vertical);
            foreach(var b in bs){int w=b.Width+b.Margin.Horizontal;if(used>0&&used+w>available){rows++;used=0;}used+=w;}
            return rows*maxHeight+bar.Padding.Vertical+bar.Margin.Vertical+2;
        }
        void FitRight(){
            if(fitting||rightPanel.ClientSize.Width<1||actionBar.Controls.Count==0||toolBar.Controls.Count==0)return;
            fitting=true;
            try{
                int w=rightPanel.ClientSize.Width;
                rightPanel.SuspendLayout();actionBar.SuspendLayout();toolBar.SuspendLayout();targetButtons.SuspendLayout();
                int h1=FitBar(actionBar,w-actionBar.Margin.Horizontal),h2=FitBar(toolBar,w-toolBar.Margin.Horizontal);
                rightPanel.RowStyles[2].Height=h1;rightPanel.RowStyles[4].Height=h2;
                int room=Math.Max(1,w-targetButtons.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth-3);
                empty.Width=Math.Min(440,room);
                PairWidths(targetButtons.Controls.OfType<Button>().ToArray(),room);
            }finally{targetButtons.ResumeLayout();actionBar.ResumeLayout();toolBar.ResumeLayout();rightPanel.ResumeLayout();fitting=false;}
        }
        void SetStatus(string s){status.Text=s;tips.SetToolTip(status,s);}
        void Fail(string msg){SetStatus(msg);if(!testMode)MessageBox.Show(this,msg,"QuickFiling",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        void OpenSelected() {
            foreach(var p in SelectedPaths){
                try{
                    if(!Moves.Eligible(p))throw new IOException(L.T("s074"));
                    string ext=Path.GetExtension(p).ToLowerInvariant();
                    string[] runnable={".exe",".com",".msi",".bat",".cmd",".ps1",".vbs",".js",".jse",".wsf",".hta",".scr",".reg",".dll"};
                    if(runnable.Contains(ext) && (testMode || MessageBox.Show(this,L.T("s075")+p,L.T("s076"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes))continue;
                    if(!testMode)Process.Start(new ProcessStartInfo(p){UseShellExecute=true});else testOpened.Add(p);
                }catch(Exception ex){Fail(L.T("s077")+ex.Message);}
            }
        }
        readonly List<string> testOpened=new List<string>(); bool testConfirmDelete;
        void Skip(){if(files.SelectedIndices.Count==0)return;SelectIndex((files.SelectedIndices.Cast<int>().Max()+1)%files.Items.Count);SetStatus(L.T("s078"));}
        void Browse() {
            using(var d=new PathDialog(SelectedPaths.Length>0)){if(d.ShowDialog(this)==DialogResult.OK)AddAndMove(d.SelectedPath,null);}
        }
        void AddAndMove(string folder,Choice? decision) {
            try{
                if(Moves.SamePath(folder,desktop))throw new IOException(L.T("s079"));
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException(L.T("s080"));
                destinations.Add(folder);RenderDestinations();
                if(SelectedPaths.Length>0)MoveSelected(folder,decision);else SetStatus(L.T("s081")+folder);
            }catch(Exception ex){Fail(ex.Message);}
        }
        void Manage() {using(var d=new ManageDialog(destinations.Paths)){if(d.ShowDialog(this)==DialogResult.OK){try{destinations.ReplaceList(d.Result);RenderDestinations();}catch(Exception ex){Fail(ex.Message);}}}}
        void MoveSelected(string folder,Choice? decision) {
            var selected=SelectedPaths;if(selected.Length==0||moving)return;
            int index=files.SelectedIndices[0];moving=true;UpdateSelected();
            var done=new List<MoveRecord>();string warning=null;bool failed=false;
            try {
                if(Moves.SamePath(folder,desktop))throw new IOException(L.T("s003"));
                foreach(var src in selected) {
                    if(!Moves.SamePath(Path.GetDirectoryName(src),desktop))throw new IOException(L.T("s082"));
                    string target=Path.Combine(folder,Path.GetFileName(src));Choice c=decision??Choice.Cancel;
                    if((File.Exists(target)||Directory.Exists(target))&&!decision.HasValue){using(var dialog=new CollisionDialog(src,target)){dialog.ShowDialog(this);c=dialog.Selected;}}
                    var r=Moves.Move(src,folder,c);
                    if(r==null){warning=L.T("s083");break;}
                    if(done.Count==0){var prior=FinalizeBatch();if(prior!=null)Fail(prior);}
                    done.Add(r);last.Add(r);
                    foreach(ListViewItem row in files.Items.Cast<ListViewItem>().ToArray())if(Moves.SamePath((string)row.Tag,src))files.Items.Remove(row);
                }
            }catch(Exception ex){warning=L.T("s084")+ex.Message;failed=true;}
            finally{
                moving=false;
                if(done.Count==selected.Length)SelectIndex(index);
                else if(files.SelectedItems.Count==0)SelectIndex(index);
                SetStatus(String.Format(L.T("s085"),done.Count)+(warning==null?"":"  ｜  "+warning));
                if(failed&&!testMode)MessageBox.Show(this,warning,"QuickFiling",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                UpdateSelected();
            }
        }
        void DeleteSelected(){
            var selected=SelectedPaths;if(selected.Length==0||moving)return;
            if(selected.Length>1 && !(testMode?testConfirmDelete:MessageBox.Show(this,String.Format(L.T("s086"),selected.Length),L.T("s087"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes))return;
            int index=files.SelectedIndices[0],done=0;moving=true;UpdateSelected();string warning=null;
            try {
                foreach(var src in selected){
                    if(!Moves.SamePath(Path.GetDirectoryName(src),desktop))throw new IOException(L.T("s082"));
                    if(!Recycler.Recycle(src,Handle)){warning=L.T("s088");break;}
                    if(done==0){var prior=FinalizeBatch();if(prior!=null)Fail(prior);}
                    done++;
                    foreach(ListViewItem row in files.Items.Cast<ListViewItem>().ToArray())if(Moves.SamePath((string)row.Tag,src))files.Items.Remove(row);
                }
            }catch(Exception ex){warning=L.T("s089")+ex.Message;}
            finally{
                moving=false;if(done==selected.Length||files.SelectedItems.Count==0)SelectIndex(index);
                SetStatus(String.Format(L.T("s090"),done)+(warning==null?"":"  ｜  "+warning));if(warning!=null)Fail(warning);UpdateSelected();
            }
        }
        void Undo() {
            if(last.Count==0||moving)return;
            moving=true;UpdateSelected();int done=0;string restored=null;var errors=new List<string>();
            for(int i=last.Count-1;i>=0;i--){
                var record=last[i];
                try{Moves.Undo(record);restored=record.Source;last.RemoveAt(i);done++;}
                catch(Exception ex){errors.Add(Path.GetFileName(record.Source)+": "+ex.Message);}
            }
            moving=false;LoadFiles(restored);SetStatus(String.Format(L.T("s091"),done));
            if(errors.Count>0)Fail(L.T("s092")+String.Join("\n",errors));UpdateSelected();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(!moving && keyData==(Keys.Control|Keys.A)){foreach(ListViewItem row in files.Items)row.Selected=true;return true;}
            int index=-1;if((keyData&Keys.Modifiers)==Keys.None){Keys k=keyData&Keys.KeyCode;if(k>=Keys.D1&&k<=Keys.D9)index=(int)k-(int)Keys.D1;else if(k>=Keys.NumPad1&&k<=Keys.NumPad9)index=(int)k-(int)Keys.NumPad1;}
            if(index>=0&&index<destinations.Paths.Count){if((msg.LParam.ToInt64()&(1L<<30))==0)MoveSelected(destinations.Paths[index],null);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override bool ShowWithoutActivation { get { return testMode; } }
        public void TestChangeSource(string folder){testSourceChoice=folder;SourceLinkClicked(sourceFolderLink,null);testSourceChoice=null;}
        public string TestSourceTooltip{get{return tips.GetToolTip(sourceFolderLink);}}
        public string TestCounter{get{return counter.Text;}}
        public bool TestMinLayout{get{return counter.Parent.PointToScreen(new Point(counter.Right,counter.Top)).X<=PointToScreen(new Point(ClientSize.Width,0)).X&&split.Right<=split.Parent.ClientSize.Width&&files.Columns[0].Width>=100;}} public bool TestResponsiveSplit(string preview){
            int initial=split.SplitterDistance,name=files.Columns[0].Width,size=files.Columns[1].Width;
            int max=split.ClientSize.Width-split.SplitterWidth-split.Panel2MinSize;
            split.SplitterDistance=max;FitRight();Application.DoEvents();
            var bs=targetButtons.Controls.OfType<Button>().ToArray();
            bool ok=split.SplitterDistance>initial&&files.Columns[0].Width>name&&files.Columns[1].Width==size&&bs.Length>=2&&bs[0].Top==bs[1].Top&&bs.Take(2).All(b=>b.Width>=TextMinimum(b));
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(preview,System.Drawing.Imaging.ImageFormat.Png);}
            split.SplitterDistance=initial;FitRight();Application.DoEvents();return ok;
        }
        public bool TestHeaderLayout{get{return title.Text=="QuickFiling"&&sourceFolderLink.LinkArea.Length==sourceFolderLink.Text.Length&&files.Parent.PointToScreen(files.Location).Y==infoPanel.Parent.PointToScreen(infoPanel.Location).Y;}} public string TestLayoutInfo{get{return title.Text+";"+sourceFolderLink.Text+";"+sourceFolderLink.LinkArea.Length+";"+files.PointToScreen(Point.Empty).Y+";"+infoPanel.PointToScreen(Point.Empty).Y+";"+counter.Text+";"+TestSourceTooltip;}}
        public string TestSource {get{return desktop;}}
        public void TestSelectAll(){var k=Keys.Control|Keys.A;var m=Message.Create(Handle,0x100,(IntPtr)(int)Keys.A,IntPtr.Zero);ProcessCmdKey(ref m,k);}
        public void TestSelectIndices(params int[] indices){foreach(ListViewItem row in files.Items)row.Selected=false;foreach(int i in indices)files.Items[i].Selected=true;}
        public void TestConfirmDelete(bool yes){testConfirmDelete=yes;}
        public bool TestIconVisible{get{return typeIcon.Image!=null;}} public string TestStatus{get{return status.Text;}}
        public int TestSelectedCount {get{return SelectedPaths.Length;}}
        public void TestOpen(){OpenSelected();} public int TestOpenedCount {get{return testOpened.Count;}}
        public int TestCount {get{return files.Items.Count;}}
        public string TestSelected {get{return SelectedPath;}}
        public int TestDestCount {get{return destinations.Paths.Count;}}
        public void TestBrowse(string folder){AddAndMove(folder,null);}
        public void TestClick(string folder,Choice c){MoveSelected(folder,c);}
        public void TestUndo(){Undo();} public void TestDelete(){DeleteSelected();} public bool TestHotkey(int n,bool repeated){var key=(Keys)((int)Keys.D1+n-1);var m=Message.Create(Handle,0x100,(IntPtr)(int)key,repeated?(IntPtr)(1L<<30):IntPtr.Zero);return ProcessCmdKey(ref m,key);}
    }
    static class Program {
        static void Assert(bool b,string s){if(!b)throw new Exception(s);}
        [STAThread] static int Main(string[] args) {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);L.Init();
            if(args.Length==2&&(args[0]=="--self-test"||args[0]=="--self-test-no-recycle")){string path=Path.GetFullPath(args[1]);if(!Directory.Exists(path)||Directory.EnumerateFileSystemEntries(path).Any()||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return 2;return Test(path,args[0]=="--self-test");}
            bool first;using(var mutex=new System.Threading.Mutex(true,@"Local\DottySort.Window.v1",out first)){
                if(!first){MessageBox.Show(L.T("s093"),"QuickFiling");return 0;}
                string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string config=ResolveConfig(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                try{Application.Run(new SortForm(desktop,config,false));}catch(Exception ex){MessageBox.Show(ex.Message,"QuickFiling");return 1;}
                return 0;
            }
        }
        static string ResolveConfig(string local) {
            string target=Path.Combine(local,"QuickFiling","destinations.txt");
            string legacy=Path.Combine(local,"DottySort","destinations.txt");
            // Migrate once. Existing QuickFiling settings are never overwritten.
            if(!File.Exists(target)&&File.Exists(legacy)){
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(legacy,target,false);
            }
            return target;
        }
        static int Test(string root,bool testRecycle) {
            string report=Path.Combine(root,"result.txt");
            try{
                Assert(L.Validate(),"Nine language resource coverage and placeholders");L.Init("zh-TW");
string fakeLocal=Path.Combine(root,"fake-local");
                string legacy=Path.Combine(fakeLocal,"DottySort","destinations.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(legacy));File.WriteAllText(legacy,"fake-destination");
                string migrated=ResolveConfig(fakeLocal);Assert(File.ReadAllText(migrated)=="fake-destination"&&File.Exists(legacy),"Legacy destination migration");
                File.WriteAllText(migrated,"new-settings");Assert(File.ReadAllText(ResolveConfig(fakeLocal))=="new-settings","Do not overwrite new settings");

                string desk=Path.Combine(root,"桌面"),d1=Path.Combine(root,"目的地 甲"),d2=Path.Combine(root,"目的地乙");
                Directory.CreateDirectory(desk);Directory.CreateDirectory(d1);Directory.CreateDirectory(d2);
                string a=Path.Combine(desk,"A 檔案.txt"),b=Path.Combine(desk,"B 檔案.txt"),c=Path.Combine(desk,"C 檔案.txt");
                File.WriteAllText(a,"a");File.WriteAllText(b,"b");File.WriteAllText(c,"c"); File.SetLastWriteTimeUtc(a,new DateTime(2026,12,29,3,0,0,DateTimeKind.Utc));File.SetLastWriteTimeUtc(b,new DateTime(2026,12,28,3,0,0,DateTimeKind.Utc));File.SetLastWriteTimeUtc(c,new DateTime(2026,12,27,3,0,0,DateTimeKind.Utc));
                Directory.CreateDirectory(Path.Combine(desk,"資料夾"));File.WriteAllText(Path.Combine(desk,"捷徑.lnk"),"fake");File.WriteAllText(Path.Combine(desk,"web.url"),"fake");
                string hidden=Path.Combine(desk,"hidden.txt");File.WriteAllText(hidden,"fake");File.SetAttributes(hidden,FileAttributes.Hidden);
                string cfg=Path.Combine(root,"destinations.txt");
                Assert(Moves.Files(desk).Length==3,"File filtering"); File.SetLastWriteTimeUtc(c,new DateTime(2026,12,30,3,0,0,DateTimeKind.Utc));Assert(Moves.Files(desk).SequenceEqual(new[]{c,a,b}),"Modified time descending");File.SetLastWriteTimeUtc(c,new DateTime(2026,12,27,3,0,0,DateTimeKind.Utc));
                string chosen;
                Assert(PathDialog.TryPath(d1,out chosen)&&Moves.SamePath(d1,chosen),"Pasted path with spaces and Chinese");
                Assert(PathDialog.TryPath(String.Concat((char)34,d1,(char)34),out chosen)&&Moves.SamePath(d1,chosen),"Pasted quoted path");
                Assert(!PathDialog.TryPath(a,out chosen)&&!PathDialog.TryPath("relative",out chosen)&&!PathDialog.TryPath(Path.Combine(root,"absent"),out chosen),"Reject file/relative/missing path");
                Assert(PathDialog.TryPath(d1,out chosen),"Path selection validated");
                using(var f=new SortForm(desk,cfg,true)){
                    f.ShowInTaskbar=false;f.Location=new Point(-20000,-20000);f.Opacity=0;f.Show();Application.DoEvents();
                    Assert(f.TestCount==3&&Moves.SamePath(f.TestSelected,a)&&f.TestDestCount==0,"Initial list");Assert(f.TestHeaderLayout&&f.TestCounter==String.Format(L.T("s066"),3)&&f.TestSourceTooltip.Contains(desk)&&f.TestSourceTooltip.Contains(L.T("s062")),"Compact header, counter, link and alignment: "+f.TestLayoutInfo);
                    f.TestBrowse(chosen);Assert(f.TestCount==2&&Moves.SamePath(f.TestSelected,b)&&f.TestDestCount==1&&File.Exists(Path.Combine(d1,Path.GetFileName(a)))&&!File.Exists(a),"Browse adds and moves, next");
                    Assert(new Destinations(cfg).Paths.Count==1,"Persistence");
                    f.TestBrowse(d1);Assert(f.TestCount==1&&Moves.SamePath(f.TestSelected,c)&&f.TestDestCount==1,"Existing destination not duplicated");
                    f.TestUndo();Assert(f.TestCount==2&&File.Exists(b)&&Moves.SamePath(f.TestSelected,b),"Undo and selection");
                    f.TestBrowse(d2);Assert(f.TestDestCount==2&&File.Exists(Path.Combine(d2,Path.GetFileName(b)))&&Moves.SamePath(f.TestSelected,c),"New destination added");Assert(f.TestResponsiveSplit(Path.Combine(root,"responsive-preview.png")),"Resizable split, filename grows and two buttons remain in row");
                    Assert(f.TestHotkey(2,true)&&f.TestCount==1,"Repeated hotkey ignored"); Assert(f.TestHotkey(2,false)&&f.TestCount==0&&File.Exists(Path.Combine(d2,Path.GetFileName(c))),"Numeric hotkey moves"); f.TestUndo(); Assert(f.TestCount==1&&Moves.SamePath(f.TestSelected,c),"Undo hotkey move"); using(var bitmap=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bitmap,new Rectangle(0,0,f.Width,f.Height));bitmap.Save(Path.Combine(root,"preview.png"),System.Drawing.Imaging.ImageFormat.Png);}
                    f.Close();
                }
                string source2=Path.Combine(root,"新來源"); Directory.CreateDirectory(source2);
                string b1=Path.Combine(source2,"1.docx"),b2=Path.Combine(source2,"2.xlsx");File.WriteAllText(b1,"one");File.WriteAllText(b2,"two");
                using(var batch=new SortForm(desk,cfg,true)){
                    batch.ShowInTaskbar=false;batch.Location=new Point(-20000,-20000);batch.Opacity=0;batch.Show();Application.DoEvents();
                    batch.TestChangeSource(source2);Assert(Moves.SamePath(batch.TestSource,source2)&&batch.TestCount==2&&batch.TestSourceTooltip.Contains(source2)&&batch.TestHeaderLayout,"Source link change");
                    batch.TestSelectAll();Assert(batch.TestSelectedCount==2&&batch.TestIconVisible,"Ctrl+A multi selection and icon");
                    batch.TestDelete();Assert(batch.TestCount==2&&File.Exists(b1)&&File.Exists(b2),"Multi Delete cancellation");
                    batch.TestOpen();Assert(batch.TestOpenedCount==2,"Open dispatch all selected");
                    batch.TestClick(d1,Choice.Cancel);Assert(batch.TestCount==0&&File.Exists(Path.Combine(d1,"1.docx"))&&File.Exists(Path.Combine(d1,"2.xlsx")),"Batch move");
                    batch.TestUndo();Assert(batch.TestCount==2&&File.Exists(b1)&&File.Exists(b2),"Batch Undo");
                    batch.TestSelectIndices(0);Assert(batch.TestIconVisible,"Single file icon");
                    using(var bitmap=new Bitmap(batch.Width,batch.Height)){batch.DrawToBitmap(bitmap,new Rectangle(0,0,batch.Width,batch.Height));bitmap.Save(Path.Combine(root,"source-preview.png"),System.Drawing.Imaging.ImageFormat.Png);}
                    batch.TestSelectAll(); string first=Moves.Files(source2)[0],second=Moves.Files(source2)[1];string conflict=Path.Combine(d1,Path.GetFileName(second));File.WriteAllText(conflict,"existing");
                    batch.TestClick(d1,Choice.Cancel);Assert(batch.TestCount==1&&File.Exists(second)&&!File.Exists(first)&&File.ReadAllText(conflict)=="existing","Partial batch cancel preserves remaining files");
                    batch.TestUndo();Assert(batch.TestCount==2&&File.Exists(first)&&File.Exists(second),"Undo partial batch");
                    if(testRecycle){batch.TestSelectAll();batch.TestConfirmDelete(true);batch.TestDelete();Assert(batch.TestCount==0&&!File.Exists(first)&&!File.Exists(second),"Confirmed multi-file Recycle Bin: "+batch.TestStatus);}
                    batch.Close();
                }
                using(var reopened=new SortForm(desk,cfg,true)){Assert(Moves.SamePath(reopened.TestSource,source2),"Remember source");reopened.TestChangeSource(desk);}
                foreach(string language in L.Supported){L.Init(language);using(var preview=new SortForm(desk,cfg,true)){preview.ShowInTaskbar=false;preview.Location=new Point(-20000,-20000);preview.Opacity=0;preview.Size=preview.MinimumSize;preview.Show();Application.DoEvents();Assert(preview.TestMinLayout,"Minimum width fits for "+language);using(var bmp=new Bitmap(preview.Width,preview.Height)){preview.DrawToBitmap(bmp,new Rectangle(0,0,preview.Width,preview.Height));bmp.Save(Path.Combine(root,"lang-"+language+".png"),System.Drawing.Imaging.ImageFormat.Png);}preview.Close();}}L.Init("zh-TW");
                var ds=new Destinations(cfg);Assert(ds.Paths.Count==2,"Saved destinations loaded");ds.ReplaceList(ds.Paths.AsEnumerable().Reverse().ToArray());Assert(Moves.SamePath(new Destinations(cfg).Paths[0],d2),"Reorder persisted");
                string target=Path.Combine(d1,Path.GetFileName(c));File.WriteAllText(target,"existing");
                File.SetLastWriteTime(c,new DateTime(2026,12,28,10,12,34));
                File.SetLastWriteTime(target,new DateTime(2026,12,27,9,8,7));
                using(var dialog=new CollisionDialog(c,target)){
                    Assert(dialog.SourceDetails.Contains("2026/12/28 10:12:34")&&dialog.SourceDetails.Contains("1 B"),"Source metadata");
                    Assert(dialog.TargetDetails.Contains("2026/12/27 09:08:07")&&dialog.TargetDetails.Contains("8 B"),"Destination metadata");
                    dialog.ShowInTaskbar=false;dialog.StartPosition=FormStartPosition.Manual;dialog.Location=new Point(-20000,-20000);dialog.Opacity=0;dialog.Show();Application.DoEvents();
                    using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bitmap,new Rectangle(0,0,dialog.Width,dialog.Height));bitmap.Save(Path.Combine(root,"collision-preview.png"),System.Drawing.Imaging.ImageFormat.Png);}
                    dialog.Close();
                }
                Assert(Moves.Move(c,d1,Choice.Cancel)==null&&File.Exists(c)&&File.ReadAllText(target)=="existing","Collision cancel");
                File.WriteAllText(Path.Combine(d1,"C 檔案 (1).txt"),"existing1");
                var kept=Moves.Move(c,d1,Choice.KeepBoth);Assert(kept.Destination.EndsWith(" (2).txt")&&File.ReadAllText(target)=="existing"&&File.ReadAllText(kept.Destination)=="c","Keep both numbering");
                Moves.Undo(kept);Assert(File.Exists(c)&&!File.Exists(kept.Destination),"Undo keep both");
                var replaced=Moves.Move(c,d1,Choice.Replace);Assert(File.ReadAllText(target)=="c"&&File.ReadAllText(replaced.Backup)=="existing"&&!File.Exists(c),"Replace preserves original for undo");
                Moves.Undo(replaced);Assert(File.ReadAllText(target)=="existing"&&File.ReadAllText(c)=="c"&&!File.Exists(replaced.Backup),"Undo replace restores both");
                bool blocked=false;try{Moves.Move(c,desk,Choice.Replace);}catch(IOException){blocked=true;}Assert(blocked&&File.Exists(c),"Same folder blocked");
                var u=Moves.Move(c,d2,Choice.Cancel);File.WriteAllText(c,"new file");blocked=false;try{Moves.Undo(u);}catch(IOException){blocked=true;}Assert(blocked&&File.ReadAllText(c)=="new file"&&File.Exists(u.Destination),"Undo refuses to overwrite new source");
                if(testRecycle){string recycleTest=Path.Combine(desk,"quickfiling-recycle-selftest-"+Guid.NewGuid().ToString("N")+".txt");
                File.WriteAllText(recycleTest,"synthetic recycle test");
                Assert(Recycler.Recycle(recycleTest,IntPtr.Zero)&&!File.Exists(recycleTest),"Verified Shell returned Recycle Bin item");}
                File.WriteAllText(report,(testRecycle?"PASS: verified Windows Recycle Bin item; ":"PASS: Recycle test not repeated; ")+"name migration and destination settings preservation, modified-time descending, source and destination collision metadata, pasted path (spaces, Chinese, quotes), invalid path safeguards, file filters, initial empty buttons, Browse adds and moves, next-file selection, persistence, duplicate path, reorder, numeric hotkey and repeat guard, cancel/keep both/replace, Undo, overwrite safeguards, Unicode, nine language resources and layout renders, total count, adjustable source/destination split with responsive buttons, source change and persistence, Ctrl+A, batch move/Undo, partial cancellation, batch delete confirmation, Open dispatch, file icons, WinForms rendering.",Encoding.UTF8);return 0;
            }catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex,Encoding.UTF8);return 1;}
        }
    }
}