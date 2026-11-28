using System;
using System.Drawing;
using System.Windows.Forms;
namespace RelicInfo {
// Shared chrome. Game capture and market data stay independent of controls.
internal static class Dashboard {
    static readonly Color Base=Color.FromArgb(17,27,34),Panel=Color.FromArgb(25,40,50),Ink=Color.FromArgb(227,237,242),Mint=Color.FromArgb(113,227,200);
    internal static void Attach(Form form,TabControl tabs){
        var frame=new Panel{Dock=DockStyle.Fill,BackColor=Base,Padding=new Padding(6,0,6,4)};form.Controls.Add(frame);
        tabs.DrawMode=TabDrawMode.OwnerDrawFixed;tabs.SizeMode=TabSizeMode.Fixed;tabs.ItemSize=new Size(135,36);tabs.Padding=new Point(12,5);tabs.Dock=DockStyle.Fill;
        tabs.DrawItem+=(s,e)=>{if(e.Index<0||e.Index>=tabs.TabPages.Count)return;bool active=e.Index==tabs.SelectedIndex;var r=e.Bounds;using(var b=new SolidBrush(active?Panel:Base))e.Graphics.FillRectangle(b,r);if(active)using(var b=new SolidBrush(Mint))e.Graphics.FillRectangle(b,r.X+6,r.Bottom-3,r.Width-12,3);TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,r,active?Ink:Color.FromArgb(163,180,191),TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);if((e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(r,-4,-4),Ink,Panel);};frame.Controls.Add(tabs);
        WindowTheme.Install(form);
    }
    internal static void Style(Button b){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(74,99,107);b.FlatAppearance.MouseOverBackColor=Color.FromArgb(48,79,87);b.BackColor=Color.FromArgb(34,57,66);b.ForeColor=Ink;b.Padding=new Padding(4,1,4,1);b.Cursor=Cursors.Hand;}
    internal static void Settings(TabPage page,Control settings,FlowLayoutPanel connections){page.BackColor=Base;var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));page.Controls.Add(layout);settings.Dock=DockStyle.Fill;layout.Controls.Add(settings,0,0);connections.WrapContents=true;connections.AutoSize=true;connections.BackColor=Panel;connections.Padding=new Padding(8,3,8,3);connections.Controls.Add(new Label{Text="游戏连接",ForeColor=Ink,AutoSize=true,Margin=new Padding(4,9,12,4)});connections.Controls.SetChildIndex(connections.Controls[connections.Controls.Count-1],0);layout.Controls.Add(connections,0,1);}
    internal static void Results(TableLayoutPanel shell,ListView list){list.BorderStyle=BorderStyle.FixedSingle;list.HideSelection=false;list.MultiSelect=false;list.Columns[0].Width=58;list.Columns[1].Width=195;list.Columns[2].Width=205;list.SizeChanged+=(s,e)=>{if(list.Columns.Count>=4)list.Columns[3].Width=Math.Max(205,list.ClientSize.Width-list.Columns[0].Width-list.Columns[1].Width-list.Columns[2].Width-5);};shell.Controls.Add(list,0,6);}
}}
