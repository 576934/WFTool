using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace RelicInfo {
public sealed class OverlayOptions {
    public int OffsetX, OffsetY;
    public Color Background = Color.FromArgb(17,28,35), Foreground = Color.White, Accent = Color.FromArgb(113,227,200);
    public int OpacityPercent = 94;
    public string LoadNotice { get; internal set; }
    public OverlayOptions Clone() { return (OverlayOptions)MemberwiseClone(); }
    public Point ScaledOffset(Size gameClient) {
        double scale = Math.Max(0, gameClient.Height) / 1080.0;
        return new Point((int)Math.Round(OffsetX * scale, MidpointRounding.AwayFromZero), (int)Math.Round(OffsetY * scale, MidpointRounding.AwayFromZero));
    }
}

public sealed class SettingsPanel : UserControl {
    const int MaxX = 960, MaxY = 1080, MinOpacity = 75;
    readonly NumericUpDown x = Number(-MaxX, MaxX), y = Number(-MaxY, MaxY), opacity = Number(MinOpacity, 100);
    readonly Button[] swatches = new Button[3];
    readonly string[] names = { "背景", "正文", "标题" };
    readonly Canvas canvas = new Canvas();
    readonly Label status = new Label { AutoSize=true, MaximumSize=new Size(700,0) };
    readonly Action<OverlayOptions> applied, preview;
    OverlayOptions draft;
    bool syncing, dragging;
    Point dragStart, dragOffset;
    static string SettingsPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "overlay-settings.ini"); } }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static bool StorageError(Exception e) { return e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException; }
    static int Integer(string s) { return Int32.Parse(s, NumberStyles.AllowLeadingSign, Inv); }
    static Color ParseColor(string s) {
        uint rgb;
        if(s.Length!=7 || s[0]!='#' || !UInt32.TryParse(s.Substring(1),NumberStyles.AllowHexSpecifier,Inv,out rgb)) throw new FormatException();
        return Color.FromArgb(unchecked((int)(0xff000000u | rgb)));
    }
    static string Hex(Color c) { return "#"+(c.ToArgb() & 0xffffff).ToString("X6",Inv); }
    static double Linear(byte channel) { double s=channel/255.0; return s<=0.04045?s/12.92:Math.Pow((s+0.055)/1.055,2.4); }
    static double Light(Color c) { return 0.2126*Linear(c.R)+0.7152*Linear(c.G)+0.0722*Linear(c.B); }
    static double Contrast(Color a, Color b) { double l=Light(a), r=Light(b); return (Math.Max(l,r)+0.05)/(Math.Min(l,r)+0.05); }
    static string Invalid(OverlayOptions o) {
        if(o.OffsetX < -MaxX || o.OffsetX > MaxX || o.OffsetY < -MaxY || o.OffsetY > MaxY || o.OpacityPercent < MinOpacity || o.OpacityPercent > 100) return "偏移或不透明度超出可调范围。";
        if(o.Background.A!=255 || o.Foreground.A!=255 || o.Accent.A!=255) return "颜色必须为不带透明通道的 RGB 值。";
        if(Contrast(o.Background,o.Foreground)<4.5) return "正文与背景的对比度不足 4.5:1，请调整其中一种颜色。";
        if(Contrast(o.Background,o.Accent)<4.5) return "标题与背景的对比度不足 4.5:1，请调整其中一种颜色。";
        return null;
    }
    public new static OverlayOptions Load() {
        var o=new OverlayOptions();
        try {
            using(var f=new FileStream(SettingsPath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
                if(f.Length>8192) throw new FormatException();
                using(var reader=new StreamReader(f,new UTF8Encoding(false,true),true)) {
                    var seen=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    string line;
                    while((line=reader.ReadLine())!=null) {
                        line=line.Trim(); if(line.Length==0 || line.StartsWith(";") || line.StartsWith("#") || line=="[Overlay]") continue;
                        int i=line.IndexOf('='); if(i<1) throw new FormatException();
                        string key=line.Substring(0,i).Trim().ToLowerInvariant(), v=line.Substring(i+1).Trim();
                        if(!seen.Add(key)) throw new FormatException();
                        switch(key) {
                            case "offsetx": o.OffsetX=Integer(v); break; case "offsety": o.OffsetY=Integer(v); break;
                            case "background": o.Background=ParseColor(v); break; case "foreground": o.Foreground=ParseColor(v); break;
                            case "accent": o.Accent=ParseColor(v); break; case "opacitypercent": o.OpacityPercent=Integer(v); break;
                            default: seen.Remove(key); break;
                        }
                    }
                    if(seen.Count!=6) throw new FormatException();
                }
            }
            string error=Invalid(o); if(error!=null) throw new FormatException(error);
            return o;
        } catch(FileNotFoundException) { return new OverlayOptions(); }
        catch(Exception e) {
            bool io=StorageError(e); if(!io && !(e is FormatException || e is OverflowException || e is DecoderFallbackException)) throw;
            return new OverlayOptions { LoadNotice=(io?"无法读取悬浮层设置，请检查程序目录读取权限。":"悬浮层设置含无效、缺失或难以辨认的值。")+"已使用默认设置；原配置未改动。" };
        }
    }
    static void WriteOptions(OverlayOptions o) {
        string dest=SettingsPath, tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        string text=String.Format(Inv,"[Overlay]\r\nOffsetX={0}\r\nOffsetY={1}\r\nBackground={2}\r\nForeground={3}\r\nAccent={4}\r\nOpacityPercent={5}\r\n",o.OffsetX,o.OffsetY,Hex(o.Background),Hex(o.Foreground),Hex(o.Accent),o.OpacityPercent);
        byte[] data=Encoding.UTF8.GetBytes(text);
        using(var f=new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            try { f.Write(data,0,data.Length); f.Flush(true); } catch { f.Dispose(); File.Delete(tmp); throw; }
        }
        try { if(File.Exists(dest)) File.Replace(tmp,dest,null); else File.Move(tmp,dest); }
        finally { File.Delete(tmp); }
    }
    sealed class Canvas : Panel { public Canvas() { DoubleBuffered=true; ResizeRedraw=true; } }
    static NumericUpDown Number(int min,int max) { return new NumericUpDown { Minimum=min,Maximum=max,Width=70,TextAlign=HorizontalAlignment.Right }; }
    static Label TextLabel(string s) { return new Label { AutoSize=true,Text=s,Margin=new Padding(3,6,4,4) }; }
    static Button MakeButton(string s) { return new Button { Text=s,AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(34,57,66), ForeColor=Color.White }; }
    static FlowLayoutPanel Bar() { return new FlowLayoutPanel { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true }; }

    public SettingsPanel(OverlayOptions current, Action<OverlayOptions> applied, Action<OverlayOptions> preview) {
        this.applied=applied; this.preview=preview;
        draft=(current??new OverlayOptions()).Clone();
        if(Invalid(draft)!=null) draft=new OverlayOptions {LoadNotice="传入设置无效，已显示默认设置。"};
        Dock=DockStyle.Fill; AutoScroll=true; BackColor=Color.FromArgb(25,40,50); ForeColor=Color.FromArgb(227,237,242);
        var layout=new TableLayoutPanel { Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); Controls.Add(layout);
        layout.Controls.Add(TextLabel("悬浮层位置  ·  在示意图中拖动，或直接输入偏移。"));
        canvas.Dock=DockStyle.Top; canvas.Height=150; canvas.BackColor=Color.FromArgb(17,27,34); canvas.Cursor=Cursors.SizeAll;
        canvas.AccessibleName="游戏区域与悬浮层位置示意，可用下方数值框代替拖动";
        canvas.Paint+=(s,e)=>Draw(e.Graphics);
        canvas.MouseDown+=(s,e)=>{ if(e.Button!=MouseButtons.Left || !ScreenBox().Contains(e.Location))return; dragging=true; dragStart=e.Location; dragOffset=new Point(draft.OffsetX,draft.OffsetY); canvas.Capture=true; };
        canvas.MouseMove+=(s,e)=>{ if(!dragging || !canvas.Capture || e.Button!=MouseButtons.Left)return; double scale=ScreenBox().Height/1080.0;if(scale<=0)return;
            x.Value=Clamp(dragOffset.X+(int)Math.Round((e.X-dragStart.X)/scale),-MaxX,MaxX);
            y.Value=Clamp(dragOffset.Y+(int)Math.Round((e.Y-dragStart.Y)/scale),-MaxY,MaxY); };
        canvas.MouseCaptureChanged+=(s,e)=>{if(!canvas.Capture)dragging=false;};
        canvas.MouseUp+=(s,e)=>{dragging=false;canvas.Capture=false;}; layout.Controls.Add(canvas);
        layout.Controls.Add(TextLabel("单位：1080p 参考像素；随游戏客户区高度等比缩放。正值向右、向下。"));
        var pos=Bar(); pos.Controls.AddRange(new Control[]{ TextLabel("水平 X"),x,TextLabel("垂直 Y"),y,TextLabel("不透明度 (%)"),opacity }); layout.Controls.Add(pos);
        x.AccessibleName="水平偏移"; y.AccessibleName="垂直偏移"; opacity.AccessibleName="不透明度百分比";
        x.ValueChanged+=(s,e)=>Edited(); y.ValueChanged+=(s,e)=>Edited(); opacity.ValueChanged+=(s,e)=>Edited();
        var palette=Bar(); layout.Controls.Add(palette);
        for(int i=0;i<3;i++) { int index=i; var b=MakeButton(""); b.Click+=(s,e)=>Pick(index); palette.Controls.Add(b); swatches[i]=b; }
        var actions=Bar(); layout.Controls.Add(actions); Button reset=MakeButton("恢复默认"), test=MakeButton("预览悬浮层"), save=MakeButton("保存并应用");
        actions.Controls.AddRange(new Control[]{reset,test,save});
        reset.Click+=(s,e)=>{draft=new OverlayOptions(); RefreshFields(); status.Text="已恢复默认草稿；保存后生效。";};
        test.Enabled=preview!=null; test.Click+=(s,e)=>Commit(false); save.Click+=(s,e)=>Commit(true);
        status.ForeColor=Color.FromArgb(255,214,148); layout.Controls.Add(status); RefreshFields();
        var credit=Bar();credit.Margin=new Padding(3,16,3,0);
        credit.ForeColor=Color.FromArgb(167,183,192);
        var small=new Font(Font.FontFamily,8.0f);var struck=new Font(small,FontStyle.Strikeout);
        credit.Font=small;
        credit.Controls.Add(new Label{AutoSize=true,Margin=Padding.Empty,Text="本软件由Ruthyring与GPT6.2-Astra制作，"});
        credit.Controls.Add(new Label{AutoSize=true,Margin=Padding.Empty,Font=struck,Text="ru负责加油打气"});
        layout.Controls.Add(credit);
        layout.Controls.Add(new Label{AutoSize=true,Margin=new Padding(3,0,3,0),ForeColor=credit.ForeColor,Font=small,Text="本软件完全免费，二改请注明原作者。"});
        Disposed+=(s,e)=>{struck.Dispose();small.Dispose();};
        status.Text=draft.LoadNotice??(preview==null?"当前模式仅显示页内示意，不弹出悬浮层。":"修改仅影响草稿；预览不会写入配置。 ");
    }
    static int Clamp(int v,int lo,int hi) { return Math.Max(lo,Math.Min(hi,v)); }
    Color Swatch(int i) { return i==0?draft.Background:i==1?draft.Foreground:draft.Accent; }
    void Pick(int index) {
        using(var d=new ColorDialog { Color=Swatch(index),FullOpen=true }) {
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(index==0) draft.Background=d.Color; else if(index==1) draft.Foreground=d.Color; else draft.Accent=d.Color;
            RefreshFields(); Edited();
        }
    }
    void RefreshFields() {
        syncing=true;
        try { x.Value=draft.OffsetX;y.Value=draft.OffsetY;opacity.Value=draft.OpacityPercent;
            for(int i=0;i<3;i++) { Color c=Swatch(i); var b=swatches[i]; b.Text=names[i]+" "+Hex(c); b.BackColor=c;
                b.ForeColor=Contrast(c,Color.White)>Contrast(c,Color.Black)?Color.White:Color.Black; }
        } finally {syncing=false;}
        canvas.Invalidate();
    }
    void Edited() { if(syncing)return; draft.OffsetX=(int)x.Value;draft.OffsetY=(int)y.Value;draft.OpacityPercent=(int)opacity.Value;
        status.Text=Invalid(draft)??"有未保存的修改。"; canvas.Invalidate(); }
    void Commit(bool save) {
        string error=Invalid(draft); if(error!=null) { status.Text=error;return; }
        var value=draft.Clone();value.LoadNotice=null;
        if(!save) { if(preview!=null){preview(value);status.Text="已请求临时预览，设置未保存。";} return; }
        try { WriteOptions(value); }
        catch(Exception ex) { if(!StorageError(ex))throw; status.Text="未能保存，未应用修改。请检查程序目录写入权限、磁盘空间及文件占用。 "+ex.Message;return; }
        if(applied!=null)applied(value);status.Text="已保存到程序目录的 overlay-settings.ini。";
    }
    Rectangle ScreenBox() {
        int w=Math.Min(Math.Max(0,canvas.ClientSize.Width-12),Math.Max(0,(canvas.ClientSize.Height-8)*16/9));
        int h=w*9/16;return new Rectangle((canvas.ClientSize.Width-w)/2,(canvas.ClientSize.Height-h)/2,w,h);
    }
    void Draw(Graphics g) {
        Rectangle r=ScreenBox(); if(r.Width<60 || r.Height<36)return;
        Color scene=Color.FromArgb(70,88,98);
        using(var b=new SolidBrush(scene))g.FillRectangle(b,r);
        var boxes=HudGeometry.Place(r,4,draft.OffsetX,draft.OffsetY);
        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
        using(var bg=new SolidBrush(Blend(draft.Background,scene)))
        using(var strip=new SolidBrush(Blend(draft.Accent,scene))) {
            for(int i=0;i<boxes.Length;i++) {
                var box=boxes[i]; g.FillRectangle(bg,box);
                g.FillRectangle(strip,box.X,box.Y,box.Width,Math.Min(3,box.Height));
                TextRenderer.DrawText(g,(i+1).ToString(Inv),Font,box,Blend(draft.Foreground,scene),flags);
            }
            // Enlarged style sample beside the miniature when the host has room.
            int space=canvas.ClientSize.Width-r.Right-20;
            if(space>=120) {
                var sample=new Rectangle(r.Right+10,r.Top+(r.Height-Font.Height*3)/2,Math.Min(space,180),Font.Height*3);
                g.FillRectangle(bg,sample);
                var line=new Rectangle(sample.Left+6,sample.Top+3,sample.Width-12,Font.Height+2);
                TextRenderer.DrawText(g,"示例  ·  遗物奖励",Font,line,Blend(draft.Accent,scene),flags);
                line.Y+=Font.Height+1; TextRenderer.DrawText(g,"卖 12p  /  买 8p",Font,line,Blend(draft.Foreground,scene),flags);
            }
        }
    }
    Color Blend(Color c, Color scene) { int p=draft.OpacityPercent,q=100-p;
        return Color.FromArgb((c.R*p+scene.R*q)/100,(c.G*p+scene.G*q)/100,(c.B*p+scene.B*q)/100); }
}
}
