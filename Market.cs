using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RelicInfo {
    public class Market {
        // Anonymous PC, crossplay orders only. Never synthesize a slug from OCR.
        const string Api = "https://api.warframe.market/v2/";
        const int Limit = 32 * 1024 * 1024;
        static readonly SemaphoreSlim Wire = new SemaphoreSlim(1, 1);
        static DateTime nextRequest, cooldownUntil;
        static string cooldownReason;
        static readonly Regex Slug = new Regex(@"^[a-z0-9_]+$");
        readonly SemaphoreSlim loading = new SemaphoreSlim(1, 1), quoting = new SemaphoreSlim(1, 1);
        readonly Dictionary<string, Quote> quotes = new Dictionary<string, Quote>();
        readonly string cache = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "market-catalog-v2.tsv");
        volatile string catalogSource = "内置词库", catalogStatus = "内置词库";
        public int CatalogCount {get{return index.Names.Count;}}
        public string CatalogStatus { get { return catalogStatus; } }
#if MARKET_TEST
        // Compiled into the standalone fixture only; production always uses Api.
        string endpoint = Api;
        internal Market(Uri local, string fixtureCache) : this() {
            if (!local.IsLoopback || local.Scheme != "http") throw new ArgumentException("Loopback HTTP only");
            endpoint=local.AbsoluteUri; cache=fixtureCache;
        }
#else
        const string endpoint = Api;
#endif
        DateTime nextLoad;
        volatile Index index;
        readonly Index bundled;
        public sealed class BuyPrice { public int? Platinum, Ask; public DateTime Utc; public string Status; }
        class Quote { public int? Bid, Ask; public string Text, Status, Failure; public DateTime When, Retry; }
        class Index {
            public readonly Dictionary<string,string> Search = new Dictionary<string,string>();
            public readonly Dictionary<string,int> Coins = new Dictionary<string,int>();
            public readonly Dictionary<string,string> Names = new Dictionary<string,string>();
            readonly Dictionary<string,List<KeyValuePair<string,string>>> aliases = new Dictionary<string,List<KeyValuePair<string,string>>>();
            public string Match(string text) {
                string observed = Glyphs(text), result = null;
                List<KeyValuePair<string,string>> candidates;
                if (!aliases.TryGetValue(Fold(observed), out candidates)) return null;
                foreach (var alias in candidates) {
                    int i = 0;
                    for (; i < observed.Length; i++) {
                        char a = alias.Key[i], b = observed[i];
                        if (Char.ToLowerInvariant(a) == Char.ToLowerInvariant(b)) continue;
                        if ((a == 'I' && b == 'l') || (a == 'l' && b == 'I')) continue;
                        break;
                    }
                    if (i != observed.Length) continue;
                    if (result != null && result != alias.Value) return null;
                    result = alias.Value;
                }
                return result;
            }
            static string Fold(string text) { return text.ToLowerInvariant().Replace('l','i'); }
            public void Add(string slug, string en, string zh) {
                if (!Slug.IsMatch(slug) || (en.Length == 0 && zh.Length == 0)) return;
                Search[slug] = Key(slug) + "\n" + Key(en) + "\n" + Key(zh);
                Names[slug] = zh.Length > 0 ? zh : en;
                foreach (string a in new [] {slug,en,zh}) {
                    string alias = Glyphs(a), key = Fold(alias);
                    if (key.Length == 0) continue;
                    List<KeyValuePair<string,string>> bucket;
                    if (!aliases.TryGetValue(key,out bucket)) aliases[key] = bucket = new List<KeyValuePair<string,string>>();
                    bucket.Add(new KeyValuePair<string,string>(alias,slug));
                }
            }
        }
        static string Key(string s) { return Glyphs(s).ToLowerInvariant(); }
        static string Glyphs(string s) {
            if (s == null || s.Length > 512) return "";
            var b = new StringBuilder();
            try { s = s.Normalize(NormalizationForm.FormKC); } catch(ArgumentException) { return ""; }
            foreach(char c in s) if (Char.IsLetterOrDigit(c) || c == '+') b.Append(c);
            return b.ToString();
        }
        static Index ReadIndex(Stream stream) {
            var ix = new Index();
            using(var r = new StreamReader(stream,Encoding.UTF8)) {
                string line;
                while ((line=r.ReadLine())!=null) { var a=line.Split('\t'); if(a.Length==3 || a.Length==4) { ix.Add(a[0],a[1],a[2]); int v; if(a.Length==4 && int.TryParse(a[3],out v) && v>=0) ix.Coins[a[0]]=v; } }
            }
            return ix;
        }
        public Market() {
            index = new Index();
            index.Add("lex_prime_barrel","Lex Prime Barrel","雷克斯 Prime 枪管");
            index.Add("braton_prime_blueprint","Braton Prime Blueprint","布莱顿 Prime 蓝图");
            try {
                var s = typeof(Market).Assembly.GetManifestResourceStream("RelicInfo.market-items.tsv") ?? File.OpenRead(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"market-items.tsv"));
                Index ix = ReadIndex(s); if (ix.Names.Count > 2) index = ix;
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            bundled=index;
        }
        public KeyValuePair<string,string>[] FindItems(string query){var ix=index;var q=Key(query);var hits=new List<KeyValuePair<string,string>>();if(q.Length<2)return hits.ToArray();foreach(var pair in ix.Names){if(ix.Search[pair.Key].Contains(q)){hits.Add(pair);if(hits.Count>=60)break;}}return hits.ToArray();}
        public int? Ducats(string slug) { int v; return slug!=null && index.Coins.TryGetValue(slug,out v) ? (int?)v : null; }
        public string Match(string text) { return index.Match(text); }
        public string SuggestStock(string text) {
            string key=Glyphs(text); int start=key.LastIndexOf("prime",StringComparison.OrdinalIgnoreCase)+5;
            if(start<=5 || start>=key.Length)return null;
            string stem=key.Substring(0,start),tail=key.Substring(start).Replace('监','蓝').Replace('圖','图');
            string result=null;
            foreach(string suffix in new[]{"蓝图","机体蓝图","系统蓝图","头部神经光元蓝图","枪机","枪管","枪托","刀刃","握柄"}) {
                if(!suffix.StartsWith(tail,StringComparison.Ordinal)||suffix.Length-tail.Length>1)continue;
                string slug=Match(stem+suffix);if(slug==null)continue;
                if(result!=null && result!=slug)return null;
                result=slug;
            }
            return result;
        }
        public string Name(string slug) { string s; return slug != null && index.Names.TryGetValue(slug,out s) ? s : slug ?? ""; }
        static object Field(object obj,string k) { var d=obj as Dictionary<string,object>; object v; return d!=null && d.TryGetValue(k,out v) ? v : null; }
        static string Str(object o) { return o as string ?? ""; }
        sealed class MarketFailure : Exception {
            public readonly DateTime Retry;
            public MarketFailure(string message,DateTime retry) : base(message) { Retry=retry; }
        }
        static DateTime RetryAt(string header,DateTime now) {
            long sec; DateTimeOffset at;
            if(long.TryParse(header,NumberStyles.None,CultureInfo.InvariantCulture,out sec)) {
                if(sec >= (DateTime.MaxValue-now).TotalSeconds) return DateTime.MaxValue;
                return now.AddSeconds(Math.Max(1L,sec));
            }
            if(DateTimeOffset.TryParseExact(header,"r",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out at))
                return at.UtcDateTime>now ? at.UtcDateTime : now.AddSeconds(1);
            return now.AddSeconds(30);
        }
        static string Explain(Exception ex) {
            if(ex is MarketFailure) return ex.Message;
            var w=ex as WebException;
            if(w!=null && (w.Status==WebExceptionStatus.TrustFailure || w.Status==WebExceptionStatus.SecureChannelFailure)) return "市场 TLS 安全连接失败";
            if(w!=null || (ex is IOException && !(ex is InvalidDataException))) return "市场网络连接失败或超时";
            return "市场响应解析失败（数据格式异常）";
        }
        async Task<object> Fetch(string path) {
            await Wire.WaitAsync().ConfigureAwait(false);
            try {
                if(DateTime.UtcNow<cooldownUntil) throw new MarketFailure(cooldownReason,cooldownUntil);
                var wait=nextRequest-DateTime.UtcNow;
                if (wait>TimeSpan.Zero) await Task.Delay(wait).ConfigureAwait(false);
                return await Task.Run(delegate {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var req=(HttpWebRequest)WebRequest.Create(endpoint+path);
                    req.Accept="application/json"; req.UserAgent="WfTool/1.7.8"; req.Headers["Language"]="zh-hans"; req.Headers["Platform"]="pc"; req.Headers["Crossplay"]="true";
                    req.Timeout=8000; req.ReadWriteTimeout=8000; req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                    nextRequest=DateTime.UtcNow.AddMilliseconds(500);
                    try {
                        using(var resp=req.GetResponse()) using(var s=resp.GetResponseStream()) using(var m=new MemoryStream()) {
                            var buf=new byte[16384]; int n;
                            while ((n=s.Read(buf,0,buf.Length))>0) { if(m.Length+n>Limit) throw new InvalidDataException(); m.Write(buf,0,n); }
                            var envelope=new JavaScriptSerializer { MaxJsonLength=Limit }.DeserializeObject(Encoding.UTF8.GetString(m.ToArray()));
                            if(Field(envelope,"error")!=null || Field(envelope,"data")==null) throw new InvalidDataException();
                            return Field(envelope,"data");
                        }
                    } catch(WebException ex) {
                        using(var r=ex.Response as HttpWebResponse) {
                            if(r!=null) {
                                int code=(int)r.StatusCode;
                                if(code==429 || code==503) {
                                    cooldownUntil=RetryAt(r.Headers["Retry-After"],DateTime.UtcNow);
                                    cooldownReason=code==429 ? "市场限流（HTTP 429）" : "市场服务暂不可用（HTTP 503）";
                                    throw new MarketFailure(cooldownReason,cooldownUntil);
                                }
                                throw new MarketFailure(code==404 ? "市场未找到该资源（HTTP 404）" : "市场请求失败（HTTP "+code+"）",DateTime.UtcNow.AddSeconds(15));
                            }
                        }
                        throw;
                    }
                }).ConfigureAwait(false);
            } finally { Wire.Release(); }
        }
        public async Task LoadAsync() {
            await loading.WaitAsync().ConfigureAwait(false);
            try {
                if(DateTime.UtcNow<nextLoad) return;
                nextLoad=DateTime.UtcNow.AddMinutes(2);
                try {
                    var f=new FileInfo(cache);
                    if(f.Exists && f.Length<Limit) {
                        var saved=ReadIndex(File.OpenRead(cache));
                        // Legacy three-column caches lack ducats; fill known values from shipped data.
                        if(saved.Coins.Count==0) foreach(var p in bundled.Coins) if(saved.Names.ContainsKey(p.Key)) saved.Coins[p.Key]=p.Value;
                        if(saved.Names.Count>100) { index=saved; catalogStatus=catalogSource="本地缓存"; if(f.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-1)) {nextLoad=f.LastWriteTimeUtc.AddDays(1);return;} }
                    }
                } catch(IOException) {} catch(UnauthorizedAccessException) {}
                var rows=await Fetch("items").ConfigureAwait(false) as object[];
                if(rows==null) throw new InvalidDataException();
                var ix=new Index(); var tsv=new StringBuilder();
                foreach(var row in rows) {
                    string slug=Str(Field(row,"slug")); object i=Field(row,"i18n");
                    string en=Str(Field(Field(i,"en"),"name")), zh=Str(Field(Field(i,"zh-hans"),"name"));
                    ix.Add(slug,en,zh); int? coin=Field(row,"ducats") as int?; if(coin.HasValue && coin.Value>=0) ix.Coins[slug]=coin.Value;
                    tsv.AppendLine(slug+"\t"+en+"\t"+zh+"\t"+coin);
                }
                if(ix.Names.Count<100) throw new InvalidDataException();
                index=ix; catalogStatus=catalogSource="联网词库"; nextLoad=DateTime.UtcNow.AddDays(1);
                Directory.CreateDirectory(Path.GetDirectoryName(cache)); string tmp=cache+Guid.NewGuid().ToString("N")+".tmp";
                try { File.WriteAllText(tmp,tsv.ToString(),Encoding.UTF8); if(File.Exists(cache)) File.Replace(tmp,cache,null); else File.Move(tmp,cache); }
                finally { if(File.Exists(tmp)) File.Delete(tmp); }
            } catch(Exception ex) { catalogStatus=(catalogSource=="联网词库" && nextLoad>DateTime.UtcNow.AddHours(1)) ? "联网词库（缓存写入失败，请检查程序目录写入权限及磁盘空间）" : catalogSource+"（更新失败："+Explain(ex)+"）"; System.Diagnostics.Trace.TraceWarning("WfTool 词库更新失败："+ex.Message); }
            finally { loading.Release(); }
        }
        // /top is a ranked, capped snapshot. Inspect the actual visible order list once for both sides.
        static Quote ParseOrders(object data) {
            var rows=data as object[]; if(rows==null) throw new InvalidDataException();
            var q=new Quote(); bool bundles=false, inactive=false;
            foreach(var row in rows) {
                bool? visible=Field(row,"visible") as bool?;
                if(!visible.HasValue) throw new InvalidDataException();
                if(!visible.Value) continue;
                string status=Str(Field(Field(row,"user"),"status"));
                if(status=="offline" || status=="invisible") {inactive=true;continue;}
                if(status!="ingame" && status!="online") throw new InvalidDataException();
                string type=Str(Field(row,"type")); int? price=Field(row,"platinum") as int?;
                if((type!="buy" && type!="sell") || !price.HasValue || price.Value<=0) throw new InvalidDataException();
                object per=Field(row,"perTrade");
                if(per!=null && (!(per is int) || (int)per<1)) throw new InvalidDataException();
                if(per!=null && (int)per>1) {bundles=true;continue;} // lot totals are not single-unit prices
                if(type=="sell" && (!q.Ask.HasValue || price.Value<q.Ask.Value)) q.Ask=price;
                if(type=="buy" && (!q.Bid.HasValue || price.Value>q.Bid.Value)) q.Bid=price;
            }
            q.Status=q.Bid.HasValue ? (q.Ask.HasValue ? "最高在线买价" : "仅有在线买单，暂无在线卖单")
                : q.Ask.HasValue ? "仅有在线卖单，暂无在线买单" : inactive ? "仅有离线单或暂无在线单" : "暂无在线买卖单";
            q.Text="最低卖价："+FormatSide(q.Ask)+"　最高买价："+FormatSide(q.Bid);
            if(bundles) {q.Status+="（不含整批单）";q.Text+="（不含整批单）";}
            q.When=DateTime.UtcNow;return q;
        }
        static string FormatSide(int? value) { return value.HasValue ? value+" 白金" : "暂无在线单"; }
        public Task<string> QuoteAsync(string slug) { return QuoteCore(slug,null); }
        public async Task<BuyPrice> BuyAsync(string slug){var b=new BuyPrice();string msg=await QuoteCore(slug,b).ConfigureAwait(false);if(b.Status==null)b.Status=msg;return b;}
        static string Result(Quote q,BuyPrice b,bool stale){if(b!=null){b.Platinum=q.Bid;b.Ask=q.Ask;b.Utc=q.When;b.Status=(stale?"旧缓存 · ":"")+q.Status+(stale?" · "+q.Failure:"");}return q.Text+(stale?"（旧缓存 "+q.When.ToLocalTime().ToString("HH:mm")+"，"+q.Failure+"）":"");}
        async Task<string> QuoteCore(string slug, BuyPrice buyer) {
            if(slug=="forma_blueprint") return "不可交易";
            if(slug==null || !index.Names.ContainsKey(slug)) return "未识别的物品，未查询行情";
            await quoting.WaitAsync().ConfigureAwait(false);
            try {
                Quote q; if(!quotes.TryGetValue(slug,out q)) quotes[slug]=q=new Quote();
                if(q.When>DateTime.UtcNow.AddMinutes(-1)) return Result(q,buyer,false);
                if(q.Retry<=DateTime.UtcNow) {
                    try {
                        q=ParseOrders(await Fetch("orders/item/"+slug).ConfigureAwait(false));
                        quotes[slug]=q; return Result(q,buyer,false);
                    } catch(Exception ex) {
                        var failure=ex as MarketFailure;
                        q.Retry=failure==null ? DateTime.UtcNow.AddSeconds(15) : failure.Retry;
                        q.Failure=Explain(ex); System.Diagnostics.Trace.TraceWarning("WfTool 报价失败："+ex.Message);
                    }
                }
                return q.When>DateTime.UtcNow.AddMinutes(-30) ? Result(q,buyer,true) : q.Failure;

            } finally { quoting.Release(); }
        }
    }
}
