using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RelicInfo {
internal static class WindowTheme {
    static readonly Color Surface = Color.FromArgb(17,27,34), Face = Color.FromArgb(34,57,66),
        Hover = Color.FromArgb(48,79,87), Edge = Color.FromArgb(74,99,107), Ink = Color.FromArgb(227,237,242);
    [DllImport("uxtheme.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int SetWindowTheme(IntPtr hwnd, string app, string classes);

    internal static void Install(Form form) {
        Size size = form.ClientSize;
        form.FormBorderStyle = FormBorderStyle.None;
        form.ClientSize = size;
        form.Padding = new Padding(6);
        var title = new Caption(form);
        form.Controls.Add(title);
        title.SendToBack(); // dock the top strip before the fill panel
        new FrameHitTest(form, title);
        Observe(form);
    }

    // Tab contents are created after Dashboard.Attach, often before they have HWNDs.
    static void Observe(Control c) {
        c.ControlAdded -= Added;
        c.ControlAdded += Added;
        Button b = c as Button;
        if (b != null && !(b is CaptionButton) && !IsColorSample(b)) {
            b.FlatStyle=FlatStyle.Flat; b.UseVisualStyleBackColor=false;
            b.FlatAppearance.BorderColor=Edge; b.FlatAppearance.MouseOverBackColor=Hover;
            b.FlatAppearance.MouseDownBackColor=Color.FromArgb(54,92,99);
            b.BackColor=Face; b.ForeColor=Ink; b.Cursor=Cursors.Hand;
            b.Paint-=PaintDisabledButton; b.Paint+=PaintDisabledButton;
            b.SizeChanged-=RoundButton; b.SizeChanged+=RoundButton; RoundButton(b,EventArgs.Empty);
        }
        // DarkMode_Explorer changes native edit painting as well as scrollbars.
        // Single-line edits have no scrollbars and must keep their normal theme.
        if (c is ScrollBar || c is ListView || c is ListBox ||
            c is DataGridView || (c is ScrollableControl && ((ScrollableControl)c).AutoScroll)) {
            c.HandleCreated -= ScrollHandleCreated; c.HandleCreated += ScrollHandleCreated;
            if (c.IsHandleCreated) ScrollHandleCreated(c,EventArgs.Empty);
        }
        foreach (Control child in c.Controls) Observe(child);
    }
    static void PaintDisabledButton(object sender, PaintEventArgs e) {
        Button button = (Button)sender;
        if (button.Enabled || SystemInformation.HighContrast) return;
        // The flat button adapter ignores ForeColor when disabled. Replace its
        // label inside the native border, keeping the real disabled control.
        Rectangle body = Rectangle.Inflate(button.ClientRectangle, -button.FlatAppearance.BorderSize, -button.FlatAppearance.BorderSize);
        if (body.Width <= 0 || body.Height <= 0) return;
        using (var fill = new SolidBrush(button.BackColor)) e.Graphics.FillRectangle(fill, body);
        Rectangle label = new Rectangle(body.X + button.Padding.Left, body.Y + button.Padding.Top,
            Math.Max(0, body.Width - button.Padding.Horizontal), Math.Max(0, body.Height - button.Padding.Vertical));
        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        if (!button.UseMnemonic) flags |= TextFormatFlags.NoPrefix;
        else if ((Control.ModifierKeys & Keys.Alt) == 0) flags |= TextFormatFlags.HidePrefix;
        TextRenderer.DrawText(e.Graphics, button.Text, button.Font, label, Color.FromArgb(175,193,199), flags);
    }
    static void RoundButton(object sender,EventArgs e){var b=(Button)sender;int w=b.Width,h=b.Height,d=Math.Min(16, Math.Min(w,h));if(d<2)return;
        using(var p=new GraphicsPath()){p.AddArc(0,0,d,d,180,90);p.AddArc(w-d,0,d,d,270,90);p.AddArc(w-d,h-d,d,d,0,90);p.AddArc(0,h-d,d,d,90,90);p.CloseFigure();var old=b.Region;b.Region=new Region(p);if(old!=null)old.Dispose();}}
    static bool IsColorSample(Button b) {
        int i=b.Text.LastIndexOf('#'); int rgb;
        return i>=0 && b.Text.Length-i==7 && int.TryParse(b.Text.Substring(i+1),System.Globalization.NumberStyles.HexNumber,null,out rgb);
    }
    static void Added(object sender,ControlEventArgs e) { Observe(e.Control); }
    static void ScrollHandleCreated(object sender,EventArgs e) {
        if (!SystemInformation.HighContrast && Application.RenderWithVisualStyles)
            SetWindowTheme(((Control)sender).Handle,"DarkMode_Explorer",null); // native fallback on older Windows
    }

    sealed class FrameHitTest : NativeWindow {
        readonly Form form; readonly Caption title;
        internal FrameHitTest(Form f,Caption t) {
            form=f; title=t;
            f.HandleCreated+=delegate { AssignHandle(f.Handle); };
            f.HandleDestroyed+=delegate { if (Handle!=IntPtr.Zero) ReleaseHandle(); };
            if (f.IsHandleCreated) AssignHandle(f.Handle);
        }
        [StructLayout(LayoutKind.Sequential)] struct MinMax { public Point reserved,maxSize,maxPosition,minTrack,maxTrack; }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(m.Msg==0x24) { // WM_GETMINMAXINFO: don't cover the taskbar, including secondary monitors
                Screen screen=Screen.FromHandle(m.HWnd); Rectangle work=screen.WorkingArea;
                MinMax info=(MinMax)Marshal.PtrToStructure(m.LParam,typeof(MinMax));
                info.maxPosition=new Point(work.Left-screen.Bounds.Left,work.Top-screen.Bounds.Top);
                info.maxSize=new Point(work.Width,work.Height);
                Marshal.StructureToPtr(info,m.LParam,false);
            }
            if (m.Msg!=0x84 || m.Result!=(IntPtr)1) return; // WM_NCHITTEST / HTCLIENT
            int xy=unchecked((int)m.LParam.ToInt64());
            Point p=form.PointToClient(new Point((short)xy,(short)(xy>>16)));
            int hit=1;
            if (form.WindowState==FormWindowState.Normal) {
                bool l=p.X<form.Padding.Left,r=p.X>=form.ClientSize.Width-form.Padding.Right;
                bool t=p.Y<form.Padding.Top,b=p.Y>=form.ClientSize.Height-form.Padding.Bottom;
                hit=t?(l?13:r?14:12):b?(l?16:r?17:15):l?10:r?11:1;
            }
            if(hit==1 && title.Bounds.Contains(p)) hit=2; // HTCAPTION: native drag & double-click
            m.Result=(IntPtr)hit;
        }
    }
    sealed class Caption : Panel {
        readonly Form form; readonly CaptionButton[] buttons=new CaptionButton[3];
        readonly Font labelFont; readonly ToolTip tips=new ToolTip();
        internal Caption(Form f) {
            form=f; Dock=DockStyle.Top; Height=46; BackColor=Surface; DoubleBuffered=true;
            labelFont=new Font(f.Font.FontFamily,f.Font.Size+3,FontStyle.Bold);
            for(int i=0;i<3;i++) { var b=new CaptionButton(f,i); buttons[i]=b; Controls.Add(b); }
            f.SizeChanged+=Sync; f.TextChanged+=Sync; Sync(f,EventArgs.Empty); Arrange();
        }
        void Sync(object sender,EventArgs e) {
            string[] names={"最小化",form.WindowState==FormWindowState.Maximized?"还原":"最大化","关闭"};
            for(int i=0;i<3;i++){ buttons[i].AccessibleName=names[i]; tips.SetToolTip(buttons[i],names[i]); buttons[i].Invalidate(); }
            Invalidate();
        }
        void Arrange(){ if(buttons==null || buttons[2]==null)return;
            int h=Math.Max(12,Height*2/3),gap=Math.Max(4,h/4),w=h+gap;
            for(int i=0;i<3;i++)buttons[i].SetBounds(Width-gap-(3-i)*w-(2-i)*gap,(Height-h)/2,w,h);
        }
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Arrange();}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);int sz=Height/2,x=Height/4;
            if(form.Icon!=null)e.Graphics.DrawIcon(form.Icon,new Rectangle(x,(Height-sz)/2,sz,sz));
            x+=sz+Height/4;
            TextRenderer.DrawText(e.Graphics,form.Text,labelFont,new Rectangle(x,0,Math.Max(0,buttons[0].Left-x-8),Height),Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        }
        protected override void WndProc(ref Message m){if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}base.WndProc(ref m);}
        protected override void Dispose(bool disposing){if(disposing){form.SizeChanged-=Sync; form.TextChanged-=Sync; tips.Dispose(); labelFont.Dispose();}base.Dispose(disposing);}
    }
    sealed class CaptionButton : Button {
        readonly Form form; readonly int kind; bool hover,down;
        internal CaptionButton(Form f,int k){form=f;kind=k; FlatStyle=FlatStyle.Flat; Cursor=Cursors.Hand; BackColor=Surface;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnClick(EventArgs e){base.OnClick(e);if(kind==0)form.WindowState=FormWindowState.Minimized;
            else if(kind==1)form.WindowState=form.WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;
            else form.Close();}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=e.Button==MouseButtons.Left;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture){down=false;Invalidate();}}
        protected override void OnPaint(PaintEventArgs e){var g=e.Graphics; g.Clear(Surface);g.SmoothingMode=SmoothingMode.AntiAlias;
            int w=Width-2,h=Height-2,d=Math.Min(14,Math.Min(w,h)); if(d<=0)return;
            using(var path=new GraphicsPath()){
                path.AddArc(1,1,d,d,180,90);path.AddArc(1+w-d,1,d,d,270,90);path.AddArc(1+w-d,1+h-d,d,d,0,90);path.AddArc(1,1+h-d,d,d,90,90);path.CloseFigure();
                using(var fill=new SolidBrush(hover?(kind==2?Color.FromArgb(150,59,69):Hover):Face))g.FillPath(fill,path);
                using(var pen=new Pen(Focused && ShowFocusCues?Ink:Edge))g.DrawPath(pen,path);
            }
            int x=Width/2,y=Height/2+(down?1:0),s=Math.Max(4,Height/6);
            using(var p=new Pen(Ink,1.5f)){p.StartCap=p.EndCap=LineCap.Round;
                if(kind==0)g.DrawLine(p,x-s,y+2,x+s,y+2);
                else if(kind==2){g.DrawLine(p,x-s,y-s,x+s,y+s);g.DrawLine(p,x-s,y+s,x+s,y-s);}
                else if(form.WindowState!=FormWindowState.Maximized)g.DrawRectangle(p,x-s,y-s,2*s,2*s);
                else {g.DrawRectangle(p,x-s,y-s+3,2*s-2,2*s-2);g.DrawLines(p,new[]{new Point(x-s+3,y-s+1),new Point(x-s+3,y-s-1),new Point(x+s+1,y-s-1),new Point(x+s+1,y+s-3),new Point(x+s-1,y+s-3)});}
            }
        }
    }
}}
