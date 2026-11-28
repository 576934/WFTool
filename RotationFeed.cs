using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
namespace RelicInfo {
// Community schedule; never extrapolate beyond a published period.
internal static class RotationFeed {
 static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
 const string Root="https://browse.wf/";
 static readonly object Gate=new object(); static DateTime next=DateTime.MinValue;
 static string downloaded="";
 static string Get(string name){var req=(HttpWebRequest)WebRequest.Create(Root+name); req.Timeout=3500;req.ReadWriteTimeout=3500;req.UserAgent="WfTool/1.7.8";using(var r=req.GetResponse())using(var s=r.GetResponseStream())using(var ms=new MemoryStream()){byte[] b=new byte[8192];int n;var sw=System.Diagnostics.Stopwatch.StartNew();while((n=s.Read(b,0,b.Length))>0){if(ms.Length+n>2500000||sw.ElapsedMilliseconds>5000)throw new IOException();ms.Write(b,0,n);}return Encoding.UTF8.GetString(ms.ToArray());}}
 internal static List<WorldEntry> Parse(string text,DateTime now){var result=new List<WorldEntry>();long t=(long)(now.ToUniversalTime()-Epoch).TotalSeconds;bool arb=false,sp=false;
 using(var reader=new StringReader(text??"")){string line;while((line=reader.ReadLine())!=null){bool daily=line.IndexOf(';')>=0;int p=line.IndexOf(daily?';':',');long start;if(p<=0||!long.TryParse(line.Substring(0,p),out start)||start<0||start>t||t-start>=(daily?86400:3600)||(daily?sp:arb))continue;string[] ids=line.Substring(p+1).Trim().Split(',');if(ids.Length!=(daily?6:1)||Array.Exists(ids,x=>!System.Text.RegularExpressions.Regex.IsMatch(x,@"^[A-Za-z][A-Za-z0-9]{1,40}$")))continue;if(daily)sp=true;else arb=true;foreach(var id in ids){string mission=WorldFeed.NodeMission(id);result.Add(new WorldEntry{Group=daily?"钢铁侵袭":"仲裁",Title=WorldFeed.NodeName(id),Detail=(mission.Length==0?"":mission+" · ")+"社区轮换表（预测）",ExpiresUtc=Epoch.AddSeconds(start+(daily?86400:3600))});}}}return result;}
 static readonly Lazy<string> Embedded=new Lazy<string>(()=>{using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("rotation-schedule.tsv")){if(s==null)return "";using(var r=new StreamReader(s))return r.ReadToEnd();}});
 internal static List<WorldEntry> Current(DateTime now){lock(Gate){var r=Parse(downloaded,now);if(r.Count!=7){var fallback=Parse(Embedded.Value,now);foreach(var group in new[]{"仲裁","钢铁侵袭"})if(!r.Exists(e=>e.Group==group))r.AddRange(fallback.FindAll(e=>e.Group==group));}if(r.Count!=7&&DateTime.UtcNow>=next){next=DateTime.UtcNow.AddMinutes(15);var sb=new StringBuilder();foreach(var src in new[]{"arbys.txt","sp-incursions.txt"})try{sb.AppendLine(Get(src));}catch(WebException){}catch(IOException){}downloaded=sb.ToString();var extra=Parse(downloaded,now);foreach(var group in new[]{"仲裁","钢铁侵袭"})if(!r.Exists(e=>e.Group==group))r.AddRange(extra.FindAll(e=>e.Group==group));}foreach(var group in new[]{"仲裁","钢铁侵袭"})if(!r.Exists(e=>e.Group==group))r.Add(new WorldEntry{Group=group,Title="当前轮换数据不可用",Detail="排班未覆盖当前时段，请在游戏中核对。"});return r;}}
}}
