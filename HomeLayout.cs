using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace RelicInfo {
// Compact placement ignores free-layout anchors, which remain available when switching back.
internal sealed class HomeLayout {
    internal const int MinWidth=220, MaxWidth=1100, MinHeight=132, MaxHeight=700, Gap=10;
    internal static readonly string[] Keys={"fissures","alerts","cycles","incursions"};
    internal readonly List<string> Order=new List<string>(Keys);
    internal readonly Dictionary<string,Size> Sizes=new Dictionary<string,Size>();
    internal readonly Dictionary<string,Point> Positions=new Dictionary<string,Point>();
    internal bool Steel, Compact=true;
    internal const int CompactGap=6;
    internal readonly List<string> CompactOrder=new List<string>(Keys);
    internal readonly Dictionary<string,int> CompactHeights=new Dictionary<string,int>();
    internal int CompactHeight(string key) {
        int height;
        return CompactHeights.TryGetValue(key,out height) ? height : Sizes[key].Height;
    }
    Dictionary<string,Rectangle> ArrangeCompact(int width) {
        // Four cards form complete bands at 1, 2 or 4 columns.
        int columns=width>=4*MinWidth+3*CompactGap ? 4 : width>=2*MinWidth+CompactGap ? 2 : 1;
        int available=width-(columns-1)*CompactGap;
        int[] nextY=new int[columns];
        var bounds=new Dictionary<string,Rectangle>();
        foreach(string key in CompactOrder) {
            int col=0;
            for(int i=1;i<columns;i++)if(nextY[i]<nextY[col])col=i;
            int baseWidth=available/columns, extra=available%columns;
            int x=col*(baseWidth+CompactGap)+Math.Min(col,extra);
            var rect=new Rectangle(x,nextY[col],baseWidth+(col<extra?1:0),CompactHeight(key));
            bounds.Add(key,rect);
            nextY[col]=rect.Bottom+CompactGap;
        }
        return bounds;
    }
    internal HomeLayout() { foreach(string key in Keys) Sizes[key]=new Size(330,205); }
    internal static int Clamp(int n,int min,int max) { return Math.Min(max,Math.Max(min,n)); }
    internal void Resize(string key,int width,int height) { Sizes[key]=new Size(Clamp(width,MinWidth,MaxWidth),Clamp(height,MinHeight,MaxHeight)); }
    internal void Pin(string key,Point location) {
        Positions[key]=new Point(Clamp(location.X,0,32767),Clamp(location.Y,0,32767));
        Order.Remove(key);Order.Insert(0,key); // latest gesture wins if two preferred positions collide
    }
    internal Dictionary<string,Rectangle> Arrange(int width) {
        width=Math.Max(1,width);
        if(Compact)return ArrangeCompact(width);
        var result=new Dictionary<string,Rectangle>();var defaults=new Dictionary<string,Point>();
        int x=0,y=0,row=0;
        foreach(string key in Positions.Count==0 ? (IEnumerable<string>)Order : Keys) {
            var size=Sizes[key];int w=Math.Min(width,size.Width);
            if(x>width-w){x=0;y+=row+Gap;row=0;}
            defaults[key]=new Point(x,y);x+=w+Gap;row=Math.Max(row,size.Height);
        }
        for(int pass=0;pass<2;pass++)foreach(string key in Order) {
            Point anchor;bool pinned=Positions.TryGetValue(key,out anchor);
            if(pinned!=(pass==0))continue;if(!pinned)anchor=defaults[key];
            var size=Sizes[key];int w=Math.Min(width,size.Width);
            var r=new Rectangle(Clamp(anchor.X,0,width-w),anchor.Y,w,size.Height);
            // Move only colliding rectangles, never snap the selected card to a grid.
            for(;;){int next=r.Y;foreach(Rectangle other in result.Values){
                var padded=Rectangle.Inflate(other,Gap,Gap);if(r.IntersectsWith(padded))next=Math.Max(next,padded.Bottom);
            }if(next==r.Y)break;r.Y=next;}
            result.Add(key,r);
        }
        return result;
    }
    internal static HomeLayout Load(string path) {
        var layout=new HomeLayout(); if(!File.Exists(path))return layout;
        var order=new List<string>();
        using(var r=new StreamReader(path,Encoding.UTF8,true)) {
            for(int i=0;i<64;i++) {
                var line=r.ReadLine(); if(line==null)break;
                if(line=="mode=steel"){layout.Steel=true;continue;}
                if(line=="layout=free"){layout.Compact=false;continue;}
                if(line.StartsWith("compact=",StringComparison.Ordinal)) {
                    string[] entry=line.Substring(8).Split('\t');int height;
                    if(entry.Length==2 && layout.Sizes.ContainsKey(entry[0]) && !layout.CompactHeights.ContainsKey(entry[0]) && int.TryParse(entry[1],out height)) {
                        layout.CompactHeights.Add(entry[0],Clamp(height,MinHeight,MaxHeight));
                        layout.CompactOrder.Remove(entry[0]);layout.CompactOrder.Add(entry[0]);
                    }
                    continue;
                }
                var parts=line.Split('	');int w,h,x,y;
                if((parts.Length!=3 && parts.Length!=5) || !layout.Sizes.ContainsKey(parts[0]) || order.Contains(parts[0]) || !int.TryParse(parts[1],out w) || !int.TryParse(parts[2],out h))continue;
                if(parts.Length==5 && int.TryParse(parts[3],out x) && int.TryParse(parts[4],out y))layout.Pin(parts[0],new Point(x,y));
                layout.Resize(parts[0],w,h);order.Add(parts[0]);
            }
        }
        foreach(string key in Keys)if(!order.Contains(key))order.Add(key);
        layout.Order.Clear();layout.Order.AddRange(order);return layout;
    }
    internal void Save(string path) {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var writer=new StreamWriter(tmp,false,new UTF8Encoding(false))) {
                writer.WriteLine(Steel?"mode=steel":"mode=normal");
                writer.WriteLine(Compact?"layout=compact":"layout=free");
                foreach(string key in CompactOrder)writer.WriteLine("compact={0}\t{1}",key,CompactHeight(key));
                foreach(string key in Order){var size=Sizes[key];Point p;writer.Write("{0}\t{1}\t{2}",key,size.Width,size.Height);if(Positions.TryGetValue(key,out p))writer.Write("\t{0}\t{1}",p.X,p.Y);writer.WriteLine();}
            }
            if(File.Exists(path)) File.Replace(tmp,path,null);else File.Move(tmp,path);
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
}
}