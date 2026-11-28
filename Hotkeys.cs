using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security;
using System.Windows.Forms;

namespace RelicInfo {
// Owns one HWND's hotkeys. Construct, use and dispose on the window's UI thread.
internal sealed class Hotkeys : IDisposable {
    readonly int first;
    readonly Keys defaultKey;
    readonly string actionName;
    internal Hotkeys Peer;
    internal Recorder OpenRecorder;
    const uint NoRepeat = 0x4000;
    readonly IntPtr window;
    readonly string path;
    int active, extra;
    uint modifiers = 2;
    Keys key = Keys.F8;
    bool disposed;

    public Hotkeys(IntPtr window) : this(window, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hotkey.txt")) {}
    internal Hotkeys(IntPtr window, string path) : this(window,path,false) {}
    internal static Hotkeys WindowShortcut(IntPtr window) {
        return new Hotkeys(window, Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"window-hotkey.txt"),true);
    }
    internal Hotkeys(IntPtr window,string path,bool summon) {
        first = summon ? 0x5252 : 0x5250;
        defaultKey = key = summon ? Keys.F9 : Keys.F8;
        actionName = summon ? "唤出主窗口" : "识别";
        if (window == IntPtr.Zero) throw new ArgumentException("需要有效的窗口句柄。", "window");
        this.window = window;
        this.path = path;
    }
    public bool IsRegistered { get { return active != 0; } }
    public string DisplayName { get { return Name(modifiers, key); } }
    static string Name(uint m, Keys k) {
        return ((m & 2) != 0 ? "Ctrl+" : "") + ((m & 1) != 0 ? "Alt+" : "") + ((m & 4) != 0 ? "Shift+" : "") +
            (k >= Keys.D0 && k <= Keys.D9 ? ((char)(int)k).ToString() : k.ToString());
    }
    static bool Valid(uint m, Keys k) {
        return m <= 7 && ((k >= Keys.F1 && k <= Keys.F11) || (m != 0 && ((k >= Keys.A && k <= Keys.Z) || (k >= Keys.D0 && k <= Keys.D9))));
    }
    static bool StorageError(Exception e) { return e is IOException || e is UnauthorizedAccessException || e is SecurityException; }
    void CheckOpen() { if (disposed) throw new ObjectDisposedException("Hotkeys"); }

