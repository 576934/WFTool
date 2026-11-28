using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelicInfo {
// An audit is a read-only draft until an individual row is explicitly confirmed.
internal sealed class AuditDraft {
    internal sealed class Row {
        internal readonly string Slug;
        internal readonly int Before;
        internal readonly int? Seen;
        internal Row(string slug, int before, int? seen) { Slug=slug; Before=before; Seen=seen; }
    }
    readonly Dictionary<string,int> baseline, counts = new Dictionary<string,int>();
    readonly HashSet<string> unknown = new HashSet<string>();
    readonly SortedSet<string> pages = new SortedSet<string>(StringComparer.Ordinal);
    readonly SortedSet<string> conflicts = new SortedSet<string>(StringComparer.Ordinal);
    internal int UnknownCount, UnmatchedCount, EmptyPages;
    internal AuditDraft(Dictionary<string,int> baseline) { this.baseline=new Dictionary<string,int>(baseline); }
    internal void AddPage(string hash, IList<StockScan> rows) {
        if(!pages.Add(hash)) return;
        if(rows.Count==0) EmptyPages++;
        foreach(var item in rows) {
            if(item.Suggested || String.IsNullOrWhiteSpace(item.Slug)) { UnmatchedCount++; continue; }
            if(!item.Count.HasValue || item.Count.Value<0) { unknown.Add(item.Slug); UnknownCount++; continue; }
            int prior;
            if(counts.TryGetValue(item.Slug,out prior) && prior!=item.Count.Value) conflicts.Add(item.Slug);
            counts[item.Slug]=item.Count.Value;
        }
    }
    internal int PageCount { get { return pages.Count; } }
    internal List<Row> Review() {
        if(conflicts.Count>0) throw new InvalidDataException("同一物品出现冲突数量："+String.Join("、",conflicts)+"。请重新选择同一时刻的库存截图。");
        if(pages.Count==0 || EmptyPages>0 || counts.Count+unknown.Count==0) throw new InvalidDataException("有页面未识别为库存，或没有任何匹配项；不能据此盘点。");
        var list=new List<Row>();
        foreach(var p in baseline.OrderBy(p=>p.Key,StringComparer.Ordinal)) {
            if(p.Value<=0 || unknown.Contains(p.Key)) continue;
            int seen;
            if(!counts.TryGetValue(p.Key,out seen)) list.Add(new Row(p.Key,p.Value,null));
            else if(seen<p.Value) list.Add(new Row(p.Key,p.Value,seen));
        }
        return list;
    }
    internal string Key(Row row) {
        using(var sha=SHA256.Create()) return "audit-v1:"+Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(String.Join("\n",pages))))+":"+row.Slug;
    }
}

