using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace QuickFiling {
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
                return e!=".lnk" && e!=".url" && e!=".website" && e!=".appref-ms" && e!=".scf";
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
            throw new IOException("找不到可用的同名檔案名稱。");
        }
        public static MoveRecord Move(string source,string folder,Choice choice) {
            if(!Eligible(source)) throw new IOException("桌面檔案已不存在、無法讀取或不再是一般檔案。");
            if(!Directory.Exists(folder)) throw new DirectoryNotFoundException("目的地資料夾已不存在。");
            string target=Path.Combine(folder,Path.GetFileName(source));
            if(SamePath(source,target)) throw new IOException("目的地不能是原桌面資料夾。");
            string backup=null;
            if(Exists(target)) {
                if(choice==Choice.Cancel) return null;
                if(choice==Choice.KeepBoth) target=UniqueName(target);
                else {
                    if(!File.Exists(target) || Directory.Exists(target) || (File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("不能取代資料夾或連結；請選擇保留兩個。");
                    backup=Path.Combine(folder,".quickfiling-undo-"+Guid.NewGuid().ToString("N")+".tmp");
                    File.Move(target,backup);
                }
            }
            long len=new FileInfo(source).Length;
            try {
                File.Move(source,target);
                if(File.Exists(source)||!File.Exists(target)||new FileInfo(target).Length!=len)
                    throw new IOException("移動後核對未通過，請先檢查原檔與目的地。");
                return new MoveRecord(source,target,backup);
            } catch(Exception ex) {
                if(backup!=null && File.Exists(backup)) {
                    if(!Exists(target)) {
                        try { File.Move(backup,target); backup=null; }
                        catch { }
                    }
                }
                throw new IOException(ex.Message+(backup!=null?"\n原有同名檔案的備份仍在：\n"+backup:""),ex);
            }
        }
        public static void Undo(MoveRecord r) {
            if(r==null) return;
            if(Exists(r.Source)) throw new IOException("桌面已存在同名檔案；不覆蓋，請先處理再復原。");
            if(!File.Exists(r.Destination)) throw new IOException("目的地檔案已不在原位置。");
            var info=new FileInfo(r.Destination);
            if(info.Length!=r.Length || info.LastWriteTimeUtc!=r.WriteTime)
                throw new IOException("目的地檔案已變更，為避免搬錯，不自動復原。");
            if(r.Backup!=null && !File.Exists(r.Backup)) throw new IOException("取代前的備份已不存在，不能完整復原。");
            File.Move(r.Destination,r.Source);
            if(File.Exists(r.Destination)||!File.Exists(r.Source)) throw new IOException("復原後核對未通過，請檢查兩處檔案。");
            if(r.Backup!=null) {
                try { File.Move(r.Backup,r.Destination); }
                catch(Exception ex) {
                    try { if(!Exists(r.Destination) && File.Exists(r.Source)) File.Move(r.Source,r.Destination); }
                    catch { }
                    throw new IOException("原有同名檔案的備份未能復原：\n"+r.Backup+"\n"+ex.Message,ex);
                }
            }
        }
        // The user already explicitly selected Replace. Keep its old file until the
        // next successful move/exit so Undo can restore both. Prefer recycling;
        // if it fails, never silently discard the backup.
        public static string FinalizeUndo(MoveRecord r) {
            if(r==null || r.Backup==null || !File.Exists(r.Backup)) return null;
            try {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(r.Backup,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
                if(!File.Exists(r.Backup)) return null;
            } catch { }
            return "取代前的備份保留於："+r.Backup;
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
        public static bool Recycle(string source,IntPtr owner) {
            if(!Moves.Eligible(source))throw new IOException("只能移動目前選取的一般檔案至資源回收筒。");
            if(new DriveInfo(Path.GetPathRoot(source)).DriveType!=DriveType.Fixed)throw new IOException("僅支援本機固定磁碟的資源回收筒。");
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
                if(File.Exists(source))throw new IOException("Windows 未能確認資源回收筒操作，檔案仍保留。");
                throw new IOException("Windows 未回傳資源回收筒項目的確認，請先檢查資源回收筒。");
            }finally{
                if(raw!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(raw);
                if(sinkPtr!=IntPtr.Zero)System.Runtime.InteropServices.Marshal.Release(sinkPtr);
                if(item!=IntPtr.Zero)System.Runtime.InteropServices.Marshal.Release(item);
                GC.KeepAlive(sink);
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
                if(File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
    }
    sealed class CollisionDialog : Form {
        public Choice Selected=Choice.Cancel;
        readonly ToolTip tips=new ToolTip();
        public readonly string SourceDetails, TargetDetails;
        public CollisionDialog(string src,string target) {
            Text="同名檔案";StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;ClientSize=new Size(764,340);Font=new Font("Microsoft JhengHei",10);BackColor=Color.FromArgb(250,248,241);
            var heading=new Label{Text="目的地已有同名檔案",Font=new Font("Microsoft JhengHei",15,FontStyle.Bold),Location=new Point(18,15),Size=new Size(728,31)};
            var desc=new Label{Text=Path.GetFileName(src),Font=new Font(Font,FontStyle.Bold),Location=new Point(18,49),Size=new Size(728,28),AutoEllipsis=true};
            SourceDetails=Describe(src);TargetDetails=Describe(target);
            Card("來源檔案（桌面）",src,SourceDetails,18,84);
            Card("目的地（原有檔案）",target,TargetDetails,390,84);
            var flow=new FlowLayoutPanel{Location=new Point(18,280),Size=new Size(728,52),FlowDirection=FlowDirection.LeftToRight};
            var replace=Make(flow,"取代",Choice.Replace);Make(flow,"保留兩個",Choice.KeepBoth);var cancel=Make(flow,"取消",Choice.Cancel);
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
                if(Directory.Exists(path))return "最後修改："+Directory.GetLastWriteTime(path).ToString("yyyy/MM/dd HH:mm:ss")+"\n檔案大小：不適用（資料夾）";
                var f=new FileInfo(path);if(!f.Exists)return "最後修改：無法取得\n檔案大小：無法取得";
                return "最後修改："+f.LastWriteTime.ToString("yyyy/MM/dd HH:mm:ss")+"\n檔案大小："+Human(f.Length)+(f.Length>=1024?"（"+f.Length.ToString("N0")+" bytes）":"");
            }catch{return "最後修改：無法取得\n檔案大小：無法取得";}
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
        public PathDialog(bool hasFile) {
            Text="選擇目的地資料夾"; StartPosition=FormStartPosition.CenterParent; FormBorderStyle=FormBorderStyle.FixedDialog;
            ClientSize=new Size(710,190); Font=new Font("Microsoft JhengHei",10F); MaximizeBox=false; MinimizeBox=false; ShowInTaskbar=false;
            var title=new Label { Text=hasFile?"貼上資料夾完整路徑，確定後立即移動目前檔案並記住按鈕。":"貼上資料夾完整路徑，確定後記住目的地按鈕。", Location=new Point(16,15), Size=new Size(675,32) };
            var label=new Label { Text="完整路徑", Location=new Point(16,53), AutoSize=true };
            pathBox.Location=new Point(16,76); pathBox.Size=new Size(560,28); pathBox.Font=new Font("Microsoft JhengHei",11F);
            var browse=new Button { Text="瀏覽...", Location=new Point(586,74), Size=new Size(106,32) };
            browse.Click+=delegate {
                using(var d=new FolderBrowserDialog()){
                    d.Description="選擇目的地資料夾"; d.ShowNewFolderButton=true;
                    string current; if(TryPath(pathBox.Text,out current))d.SelectedPath=current;
                    if(d.ShowDialog(this)==DialogResult.OK){pathBox.Text=d.SelectedPath;error.Text="";}
                }
            };
            error.Location=new Point(16,111); error.Size=new Size(680,25); error.ForeColor=Color.Firebrick;
            var ok=new Button { Text=hasFile?"選擇並移動":"確定", Location=new Point(457,145), Size=new Size(125,32), BackColor=Color.FromArgb(255,220,102), FlatStyle=FlatStyle.Flat };
            ok.Click+=delegate { string p;if(TryPath(pathBox.Text,out p)){SelectedPath=p;DialogResult=DialogResult.OK;Close();}else{error.Text="請輸入存在的完整資料夾路徑，不可為檔案或相對路徑。";pathBox.Focus();} };
            var cancel=new Button { Text="取消", Location=new Point(587,145), Size=new Size(105,32), DialogResult=DialogResult.Cancel };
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
            Text="管理常用目的地";StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(700,350);MinimizeBox=false;MaximizeBox=false;
            Font=new Font("Microsoft JhengHei",10);
            list.Location=new Point(12,12);list.Size=new Size(675,245);list.HorizontalScrollbar=true;
            list.Items.AddRange(paths.Cast<object>().ToArray());Controls.Add(list);
            var bar=new FlowLayoutPanel{Location=new Point(12,272),Size=new Size(680,45)};
            Add(bar,"往上",delegate{Shift(-1);});Add(bar,"往下",delegate{Shift(1);});
            Add(bar,"移除按鈕",delegate{int i=list.SelectedIndex;if(i>=0){list.Items.RemoveAt(i);if(list.Items.Count>0)list.SelectedIndex=Math.Min(i,list.Items.Count-1);}});
            Add(bar,"儲存",delegate{Result=list.Items.Cast<string>().ToList();DialogResult=DialogResult.OK;Close();});
            var cancel=Add(bar,"取消",delegate{DialogResult=DialogResult.Cancel;Close();});CancelButton=cancel;Controls.Add(bar);
        }
        Button Add(FlowLayoutPanel bar,string t,EventHandler h){var b=new Button{Text=t,Width=120,Height=34};b.Click+=h;bar.Controls.Add(b);return b;}
        void Shift(int d){int i=list.SelectedIndex,j=i+d;if(i<0||j<0||j>=list.Items.Count)return;object o=list.Items[i];list.Items.RemoveAt(i);list.Items.Insert(j,o);list.SelectedIndex=j;}
    }
    sealed class SortForm : Form {
        readonly string desktop; readonly Destinations destinations;
        readonly ListView files=new ListView(); readonly FlowLayoutPanel targetButtons=new FlowLayoutPanel();
        readonly Label selectedName=new Label(),selectedInfo=new Label(),counter=new Label(),status=new Label(),empty=new Label();
        readonly Button open,delete,skip,undo,browse,manage,refresh;
        readonly ToolTip tips=new ToolTip();
        readonly Color ink=Color.FromArgb(43,43,47),yellow=Color.FromArgb(255,220,102),paper=Color.FromArgb(250,248,241);
        MoveRecord last; bool moving, testMode;
        public SortForm(string desktop,string config,bool testMode) {
            this.desktop=desktop;this.testMode=testMode;destinations=new Destinations(config);
            Text="QuickFiling";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);Font=new Font("Microsoft JhengHei",10F);
            BackColor=paper;ForeColor=ink;StartPosition=FormStartPosition.CenterScreen;Size=new Size(1000,670);
            MinimumSize=new Size(780,510);AutoScaleMode=AutoScaleMode.Dpi;
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=3,BackColor=paper};
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,62));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
            Controls.Add(root);
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
            var title=new Label{Text="QuickFiling  ｜  桌面檔案快速分流",Dock=DockStyle.Fill,Font=new Font("Microsoft JhengHei",18,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
            counter.Dock=DockStyle.Fill;counter.TextAlign=ContentAlignment.MiddleRight;counter.Font=new Font(Font,FontStyle.Bold);
            header.Controls.Add(title,0,0);header.Controls.Add(counter,1,0);root.Controls.Add(header,0,0);
            var main=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,44));main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,56));
            var left=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=new Padding(0,0,12,0)};
            left.RowStyles.Add(new RowStyle(SizeType.Absolute,32));left.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var listTitle=new Label{Text="桌面檔案",Dock=DockStyle.Fill,Font=new Font(Font,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft};
            left.Controls.Add(listTitle,0,0);
            files.Dock=DockStyle.Fill;files.View=View.Details;files.FullRowSelect=true;files.HideSelection=false;files.MultiSelect=false;files.GridLines=false;
            files.Columns.Add("檔名",260);files.Columns.Add("大小",86);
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
            left.Controls.Add(files,0,1);main.Controls.Add(left,0,0);
            var right=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Margin=new Padding(0)};
            right.RowStyles.Add(new RowStyle(SizeType.Absolute,92));right.RowStyles.Add(new RowStyle(SizeType.Absolute,55));right.RowStyles.Add(new RowStyle(SizeType.Absolute,49));right.RowStyles.Add(new RowStyle(SizeType.Percent,100));right.RowStyles.Add(new RowStyle(SizeType.Absolute,53));
            selectedName.Dock=DockStyle.Fill;selectedName.TextAlign=ContentAlignment.MiddleLeft;selectedName.Font=new Font("Microsoft JhengHei",15,FontStyle.Bold);selectedName.BackColor=Color.White;selectedName.Padding=new Padding(12,0,8,0);selectedName.AutoEllipsis=true;
            selectedInfo.Dock=DockStyle.Fill;selectedInfo.Padding=new Padding(12,0,8,0);selectedInfo.TextAlign=ContentAlignment.MiddleLeft;selectedInfo.BackColor=Color.White;
            right.Controls.Add(selectedName,0,0);right.Controls.Add(selectedInfo,0,1);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0,4,0,0)};
            open=Btn("Open",83,false);open.Click+=delegate{OpenSelected();};actions.Controls.Add(open);
            delete=Btn("Delete",83,false);delete.BackColor=Color.FromArgb(253,226,219);delete.Click+=delegate{DeleteSelected();};tips.SetToolTip(delete,"移到 Windows 資源回收筒");actions.Controls.Add(delete);
            skip=Btn("Skip",83,false);skip.Click+=delegate{Skip();};actions.Controls.Add(skip);
            undo=Btn("Undo",83,false);undo.Click+=delegate{Undo();};actions.Controls.Add(undo);
            right.Controls.Add(actions,0,2);
            targetButtons.Dock=DockStyle.Fill;targetButtons.AutoScroll=true;targetButtons.WrapContents=true;targetButtons.Margin=new Padding(0,7,0,4);
            empty.Text="還沒有常用目的地。\n按 Browse... 選資料夾，會直接移動目前檔案，並新增按鈕。";empty.Size=new Size(440,66);empty.ForeColor=Color.DimGray;
            right.Controls.Add(targetButtons,0,3);
            var tools=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,4,0,0)};
            browse=Btn("Browse...",122,true);browse.Click+=delegate{Browse();};tools.Controls.Add(browse);
            manage=Btn("管理按鈕",108,false);manage.Click+=delegate{Manage();};tools.Controls.Add(manage);
            refresh=Btn("重新整理",108,false);refresh.Click+=delegate{LoadFiles(SelectedPath);SetStatus("已重新掃描桌面。");};tools.Controls.Add(refresh);
            right.Controls.Add(tools,0,4);main.Controls.Add(right,1,0);root.Controls.Add(main,0,1);
            status.Dock=DockStyle.Fill;status.TextAlign=ContentAlignment.MiddleLeft;status.AutoEllipsis=true;status.Text="目的地按鈕或 1–9：移動選取檔案。";
            root.Controls.Add(status,0,2);
            LoadFiles(null);RenderDestinations();UpdateSelected();
            FormClosing+=delegate{string warning=Moves.FinalizeUndo(last);if(warning!=null&&!testMode)MessageBox.Show(this,warning,"備份保留");};
        }
        Button Btn(string text,int width,bool accent) {
            var b=new Button{Text=text,Width=width,Height=36,FlatStyle=FlatStyle.Flat,BackColor=accent?yellow:Color.White,ForeColor=ink,Margin=new Padding(0,4,8,4)};
            b.FlatAppearance.BorderColor=Color.FromArgb(199,191,167);return b;
        }
        string SelectedPath { get { return files.SelectedItems.Count==1 ? (string)files.SelectedItems[0].Tag : null; } }
        string SizeText(long b){if(b<1024)return b+" B";if(b<1048576)return (b/1024.0).ToString("0.0")+" KB";if(b<1073741824)return (b/1048576.0).ToString("0.0")+" MB";return (b/1073741824.0).ToString("0.0")+" GB";}
        void LoadFiles(string selected) {
            files.BeginUpdate();try {
                files.Items.Clear();foreach(var p in Moves.Files(desktop)) {
                    try {var info=new FileInfo(p);var i=new ListViewItem(info.Name);i.SubItems.Add(SizeText(info.Length));i.Tag=p;files.Items.Add(i);}catch{}
                }
                int index=0;if(selected!=null){for(int i=0;i<files.Items.Count;i++)if(Moves.SamePath((string)files.Items[i].Tag,selected)){index=i;break;}}
                SelectIndex(index);
            } finally {files.EndUpdate();}UpdateSelected();
        }
        void SelectIndex(int i){if(files.Items.Count==0)return;foreach(ListViewItem x in files.SelectedItems.Cast<ListViewItem>().ToArray())x.Selected=false;var next=files.Items[Math.Max(0,Math.Min(i,files.Items.Count-1))];next.Selected=true;next.Focused=true;next.EnsureVisible();}
        void UpdateSelected() {
            string p=SelectedPath;bool has=p!=null;
            files.Invalidate();counter.Text=has?(files.SelectedIndices[0]+1)+" / "+files.Items.Count+"  ｜  剩餘 "+files.Items.Count:"剩餘 "+files.Items.Count;
            if(has){try{var i=new FileInfo(p);selectedName.Text=i.Name;tips.SetToolTip(selectedName,p);selectedInfo.Text=(String.IsNullOrEmpty(i.Extension)?"無副檔名":i.Extension)+"  ｜  "+SizeText(i.Length)+"\n修改："+i.LastWriteTime.ToString("yyyy/MM/dd HH:mm");}catch{selectedName.Text=Path.GetFileName(p);selectedInfo.Text="檔案資訊暫時無法讀取。";}}
            else{selectedName.Text="沒有選取檔案";selectedInfo.Text="桌面沒有符合條件的檔案，或請重新整理。";}
            if(open!=null){open.Enabled=has&&!moving;delete.Enabled=has&&!moving;skip.Enabled=has&&!moving;undo.Enabled=last!=null&&!moving;}
            if(browse!=null)browse.Enabled=!moving; if(manage!=null)manage.Enabled=destinations.Paths.Count>0&&!moving;
            foreach(Control b in targetButtons.Controls)if(b is Button)b.Enabled=has&&!moving;
        }
        void RenderDestinations() {
            targetButtons.SuspendLayout();
            foreach(Control c in targetButtons.Controls.Cast<Control>().ToArray()){targetButtons.Controls.Remove(c);if(c!=empty)c.Dispose();}
            if(destinations.Paths.Count==0)targetButtons.Controls.Add(empty);
            for(int i=0;i<destinations.Paths.Count;i++){
                string path=destinations.Paths[i];string name=Path.GetFileName(path.TrimEnd('\\','/'));if(String.IsNullOrEmpty(name))name=path;
                var b=Btn((i<9?(i+1)+"  ·  ":"")+name,208,true);b.Height=54;b.AutoEllipsis=true;b.TextAlign=ContentAlignment.MiddleLeft;b.Padding=new Padding(8,0,0,0);
                tips.SetToolTip(b,path);b.Click+=delegate{MoveSelected(path,null);};targetButtons.Controls.Add(b);
            }
            targetButtons.ResumeLayout();UpdateSelected();
        }
        void SetStatus(string s){status.Text=s;tips.SetToolTip(status,s);}
        void Fail(string msg){SetStatus(msg);if(!testMode)MessageBox.Show(this,msg,"QuickFiling",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        void OpenSelected() {
            var p=SelectedPath;if(p==null)return;
            try{
                if(!Moves.Eligible(p))throw new IOException("檔案已不存在或無法讀取。");
                string ext=Path.GetExtension(p).ToLowerInvariant();
                string[] runnable={".exe",".com",".msi",".bat",".cmd",".ps1",".vbs",".js",".jse",".wsf",".hta",".scr",".reg",".dll"};
                if(runnable.Contains(ext) && MessageBox.Show(this,"這是可能執行程式或變更系統的檔案，確定要開啟？\n"+p,"開啟檔案",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
                Process.Start(new ProcessStartInfo(p){UseShellExecute=true});
            }catch(Exception ex){Fail("無法開啟："+ex.Message);}
        }
        void Skip(){if(files.SelectedIndices.Count==0)return;SelectIndex((files.SelectedIndices[0]+1)%files.Items.Count);SetStatus("已略過，檔案仍留在桌面。");}
        void Browse() {
            using(var d=new PathDialog(SelectedPath!=null)){if(d.ShowDialog(this)==DialogResult.OK)AddAndMove(d.SelectedPath,null);}
        }
        void AddAndMove(string folder,Choice? decision) {
            try{
                if(Moves.SamePath(folder,desktop))throw new IOException("不能選原桌面資料夾為目的地。");
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException("目的地資料夾不存在。");
                destinations.Add(folder);RenderDestinations();
                if(SelectedPath!=null)MoveSelected(folder,decision);else SetStatus("已記住目的地："+folder);
            }catch(Exception ex){Fail(ex.Message);}
        }
        void Manage() {using(var d=new ManageDialog(destinations.Paths)){if(d.ShowDialog(this)==DialogResult.OK){try{destinations.ReplaceList(d.Result);RenderDestinations();}catch(Exception ex){Fail(ex.Message);}}}}
        void MoveSelected(string folder,Choice? decision) {
            string src=SelectedPath;if(src==null||moving)return;
            int index=files.SelectedIndices[0];moving=true;UpdateSelected();
            try {
                if(Moves.SamePath(folder,desktop))throw new IOException("目的地不能是原桌面資料夾。");
                string target=Path.Combine(folder,Path.GetFileName(src));Choice c=decision??Choice.Cancel;
                if((File.Exists(target)||Directory.Exists(target))&&!decision.HasValue){using(var dialog=new CollisionDialog(src,target)){dialog.ShowDialog(this);c=dialog.Selected;}}
                var r=Moves.Move(src,folder,c);if(r==null){SetStatus("已取消移動。");return;}
                string prior=Moves.FinalizeUndo(last);last=r;
                files.Items.RemoveAt(index);SelectIndex(index);
                SetStatus("已移動："+Path.GetFileName(r.Destination)+"  →  "+folder);
                if(prior!=null)Fail(prior);
            }catch(Exception ex){Fail("移動未完成："+ex.Message);}
            finally{moving=false;UpdateSelected();}
        }
        void DeleteSelected(){
            string src=SelectedPath;if(src==null||moving)return;
            int index=files.SelectedIndices[0];moving=true;UpdateSelected();
            try {
                if(!Recycler.Recycle(src,Handle)){SetStatus("已取消 Delete，原檔保留。");return;}
                string prior=Moves.FinalizeUndo(last);last=null;
                files.Items.RemoveAt(index);SelectIndex(index);SetStatus("已移到資源回收筒："+Path.GetFileName(src)+"；可從資源回收筒還原。");
                if(prior!=null)Fail(prior);
            }catch(Exception ex){Fail("Delete 未完成："+ex.Message);}
            finally{moving=false;UpdateSelected();}
        }

        void Undo() {
            if(last==null||moving)return;
            try{string src=last.Source;Moves.Undo(last);last=null;LoadFiles(src);SetStatus("已復原："+Path.GetFileName(src));}
            catch(Exception ex){Fail("無法復原："+ex.Message);}finally{UpdateSelected();}
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            int index=-1;if((keyData&Keys.Modifiers)==Keys.None){Keys k=keyData&Keys.KeyCode;if(k>=Keys.D1&&k<=Keys.D9)index=(int)k-(int)Keys.D1;else if(k>=Keys.NumPad1&&k<=Keys.NumPad9)index=(int)k-(int)Keys.NumPad1;}
            if(index>=0&&index<destinations.Paths.Count){if((msg.LParam.ToInt64()&(1L<<30))==0)MoveSelected(destinations.Paths[index],null);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override bool ShowWithoutActivation { get { return testMode; } }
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
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==2&&(args[0]=="--self-test"||args[0]=="--self-test-no-recycle"))return Test(args[1],args[0]=="--self-test");
            bool first;using(var mutex=new System.Threading.Mutex(true,@"Local\DottySort.Window.v1",out first)){
                if(!first){MessageBox.Show("QuickFiling 已開啟。","QuickFiling");return 0;}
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
                    Assert(f.TestCount==3&&Moves.SamePath(f.TestSelected,a)&&f.TestDestCount==0,"Initial list");
                    f.TestBrowse(chosen);Assert(f.TestCount==2&&Moves.SamePath(f.TestSelected,b)&&f.TestDestCount==1&&File.Exists(Path.Combine(d1,Path.GetFileName(a)))&&!File.Exists(a),"Browse adds and moves, next");
                    Assert(new Destinations(cfg).Paths.Count==1,"Persistence");
                    f.TestBrowse(d1);Assert(f.TestCount==1&&Moves.SamePath(f.TestSelected,c)&&f.TestDestCount==1,"Existing destination not duplicated");
                    f.TestUndo();Assert(f.TestCount==2&&File.Exists(b)&&Moves.SamePath(f.TestSelected,b),"Undo and selection");
                    f.TestBrowse(d2);Assert(f.TestDestCount==2&&File.Exists(Path.Combine(d2,Path.GetFileName(b)))&&Moves.SamePath(f.TestSelected,c),"New destination added");
                    Assert(f.TestHotkey(2,true)&&f.TestCount==1,"Repeated hotkey ignored"); Assert(f.TestHotkey(2,false)&&f.TestCount==0&&File.Exists(Path.Combine(d2,Path.GetFileName(c))),"Numeric hotkey moves"); f.TestUndo(); Assert(f.TestCount==1&&Moves.SamePath(f.TestSelected,c),"Undo hotkey move"); using(var bitmap=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(bitmap,new Rectangle(0,0,f.Width,f.Height));bitmap.Save(Path.Combine(root,"preview.png"),System.Drawing.Imaging.ImageFormat.Png);}
                    f.Close();
                }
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
                File.WriteAllText(report,(testRecycle?"PASS: verified Windows Recycle Bin item; ":"PASS: Recycle test not repeated; ")+"name migration and destination settings preservation, modified-time descending, source and destination collision metadata, pasted path (spaces, Chinese, quotes), invalid path safeguards, file filters, initial empty buttons, Browse adds and moves, next-file selection, persistence, duplicate path, reorder, numeric hotkey and repeat guard, cancel/keep both/replace, Undo, overwrite safeguards, Unicode, WinForms rendering.",Encoding.UTF8);return 0;
            }catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex,Encoding.UTF8);return 1;}
        }
    }
}
