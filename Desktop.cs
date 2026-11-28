using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text;

namespace RelicInfo {
internal static class Desktop {
 [StructLayout(LayoutKind.Sequential)] struct R { public int L,T,Rt,B; }
 [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out R r);
 [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point p);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h,int id);
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 internal static void Dpi(){try{if(SetProcessDpiAwarenessContext(new IntPtr(-4)))return;}catch(EntryPointNotFoundException){} SetProcessDPIAware();}
 // All capture/bind requests are made by the UI thread. Never activate a window or open a process for writing.
 internal static string GameStatus="尚未检测前台窗口";
 static readonly string[] GameTitles={"Warframe","星际战甲","星際戰甲","戰甲神兵"};
 static readonly uint OwnPid=CurrentPid();
 static uint CurrentPid(){using(var p=Process.GetCurrentProcess())return (uint)p.Id;}
 sealed class Target {internal IntPtr H; internal uint Pid;internal string ProcessName,Title,ClassName;}
 static Target binding;
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder b,int n);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder b,int n);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out R r);
 [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
 delegate bool EnumProc(IntPtr h,IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,IntPtr l);
 [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
 [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h,uint flags,StringBuilder path,ref int length);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
 static string ImageName(uint pid){
  // PROCESS_QUERY_LIMITED_INFORMATION works when Process.MainModule is inaccessible.
  IntPtr p=OpenProcess(0x1000,false,pid);if(p==IntPtr.Zero)return "";
  try{var path=new StringBuilder(32768);int n=path.Capacity;return QueryFullProcessImageName(p,0,path,ref n)?System.IO.Path.GetFileNameWithoutExtension(path.ToString()):"";}finally{CloseHandle(p);}
 }
 static Target Inspect(IntPtr h){uint pid;if(h==IntPtr.Zero||GetWindowThreadProcessId(h,out pid)==0||pid==0)return null;
  var title=new StringBuilder(1024);var cls=new StringBuilder(256);GetWindowText(h,title,title.Capacity);GetClassName(h,cls,cls.Capacity);
  return new Target{H=h,Pid=pid,ProcessName=ImageName(pid),Title=title.ToString(),ClassName=cls.ToString()};}
 static bool Is(string value,params string[] choices){foreach(string c in choices)if(String.Equals(value,c,StringComparison.OrdinalIgnoreCase))return true;return false;}
 static bool GameProcess(string name){return Is(name,"Warframe.x64","Warframe");}
 static bool TitleMatch(string title){return Is(title,GameTitles);}
 static bool UnsafeTarget(Target t){string c=t.ClassName;
  return t.Pid==OwnPid||t.H==GetShellWindow()||c.Length==0||Is(c,"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","CabinetWClass","ExploreWClass","ConsoleWindowClass","CASCADIA_HOSTING_WINDOW_CLASS","MozillaWindowClass","ApplicationFrameWindow","Windows.UI.Core.CoreWindow","#32770","Notepad","Notepad++","rctrl_renwnd32","OpusApp","XLMAIN","PPTFrameClass")||c.StartsWith("Chrome_WidgetWin",StringComparison.OrdinalIgnoreCase)||Is(t.ProcessName,"explorer","chrome","msedge","firefox","brave","opera","vivaldi","iexplore","notepad","winword","excel","powerpnt","outlook","olk","devenv","code","windowsterminal","taskmgr","applicationframehost","searchhost","startmenuexperiencehost");}
 static string MatchMode(Target t){return Bound(t)?"手动绑定":GameProcess(t.ProcessName)?"游戏进程":t.ProcessName.Length==0&&TitleMatch(t.Title)?"进程不可读，精确标题匹配":null;}
 static bool Bound(Target t){var b=binding;return b!=null&&t.H==b.H&&t.Pid==b.Pid&&t.ClassName==b.ClassName&&t.Title==b.Title&&Is(t.ProcessName,b.ProcessName);}
 static string Clean(string text){var s=new StringBuilder();foreach(char c in text){if(s.Length>=80)break;if(!Char.IsControl(c)&&Char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format)s.Append(c);}return s.ToString();}
 static string Identity(Target t,bool showTitle){return (showTitle?"窗口「"+Clean(t.Title)+"」 · ":"")+"进程 "+(t.ProcessName.Length==0?"不可读":Clean(t.ProcessName))+" · PID "+t.Pid+" · HWND 0x"+t.H.ToInt64().ToString("X");}
 static bool Fail(string reason){GameStatus=reason;return false;}
 static bool SameForeground(Target t){uint id;return GetForegroundWindow()==t.H&&GetWindowThreadProcessId(t.H,out id)!=0&&id==t.Pid;}
 static bool ClientBounds(IntPtr h,out Rectangle area){R r;Point pt=Point.Empty;area=Rectangle.Empty;if(!GetClientRect(h,out r)||!ClientToScreen(h,ref pt))return false;area=new Rectangle(pt,new Size(r.Rt-r.L,r.B-r.T));return true;}
 static bool CoveredByDisplays(Rectangle area){using(var rest=new Region(area)){foreach(var display in Screen.AllScreens)rest.Exclude(display.Bounds);using(var matrix=new System.Drawing.Drawing2D.Matrix())return rest.GetRegionScans(matrix).Length==0;}}
 static bool Uncovered(IntPtr target,Rectangle area,out string why){bool reached=false;string blocker=null;
  // Top-level Z order, including non-activating/tool windows. Do not read occluder titles.
  EnumWindows(delegate(IntPtr h,IntPtr unused){if(h==target){reached=true;return false;}if(!IsWindowVisible(h)||IsIconic(h))return true;
   R r;if(!GetWindowRect(h,out r)){blocker="无法核实上层窗口位置";return false;}if(!area.IntersectsWith(Rectangle.FromLTRB(r.L,r.T,r.Rt,r.B)))return true;
   int cloak;if(DwmGetWindowAttribute(h,14,out cloak,4)==0&&cloak!=0)return true;
   blocker="客户区被其他可见窗口遮挡";return false;},IntPtr.Zero);
  why=blocker??(reached?"":"无法核实前台窗口层级");return reached;
 }
 static bool Validate(Target t,out Rectangle bounds,string mode){bounds=Rectangle.Empty;string identity=Identity(t,true);Rectangle area;
  if((GetWindowLong(t.H,-20)&(0x80000|0x20))!=0)return Fail(identity+"：透明或分层窗口可能露出其他内容，不采集");
  if(IsIconic(t.H)||!IsWindowVisible(t.H))return Fail(identity+"：窗口不可见或已最小化");
  if(!ClientBounds(t.H,out area))return Fail(identity+"：无法读取客户区位置/尺寸");
  string info=identity+" · "+area.Width+"×"+area.Height;
  if(area.Width<320||area.Height<200)return Fail(info+"：客户区过小（至少 320×200）");
  if(!CoveredByDisplays(area))return Fail(info+"：客户区部分不在显示器内");
  string why;if(!Uncovered(t.H,area,out why))return Fail(info+"："+why);
  if(!SameForeground(t))return Fail("前台窗口已切换，已取消");bounds=area;GameStatus=mode+" · "+info;return true;
 }
 static bool BackgroundGame(IntPtr fg){var b=binding;uint pid;if(b!=null&&b.H!=fg&&GetWindowThreadProcessId(b.H,out pid)!=0&&b.Pid==pid)return true;
  foreach(var title in GameTitles){var h=FindWindow(null,title);if(h==IntPtr.Zero||h==fg)continue;var t=Inspect(h);if(t!=null&&!UnsafeTarget(t)&&(GameProcess(t.ProcessName)||(t.ProcessName.Length==0&&TitleMatch(t.Title))))return true;}return false;}
 internal static void ClearBinding(){binding=null;GameStatus="未绑定窗口";}
 internal static bool BindForeground(out string message){binding=null;var t=Inspect(GetForegroundWindow());Rectangle area;
  if(t==null)Fail("没有可绑定的前台窗口");else if(UnsafeTarget(t)||(GetWindowLong(t.H,-20)&0x80)!=0||t.Title.Trim().Length==0||t.Title.Length>=1023)Fail("不绑定此类前台窗口 · "+Identity(t,false));
  else if(Validate(t,out area,"手动绑定")){binding=t;message=GameStatus;return true;}message=GameStatus;return false;}
 internal static bool Game(out IntPtr h,out Rectangle bounds){h=IntPtr.Zero;bounds=Rectangle.Empty;var t=Inspect(GetForegroundWindow());if(t==null)return Fail("没有可识别的前台窗口");
  string mode=MatchMode(t);
  if(mode==null||UnsafeTarget(t))return Fail((BackgroundGame(t.H)?"游戏在后台，不采集":"前台不是已识别游戏，不采集")+" · "+Identity(t,false));
  if(!Validate(t,out bounds,mode))return false;h=t.H;return true;
 }
 // Position-only check for updating an already visible HUD. Never authorizes capture.
 internal static bool DisplayArea(IntPtr expected,out Rectangle area){area=Rectangle.Empty;var t=Inspect(GetForegroundWindow());Rectangle now;
  if(t==null||t.H!=expected||UnsafeTarget(t)||MatchMode(t)==null||!IsWindowVisible(t.H)||IsIconic(t.H)||!ClientBounds(t.H,out now)||now.Width<320||now.Height<200||!CoveredByDisplays(now)||!SameForeground(t))return false;
  area=now;return true;
 }
 static void Guard(IntPtr expected,Rectangle area){IntPtr actual;Rectangle now;if(!Game(out actual,out now))throw new InvalidOperationException(GameStatus);if(expected!=actual||area!=now){Fail("窗口或客户区已变化，已丢弃本帧");throw new InvalidOperationException(GameStatus);}}
 internal static Bitmap Capture(IntPtr expected,Rectangle r){Guard(expected,r);var b=new Bitmap(r.Width,r.Height);try{using(var g=Graphics.FromImage(b))g.CopyFromScreen(r.Location,Point.Empty,r.Size,CopyPixelOperation.SourceCopy);Guard(expected,r);return b;}catch{b.Dispose();throw;}}
 internal static Bitmap Capture(Rectangle r){return Capture(GetForegroundWindow(),r);}
}
internal sealed class Hud:Form {
 static readonly HudCard Missing=new HudCard(null,null);
 static readonly TextFormatFlags Flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.PreserveGraphicsClipping;
 Rectangle[] cells=new Rectangle[0]; HudCard[] data=new HudCard[0];
 Color foreground,accent; int alpha=255;
 [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
 public Hud(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;}
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x20|0x80|0x80000;return p;}}
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SetLayeredWindowAttributes(Handle,0,(byte)alpha,2);}
 protected override void WndProc(ref Message m){if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}base.WndProc(ref m);}
 // UI thread. area = game client in screen coordinates, or display WorkingArea for preview.
 public void PaintCards(Rectangle area,HudCard[] cards,OverlayOptions options){
  if(options==null)options=new OverlayOptions();
  var next=HudGeometry.Place(area,cards==null?0:cards.Length,options.OffsetX,options.OffsetY);
  if(next.Length==0){Hide();return;}
  var bounds=Rectangle.Union(next[0],next[next.Length-1]);
  var shape=new Region();shape.MakeEmpty();
  for(int i=0;i<next.Length;i++){next[i].Offset(-bounds.X,-bounds.Y);shape.Union(next[i]);}
  cells=next;data=(HudCard[])cards.Clone();foreground=options.Foreground;accent=options.Accent;BackColor=options.Background;
  alpha=(int)Math.Round(Math.Max(1,Math.Min(100,options.OpacityPercent))*2.55);
  Bounds=bounds;Region=shape; // WinForms owns the assigned Region and disposes its predecessor.
  SetLayeredWindowAttributes(Handle,0,(byte)alpha,2);
  if(!Visible)Show();Invalidate();
 }
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(cells.Length==0)return;
  float scale=cells[0].Height/58f;
  using(var nameFont=new Font("Microsoft YaHei UI",Math.Max(8,15*scale),FontStyle.Regular,GraphicsUnit.Pixel))
  using(var priceFont=new Font("Microsoft YaHei UI",Math.Max(8,18*scale),FontStyle.Bold,GraphicsUnit.Pixel))
  using(var brush=new SolidBrush(accent)){
   for(int i=0;i<cells.Length;i++){
    Rectangle box=cells[i];HudCard card=data[i]??Missing;
    int pad=Math.Max(2,(int)Math.Round(8*scale)),stripe=Math.Max(1,(int)Math.Round(3*scale));
    e.Graphics.FillRectangle(brush,box.X,box.Y,stripe,box.Height);
    int width=box.Width-2*pad;if(width<=0)continue;
    var name=new Rectangle(box.X+pad,box.Y,width,box.Height/2);
    var price=new Rectangle(name.X,name.Bottom,width,box.Bottom-name.Bottom);
    TextRenderer.DrawText(e.Graphics,(i+1).ToString("00")+"  "+card.Name,nameFont,name,foreground,Flags);
    TextRenderer.DrawText(e.Graphics,card.Quote,priceFont,price,accent,Flags);
   }
  }
 }
}
}