public sealed class InventoryAudit : Form {
    readonly Market market;
    readonly InventoryBook book;
    readonly string lang;
    readonly Button start=Btn("开始完整盘点：选择全部截图…"), confirm=Btn("核对并确认此项…"), skip=Btn("跳过此项");
    readonly Label status=new Label { AutoSize=true, Dock=DockStyle.Fill, Padding=new Padding(4) };
    readonly DataGridView grid=new DataGridView { Dock=DockStyle.Fill, ReadOnly=true, RowHeadersVisible=false, AllowUserToAddRows=false, AllowUserToDeleteRows=false, MultiSelect=false, SelectionMode=DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill };
    AuditDraft draft;
    bool busy;
    static Button Btn(string label) { return new Button { Text=label, AutoSize=true }; }
    public InventoryAudit(Market market, InventoryBook book, string lang) {
        if(market==null || book==null || String.IsNullOrWhiteSpace(lang)) throw new ArgumentException("需要账本、物品目录和 OCR 语言。");
        this.market=market; this.book=book; this.lang=lang;
        Text="WfTool · 完整库存盘点"; StartPosition=FormStartPosition.CenterParent; ClientSize=new Size(820,470); MinimumSize=new Size(640,360);
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=5, Padding=new Padding(8) };
        for(int i=0;i<5;i++) layout.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label {AutoSize=true,Text="请清除游戏内筛选，截全当前库存的所有页。缺页或识别遗漏会产生未见项；未见不代表零。"},0,0);
        layout.Controls.Add(start,0,1); layout.Controls.Add(grid,0,2); layout.Controls.Add(status,0,3);
        var bar=new FlowLayoutPanel { Dock=DockStyle.Fill,AutoSize=true }; layout.Controls.Add(bar,0,4);
        var close=Btn("关闭"); bar.Controls.AddRange(new Control[]{confirm,skip,close}); close.Click+=(s,e)=>Close();
        grid.Columns.Add("item","物品"); grid.Columns.Add("before","账本"); grid.Columns.Add("seen","截图"); grid.Columns.Add("result","处理状态"); grid.Columns[0].FillWeight=190;
        status.Text="尚未开始。关闭或跳过不会写入未确认项。";
        grid.CurrentCellChanged+=(s,e)=>Buttons(); Buttons();
        start.Click+=async(s,e)=>await BeginAsync(); skip.Click+=(s,e)=>FinishRow("已跳过"); confirm.Click+=(s,e)=>Confirm();
    }
    void Buttons() { confirm.Enabled=skip.Enabled=!busy && draft!=null && grid.CurrentRow!=null && grid.CurrentRow.Tag is AuditDraft.Row; }
    async Task BeginAsync() {
        if(busy) return;
        using(var picker=new OpenFileDialog { Multiselect=true, Filter="库存截图|*.png;*.jpg;*.jpeg;*.bmp",Title="选择同一时间的全部库存页面" }) {
            if(picker.ShowDialog(this)!=DialogResult.OK) return;
            busy=true; start.Enabled=false; draft=null; grid.Rows.Clear(); Buttons();
            try {
                var next=new AuditDraft(book.Snapshot()); string[] files=picker.FileNames;
                for(int i=0;i<files.Length;i++) {
                    status.Text=String.Format("本地识别 {0}/{1}：{2}",i+1,files.Length,Path.GetFileName(files[i]));
                    string path=files[i];
                    await Task.Run(async delegate {
                        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) using(var sha=SHA256.Create()) {
                            string hash=Convert.ToBase64String(sha.ComputeHash(stream)); stream.Position=0;
                            using(var bitmap=new Bitmap(stream)) next.AddPage(hash,await InventoryVision.Scan(bitmap,lang,market).ConfigureAwait(false));
                        }
                    });
                    if(IsDisposed || Disposing) return;
                }
                string summary=String.Format("已读 {0} 张不同截图；数量未知 {1} 行，未匹配 {2} 行（均不作为减少依据）。",next.PageCount,next.UnknownCount,next.UnmatchedCount);
                List<AuditDraft.Row> review;
                try { review=next.Review(); } catch(InvalidDataException ex) { status.Text=summary+"\r\n已拒绝本次盘点："+ex.Message; return; }
                foreach(var row in review) {
                    var index=grid.Rows.Add(market.Name(row.Slug),row.Before,row.Seen.HasValue?row.Seen.ToString():"未识别到",row.Seen.HasValue?"减少 · 待核对":"未见 · 默认保留"); grid.Rows[index].Tag=row;
                }
                draft=next; grid.ClearSelection(); grid.CurrentCell=null;
                status.Text=summary+"\r\n待人工核对 "+review.Count+" 项；只处理减少和未见项，不导入新增或增加项。";
            } catch(Exception ex) { if(!IsDisposed && !Disposing) status.Text="未生成盘点草稿："+ex.GetBaseException().Message; }
            finally { if(!IsDisposed && !Disposing) { busy=false; start.Enabled=true; Buttons(); } }
        }
    }
    void FinishRow(string result) {
        var line=grid.CurrentRow; if(line==null || !(line.Tag is AuditDraft.Row)) return;
        line.Tag=null; line.Cells[3].Value=result; Buttons();
    }
    void Confirm() {
        var row=grid.CurrentRow==null?null:grid.CurrentRow.Tag as AuditDraft.Row;
        if(row==null || draft==null || busy) return;
        string text=row.Seen.HasValue?"请对照游戏内实际持有数量。":"缺页、筛选或未匹配都可能造成未见。您已在游戏内逐项核实，该物品实际持有为零吗？";
        text+="\r\n"+market.Name(row.Slug)+" ("+row.Slug+")："+row.Before+" → "+(row.Seen??0)+"\r\n确认修改此项账本？";
        if(MessageBox.Show(this,text,"WfTool · 逐项确认",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        try { FinishRow(book.TryApplyAudit(draft.Key(row),row.Slug,row.Before,row.Seen??0)?"已确认写入":"未写入：已处理或账本已变"); }
        catch(Exception ex) { status.Text="提交失败，请检查账本后重试："+ex.GetBaseException().Message; }
    }
}
}
