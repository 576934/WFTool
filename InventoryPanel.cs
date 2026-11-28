using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelicInfo {
// Host calls all public members on the UI thread. The caller retains ownership of its bitmap.
public sealed class InventoryPanel : UserControl {
    static readonly Color Navy=Color.FromArgb(25,42,53), Ink=Color.FromArgb(34,55,66), Teal=Color.FromArgb(27,104,102);
    readonly TextBox query=new TextBox{Width=200,BackColor=SystemColors.Window,ForeColor=SystemColors.WindowText,BorderStyle=BorderStyle.FixedSingle};readonly ComboBox filter=new ComboBox{Width=116};
    readonly Label summary=Caption("",Teal);readonly Button reduce=ActionButton("手动扣减…"),zero=ActionButton("核实归零…");
    readonly Market market;
    readonly InventoryBook book;
    readonly Func<string> getLang;
    readonly ComboBox sort = new ComboBox();
    readonly TabControl tabs = new TabControl();
    readonly StockGrid stock = new StockGrid();
    readonly DataGridView preview = Grid();
    bool rendering;
    readonly Label notice = new Label();
    readonly Button import = ActionButton("打开库存截图…"), refresh = ActionButton("刷新整库白金"), undo = ActionButton("撤销上次变更");
    readonly Dictionary<string,Market.BuyPrice> prices = new Dictionary<string,Market.BuyPrice>();
    readonly Button quoteSelected=ActionButton("查选中项白金");
    readonly HashSet<string> pendingQuotes=new HashSet<string>();
    readonly Func<string,Task<Market.BuyPrice>> lookup;
    readonly Func<string,bool> confirmDraft;
    string imageId = Guid.NewGuid().ToString("N");
    Dictionary<string,int> prior = new Dictionary<string,int>();
    int quoteRun;
    bool scanning;
    bool Closed { get { return IsDisposed || Disposing; } }

    public InventoryPanel(Market market, InventoryBook book, Func<string> getLang) : this(market,book,getLang,null) {}
    internal InventoryPanel(Market market, InventoryBook book, Func<string> getLang, Func<string,Task<Market.BuyPrice>> lookup, Func<string,bool> confirmDraft=null) {
        if(market == null || book == null || getLang == null) throw new ArgumentNullException();
        this.market=market; this.book=book; this.getLang=getLang; this.lookup=lookup??market.BuyAsync;
        this.confirmDraft=confirmDraft??(message=>MessageBox.Show(this,message,"确认添加",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes);
        Dock=DockStyle.Fill; BackColor=Navy; ForeColor=Color.White; Padding=new Padding(10);
        var layout = MakeLayout(3);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var toolbar=Bar(); toolbar.Controls.Add(Caption("本地库存账本",Color.White)); toolbar.Controls.Add(Caption("请完整露出首排部件名称和左上角数量，否则就遮住文字，但要截全屏",Color.FromArgb(184,218,218)));
        toolbar.Controls.Add(import);var audit=ActionButton("多图对账…");toolbar.Controls.Add(audit);
        audit.Click+=(s,e)=>{using(var dialog=new InventoryAudit(market,book,getLang()))dialog.ShowDialog(this);ReloadBook();};
        layout.Controls.Add(toolbar,0,0); tabs.Dock=DockStyle.Fill; layout.Controls.Add(tabs,0,1);
        notice.AutoSize=true; notice.Margin=new Padding(5); notice.ForeColor=Color.FromArgb(183,224,214); layout.Controls.Add(notice,0,2);

        TabPage stockPage=Page("已建账物品"), scanPage=Page("截图草稿");
        tabs.TabPages.Add(stockPage); tabs.TabPages.Add(scanPage);
        var view=MakeLayout(4);stockPage.Controls.Add(view);
        for(int i=0;i<4;i++)view.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        var searchBar=Bar(); view.Controls.Add(searchBar,0,0);
        filter.DropDownStyle=ComboBoxStyle.DropDownList;filter.Items.AddRange(new object[]{"全部数量","持有中","已确认零"});filter.SelectedIndex=0;
        searchBar.Controls.AddRange(new Control[]{Caption("查找物品",Ink),query,filter});var reset=ActionButton("重置");searchBar.Controls.Add(reset);searchBar.Controls.Add(summary);
        query.AccessibleName="搜索账本中的物品名称或 slug";filter.AccessibleName="按账本数量筛选";query.TextChanged+=(s,e)=>RenderStock();filter.SelectedIndexChanged+=(s,e)=>RenderStock();reset.Click+=(s,e)=>{query.Clear();filter.SelectedIndex=0;query.Focus();};
        var modes=Bar();view.Controls.Add(modes,0,1);modes.Controls.Add(Caption("价值排序 ↓",Ink));
        sort.DropDownStyle=ComboBoxStyle.DropDownList; sort.Width=165;
        sort.Items.AddRange(new object[]{"杜卡德 · 单价","杜卡德 · 持有总值","白金 · 单价","白金 · 持有总值"});
        sort.SelectedIndex=0; modes.Controls.Add(sort); modes.Controls.Add(quoteSelected);modes.Controls.Add(refresh);quoteSelected.Click+=async(s,e)=>await QuoteSelectedAsync();
        StyleGrid(stock); stock.MultiSelect=true; stock.ReadOnly=true; AddText(stock,"name","物品",155,true); AddText(stock,"count","账本数量",76,false);
        AddText(stock,"ducats","杜卡德/件",80,false); AddText(stock,"plat","最高买/件",84,false);AddText(stock,"ask","最低卖/件",84,false);
        AddText(stock,"value","排序值",75,false); AddText(stock,"time","行情时间（本地）",158,false); AddText(stock,"state","行情状态",112,false);
        view.Controls.Add(stock,0,2);
        var actions=Bar();view.Controls.Add(actions,0,3);actions.Controls.AddRange(new Control[]{Caption("人工核对",Ink),reduce,zero,undo});
        reduce.Click+=(s,e)=>ReduceStock();zero.Click+=(s,e)=>ReviewReduction(true);stock.SelectionChanged+=(s,e)=>{if(!rendering)UpdateActions();};

        var check=TwoRows(scanPage); var bar=Bar(); check.Controls.Add(bar,0,0);
        Button add=ActionButton("补一行"), find=ActionButton("查找名称…"), apply=ActionButton("确认添加"), clear=ActionButton("放弃草稿");
        var selectAll=ActionButton("全选"); selectAll.Click+=(s,e)=>SelectAllRows();
        var ready=ActionButton("选中可入库项");
        ready.Click+=(s,e)=>{
            if(scanning || !preview.EndEdit())return;
            int selected=0;
            foreach(DataGridViewRow row in preview.Rows){
                int qty;bool valid=TryQuantity(row,out qty) && market.Match(Convert.ToString(row.Cells["item"].Value))!=null;
                row.Cells["take"].Value=valid;if(valid)selected++;
            }
            Say("已勾选名称和数量完整的 "+selected+" 行。请核对后点「确认添加」，其余行可继续补填。");
        };
        bar.Controls.AddRange(new Control[]{add,find,selectAll,ready,apply,clear}); check.Controls.Add(preview,0,1);
        preview.Columns.Add(new DataGridViewCheckBoxColumn{Name="take",HeaderText="采用",Width=54});
        AddText(preview,"raw","截图原文",150,true); preview.Columns["raw"].ReadOnly=true;
        AddText(preview,"item","名称或市场 slug（可改）",180,true); AddText(preview,"qty","持有数量",90,false);
        AddText(preview,"effect","确认效果（覆盖）",125,false); preview.Columns["effect"].ReadOnly=true;
        preview.CellValueChanged+=(s,e)=>{if(e.RowIndex>=0 && (e.ColumnIndex==2 || e.ColumnIndex==3)){var r=preview.Rows[e.RowIndex];r.Cells["take"].Value=false;ShowEffect(r);}};
        preview.EditMode=DataGridViewEditMode.EditOnEnter;
        preview.CurrentCellDirtyStateChanged+=(s,e)=>{if(preview.IsCurrentCellDirty && preview.CurrentCell is DataGridViewCheckBoxCell)preview.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        import.Click+=async(s,e)=>await ImportAsync(); undo.Click+=(s,e)=>UndoLast();
        refresh.Click+=async(s,e)=>await UpdatePricesAsync();
        sort.SelectedIndexChanged+=(s,e)=>{++quoteRun; RenderStock(); if(sort.SelectedIndex>=2)Say("按已有最高买价排序；未知价不计为零。选一行查价，或主动刷新整库。");};
        stock.CellDoubleClick+=(s,e)=>{if(e.RowIndex<0 || stock.Rows[e.RowIndex].Tag as string!=SingleSlug())return;var slug=SingleSlug();if(!String.IsNullOrEmpty(slug))try{System.Diagnostics.Process.Start("https://warframe.market/items/"+Uri.EscapeDataString(slug));}catch(Exception ex){Say("打开市场网页失败："+ex.Message);}};
        add.Click+=(s,e)=>EditDraft(true);
        find.Click+=(s,e)=>EditDraft(false); apply.Click+=(s,e)=>ConfirmScan(); clear.Click+=(s,e)=>{
            if(preview.Rows.Count>0 && MessageBox.Show(this,"清空未确认的扫描草稿？库存不会改变。","WfTool",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){ResetDraft(); tabs.SelectedIndex=0; Say("草稿已放弃。");}
        };
        Say("按名称或 slug 查账，再选中物品扣减或归零。截图未见不等于零。"); ReloadBook();
    }
    static Label Caption(string text,Color color){return new Label{Text=text,ForeColor=color,AutoSize=true,Margin=new Padding(6,8,6,4)};}
    static TableLayoutPanel MakeLayout(int rows){return new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows,Margin=Padding.Empty};}
    static TableLayoutPanel TwoRows(TabPage page){var p=MakeLayout(2);p.RowStyles.Add(new RowStyle(SizeType.AutoSize));p.RowStyles.Add(new RowStyle(SizeType.Percent,100));page.Controls.Add(p);return p;}
    static TabPage Page(string text){return new TabPage(text){Padding=new Padding(5),ForeColor=Ink,BackColor=Color.FromArgb(241,246,246)};}
    static FlowLayoutPanel Bar(){return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};}
    static Button ActionButton(string text){return new Button{Text=text,AutoSize=true,ForeColor=SystemColors.ControlText,UseVisualStyleBackColor=true};}
    static DataGridView Grid(){var g=new DataGridView();StyleGrid(g);return g;}
    static void StyleGrid(DataGridView g){g.Dock=DockStyle.Fill;g.AllowUserToAddRows=false;g.AllowUserToDeleteRows=false;g.RowHeadersVisible=false;g.MultiSelect=false;g.SelectionMode=DataGridViewSelectionMode.FullRowSelect;g.BackgroundColor=Color.White;g.ForeColor=Ink;g.BorderStyle=BorderStyle.FixedSingle;g.EnableHeadersVisualStyles=false;g.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;g.GridColor=Color.FromArgb(213,225,226);g.AllowUserToResizeRows=false;g.AllowUserToResizeColumns=false;g.AllowUserToOrderColumns=false;g.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;g.ColumnHeadersDefaultCellStyle.BackColor=Navy;g.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;g.DefaultCellStyle.SelectionBackColor=Teal;g.DefaultCellStyle.SelectionForeColor=Color.White;g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(242,248,248);g.RowTemplate.Height=28;}
    // Track the anchor in document coordinates so scrolling cannot move the start of the box.
    sealed class StockGrid : DataGridView {
        readonly Timer scroll=new Timer{Interval=65};
        Point down, pointer; int anchorY, anchorX; bool tracking, dragging, additive;
        HashSet<int> original; Rectangle band;
        public StockGrid(){DoubleBuffered=true;scroll.Tick+=(s,e)=>ScrollBand();}
        Rectangle Body(){var b=ClientRectangle; b.Inflate(-1,-1); b.Y+=ColumnHeadersHeight;b.Height-=ColumnHeadersHeight;
            foreach(Control c in Controls)if(c.Visible && c is VScrollBar)b.Width=Math.Min(b.Width,c.Left-b.Left);else if(c.Visible && c is HScrollBar)b.Height=Math.Min(b.Height,c.Top-b.Top);
            return b;}
        int Offset(){int i=FirstDisplayedScrollingRowIndex;return i<0?0:i*Rows[i].Height;}
        protected override void OnMouseDown(MouseEventArgs e){
            if(e.Button!=MouseButtons.Left){base.OnMouseDown(e);return;}
            if(e.Y<ColumnHeadersHeight)return;
            if(e.Clicks>1 || (ModifierKeys&Keys.Shift)!=0 || !Body().Contains(e.Location)){base.OnMouseDown(e);return;}
            Focus();down=pointer=e.Location;anchorY=e.Y+Offset();anchorX=e.X+HorizontalScrollingOffset;
            additive=(ModifierKeys&Keys.Control)!=0;original=new HashSet<int>(SelectedRows.Cast<DataGridViewRow>().Select(r=>r.Index));
            tracking=true;Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){if(!tracking){base.OnMouseMove(e);return;}pointer=e.Location;
            var d=SystemInformation.DragSize;if(!dragging && new Rectangle(down.X-d.Width/2,down.Y-d.Height/2,d.Width,d.Height).Contains(pointer))return;
            dragging=true;scroll.Start();PreviewBand();}
        void ScrollBand(){if(!dragging || Rows.Count==0)return;var b=Body();int delta=pointer.Y<=b.Top+10?-1:pointer.Y>=b.Bottom-10?1:0;
            int first=FirstDisplayedScrollingRowIndex;if(first<0)return;int target=Math.Max(0,Math.Min(Rows.Count-1,first+delta));
            if(first!=target)FirstDisplayedScrollingRowIndex=target;
            int dx=pointer.X<=b.Left+10?-16:pointer.X>=b.Right-10?16:0;
            if(dx!=0){int max=Math.Max(0,Columns.GetColumnsWidth(DataGridViewElementStates.Visible)-b.Width);HorizontalScrollingOffset=Math.Max(0,Math.Min(max,HorizontalScrollingOffset+dx));}
            PreviewBand();}
        protected override void OnScroll(ScrollEventArgs e){base.OnScroll(e);if(dragging)PreviewBand();}
        void PreviewBand(){var body=Body();int off=Offset(), y=Math.Max(body.Top,Math.Min(pointer.Y,body.Bottom-1));
            int x=Math.Max(body.Left,Math.Min(pointer.X,body.Right-1)), ax=anchorX-HorizontalScrollingOffset, ay=anchorY-off;
            band=Rectangle.Intersect(body,Rectangle.FromLTRB(Math.Min(ax,x),Math.Min(ay,y),Math.Max(ax,x)+1,Math.Max(ay,y)+1));
            int h=Rows.Count==0?1:Rows[0].Height,lo=(Math.Min(anchorY,y+off)-body.Top)/h,hi=(Math.Max(anchorY,y+off)-body.Top)/h;
            int width=Columns.GetColumnsWidth(DataGridViewElementStates.Visible);bool overlap=Math.Min(ax,x)+HorizontalScrollingOffset<width;
            for(int i=0;i<Rows.Count;i++){bool selected=(overlap && i>=lo && i<=hi) || (additive && original.Contains(i));if(Rows[i].Selected!=selected)Rows[i].Selected=selected;}Invalidate();}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(!dragging || band.IsEmpty)return;
            using(var fill=new SolidBrush(Color.FromArgb(46,SystemColors.Highlight)))e.Graphics.FillRectangle(fill,band);
            using(var pen=new Pen(SystemColors.Highlight))e.Graphics.DrawRectangle(pen,band.X,band.Y,band.Width-1,band.Height-1);}
        protected override void OnMouseUp(MouseEventArgs e){if(!tracking || e.Button!=MouseButtons.Left){base.OnMouseUp(e);return;}
            if(dragging){pointer=e.Location;PreviewBand();EndBand();return;}
            var hit=HitTest(down.X,down.Y);EndBand();if(hit.Type==DataGridViewHitTestType.Cell){
                // Delegate ordinary clicks (including Ctrl and the keyboard range anchor) to WinForms.
                base.OnMouseDown(new MouseEventArgs(e.Button,1,down.X,down.Y,0));base.OnMouseUp(e);
            }else if(!additive)ClearSelection();}
        void EndBand(){tracking=dragging=false;scroll.Stop();original=null;Capture=false;Invalidate();}
        public void CancelBand(){if(!tracking)return;var restore=original;bool changed=dragging;EndBand();
            if(changed)foreach(DataGridViewRow row in Rows)row.Selected=restore.Contains(row.Index);}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)CancelBand();}
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){if(tracking && keyData==Keys.Escape){CancelBand();return true;}return base.ProcessCmdKey(ref msg,keyData);}
        protected override void Dispose(bool disposing){if(disposing){CancelBand();scroll.Dispose();}base.Dispose(disposing);}
    }
    static void AddText(DataGridView g,string id,string title,int width,bool fill){g.Columns.Add(new DataGridViewTextBoxColumn{Name=id,HeaderText=title,MinimumWidth=width,Width=width,AutoSizeMode=fill?DataGridViewAutoSizeColumnMode.Fill:DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});}
    void Say(string text){if(!Closed)notice.Text=text;}

    // Reload only the local book; opening the page never triggers a market request.
    public void ReloadBook(){
        if(Closed)return; var old=prior;try{prior=book.Snapshot();}catch(Exception ex){Say("读取库存失败："+ex.GetBaseException().Message);return;}
        foreach(DataGridViewRow row in preview.Rows){string slug=market.Match(Convert.ToString(row.Cells["item"].Value));int a=0,b=0;
            bool existed=slug!=null && old.TryGetValue(slug,out a), exists=slug!=null && prior.TryGetValue(slug,out b); if(a!=b || existed!=exists)row.Cells["take"].Value=false; ShowEffect(row);}
        RenderStock();
    }
    void ShowEffect(DataGridViewRow row){
        string slug=market.Match(Convert.ToString(row.Cells["item"].Value)); int count,previous=0;
        var cell=row.Cells["effect"];cell.Style.ForeColor=SystemColors.WindowText;
        if(slug==null){cell.Value="待校正名称";return;} string before=prior.TryGetValue(slug,out previous)?previous.ToString():"未建账（未知）";
        if(!int.TryParse(Convert.ToString(row.Cells["qty"].Value),out count)||count<0){cell.Value=before+" → 待填";return;}
        cell.Value=before+" → "+count+(count<previous?" ↓ 覆盖减少":"");if(count<previous)cell.Style.ForeColor=Color.Firebrick;
    }
    void ResetDraft(){preview.Rows.Clear();imageId=Guid.NewGuid().ToString("N");}
    internal static string Fingerprint(Bitmap bitmap){
        var rect=new Rectangle(0,0,bitmap.Width,bitmap.Height);
        var bits=bitmap.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{using(var hash=SHA256.Create()){
            byte[] size=Encoding.ASCII.GetBytes(bitmap.Width.ToString(CultureInfo.InvariantCulture)+"x"+bitmap.Height.ToString(CultureInfo.InvariantCulture)+"\n");
            hash.TransformBlock(size,0,size.Length,size,0);byte[] line=new byte[checked(bitmap.Width*4)];
            for(int y=0;y<bitmap.Height;y++){Marshal.Copy(IntPtr.Add(bits.Scan0,checked(y*bits.Stride)),line,0,line.Length);hash.TransformBlock(line,0,line.Length,line,0);}
            hash.TransformFinalBlock(new byte[0],0,0);return Hex(hash.Hash);
        }}finally{bitmap.UnlockBits(bits);}
    }
    static string Hex(byte[] bytes){return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();}
    internal static string ScanKey(string id,IEnumerable<KeyValuePair<string,int>> rows){
        string canonical=id+"\n"+String.Join("\n",rows.Distinct().OrderBy(p=>p.Key,StringComparer.Ordinal).ThenBy(p=>p.Value).Select(p=>p.Key+"="+p.Value.ToString(CultureInfo.InvariantCulture)));
        using(var h=SHA256.Create())return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
    }
    internal static long? RankValue(int mode,int count,int? ducats,int? platinum){int? unit=mode<2?ducats:platinum;return !unit.HasValue?(long?)null:(long)unit.Value*(mode%2==1?count:1);}
    void RenderStock(){
        stock.CancelBand();
        var selected=new HashSet<string>(stock.SelectedRows.Cast<DataGridViewRow>().Select(r=>r.Tag as string));
        string current=stock.CurrentRow==null?null:stock.CurrentRow.Tag as string;
        bool keepEmpty=stock.Rows.Count>0 && selected.Count==0;
        DataGridViewRow focus=null;
        string term=SearchKey(query.Text);int mode=filter.SelectedIndex;
        var rows=prior.Where(p=>(mode!=1 || p.Value>0) && (mode!=2 || p.Value==0) && (term.Length==0 || SearchKey(p.Key).Contains(term) || SearchKey(market.Name(p.Key)).Contains(term))).Select(p=>{
            Market.BuyPrice q; prices.TryGetValue(p.Key,out q); var d=market.Ducats(p.Key);
            int? pt=q==null?(int?)null:q.Platinum;
            return new {Slug=p.Key,Name=market.Name(p.Key),Qty=p.Value,D=d,P=pt,Q=q,Score=RankValue(sort.SelectedIndex,p.Value,d,pt)};
        }).OrderByDescending(x=>x.Score.HasValue).ThenByDescending(x=>x.Score).ThenBy(x=>x.Name,StringComparer.CurrentCulture).ThenBy(x=>x.Slug,StringComparer.Ordinal);
        rendering=true;try{stock.Rows.Clear(); foreach(var x in rows){int i=stock.Rows.Add(x.Name,x.Qty==0?"0（已确认）":x.Qty.ToString(),ValueText(x.D),ValueText(x.P),ValueText(x.Q==null?null:x.Q.Ask),ValueText(x.Score),x.Q==null || x.Q.Utc==default(DateTime)?"—":x.Q.Utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),x.Q==null?"未查询":x.Q.Status);stock.Rows[i].Tag=x.Slug;stock.Rows[i].Cells["name"].ToolTipText=x.Slug;if(x.Slug==current || (focus==null && selected.Contains(x.Slug)))focus=stock.Rows[i];}
        if(stock.Rows.Count>0){stock.CurrentCell=(focus??stock.Rows[0]).Cells[0];stock.ClearSelection();
            foreach(DataGridViewRow r in stock.Rows)if(selected.Contains(r.Tag as string))r.Selected=true;
            if(!keepEmpty && selected.Count<=1 && stock.SelectedRows.Count==0)stock.CurrentRow.Selected=true;
        }}finally{rendering=false;}
        summary.Text=prior.Count==0?"尚无建账物品":stock.Rows.Count==0?"无符合条件的已建账物品":"显示 "+stock.Rows.Count+" / "+prior.Count+" 种";UpdateActions();
    }
    static string SearchKey(string text){return new string(text.Where(c=>!Char.IsWhiteSpace(c) && c!='_').Select(Char.ToLowerInvariant).ToArray());}
    string SingleSlug(){return stock.Rows.GetRowCount(DataGridViewElementStates.Selected)==1?stock.SelectedRows[0].Tag as string:null;}
    void UpdateActions(){string slug=SingleSlug();int n;quoteSelected.Enabled=slug!=null && !pendingQuotes.Contains(slug);zero.Enabled=reduce.Enabled=slug!=null && prior.TryGetValue(slug,out n) && n>0;}
    static string ValueText(long? value){return value.HasValue?value.Value.ToString(CultureInfo.CurrentCulture):"—";}
    async Task QuoteSelectedAsync(){
        string slug=SingleSlug();
        if(slug==null || !pendingQuotes.Add(slug))return;UpdateActions();Say("正在查询："+market.Name(slug)+"…");
        try{
            var q=await lookup(slug);if(Closed)return;prices[slug]=q;RenderStock();
            if(SingleSlug()==slug)Say(market.Name(slug)+"　最低卖："+ValueText(q.Ask)+"　最高买："+ValueText(q.Platinum)+"　"+q.Status+(q.Utc==default(DateTime)?"":"　"+q.Utc.ToLocalTime().ToString("HH:mm:ss")));
            else Say("已更新「"+market.Name(slug)+"」行情，未更改当前选项。");
        }catch(Exception ex){if(!Closed)Say(market.Name(slug)+" 行情查询失败："+ex.GetBaseException().Message);}
        finally{pendingQuotes.Remove(slug);if(!Closed)UpdateActions();}
    }
    async Task UpdatePricesAsync(){
        int run=++quoteRun; var slugs=prior.Keys.ToArray();
        try {
            for(int i=0;i<slugs.Length;i++){
                if(Closed || run!=quoteRun)return;
                Say(String.Format("正在查询在线买价 {0}/{1}…",i+1,slugs.Length));
                var quote=await lookup(slugs[i]);
                if(Closed || run!=quoteRun)return; prices[slugs[i]]=quote;
            }
            if(!Closed && run==quoteRun){RenderStock();Say(slugs.Length==0?"库存为空，无需查价。":"行情查询完成。— 表示未知或无买单，不计为 0。");}
        }catch(Exception ex){if(!Closed && run==quoteRun){RenderStock();Say("行情更新失败："+ex.GetBaseException().Message);}}
    }
    async Task ImportAsync(){using(var file=new OpenFileDialog{Filter="库存截图|*.png;*.jpg;*.jpeg;*.bmp",Title="WfTool"}){
        if(file.ShowDialog(this)!=DialogResult.OK)return;
        try{using(var bitmap=new Bitmap(file.FileName))await ScanBitmapAsync(bitmap);}catch(Exception ex){Say("打开截图失败："+ex.GetBaseException().Message);}
    }}
    public async Task ScanBitmapAsync(Bitmap bitmap){
        if(bitmap==null)throw new ArgumentNullException("bitmap"); if(Closed)return;
        if(scanning){Say("库存截图仍在识别，请稍后再试。");return;}
        tabs.SelectedIndex=1;
        if(preview.Rows.Count>0){Say("请先确认或放弃当前草稿，再扫描下一张。");return;}
        scanning=true;import.Enabled=false;tabs.TabPages[1].Enabled=false;
        try{using(var copy=new Bitmap(bitmap)){
            string lang=getLang(); Say("正在本机识别库存截图…");
            var result=await Task.Run(async()=>{imageId=Fingerprint(copy);return await InventoryVision.Scan(copy,lang,market).ConfigureAwait(false);}); if(Closed)return;
            foreach(var r in result){int i=preview.Rows.Add(false,(r.Suggested?"【补全待核对】":"")+r.Raw,r.Slug??r.Raw,r.Count);ShowEffect(preview.Rows[i]);}
            Say(preview.Rows.Count==0?"未识别到物品。可补一行手动填写，或换张截图。":"请核对名称、数量并勾选。确认将覆盖这些物品的持有数量，不影响其他物品。");
        }}catch(Exception ex){Say("库存识别失败："+ex.GetBaseException().Message);}finally{scanning=false;if(!Closed){import.Enabled=true;tabs.TabPages[1].Enabled=true;}}
    }
    // Only commit dialog edits on OK. Screenshot and manual rows share the same review/undo path.
    void EditDraft(bool add){
        if(scanning || !preview.EndEdit())return;
        var row=add?null:preview.CurrentRow;
        if(!add && row==null){Say("请先选择需要校正的行。");return;}
        using(var dialog=new ItemDialog(market,row==null?"":Convert.ToString(row.Cells["item"].Value),
            row==null?"1":Convert.ToString(row.Cells["qty"].Value))){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            if(add)row=preview.Rows[preview.Rows.Add(false,"（手动）",dialog.Slug,dialog.Quantity)];
            else {row.Cells["item"].Value=dialog.Slug;row.Cells["qty"].Value=dialog.Quantity;}
            row.Cells["take"].Value=false;ShowEffect(row);preview.CurrentCell=row.Cells["take"];
            Say("已更新草稿；请核对旧 → 新数量并勾选，再点「确认勾选行」写入库存。");
        }
    }
    internal sealed class ItemDialog : Form {
        readonly TextBox query=new TextBox{Dock=DockStyle.Fill}, quantity=new TextBox{Width=96};
        readonly ListBox hits=new ListBox{Dock=DockStyle.Fill,DisplayMember="Value"};
        readonly Button ok=ActionButton("确认到草稿"); readonly Market market;
        public string Slug {get;private set;} public int Quantity {get;private set;}
        public ItemDialog(Market market,string initial,string count){
            this.market=market;Text="WfTool";StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(565,350);MinimizeBox=false;MaximizeBox=false;
            var layout=MakeLayout(5);Controls.Add(layout);
            for(int i=0;i<5;i++)layout.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label{AutoSize=true,Text="输入中文名、英文名或市场 slug。多个结果请点选物品。"},0,0);
            layout.Controls.Add(query,0,1);layout.Controls.Add(hits,0,2);
            var bar=Bar();bar.Controls.Add(new Label{Text="持有总数量",AutoSize=true});bar.Controls.Add(quantity);layout.Controls.Add(bar,0,3);
            var buttons=Bar();var cancel=ActionButton("取消");cancel.DialogResult=DialogResult.Cancel;buttons.Controls.AddRange(new Control[]{ok,cancel});layout.Controls.Add(buttons,0,4);
            AcceptButton=ok;CancelButton=cancel;query.TextChanged+=(s,e)=>Search();quantity.TextChanged+=(s,e)=>ValidateChoice();hits.SelectedIndexChanged+=(s,e)=>ValidateChoice();
            ok.Click+=(s,e)=>{int n;if(hits.SelectedIndex<0 || !ParseCount(quantity.Text,out n))return;Slug=((KeyValuePair<string,string>)hits.SelectedItem).Key;Quantity=n;DialogResult=DialogResult.OK;};
            quantity.Text=count;query.Text=initial;Search();ActiveControl=query;query.SelectAll();
        }
        void Search(){
            string exact=market.Match(query.Text);hits.BeginUpdate();
            try{hits.Items.Clear();if(exact!=null)AddHit(exact,market.Name(exact));
                foreach(var pair in market.FindItems(query.Text))if(pair.Key!=exact)AddHit(pair.Key,pair.Value);
                if(exact!=null || hits.Items.Count==1)hits.SelectedIndex=0;
            }finally{hits.EndUpdate();}ValidateChoice();
        }
        void AddHit(string slug,string name){hits.Items.Add(new KeyValuePair<string,string>(slug,name+" / "+slug));}
        void ValidateChoice(){int n;ok.Enabled=hits.SelectedIndex>=0 && ParseCount(quantity.Text,out n);}
    }
    static bool ParseCount(string text,out int n){return Int32.TryParse(text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out n);}
    void ReduceStock(){ReviewReduction(false);}
    void ReviewReduction(bool all){
        string slug=SingleSlug();int old;
        if(slug==null || !prior.TryGetValue(slug,out old) || old<=0){Say("请选择数量大于零的库存物品。");return;}
        using(var dialog=new ReduceDialog(market.Name(slug)+" / "+slug,old,all)){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try{bool saved=book.TryApplyAudit(Guid.NewGuid().ToString("N"),slug,old,dialog.Remaining);ReloadBook();
                Say(saved?"已扣减："+market.Name(slug)+"，"+old+" → "+dialog.Remaining+"。可撤销。":"库存已变化，未扣减。请按最新数量重新确认。");
            }catch(Exception ex){Say("扣减失败："+ex.GetBaseException().Message);}
        }
    }
    internal sealed class ReduceDialog : Form {
        readonly TextBox amount=new TextBox{Width=95};readonly Label effect=new Label{AutoSize=true};readonly Button ok=ActionButton("确认扣减");
        public int Remaining {get;private set;}
        public ReduceDialog(string name,int old,bool all=false){
            Text="WfTool";StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(590,210);MinimizeBox=false;MaximizeBox=false;
            var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(6)};Controls.Add(p);
            p.Controls.Add(new Label{AutoSize=true,MaximumSize=new Size(550,0),Text="选中物品："+name+"（账本 "+old+" 件）"});
            p.Controls.Add(new Label{AutoSize=true,Text=all?"请先在游戏内确认已无此物品。截图中没有出现，不能作为归零依据。":"请在游戏内核实，再填写要从账本扣除的件数。"});
            var line=Bar();var zero=ActionButton("全部扣除（归零）");line.Controls.AddRange(new Control[]{new Label{Text="扣减数量",AutoSize=true},amount,zero});p.Controls.Add(line);p.Controls.Add(effect);
            var buttons=Bar();var cancel=ActionButton("取消");cancel.DialogResult=DialogResult.Cancel;buttons.Controls.AddRange(new Control[]{ok,cancel});p.Controls.Add(buttons);
            amount.TextChanged+=(s,e)=>{int n;ok.Enabled=ParseCount(amount.Text,out n) && n>0 && n<=old;
                effect.Text=ok.Enabled?"确认后："+old+" → "+(old-n):"请输入 1 到 "+old+" 之间的整数。";};
            zero.Click+=(s,e)=>amount.Text=old.ToString(CultureInfo.InvariantCulture);
            ok.Click+=(s,e)=>{int n;if(!ParseCount(amount.Text,out n)||n<=0||n>old)return;Remaining=old-n;DialogResult=DialogResult.OK;};
            AcceptButton=all?cancel:ok;CancelButton=cancel;amount.Text=all?old.ToString(CultureInfo.InvariantCulture):"1";amount.ReadOnly=all;zero.Visible=!all;ok.Text=all?"已核实，确认归零":"确认扣减";ActiveControl=all?(Control)cancel:amount;amount.SelectAll();
        }
    }
    void SelectAllRows(){
        if(scanning || !preview.EndEdit())return;
        foreach(DataGridViewRow r in preview.Rows)r.Cells["take"].Value=true;
        Say("已全选 "+preview.Rows.Count+" 行，尚未写入。请核对名称、数量和覆盖效果，再点「确认添加」。");
    }
    static bool TryQuantity(DataGridViewRow r,out int qty){return int.TryParse(Convert.ToString(r.Cells["qty"].Value).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out qty);}
    void ConfirmScan(){
        if(scanning || !preview.EndEdit())return;var changes=new List<KeyValuePair<string,int>>();
        foreach(DataGridViewRow r in preview.Rows){if(!Object.Equals(r.Cells["take"].Value,true))continue;
            string slug=market.Match(Convert.ToString(r.Cells["item"].Value));int qty;
            if(slug==null){preview.CurrentCell=r.Cells["item"];Say("无法匹配第 "+(r.Index+1)+" 行名称，请点「查找名称」或填写完整 slug。");return;}
            if(!TryQuantity(r,out qty)){preview.CurrentCell=r.Cells["qty"];Say("请为第 "+(r.Index+1)+" 行填写有效的非负整数持有数量。");return;}
            changes.Add(new KeyValuePair<string,int>(slug,qty));
        }
        if(changes.Count==0){Say("请先勾选要写入库存的行。");return;}
        try{
            var items=new Dictionary<string,int>();
            foreach(var change in changes){int count;
                if(items.TryGetValue(change.Key,out count) && count!=change.Value){Say("同一物品有不同的持有数量："+market.Name(change.Key)+"。请校正或取消勾选冲突行。");return;}
                items[change.Key]=change.Value;
            }
            int decreases=items.Count(p=>prior.ContainsKey(p.Key) && p.Value<prior[p.Key]);
            string prompt=String.Format("将按勾选的 {0} 行写入 {1} 种物品的持有数量。已有数量会被覆盖，不会累加；其他物品不变。",changes.Count,items.Count);
            if(decreases>0)prompt+="\n其中 "+decreases+" 种物品的数量将减少。";
            if(!confirmDraft(prompt+"\n确认添加到库存？"))return;
            bool changed=book.ApplyScan(ScanKey(imageId,changes),changes);
            for(int i=preview.Rows.Count-1;i>=0;i--)if(Object.Equals(preview.Rows[i].Cells["take"].Value,true))preview.Rows.RemoveAt(i);
            if(preview.Rows.Count==0){ResetDraft();tabs.SelectedIndex=0;}
            ReloadBook();Say((changed?"已记录本次确认，可撤销。":"重复扫描或数量没有变化；库存未更改。")+(preview.Rows.Count>0?"剩余未勾选行保留在草稿中。":""));
        }
        catch(Exception ex){Say("库存未确认："+ex.GetBaseException().Message);}
    }
    void UndoLast(){try{bool changed=book.Undo();ReloadBook();Say(changed?"已撤销最近一次库存变更。":"没有可撤销的库存变更。");}catch(Exception ex){Say("撤销失败："+ex.GetBaseException().Message);}}
}
}