    public bool TryStart(out string error) {
        CheckOpen(); error = null;
        if (IsRegistered) return true;
        modifiers = 2; key = defaultKey;
        try {
            string[] parts = File.ReadAllText(path).Trim().Split(':');
            uint m, k;
            if (parts.Length == 2 && UInt32.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out m) &&
                    UInt32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out k) && Valid(m, (Keys)k)) {
                modifiers = m; key = (Keys)k;
            } else error = "快捷键设置无效，已改用 " + DisplayName + "。";
        } catch (FileNotFoundException) {} catch (DirectoryNotFoundException) {}
        catch (Exception e) { if (!StorageError(e)) throw; error = "无法读取快捷键设置，已改用 " + DisplayName + "：" + e.Message; }
        string registrationError;
        if (Apply(modifiers, key, false, out registrationError)) return true;
        error = (error ?? "") + registrationError;
        return false;
    }
    void Save(uint m, Keys k) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(temp, String.Format(CultureInfo.InvariantCulture, "{0}:{1}", m, (uint)k));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        } finally { try { File.Delete(temp); } catch (Exception e) { if (!StorageError(e)) throw; } }
    }
    internal bool TrySet(uint m, Keys k, out string error) { return Apply(m, k, true, out error); }
    bool Apply(uint m, Keys k, bool save, out string error) {
        CheckOpen(); error = null;
        if (!Valid(m,k)) { error = "请选择 F1 至 F11，或带修饰键的字母、数字。"; return false; }
        bool same = IsRegistered && modifiers == m && key == k;
        if (Peer != null && Peer.IsRegistered && Peer.modifiers == m && Peer.key == k) {
            error = Name(m,k) + " 已用于「" + Peer.actionName + "」，请选择其他组合。"; return false;
        }
        int next = active == first ? first+1 : first;
        if (extra != 0) {
            if (!Desktop.UnregisterHotKey(window, extra)) { error = "无法释放备用快捷键，请重启应用后重试。"; return false; }
            extra = 0;
        }
        // Acquire a different ID before touching the old one: a conflict cannot disable it.
        if (!same && !Desktop.RegisterHotKey(window,next,m | NoRepeat,(uint)k)) {
            error = "无法注册 " + Name(m,k) + "，可能已被其他程序占用。" + (IsRegistered ? "原快捷键仍有效。" : "请另选快捷键。"); return false;
        }
        if (save) try { Save(m,k); }
        catch (Exception e) {
            if (!same && !Desktop.UnregisterHotKey(window,next)) extra = next;
            if (!StorageError(e)) throw;
            error = "无法保存快捷键，未应用更改。请检查程序目录写入权限及磁盘空间：" + e.Message; return false;
        }
        if (!same) {
            if (IsRegistered && !Desktop.UnregisterHotKey(window,active)) extra = active;
            active = next; modifiers = m; key = k;
        }
        return true;
    }
    public bool Matches(Message message) {
        if (!IsRegistered || message.HWnd != window || message.Msg != 0x312 || message.WParam != new IntPtr(active)) return false;
        long data = message.LParam.ToInt64();
        return (data & 0xbfff) == modifiers && ((data >> 16) & 0xffff) == (uint)key;
    }
    internal Keys KeyData {get{return key | ((modifiers&1)!=0?Keys.Alt:Keys.None) | ((modifiers&2)!=0?Keys.Control:Keys.None) | ((modifiers&4)!=0?Keys.Shift:Keys.None);}}
    internal sealed class Recorder : Form {
        internal Action<Keys> CaptureKey;
        protected override bool ProcessCmdKey(ref Message msg, Keys data) {
            Keys k=data & Keys.KeyCode;
            if(k==Keys.Escape || k==Keys.Enter || k==Keys.Tab || (data==(Keys.Alt|Keys.F4))) return base.ProcessCmdKey(ref msg,data);
            if(CaptureKey!=null) CaptureKey(data); return true;
        }
    }
    public bool Choose(IWin32Window owner) {
        CheckOpen(); using(var d=new Recorder()){d.Text="录制"+actionName+"快捷键";d.FormBorderStyle=FormBorderStyle.FixedDialog;d.StartPosition=FormStartPosition.CenterParent;d.MinimizeBox=d.MaximizeBox=d.ShowInTaskbar=false;d.ClientSize=new Size(425,155);
        uint m=modifiers;Keys k=key;
        var hint=new Label{Left=14,Top=12,Width=395,Height=40,Text="直接按下新的组合键，然后保存。支持 F1–F11，或 Ctrl / Alt / Shift 搭配字母、数字。Esc 取消。"};
        var value=new Label{Left=14,Top=60,Width=398,Height=42,Text="当前："+DisplayName};var ok=new Button{Text="保存",Left=242,Top=112};var cancel=new Button{Text="取消",Left=328,Top=112,DialogResult=DialogResult.Cancel};
        d.CaptureKey=data=>{Keys main=data&Keys.KeyCode;if(main==Keys.ControlKey||main==Keys.ShiftKey||main==Keys.Menu)return;uint mods=(uint)(((data&Keys.Control)!=0?2:0)|((data&Keys.Alt)!=0?1:0)|((data&Keys.Shift)!=0?4:0));if(!Valid(mods,main)){ok.Enabled=false;value.Text="不支持这个按键，请重新按。";return;}m=mods;k=main;ok.Enabled=true;value.Text="待保存："+Name(m,k);};
        ok.Click+=delegate{string error;if(TrySet(m,k,out error))d.DialogResult=DialogResult.OK;else value.Text=error;};d.Controls.AddRange(new Control[]{hint,value,ok,cancel});d.AcceptButton=ok;d.CancelButton=cancel;OpenRecorder=d;try{return d.ShowDialog(owner)==DialogResult.OK;}finally{OpenRecorder=null;}}
    }
    public void Dispose() {
        if (disposed) return;
        if (extra != 0) Desktop.UnregisterHotKey(window,extra);
        if (IsRegistered) Desktop.UnregisterHotKey(window,active);
        active = extra = 0; disposed = true;
    }
}
}
