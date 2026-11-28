using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RelicInfo {
internal sealed class WorldEntry { internal string Group, Title, Detail; internal DateTime? ExpiresUtc; }
internal sealed class WorldSnapshot { internal string Status; internal DateTime FetchedUtc; internal List<WorldEntry> Entries = new List<WorldEntry>(); }
internal static partial class WorldFeed {
    const string Source = "https://api.warframe.com/cdn/worldState.php";
    const int Limit = 4*1024*1024;
    static readonly DateTime Epoch = new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
    static readonly object Gate = new object();
    static string lastJson, lastError;
    static DateTime lastTry;
    static string CachePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"worldstate-v1.json"); } }
    static string Download() {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
        var req=(HttpWebRequest)WebRequest.Create(Source); req.Timeout=6500; req.ReadWriteTimeout=6500; req.UserAgent="WfTool/1.7.8";
        req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        using(var resp=req.GetResponse()) using(var s=resp.GetResponseStream()) using(var m=new MemoryStream()) {
            var buf=new byte[16384]; int n; var timer=System.Diagnostics.Stopwatch.StartNew();
            while((n=s.Read(buf,0,buf.Length))!=0) { if(m.Length+n>Limit || timer.ElapsedMilliseconds>8000)throw new IOException(); m.Write(buf,0,n); }
            return Encoding.UTF8.GetString(m.ToArray());
        }
    }
    static void Save(string json) {
        string temp=CachePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(temp,json,new UTF8Encoding(false)); if(File.Exists(CachePath))File.Replace(temp,CachePath,null);else File.Move(temp,CachePath); }
        catch(IOException){} catch(UnauthorizedAccessException){} finally {try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    static object Get(object d,string k) { var m=d as Dictionary<string,object>; object v;return m!=null&&m.TryGetValue(k,out v)?v:null; }
    static string Str(object d,string k) { return Convert.ToString(Get(d,k),CultureInfo.InvariantCulture); }
    static DateTime? Unix(object val,bool ms) { long n; if(!long.TryParse(Convert.ToString(val,CultureInfo.InvariantCulture),out n)||n<0||n>(ms?4102444800000L:4102444800L))return null;return ms?Epoch.AddMilliseconds(n):Epoch.AddSeconds(n); }
    static DateTime? Time(object row,string key) { var d=Get(Get(row,key),"$date");return Unix(Get(d,"$numberLong")??d,true); }
    static void Add(WorldSnapshot s,string group,string title,string detail,DateTime? until) { s.Entries.Add(new WorldEntry{Group=group,Title=title,Detail=detail,ExpiresUtc=until}); }
    static string Mission(string id) {
        switch(id){case "MT_CAPTURE":return "捕获";case "MT_EXTERMINATION":return "歼灭";case "MT_DEFENSE":return "防御";case "MT_MOBILE_DEFENSE":return "移动防御";case "MT_RESCUE":return "救援";case "MT_SURVIVAL":return "生存";case "MT_TERRITORY":return "拦截";case "MT_SABOTAGE":return "破坏";case "MT_EXCAVATE":return "挖掘";case "MT_INTEL":return "间谍";case "MT_ASSASSINATION":return "刺杀";case "MT_HIVE":return "清巢";case "MT_ARTIFACT":return "中断";case "MT_ALCHEMY":return "炼金";case "MT_CORRUPTION":return "虚空洪流";case "MT_SECTOR":return "黑暗地带";case "MT_ASSAULT":return "强袭";case "MT_VOID_CASCADE":return "虚空覆涌";case "MT_ASCENSION":return "升天";case "MT_EVACUATION":return "叛逃";case "MT_RETRIEVAL":return "劫持";case "MT_PURIFY":return "Infested 资源回收";default:return id.Length==0?"任务类型未提供":id;}
    }
    static string Tier(string t) { switch(t){case "VoidT1":return "古纪";case "VoidT2":return "前纪";case "VoidT3":return "中纪";case "VoidT4":return "后纪";case "VoidT5":return "安魂";case "VoidT6":return "全能";default:return t.Length>0?t:"纪元未提供";} }
    static string Reward(object m){var rew=Get(m,"missionReward");var parts=new List<string>();string cr=Str(rew,"credits");if(cr.Length>0&&cr!="0")parts.Add(cr+" 现金");var items=Get(rew,"countedItems") as object[];if(items!=null)foreach(var i in items){string key=Str(i,"ItemType");if(key.Length==0)continue;string name=key.Substring(key.LastIndexOf('/')+1);switch(name){case "UtilityUnlocker":name="特殊功能槽连接器";break;case "WeaponUtilityUnlocker":name="特殊功能武器连接器";break;case "Forma":name="福马";break;case "OrokinCatalyst":name="奥罗金催化剂";break;case "OrokinReactor":name="奥罗金反应堆";break;}parts.Add(name+" ×"+Str(i,"ItemCount"));}return parts.Count>0?" · "+String.Join("、",parts.ToArray()):"";}
    static void Missions(WorldSnapshot s,object root,string field,bool alerts,DateTime now,bool fresh) {
        var list=Get(root,field) as object[];var malformed=new HashSet<string>();int start=s.Entries.Count;
        if(list!=null)foreach(var item in list) {
            string g=alerts?"警报":Object.Equals(Get(item,"Hard"),true)?"钢铁裂缝":"普通裂缝";
            var exp=Time(item,"Expiry");var act=Time(item,"Activation");if(!exp.HasValue||!act.HasValue){malformed.Add(g);continue;}if(exp<=now||act>now)continue;
            var m=alerts?Get(item,"MissionInfo"):item;string node=Str(m,alerts?"location":"Node");if(node.Length==0){malformed.Add(g);continue;}
            string type=Mission(Str(m,alerts?"missionType":"MissionType"));
            string title=alerts?type:Tier(Str(m,"Modifier"))+" · "+type;
            Add(s,g,title,NodeName(node)+(alerts?Reward(m):""),exp);
        }
        if(!alerts) {
            var storms=Get(root,"VoidStorms") as object[];
            if(storms!=null)foreach(var item in storms) {
                var exp=Time(item,"Expiry");var act=Time(item,"Activation");string node=Str(item,"Node");
                if(!exp.HasValue||!act.HasValue||node.Length==0){malformed.Add("普通裂缝");continue;}
                if(exp>now&&act<=now)Add(s,"普通裂缝",Tier(Str(item,"ActiveMissionTier"))+" · 虚空风暴",NodeName(node),exp);
            }
        }
        foreach(string g in alerts?new[]{"警报"}:new[]{"普通裂缝","钢铁裂缝"}) {
            bool any=s.Entries.FindIndex(start,e=>e.Group==g)>=0;
            if(!any||malformed.Contains(g)) Add(s,g,list==null||malformed.Contains(g)?"数据不完整":fresh?"当前无活动":"暂无可验证的当前活动",list==null?"官方数据未提供此栏目":malformed.Contains(g)?"已略过缺少节点或时间的记录":fresh?"本次官方快照中没有进行中的活动":"无法根据旧快照确认是否有新活动",null);
        }
    }
    static void Cycles(WorldSnapshot s,object root,DateTime now) {
        var list=Get(root,"SyndicateMissions") as object[];DateTime? end=null;
        if(list!=null)foreach(var item in list)if(Str(item,"Tag")=="CetusSyndicate") {var x=Time(item,"Expiry");var a=Time(item,"Activation");if(x>now&&x<=now.AddMinutes(151)&&a<=now){end=x;break;}}
        bool night=end.HasValue&&now>=end.Value.AddMinutes(-50); DateTime? phase=end.HasValue?(night?end:end.Value.AddMinutes(-50)):null;
        Add(s,"开放世界","夜灵平野",end.HasValue?(night?"夜晚":"白昼"):"当前赏金周期未提供",phase);
        var anchor=new DateTime(2018,11,10,8,13,48,DateTimeKind.Utc);long span=(now-anchor).Ticks%(1600L*TimeSpan.TicksPerSecond);if(span<0)span+=1600L*TimeSpan.TicksPerSecond;
        bool warm=span<400L*TimeSpan.TicksPerSecond;
        Add(s,"开放世界","奥布山谷",(warm?"温暖":"寒冷")+" · 按固定周期推算",now.AddTicks((warm?400L:1600L)*TimeSpan.TicksPerSecond-span));
        Add(s,"开放世界","魔胎之境",end.HasValue?(night?"秩序（Vome）":"混乱（Fass）"):"当前赏金周期未提供",phase);
    }
    internal static WorldSnapshot Parse(string json,DateTime now,bool cached) {
        var root=new JavaScriptSerializer{MaxJsonLength=Limit}.DeserializeObject(json);var stamp=Unix(Get(root,"Time"),false);
        if(!stamp.HasValue||stamp>now.AddMinutes(5))throw new InvalidDataException("官方时间戳无效");
        bool fresh=stamp>=now.AddMinutes(-15);var s=new WorldSnapshot{FetchedUtc=stamp.Value,Status=(cached?"缓存":"PC 官方世界状态")+(fresh?"":" · 快照已过时")};
        Missions(s,root,"ActiveMissions",false,now,fresh&&!cached);Missions(s,root,"Alerts",true,now,fresh&&!cached);Cycles(s,root,now);return s;
    }
    internal static WorldSnapshot Load(bool force) {
        var rotation=Task.Factory.StartNew(()=>RotationFeed.Current(DateTime.UtcNow),System.Threading.CancellationToken.None,TaskCreationOptions.None,TaskScheduler.Default);
        WorldSnapshot s=null;
        lock(Gate) {
            var now=DateTime.UtcNow;
            if(lastJson==null&&lastTry==DateTime.MinValue)try{var f=new FileInfo(CachePath);if(f.Exists&&f.Length<=Limit){string text=File.ReadAllText(CachePath);Parse(text,now,true);lastJson=text;}}catch(Exception){}
            if(force||now-lastTry>=TimeSpan.FromSeconds(60)){lastTry=now;try{string text=Download();now=DateTime.UtcNow;s=Parse(text,now,false);lastJson=text;lastError=null;Save(text);}catch(Exception){lastError="官方接口连接失败或响应无效";}}
            if(s==null&&lastJson!=null)s=Parse(lastJson,DateTime.UtcNow,lastError!=null);
            if(s==null){s=new WorldSnapshot{Status=lastError??"无官方快照"};Missions(s,null,"ActiveMissions",false,now,false);Missions(s,null,"Alerts",true,now,false);Cycles(s,null,now);}else if(lastError!=null)s.Status=lastError+" · "+s.Status;
        }
        try{s.Entries.AddRange(rotation.Result);}catch(AggregateException){foreach(string g in new[]{"仲裁","钢铁侵袭"})Add(s,g,"轮换表暂不可用","未提供可验证的任务",null);} return s;
    }
    // WFCD/warframe-worldstate-data zh/solNodes.json, blob 7ba9647ce899962a5ab0549ab1b485ea069e857c.
    /* The MIT License (MIT)

Copyright (c) 2016 Matej Voboril

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE. */
    static readonly Dictionary<string,string[]> Nodes = MakeNodes();
    static Dictionary<string,string[]> MakeNodes() {
        var d = new Dictionary<string,string[]>();
        foreach(string line in NodeData.Split('\n')) { var p=line.TrimEnd('\r').Split('|'); d[p[0]]=p; }
        return d;
    }
    internal static string NodeName(string key) { string[] p; return key!=null && Nodes.TryGetValue(key,out p) ? p[1] : String.IsNullOrEmpty(key)?"未知节点":"节点 "+key; }
    internal static string NodeMission(string key) { string[] p; return key!=null && Nodes.TryGetValue(key,out p)?p[2]:""; }
    const string NodeData = @"SolNode0|SolNode0|远古惩戒
SolNode1|Galatea (海王星)|捕获
SolNode2|Aphrodite (金星)|移动防御
SolNode3|Cordelia (天王星)|远古惩戒
SolNode4|Acheron (冥王星)|歼灭
SolNode5|Perdita (天王星)|远古惩戒
SolNode6|Despina (海王星)|挖掘
SolNode7|Epimetheus (土星)|远古惩戒
SolNode8|Nix (冥王星)|远古惩戒
SolNode9|Rosalind (天王星)|间谍
SolNode10|Thebe (木星)|破坏
SolNode11|Tharsis (火星)|移动防御
SolNode12|Elion (水星)|捕获
SolNode13|Bianca (天王星)|远古惩戒
SolNode14|Ultor (火星)|歼灭
SolNode15|Pacific (地球)|救援
SolNode16|Augustus (火星)|挖掘
SolNode17|Proteus (海王星)|防御
SolNode18|Rhea (土星)|拦截
SolNode19|Enceladus (土星)|破坏
SolNode20|Telesto (土星)|歼灭
SolNode21|Narcissus (冥王星)|歼灭
SolNode22|Tessera (金星)|防御
SolNode23|Cytherean (金星)|拦截
SolNode24|Oro (地球)|刺杀
SolNode25|Callisto (木星)|拦截
SolNode26|Lith (地球)|防御
SolNode27|E Prime (地球)|歼灭
SolNode28|Terminus (水星)|破坏
SolNode29|Oberon (天王星)|远古惩戒
SolNode30|Olympus (火星)|中断
SolNode31|Anthe (土星)|救援
SolNode32|Tethys (土星)|刺杀
SolNode33|Ariel (天王星)|捕获
SolNode34|Sycorax (天王星)|歼灭
SolNode35|Arcadia (火星)|远古惩戒
SolNode36|Martialis (火星)|救援
SolNode37|Pallene (土星)|远古惩戒
SolNode38|Minthe (冥王星)|移动防御
SolNode39|Everest (地球)|挖掘
SolNode40|Prospero (天王星)|远古惩戒
SolNode41|Arval (火星)|间谍
SolNode42|Helene (土星)|防御
SolNode43|Cerberus (冥王星)|拦截
SolNode44|Mimas (土星)|远古惩戒
SolNode45|Ara (火星)|捕获
SolNode46|Spear (火星)|防御
SolNode47|Janus (土星)|远古惩戒
SolNode48|Regna (冥王星)|救援
SolNode49|Larissa (海王星)|移动防御
SolNode50|Numa (土星)|救援
SolNode51|Hades (冥王星)|刺杀
SolNode52|Portia (天王星)|远古惩戒
SolNode53|Themisto (木星)|刺杀
SolNode54|Silvanus (火星)|远古惩戒
SolNode55|Methone (土星)|远古惩戒
SolNode56|Cypress (冥王星)|破坏
SolNode57|Sao (海王星)|破坏
SolNode58|Hellas (火星)|歼灭
SolNode59|Eurasia (地球)|移动防御
SolNode60|Caliban (天王星)|救援
SolNode61|Ishtar (金星)|破坏
SolNode62|Neso (海王星)|歼灭
SolNode63|Mantle (地球)|捕获
SolNode64|Umbriel (天王星)|拦截
SolNode65|Gradivus (火星)|破坏
SolNode66|Unda (金星)|间谍
SolNode67|Dione (土星)|间谍
SolNode68|Vallis (火星)|移动防御
SolNode69|Ophelia (天王星)|生存
SolNode70|Cassini (土星)|捕获
SolNode71|Vesper (金星)|间谍
SolNode72|Outer Terminus (冥王星)|防御
SolNode73|Ananke (木星)|捕获
SolNode74|Carme (木星)|移动防御
SolNode75|Cervantes (地球)|破坏
SolNode76|Hydra (冥王星)|捕获
SolNode77|Cupid (天王星)|远古惩戒
SolNode78|Triton (海王星)|救援
SolNode79|Cambria (地球)|间谍
SolNode80|Phoebe (土星)|远古惩戒
SolNode81|Palus (冥王星)|生存
SolNode82|Calypso (土星)|破坏
SolNode83|Cressida (天王星)|移动防御
SolNode84|Nereid (海王星)|间谍
SolNode85|Gaia (地球)|拦截
SolNode86|Aegaeon (土星)|远古惩戒
SolNode87|Ganymede (木星)|中断
SolNode88|Adrastea (木星)|破坏
SolNode89|Mariana (地球)|歼灭
SolNode90|Miranda|远古惩戒
SolNode91|Iapetus (土星)|远古惩戒
SolNode92|Charon (冥王星)|远古惩戒
SolNode93|Keeler (土星)|移动防御
SolNode94|Apollodorus (水星)|生存
SolNode95|Thalassa (海王星)|远古惩戒
SolNode96|Titan (土星)|生存
SolNode97|Amalthea (木星)|间谍
SolNode98|Desdemona (天王星)|破坏 (Archwing)
SolNode99|War (火星)|刺杀
SolNode100|Elara (木星)|生存
SolNode101|Kiliken (金星)|挖掘
SolNode102|Oceanum (冥王星)|间谍
SolNode103|M Prime (水星)|歼灭
SolNode104|Fossa (金星)|刺杀
SolNode105|Titania (天王星)|刺杀
SolNode106|Alator (火星)|拦截
SolNode107|Venera (金星)|捕获
SolNode108|Tolstoj (水星)|刺杀
SolNode109|Linea (金星)|救援
SolNode110|Hyperion (土星)|远古惩戒
SolNode111|Juliet (天王星)|远古惩戒
SolNode112|Setebos (天王星)|远古惩戒
SolNode113|Ares (火星)|破坏
SolNode114|Puck (天王星)|歼灭
SolNode115|Quirinus (火星)|远古惩戒
SolNode116|Mab (天王星)|远古惩戒
SolNode117|Naiad (海王星)|远古惩戒
SolNode118|Laomedeia (海王星)|中断
SolNode119|Caloris (水星)|救援
SolNode120|Halimede (海王星)|远古惩戒
SolNode121|Carpo (木星)|歼灭
SolNode122|Stephano (天王星)|防御
SolNode123|V Prime (金星)|生存
SolNode124|Trinculo (天王星)|远古惩戒
SolNode125|Io (木星)|防御
SolNode126|Metis (木星)|救援
SolNode127|Psamathe (海王星)|刺杀
SolNode128|E Gate (金星)|歼灭
SolNode129|奥布山谷 (金星)|自由探索
SolNode130|Lares (水星)|防御
SolNode131|Pallas (谷神星)|歼灭
SolNode132|Bode (谷神星)|间谍
SolNode133|Vedic (谷神星)|远古惩戒
SolNode134|Varro (谷神星)|远古惩戒
SolNode135|Thon (谷神星)|破坏
SolNode136|Olla (谷神星)|远古惩戒
SolNode137|Nuovo (谷神星)|救援
SolNode138|Ludi (谷神星)|劫持
SolNode139|Lex (谷神星)|捕获
SolNode140|Kiste (谷神星)|移动防御
SolNode141|Ker (谷神星)|破坏
SolNode142|Hapke (谷神星)|远古惩戒
SolNode143|Gefion (谷神星)|远古惩戒
SolNode144|Exta (谷神星)|刺杀
SolNode145|Egeria (谷神星)|远古惩戒
SolNode146|Draco (谷神星)|生存
SolNode147|Cinxia (谷神星)|拦截
SolNode148|Cerium (谷神星)|
SolNode149|Casta (谷神星)|防御
SolNode150|Albedo (谷神星)|远古惩戒
SolNode151|Acanth (阋神星)|远古惩戒
SolNode152|Ascar (阋神星)|远古惩戒
SolNode153|Brugia (阋神星)|救援
SolNode154|Candiru (阋神星)|远古惩戒
SolNode155|Cosis (阋神星)|远古惩戒
SolNode156|Cyath (阋神星)|远古惩戒
SolNode157|Giardia (阋神星)|远古惩戒
SolNode158|Gnathos (阋神星)|远古惩戒
SolNode159|Lepis (阋神星)|远古惩戒
SolNode160|Histo (阋神星)|远古惩戒
SolNode161|Hymeno (阋神星)|远古惩戒
SolNode162|Isos (阋神星)|捕获
SolNode163|Ixodes (阋神星)|
SolNode164|Kala-azar (阋神星)|防御
SolNode165|Sporid (阋神星)|清巢
SolNode166|Nimus (阋神星)|生存
SolNode167|Oestrus (阋神星)|Infested资源回收
SolNode168|Phalan (阋神星)|远古惩戒
SolNode169|Psoro (阋神星)|远古惩戒
SolNode170|Ranova (阋神星)|远古惩戒
SolNode171|Saxis (阋神星)|歼灭
SolNode172|Xini (阋神星)|拦截
SolNode173|Solium (阋神星)|移动防御
SolNode174|Sparga (阋神星)|远古惩戒
SolNode175|Naeglar (阋神星)|清巢
SolNode176|Viver (阋神星)|远古惩戒
SolNode177|Kappa (赛德娜)|中断
SolNode178|Hyosube (赛德娜)|远古惩戒
SolNode179|Jengu (赛德娜)|远古惩戒
SolNode180|Undine (赛德娜)|远古惩戒
SolNode181|Adaro (赛德娜)|歼灭
SolNode182|Camenae (赛德娜)|远古惩戒
SolNode183|Vodyanoi (赛德娜)|竞技场
SolNode184|Rusalka (赛德娜)|破坏
SolNode185|Berehynia (赛德娜)|拦截
SolNode186|Phithale (赛德娜)|破坏
SolNode187|Selkie (赛德娜)|生存
SolNode188|Kelpie (赛德娜)|间谍
SolNode189|Naga (赛德娜)|救援
SolNode190|Nakki (赛德娜)|竞技场
SolNode191|Marid (赛德娜)|劫持
SolNode192|Tikoloshe (赛德娜)|间谍
SolNode193|Merrow (赛德娜)|刺杀
SolNode194|Ponaturi (赛德娜)|远古惩戒
SolNode195|Hydron (赛德娜)|防御
SolNode196|Charybdis (赛德娜)|移动防御
SolNode197|Graeae (赛德娜)|远古惩戒
SolNode198|Scylla (赛德娜)|远古惩戒
SolNode199|Yam (赛德娜)|竞技场
SolNode200|Veles (赛德娜)|远古惩戒
SolNode201|Tiamat (赛德娜)|远古惩戒
SolNode202|Yemaja (赛德娜)|远古惩戒
SolNode203|Abaddon (欧罗巴)|捕获
SolNode204|Armaros (欧罗巴)|歼灭
SolNode205|Baal (欧罗巴)|歼灭
SolNode206|Eligor (欧罗巴)|
SolNode207|Gamygyn (欧罗巴)|远古惩戒
SolNode208|Lillith (欧罗巴)|远古惩戒
SolNode209|Morax (欧罗巴)|移动防御
SolNode210|Naamah (欧罗巴)|刺杀
SolNode211|Ose (欧罗巴)|拦截
SolNode212|Paimon (欧罗巴)|防御
SolNode213|Shax (欧罗巴)|
SolNode214|Sorath (欧罗巴)|劫持
SolNode215|Valac (欧罗巴)|间谍
SolNode216|Valefor (欧罗巴)|挖掘
SolNode217|Orias (欧罗巴)|救援
SolNode218|Zagan (欧罗巴)|远古惩戒
SolNode219|Beleth (欧罗巴)|远古惩戒
SolNode220|Kokabiel (欧罗巴)|破坏
SolNode221|Neruda (水星)|远古惩戒
SolNode222|Eminescu (水星)|远古惩戒
SolNode223|Boethius (水星)|移动防御
SolNode224|Odin (水星)|拦截
SolNode225|Suisei (水星)|间谍
SolNode226|Pantheon (水星)|歼灭
SolNode227|Verdi (水星)|
SolNode228|夜灵平野(地球)|自由探索
SolNode229|魔胎之境 (火卫二)|自由探索
SolNode230|永视弧域(扎里曼)|虚空洪流
SolNode231|哈拉科防线(扎里曼)|歼灭
SolNode232|涂沃主厅(扎里曼)|虚空覆涌
SolNode233|奥金工场(扎里曼)|虚空决战
SolNode234|居住舱(扎里曼)|中继站
SolNode235|翠径(扎里曼)|移动防御
SolNode236|双衍历程(双衍王境)|自由探索
SolNode237|孤独纪事(双衍王境)|自由探索
SolNode238|无尽回廊(双衍王境)|自由探索
SolNode239|Vesper 中继站 (金星)|中继站
ZarimanHub|羽化之穹(扎里曼)|中继站
SolNode400|Teshub (虚空)|歼灭
SolNode401|Hepit (虚空)|捕获
SolNode402|Taranis (虚空)|防御
SolNode403|Tiwaz (虚空)|移动防御
SolNode404|Stribog (虚空)|Orokin 破坏
SolNode405|Ani (虚空)|生存
SolNode406|Ukko (虚空)|捕获
SolNode407|Oxomoco (虚空)|歼灭
SolNode408|Belenus (虚空)|防御
SolNode409|Mot (虚空)|生存
SolNode410|Aten (虚空)|移动防御
SolNode411|Marduk (虚空)|破坏
SolNode412|Mithra (虚空)|拦截
SolNode413|虛空|远古惩戒
SolNode450|Tyana Pass (火星)|镜像防御
DeimosHub|Necralisk (火卫二)|中继站
SolNode706|Horend (火卫二)|捕获
SolNode707|Hyf (火卫二)|防御
SolNode708|Phlegyas (火卫二)|歼灭
SolNode709|Dirus (火卫二)|移动防御
SolNode710|Formido (火卫二)|破坏
SolNode711|Terrorem (火卫二)|生存
SolNode712|Magnacidium (火卫二)|刺杀
SolNode713|Exequias (火卫二)|刺杀
SolNode714|解剖圣所(火卫二)|中继站
SolNode715|恶涌(火卫二)|刺杀
SolNode716|孽杀(火卫二)|歼灭
SolNode717|不灭之地(火卫二)|生存
SolNode718|异化区(火卫二)|元素转换
SolNode719|墓垒(火卫二)|镜像防御
SolNode720|孤冢(火卫二)|衰退室
SolNode721|Armatus (火卫二)|中断
SolNode251|Dark Refactory (火卫二)|The Perita Rebellion
SolNode740|蝠力使 (木星)|刺杀
SolNode741|Koro (赤毒要塞)|强袭
SolNode742|Nabuk (赤毒要塞)|防御
SolNode743|Rotuma (赤毒要塞)|移动防御
SolNode744|Taveuni (赤毒要塞)|生存
SolNode745|Tamu (赤毒要塞)|中断
SolNode746|Dakata (赤毒要塞)|歼灭
SolNode747|Pago (赤毒要塞)|间谍
SolNode748|Garus (赤毒要塞)|救援
SolNode901|Caduceus|远古惩戒
SolNode902|Montes (金星)|歼灭 (Archwing)
SolNode903|Erpo (地球)|移动防御 (Archwing)
SolNode904|Syrtis (火星)|歼灭 (Archwing)
SolNode905|Galilea (木星)|破坏 (Archwing)
SolNode906|Pandora (土星)|追击 (Archwing)
SolNode907|Caelus (天王星)|拦截 (Archwing)
SolNode908|Salacia (海王星)|移动防御 (Archwing)
SolNode300|Plato (月球)|歼灭
SolNode301|Grimaldi (月球)|移动防御
SolNode302|Tycho (月球)|生存
SolNode304|Copernicus (月球)|捕获
SolNode305|Stöfler (月球)|防御
SolNode306|Pavlov (月球)|间谍
SolNode307|Zeipel (月球)|救援
SolNode308|Apollo (月球)|中断
SolNode309|Yuvarium (月球)|生存
SolNode310|Circulus (月球)|生存
SettlementNode1|Roche (火卫一)|歼灭
SettlementNode2|Skyresh (火卫一)|捕获
SettlementNode3|Stickney (火卫一)|生存
SettlementNode4|Drunlo (火卫一)|远古惩戒
SettlementNode5|Grildrig (火卫一)|远古惩戒
SettlementNode6|Limtoc (火卫一)|远古惩戒
SettlementNode7|Hall (火卫一)|远古惩戒
SettlementNode8|Reldresal (火卫一)|远古惩戒
SettlementNode9|Clustril (火卫一)|远古惩戒
SettlementNode10|Kepler (火卫一)|追击 (Archwing)
SettlementNode11|Gulliver (火卫一)|防御
SettlementNode12|Monolith (火卫一)|救援
SettlementNode13|D'Arrest (火卫一)|远古惩戒
SettlementNode14|Shklovsky (火卫一)|间谍
SettlementNode15|Sharpless (火卫一)|移动防御
SettlementNode16|Wendell (火卫一)|远古惩戒
SettlementNode17|Flimnap (火卫一)|远古惩戒
SettlementNode18|Opik (火卫一)|远古惩戒
SettlementNode19|Todd (火卫一)|远古惩戒
SettlementNode20|Iliad (火卫一)|刺杀
MercuryHUB|Larunda 中继站 (水星)|中继站
金星HUB|Vesper 中继站 (金星)|中继站
EarthHUB|Strata 中继站 (地球)|中继站
SaturnHUB|Kronia 中继站 (土星)|中继站
ErisHUB|Kuiper 中继站 (阋神星)|中继站
EuropaHUB|Leonov 中继站 (欧罗巴)|中继站
PlutoHUB|Orcus 中继站 (冥王星)|中继站
TradeHUB1|Marro 的集市 (火星)|中继站
EventNode0|Balor|远古惩戒
EventNode1|Tethra|远古惩戒
EventNode2|行动代号：摧毁传送门|远古惩戒
EventNode3|Elatha|远古惩戒
EventNode4|机械叛乱|生存
EventNode5|Birog|远古惩戒
EventNode6|Tyl Reygor 深海研究所|远古惩戒
EventNode7|机械叛乱|拦截
EventNode8|Corb|远古惩戒
EventNode9|行动代号：摧毁传送门 Pt. 2|远古惩戒
EventNode10|Lugh|远古惩戒
EventNode11|Nemed|远古惩戒
EventNode12|行动代号：永冻晶矿前线|远古惩戒
EventNode13|流沙|远古惩戒
EventNode14|摧毁传送门|远古惩戒
EventNode15|行动代号：永冻晶矿前线|远古惩戒
EventNode16|行动代号：永冻晶矿前线|远古惩戒
EventNode17|机械叛乱|防御
EventNode18|机械叛乱|防御
EventNode19|火星|防御
EventNode20|Tyl Regor 深海研究所|远古惩戒
EventNode22|Tyl Regor 深海研究所|远古惩戒
EventNode24|地球|竞技场
EventNode25|地球|竞技场
EventNode26|地球|歼灭
EventNode27|虚空|生存
EventNode28|土星|刺杀
EventNode29|土星|刺杀
EventNode30|Ganymede (木星)|中断
EventNode31|Ganymede (木星)|中断
EventNode32|Ganymede (木星)|中断
EventNode33|Ganymede (木星)|中断
EventNode34|地球|竞技场
EventNode35|地球|竞技场
EventNode761|指數之場|竞技场
EventNode762|指数之场 Pt 2|竞技场
EventNode763|指数之场：耐久|竞技场
PvpNode0|武形秘仪 奪取中樞|武形秘仪
PvpNode1|武形秘仪|武形秘仪
PvpNode2|武形秘仪|武形秘仪
PvpNode3|武形秘仪 奪取中樞|武形秘仪
PvpNode4|武形秘仪|武形秘仪
PvpNode5|武形秘仪|武形秘仪
PvpNode6|武形秘仪|武形秘仪
PvpNode7|武形秘仪|武形秘仪
PvpNode8|武形秘仪|武形秘仪
PvpNode9|武形秘仪 團隊殲奪|武形秘仪
PvpNode10|武形秘仪 殲奪|武形秘仪
PvpNode11|武形秘仪 殲奪|武形秘仪
PvpNode12|武形秘仪 殲奪|武形秘仪
PvpNode13|戰術警報 : 雪球大戰!|武形秘仪
PvpNode14|武形秘仪：急速锋刃|武形秘仪
ClanNode0|Romula (金星)|黑暗地带防御
ClanNode1|Malva (金星)|黑暗地带生存
ClanNode2|Coba (地球)|黑暗地带防御
ClanNode3|Tikal (地球)|黑暗地带挖掘
ClanNode4|Sinai (木星)|黑暗地带防御
ClanNode5|Cameria (木星)|黑暗地带生存
ClanNode6|Larzac (欧罗巴)|黑暗地带防御
ClanNode7|Cholistan (欧罗巴)|黑暗地带挖掘
ClanNode8|Kadesh (火星)|黑暗地带防御
ClanNode9|Wahiba (火星)|黑暗地带生存
ClanNode10|Memphis (火卫一)|黑暗地带叛逃
ClanNode11|Zeugma (火卫一)|黑暗地带生存
ClanNode12|Caracol (土星)|黑暗地带叛逃
ClanNode13|Piscinas (土星)|黑暗地带生存
ClanNode14|Amarna (赛德娜)|黑暗地带生存
ClanNode15|Sangeru (赛德娜)|黑暗地带防御
ClanNode16|Ur (天王星)|黑暗地带中断
ClanNode17|Assur (天王星)|黑暗地带生存
ClanNode18|Akkad (阋神星)|黑暗地带防御
ClanNode19|Zabala (阋神星)|黑暗地带生存
ClanNode20|Yursa (海王星)|黑暗地带叛逃
ClanNode21|Kelashin (海王星)|黑暗地带生存
ClanNode22|Seimeni (谷神星)|黑暗地带防御
ClanNode23|Gabii (谷神星)|黑暗地带生存
ClanNode24|Sechura (冥王星)|黑暗地带防御
ClanNode25|Hieracon (冥王星)|黑暗地带挖掘
/Lotus/Types/Keys/SortieBossKeyPhorid|突击 Boss: Phorid|刺杀
CrewBattleNode501|魔多星团 (土星比邻星域)|前哨战
CrewBattleNode502|深眠峡道 (地球比邻星域)|前哨战
CrewBattleNode503|虹桥回声 (金星比邻星域)|歼灭
CrewBattleNode504|时空坐标 (海王星比邻星域)|防御
CrewBattleNode505|Ruse 战场 (面纱)|前哨战
CrewBattleNode509|虚无神殿 (地球比邻星域)|前哨战
CrewBattleNode510|Gian 点 (面纱)|前哨战
CrewBattleNode511|卫标星环 (金星比邻星域)|爆发
CrewBattleNode512|欧文－哈克 (金星比邻星域)|间谍
CrewBattleNode513|维斯珀峡道 (金星比邻星域)|奥菲斯
CrewBattleNode514|落没之耀 (金星比邻星域)|防御
CrewBattleNode515|无垠华盖 (金星比邻星域)|生存
CrewBattleNode516|女娲之矿 (海王星比邻星域)|歼灭
CrewBattleNode518|奥加尔星团 (地球比邻星域)|前哨战
CrewBattleNode519|克姆地带 (地球比邻星域)|前哨战
CrewBattleNode521|初裔冰渍区 (海王星比邻星域)|生存
CrewBattleNode522|本达尔星团 (地球比邻星域)|前哨战
CrewBattleNode523|诱惑之景 (海王星比邻星域)|奥菲斯
CrewBattleNode524|星主之握 (海王星比邻星域)|爆发
CrewBattleNode525|薄暮星团 (海王星比邻星域)|间谍
CrewBattleNode526|胡夫之遣 (冥王星比邻星域)|奥菲斯
CrewBattleNode527|七魅之息 (冥王星比邻星域)|歼灭
CrewBattleNode528|冥渡 (冥王星比邻星域)|防御
CrewBattleNode529|利益外缘 (冥王星比邻星域)|爆发
CrewBattleNode530|卡希欧安息处 (土星比邻星域)|前哨战
CrewBattleNode531|芬顿之地 (冥王星比邻星域)|生存
CrewBattleNode533|诺朵星峡 (土星比邻星域)|前哨战
CrewBattleNode534|卢帕星道 (土星比邻星域)|前哨战
CrewBattleNode535|水域星团 (土星比邻星域)|前哨战
CrewBattleNode536|外域星轴 (冥王星比邻星域)|间谍
CrewBattleNode538|蒲芦 (面纱)|歼灭
CrewBattleNode539|努秘 (面纱)|爆发
CrewBattleNode540|曲银之地 (面纱)|防御
CrewBattleNode541|深情之域 (面纱)|奥菲斯
CrewBattleNode542|鹿岩 (面纱)|生存
CrewBattleNode543|萨米尔星云 (面纱)|间谍
CrewBattleNode550|恩斯尤区格 (面纱)|前哨战
CrewBattleNode551|Ganalen 之墓 (面纱)|前哨战
CrewBattleNode552|Rya (面纱)|前哨战
CrewBattleNode553|弗雷沙 (面纱)|前哨战
CrewBattleNode554|H-2 星云 (面纱)|前哨战
CrewBattleNode555|R-9 星云 (面纱)|前哨战
SolNode723|Brutus (天王星)|升天
SolarisUnitedHub1|Fortuna (金星)|中继站";
}
}
