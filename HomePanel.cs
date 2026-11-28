using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelicInfo {
public sealed class HomePanel : UserControl {
    static readonly Color Base=Color.FromArgb(17,27,34), Surface=Color.FromArgb(28,46,56), Ink=Color.FromArgb(230,239,243), Mint=Color.FromArgb(113,227,200), Muted=Color.FromArgb(169,193,200);
    static readonly string[] Titles={"虚空裂缝","警报与仲裁","平原循环","钢铁侵袭"};
    readonly Panel viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
    readonly Panel canvas=new Panel{Location=Point.Empty};
    readonly Label status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Button refresh=new Button{Text="刷新",Width=70,Dock=DockStyle.Right};
    readonly Button arrangement=new Button{Width=100,Dock=DockStyle.Right,AccessibleName="切换卡片布局"};
    readonly Label title=new Label{ForeColor=Mint,Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    Dictionary<string,Rectangle> startSlots;
    string[] startOrder;
    readonly Button mode=new Button{Width=78,Height=26,AccessibleName="切换普通或钢铁裂缝"};
    readonly Dictionary<string,Card> cards=new Dictionary<string,Card>();
    readonly Timer clock=new Timer{Interval=15000};
    readonly ToolTip hints=new ToolTip();
    readonly bool checking; readonly string path;
    HomeLayout layout=new HomeLayout(); WorldSnapshot snapshot;
    DateTime lastAttempt=DateTime.MinValue; bool loading,ready,placing;
    string notice="等待载入世界状态",layoutNotice="";
    Card active; int gesture; Point origin; Size startSize; int startIndex;
    Rectangle startBounds; Point startPosition; bool wasPinned,changed;
    const int MoveGrip=1, LeftEdge=2,RightEdge=4,TopEdge=8,BottomEdge=16;
    readonly Func<bool,WorldSnapshot> fetch;
    public HomePanel(bool checking=false) : this(checking,WorldFeed.Load) {}
    internal HomePanel(bool checking,Func<bool,WorldSnapshot> fetch) {
        this.fetch=fetch;
        this.checking=checking; path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"home-layout-v1.txt");
        if(!checking)try{layout=HomeLayout.Load(path);}catch(Exception){layoutNotice="无法读取布局，使用默认布局";}
        Dock=DockStyle.Fill;BackColor=Base;ForeColor=Ink;Padding=new Padding(10,6,10,5);
        var frame=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute,38));frame.RowStyles.Add(new RowStyle(SizeType.Percent,100));frame.RowStyles.Add(new RowStyle(SizeType.Absolute,26));Controls.Add(frame);
        var bar=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};frame.Controls.Add(bar,0,0);
        bar.Controls.Add(title);Style(arrangement);bar.Controls.Add(arrangement);Style(refresh);bar.Controls.Add(refresh);refresh.Enabled=!checking;
        frame.Controls.Add(viewport,0,1);viewport.Controls.Add(canvas);frame.Controls.Add(status,0,2);status.ForeColor=Muted;
        for(int i=0;i<HomeLayout.Keys.Length;i++) {
            string key=HomeLayout.Keys[i]; var card=new Card(Titles[i],key,i==0?mode:null);cards[key]=card;canvas.Controls.Add(card);
            card.MouseDown+=(s,e)=>StartGesture(card,e);card.MouseMove+=(s,e)=>UpdateGesture(card,e);card.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Left && active==card)EndGesture(true);};
            card.MouseCaptureChanged+=(s,e)=>{if(active==card && !card.Capture)EndGesture(false);};

        }
        arrangement.Click+=(s,e)=>{EndGesture(false);layout.Compact=!layout.Compact;UpdateLayoutMode();PlaceCards();Persist();ShowStatus();};
        UpdateLayoutMode();
        Style(mode);mode.Click+=(s,e)=>{layout.Steel=!layout.Steel;Render();Persist();ShowStatus();};hints.SetToolTip(mode,"切换普通裂缝 / 钢铁裂缝");
        refresh.Click+=async(s,e)=>await Fetch(true);clock.Tick+=async(s,e)=>{if(Visible){Render();await Fetch(false);}};
        viewport.SizeChanged+=(s,e)=>{PlaceCards();if(ready && IsHandleCreated)BeginInvoke((MethodInvoker)delegate{if(!IsDisposed)viewport.PerformLayout();});};VisibleChanged+=(s,e)=>ActivateFeed();
        Load+=(s,e)=>{ready=true;PlaceCards();ActivateFeed();};Render();ShowStatus();
    }
    static void Style(Button b) { b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(72,109,116);b.ForeColor=Mint;b.BackColor=Surface;b.Cursor=Cursors.Hand;b.UseVisualStyleBackColor=false; }
    void UpdateLayoutMode() {
        string help=layout.Compact?"拖动标题换序，拖动上下边调高":"拖动标题自由定位，拖动四边缩放";
        title.Text="世界状态  /  "+help;
        arrangement.Text=layout.Compact?"紧密排列 ▾":"自由布局 ▾";
        hints.SetToolTip(arrangement,layout.Compact?"切换到自由布局":"切换到紧密排列");
        foreach(Card card in cards.Values)hints.SetToolTip(card,help+"；Esc 取消");
    }
    void PlaceCards() {
        if(placing || cards.Count!=4)return;placing=true;
        try {
            int w=Math.Max(1,viewport.Width);
            var bounds=layout.Arrange(w);
            if(bounds.Values.Max(r=>r.Bottom)>viewport.Height) {
                w=Math.Max(1,w-SystemInformation.VerticalScrollBarWidth);
                bounds=layout.Arrange(w);
            }
            canvas.Size=new Size(w,bounds.Values.Max(r=>r.Bottom));
            viewport.AutoScrollMinSize=canvas.Size;
            foreach(var pair in bounds)cards[pair.Key].Bounds=pair.Value;
        }finally{placing=false;}
    }
    void ActivateFeed(){if(!ready || IsDisposed || Disposing || checking)return;clock.Enabled=Visible;if(Visible)BeginFetch();}
    async void BeginFetch(){await Fetch(false);}
    async Task Fetch(bool force) {
        if(checking || loading || !Visible || (!force && DateTime.UtcNow-lastAttempt<TimeSpan.FromMinutes(1)))return;
        lastAttempt=DateTime.UtcNow;loading=true;refresh.Enabled=false;notice="正在刷新世界状态…";ShowStatus();
        try {
            var result=await Task.Run(()=>fetch(force));if(IsDisposed || Disposing)return;
            if(result==null)throw new InvalidDataException();snapshot=result;notice=result.Status;
            if(result.FetchedUtc!=DateTime.MinValue)notice+="  ·  数据时间 "+result.FetchedUtc.ToLocalTime().ToString("MM-dd HH:mm");
            Render();
        } catch(Exception){if(!IsDisposed && !Disposing){notice="刷新失败"+(snapshot!=null?"，保留上次数据":"，请检查网络后重试");Render();}}
        finally {loading=false;if(!IsDisposed && !Disposing){refresh.Enabled=true;ShowStatus();}}
    }
    string CycleText(DateTime now) {
        var lines=new List<string>();
        foreach(string place in new[]{"夜灵平野","奥布山谷","魔胎之境"}) {
            var row=snapshot==null || snapshot.Entries==null ? null : snapshot.Entries.FirstOrDefault(e=>e!=null && e.Group=="开放世界" && e.Title!=null && e.Title.Contains(place));
            string detail=row==null || String.IsNullOrWhiteSpace(row.Detail)?"待更新":row.Detail;
            if(row!=null && row.ExpiresUtc.HasValue){var left=row.ExpiresUtc.Value-now;
                detail=left<=TimeSpan.Zero?"阶段已结束，等待更新":detail+" · "+Math.Ceiling(left.TotalMinutes)+"分";
            }
            lines.Add((place=="奥布山谷"?"金星 · ":"")+place+"："+detail);
        }
        return String.Join(Environment.NewLine,lines.ToArray());
    }
    void Render() {
        mode.Text=layout.Steel?"钢铁 ▾":"普通 ▾";
        var now=DateTime.UtcNow;
        foreach(var pair in cards) {
            if(pair.Key=="cycles"){pair.Value.SetBody(CycleText(now));continue;}
            var text=new StringBuilder(); if(snapshot!=null && snapshot.Entries!=null)foreach(var row in snapshot.Entries) {
                if(row==null)continue;string g=row.Group;
                bool include=pair.Key=="fissures"?g==(layout.Steel?"钢铁裂缝":"普通裂缝"):pair.Key=="alerts"?g=="警报"||g=="仲裁":g=="钢铁侵袭";
                if(!include || (row.ExpiresUtc.HasValue && row.ExpiresUtc.Value<=now))continue;
                if(text.Length>0)text.AppendLine().AppendLine();
                if(pair.Key=="alerts")text.Append(g).Append(" · ");text.Append(row.Title);
                if(row.ExpiresUtc.HasValue){int minutes=(int)Math.Ceiling((row.ExpiresUtc.Value-now).TotalMinutes);text.Append("   ·   ").Append(minutes>=1440?(minutes/1440)+"天 "+(minutes%1440/60)+"时":minutes>=60?(minutes/60)+"时 "+(minutes%60)+"分":minutes+"分");}
                if(!String.IsNullOrWhiteSpace(row.Detail))text.AppendLine().Append(row.Detail);
            }
            pair.Value.SetBody(text.Length>0?text.ToString():checking?"检查模式 · 不连接网络":snapshot==null?"暂无数据":"暂无进行中的项目");
        }
    }
    void Persist(){if(checking)return;try{layout.Save(path);layoutNotice="布局已保存";}catch(Exception){layoutNotice="布局未保存：请检查程序目录写权限";}}
    void ShowStatus(){if(active==null)status.Text=notice+(layoutNotice.Length>0?"  ·  "+layoutNotice:"");}
    int Hit(Card c,Point p){int hit=0;if(p.X<6)hit|=LeftEdge;else if(p.X>=c.Width-6)hit|=RightEdge;if(p.Y<6)hit|=TopEdge;else if(p.Y>=c.Height-6)hit|=BottomEdge;if(layout.Compact)hit&=~(LeftEdge|RightEdge);if(hit==0 && p.X>=6 && p.Y<37)hit=MoveGrip;return hit;}
    static Cursor Pointer(int g){if(g==MoveGrip)return Cursors.SizeAll;bool x=(g&(LeftEdge|RightEdge))!=0,y=(g&(TopEdge|BottomEdge))!=0;if(x&&y)return g==(LeftEdge|TopEdge)||g==(RightEdge|BottomEdge)?Cursors.SizeNWSE:Cursors.SizeNESW;return x?Cursors.SizeWE:y?Cursors.SizeNS:Cursors.Default;}
    void StartGesture(Card c,MouseEventArgs e){if(e.Button!=MouseButtons.Left || active!=null)return;int hit=Hit(c,e.Location);if(hit==0)return;
        active=c;gesture=hit;origin=c.PointToScreen(e.Location);startSize=layout.Sizes[c.Key];startIndex=(layout.Compact?layout.CompactOrder:layout.Order).IndexOf(c.Key);
        if(layout.Compact){startSlots=layout.Arrange(canvas.Width);startOrder=layout.CompactOrder.ToArray();}
        startBounds=c.Bounds;wasPinned=layout.Positions.TryGetValue(c.Key,out startPosition);changed=false;c.Focus();c.Selected=true;c.Invalidate();c.Cursor=Pointer(hit);c.Capture=true;UpdateGesture(c,e);
    }
    void UpdateGesture(Card c,MouseEventArgs e){if(active==null){c.Cursor=Pointer(Hit(c,e.Location));return;}if(active!=c)return;
        Point screen=c.PointToScreen(e.Location);int dx=screen.X-origin.X,dy=screen.Y-origin.Y;
        if(layout.Compact){UpdateCompactGesture(c,screen,dy);return;}
        int x=startBounds.X,y=startBounds.Y,w=startSize.Width,h=startSize.Height;
        if(gesture==MoveGrip){
            x=HomeLayout.Clamp(x+dx,0,canvas.Width-startBounds.Width);y=Math.Max(0,y+dy);
        }else{
            if(dx!=0 && (gesture&LeftEdge)!=0){int min=Math.Min(canvas.Width,HomeLayout.MinWidth);x=HomeLayout.Clamp(x+dx,Math.Max(0,startBounds.Right-HomeLayout.MaxWidth),startBounds.Right-min);w=startBounds.Right-x;}
            if(dx!=0 && (gesture&RightEdge)!=0)w=HomeLayout.Clamp(startBounds.Width+dx,Math.Min(HomeLayout.MinWidth,canvas.Width-x),Math.Min(HomeLayout.MaxWidth,canvas.Width-x));
            if((gesture&TopEdge)!=0){y=HomeLayout.Clamp(y+dy,Math.Max(0,startBounds.Bottom-HomeLayout.MaxHeight),startBounds.Bottom-HomeLayout.MinHeight);h=startBounds.Bottom-y;}
            if((gesture&BottomEdge)!=0)h=HomeLayout.Clamp(startSize.Height+dy,HomeLayout.MinHeight,HomeLayout.MaxHeight);
        }
        changed=x!=startBounds.X || y!=startBounds.Y || w!=startSize.Width || h!=startSize.Height;
        if(changed){layout.Resize(c.Key,w,h);layout.Pin(c.Key,new Point(x,y));}else RestoreStart(c);
        PlaceCards();status.Text=(gesture==MoveGrip?"位置预览":"大小预览")+" · "+c.Caption+"  ("+c.Left+", "+c.Top+")  "+c.Width+" × "+c.Height+"  /  松开保存，Esc 取消";
    }
    void UpdateCompactGesture(Card c,Point screen,int dy) {
        if(gesture==MoveGrip) {
            Point p=canvas.PointToClient(screen);
            // Hit-test the original slots so live reflow cannot move the target under the pointer.
            foreach(var slot in startSlots)if(slot.Value.Contains(p)) {
                int index=Array.IndexOf(startOrder,slot.Key);
                layout.CompactOrder.Remove(c.Key);
                layout.CompactOrder.Insert(index,c.Key);
                break;
            }
            changed=layout.CompactOrder.IndexOf(c.Key)!=startIndex;
        } else {
            int height=HomeLayout.Clamp(startBounds.Height+(gesture==TopEdge?-dy:dy),HomeLayout.MinHeight,HomeLayout.MaxHeight);
            layout.CompactHeights[c.Key]=height;
            changed=height!=startBounds.Height;
        }
        PlaceCards();
        status.Text=c.Caption+"  ·  "+c.Width+" × "+c.Height+"  /  松开保存，Esc 取消";
    }
    void RestoreStart(Card c){
        if(layout.Compact){layout.CompactOrder.Remove(c.Key);layout.CompactOrder.Insert(startIndex,c.Key);layout.CompactHeights[c.Key]=startBounds.Height;return;}
        layout.Order.Remove(c.Key);layout.Order.Insert(startIndex,c.Key);layout.Sizes[c.Key]=startSize;if(wasPinned)layout.Positions[c.Key]=startPosition;else layout.Positions.Remove(c.Key);}
    void EndGesture(bool commit){var c=active;if(c==null)return;active=null;if(!commit){RestoreStart(c);layoutNotice="已取消布局更改";}c.Selected=false;c.Invalidate();c.Capture=false;c.Cursor=Cursors.Default;PlaceCards();if(commit && changed)Persist();ShowStatus();}
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){if(keyData==Keys.Escape && active!=null){EndGesture(false);return true;}return base.ProcessCmdKey(ref msg,keyData);}
    protected override void Dispose(bool disposing){if(disposing){ready=false;active=null;clock.Dispose();hints.Dispose();}base.Dispose(disposing);}

    sealed class Card:Panel {
        internal readonly string Key,Caption;internal bool Selected;
        readonly RichTextBox body;readonly Button toggle;
        internal Card(string caption,string key,Button toggle){Key=key;Caption=caption;this.toggle=toggle;BackColor=Surface;DoubleBuffered=true;ResizeRedraw=true;SetStyle(ControlStyles.Selectable,true);TabStop=false;
            body=new RichTextBox{ReadOnly=true,TabStop=true,BorderStyle=BorderStyle.None,DetectUrls=false,BackColor=Surface,ForeColor=Ink,ScrollBars=RichTextBoxScrollBars.Vertical,AccessibleName=caption};Controls.Add(body);if(toggle!=null)Controls.Add(toggle);
        }
        internal void SetBody(string text){if(body.Text!=text)body.Text=text;}
        protected override void OnResize(EventArgs e){base.OnResize(e);if(body==null)return;body.SetBounds(12,45,Math.Max(1,Width-24),Math.Max(1,Height-55));if(toggle!=null)toggle.Location=new Point(Width-toggle.Width-10,9);}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using(var pen=new Pen(Selected?Mint:Color.FromArgb(65,88,97),Selected?3:1))e.Graphics.DrawRectangle(pen,1,1,Width-3,Height-3);
            using(var grip=new SolidBrush(Selected?Ink:Muted))for(int y=0;y<3;y++)for(int x=0;x<2;x++)e.Graphics.FillRectangle(grip,14+x*6,15+y*5,3,3);
            TextRenderer.DrawText(e.Graphics,Caption,Font,new Rectangle(37,6,Math.Max(1,Width-48-(toggle==null?0:toggle.Width+5)),30),Mint,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }
}}