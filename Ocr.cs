using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace RelicInfo {
 public static class Vision {
    private static Bitmap Crop(Bitmap source, RectangleF area, int w, int h) {
        var b=new Bitmap(w,h,PixelFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(b)) {
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(source,new Rectangle(0,0,w,h),area,GraphicsUnit.Pixel);
        }
        return b;
    }
    // Four possible card slots occupy a centered strip. WFInfo's debug crops contain
    // this entire strip but omit either the rest of the screen or the card artwork.
    private static Bitmap Band(Bitmap b,bool tall) {
        double aspect=(double)b.Width/b.Height;
        float w=(float)Math.Min(b.Width,b.Height*.896);
        RectangleF area=new RectangleF((b.Width-w)/2,b.Height*.378f,w,b.Height*.052f);
        if(aspect>8) area=new RectangleF(0,0,b.Width,b.Height);
        else if(aspect>3.6 && aspect<4.6) area=new RectangleF(0,b.Height*.744f,b.Width,b.Height*.256f);
        if(tall && aspect<=3.6)area=new RectangleF(area.X,b.Height*.349f,area.Width,b.Height*.113f);
        return Crop(b,area,1280,tall?174:80);
    }
    // Projection is only a cheap empty-cell check; it never selects the layout.
    private static Bitmap Mask(Bitmap b, out int[] ink) {
        int w=b.Width,h=b.Height; var box=new Rectangle(0,0,w,h);
        var m=new Bitmap(w,h,PixelFormat.Format32bppArgb); int[] px=new int[w*h];
        var d=b.LockBits(box,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try { System.Runtime.InteropServices.Marshal.Copy(d.Scan0,px,0,px.Length); } finally { b.UnlockBits(d); }
        int reds=0; foreach(int p in px){int r=(p>>16)&255,g=(p>>8)&255,bl=p&255; if(r>150 && r-g>40 && r-bl>30) reds++;}
        bool red=reds>150 && reds<px.Length/3; ink=new int[w];
        for(int i=0;i<px.Length;i++) { int p=px[i],r=(p>>16)&255,g=(p>>8)&255,bl=p&255;
            bool on=red ? r>135 && r-g>36 && r-bl>27 : (r*3+g*6+bl)>1660;
            if(on) ink[i%w]++; px[i]=on ? unchecked((int)0xff000000) : -1;
        }
        d=m.LockBits(box,ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
        try {System.Runtime.InteropServices.Marshal.Copy(px,0,d.Scan0,px.Length);} finally {m.UnlockBits(d);}
        return m;
    }
    private static string Clean(OcrResult r) {
        return CleanText(string.Join(" ",r.Lines.Select(l=>l.Text)));
    }
    private static string CleanText(string text) {
        text=Regex.Replace(text,@"(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])", "");
        return Regex.Replace(text,@"\s+"," ").Trim();
    }
    static string JoinKey(string text){return new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());}
    // All OCR calls receive exactly one physical slot. Never reconstruct text from
    // the whole strip: a word in the neighboring reward is not a suffix.
    static bool Usable(string text) {
        return Regex.IsMatch(text,@"[a-zA-Z\u3400-\u9fff]{2}") && !Regex.IsMatch(text,@"载入中|loading",RegexOptions.IgnoreCase);
    }
    static bool Centered(OcrResult r,int w) {
        var words=r.Lines.SelectMany(l=>l.Words).ToList(); if(words.Count==0)return false;
        double left=words.Min(v=>v.BoundingRect.Left),right=words.Max(v=>v.BoundingRect.Right);
        return left>w*.01 && right<w*.99 && Math.Abs((left+right)/2-w/2)<w*.15;
    }
    static async Task<string> ReadCrop(Bitmap b,OcrEngine engine) {
        var r=await Recognize(b,engine).ConfigureAwait(false);
        string t=Clean(r);return Centered(r,b.Width)&&Usable(t)?t:"";
    }
    // Find compact groups of adjacent text rows. Only a complete group can be a
    // candidate, never a keyword or a dictionary-valid prefix of a longer group.
    static async Task<string> Wrapped(Bitmap mask,int x,OcrEngine engine,Func<string,bool> known) {
        int w=320,h=mask.Height; var rows=new List<int[]>();int[] pixels=new int[w*h];
        var d=mask.LockBits(new Rectangle(x,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try {for(int y=0;y<h;y++)System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(d.Scan0,y*d.Stride),pixels,y*w,w);} finally {mask.UnlockBits(d);}
        int start=-1,last=0;
        for(int y=0;y<=h+2;y++) {
            int ink=0;if(y<h)for(int u=0;u<w;u++)if((pixels[y*w+u]&255)==0)ink++;
            if(ink>=3 && ink<w*.8){if(start<0)start=y;last=y;}
            else if(start>=0 && y-last>=3){if(last-start>=5 && last-start<=45)rows.Add(new[]{start,last});start=-1;}
        }
        // Card ornament / owned indicator below the name can also make a row.
        // Split at the wide gap, keeping the entire group nearest the title anchor.
        var groups=new List<List<int[]>>();
        foreach(var row in rows){if(groups.Count==0 || row[0]-groups.Last().Last()[1]>21)groups.Add(new List<int[]>());groups.Last().Add(row);}
        rows=groups.Where(g=>g.Count<=3).OrderBy(g=>Math.Abs((g[0][0]+g.Last()[1])/2-84)).FirstOrDefault();
        if(rows==null || (rows[0][0]+rows.Last()[1])/2<30 || (rows[0][0]+rows.Last()[1])/2>145)return "";
        if(rows.Count>=2) {
            // A final singleton glyph may not be recognized in isolation. OCR the
            // entire connected group, requiring position evidence for EVERY row.
            int top=rows[0][0],ht=rows.Last()[1]-top+1;
            int from=Math.Max(0,top-12),to=Math.Min(h,rows.Last()[1]+18);
            using(var block=Crop(mask,new RectangleF(x,from,320,to-from),640,2*(to-from))) {
                var r=await Recognize(block,engine).ConfigureAwait(false);
                var lines=r.Lines.OrderBy(l=>l.Words.Min(v=>v.BoundingRect.Top)).ToList();
                if(known!=null && Centered(r,block.Width) && lines.Count==rows.Count) {
                    var pieces=new List<string>();
                    for(int i=0;i<rows.Count;i++) {
                        var wordsInRow=lines[i].Words;double cy=wordsInRow.Average(v=>v.BoundingRect.Top+.5*v.BoundingRect.Height)*.5+from;
                        if(cy<rows[i][0]-2 || cy>rows[i][1]+2)break;
                        pieces.Add(lines[i].Text);
                    }
                    if(pieces.Count==rows.Count){string combined=String.Join(" ",pieces);if(known(combined))return combined;
                        // A second, isolated read of the same first row can avoid
                        // a damaged stroke; the suffix still comes from a real box.
                        int firstTop=Math.Max(0,top-4),firstHeight=rows[0][1]-firstTop+4;
                        using(var first=Crop(mask,new RectangleF(x,firstTop,320,firstHeight),640,2*firstHeight)) {
                            string firstText=await ReadCrop(first,engine).ConfigureAwait(false);if(firstText!=""){pieces[0]=firstText;combined=String.Join(" ",pieces);if(known(combined))return combined;}
                        }
                    }
                }
            }
            foreach(int pad in new[]{0,4})using(var block=new Bitmap(664,2*(ht+2*pad)+24)) {
                using(var g=Graphics.FromImage(block)){g.Clear(Color.White);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(mask,new Rectangle(12,12+2*pad,640,ht*2),new Rectangle(x,top,320,ht),GraphicsUnit.Pixel);}
                var r=await Recognize(block,engine).ConfigureAwait(false);var boxes=r.Lines.SelectMany(l=>l.Words).Select(v=>v.BoundingRect).ToList();
                if(Centered(r,block.Width) && rows.All(row=>boxes.Any(b=>b.Top+b.Height*.5>=12+2*(pad+row[0]-top)-3 && b.Top+b.Height*.5<=12+2*(pad+row[1]-top)+3))) {
                    string complete=Clean(r);if(known!=null && known(complete))return complete;
                }
            }
        }
        // Reflow the actual ink, never text predictions. Windows OCR often skips
        // an isolated CJK glyph on its own line even when its strokes are intact.
        if(rows.Count>=2 && known!=null) {
            var rects=new List<Rectangle>();
            foreach(var row in rows){int left=w,right=-1;
                for(int u=0;u<w;u++){int n=0;for(int y=row[0];y<=row[1];y++)if((pixels[y*w+u]&255)==0)n++;if(n>=2){left=Math.Min(left,u);right=u;}}
                if(right<left || left<2 || right>w-3 || Math.Abs((left+right)/2-w/2)>w*.15)break;
                rects.Add(new Rectangle(x+left,row[0],right-left+1,row[1]-row[0]+1));
            }
            if(rects.Count==rows.Count)using(var line=new Bitmap(24+rects.Sum(r=>2*r.Width+8),24+rects.Max(r=>2*r.Height))) {
                using(var g=Graphics.FromImage(line)){g.Clear(Color.White);g.InterpolationMode=InterpolationMode.NearestNeighbor;int dx=12;
                    foreach(var rect in rects){g.DrawImage(mask,new Rectangle(dx,line.Height-12-rect.Height*2,rect.Width*2,rect.Height*2),rect,GraphicsUnit.Pixel);dx+=rect.Width*2+8;}}
                var result=await Recognize(line,engine).ConfigureAwait(false);string joined=Clean(result);
                // A valid shorter prefix is not enough: last row's ink has to be read too.
                if(known(joined) && result.Lines.SelectMany(l=>l.Words).Any(v=>v.BoundingRect.Right>line.Width-20-rects.Last().Width))return joined;
            }
        }
        var words=new List<string>();
        for(int i=0;i<rows.Count;i++) {
            if(i>0 && rows[i][0]-rows[i-1][1]>21)return "";
            int ht=rows[i][1]-rows[i][0]+1;
            using(var line=new Bitmap(664,ht*2+20)) {
                using(var g=Graphics.FromImage(line)){g.Clear(Color.White);g.InterpolationMode=InterpolationMode.NearestNeighbor;g.DrawImage(mask,new Rectangle(12,10,640,ht*2),new Rectangle(x,rows[i][0],320,ht),GraphicsUnit.Pixel);}
                var r=await Recognize(line,engine).ConfigureAwait(false);string text=Clean(r);
                if(text.Length==0||!Centered(r,line.Width))return "";words.Add(text);
            }
        }
        return String.Join(" ",words);
    }
    sealed class Layout { public List<string> Names=new List<string>();public int Score; }
    static async Task<Layout> Evaluate(Bitmap source,Bitmap mask,int[] ink,Bitmap tall,int[] ext,OcrEngine engine,Func<string,string> match,int count) {
        Func<string,bool> known=match==null?null:(Func<string,bool>)(s=>match(s)!=null);
        var layout=new Layout();float strip=Math.Min(source.Width,source.Height*.896f);
        for(int i=0;i<count;i++) {
            int x=(4-count)*160+i*320;string text="";var alternatives=new List<string>();
            if(ink.Skip(x).Take(320).Sum()>=65)using(var card=Crop(mask,new RectangleF(x,0,320,80),640,160))text=await ReadCrop(card,engine).ConfigureAwait(false);
            if(tall!=null) {
                // Use original colours as well as the threshold mask: CJK strokes
                // and antialiased text sometimes disappear when binarized.
                var src=new RectangleF((source.Width-strip)/2+x*strip/1280f,source.Height*.349f,strip/4,source.Height*.113f);
                using(var natural=Crop(source,src,Math.Max(1,(int)src.Width*2),Math.Max(1,(int)src.Height*2))) {
                    string t=await ReadCrop(natural,engine).ConfigureAwait(false);if(t!="") alternatives.Add(t);
                }
                if(ext.Skip(x).Take(320).Sum()>=65 && !alternatives.Any(t=>known!=null&&known(t))) {
                    string t=await Wrapped(tall,x,engine,known).ConfigureAwait(false);if(Usable(t))alternatives.Add(t);
                }
            }
            var all=alternatives.Concat(new[]{text}).Where(t=>t!="").ToList();
            var hits=all.Where(t=>known!=null&&known(t)).ToList();
            if(hits.Count>0) {
                var best=hits.OrderByDescending(t=>JoinKey(t).Length).First();string k=JoinKey(best);
                // Contradictory complete names or a visibly truncated prefix: abstain.
                if(hits.Any(t=>match(t)!=match(best)) || alternatives.Any(t=>JoinKey(t)!=k && JoinKey(t).StartsWith(k,StringComparison.Ordinal)))text="";
                else {text=best;layout.Score+=6;}
            } else if(alternatives.Count>0 && (text=="" || alternatives.Any(t=>JoinKey(t).StartsWith(JoinKey(text),StringComparison.Ordinal))))text=alternatives.OrderByDescending(t=>JoinKey(t).Length).First();
            if(text!="")layout.Score++;
            layout.Names.Add(CleanText(text));
        }
        return layout;
    }
    public static Task<string[]> ReadAsync(Bitmap gameImage,string lang){return ReadAsync(gameImage,lang,null,0);}
    public static Task<string[]> ReadAsync(Bitmap gameImage,string lang,Func<string,bool> known){return ReadAsync(gameImage,lang,known==null?null:(Func<string,string>)(s=>known(s)?JoinKey(s):null),0);}
    public static async Task<string[]> ReadAsync(Bitmap gameImage,string lang,Func<string,string> match,int slots) {
        if(gameImage==null)throw new ArgumentNullException("gameImage");
        if(slots<0||slots>4)throw new ArgumentOutOfRangeException("slots");
        int[] ink,ext=null;bool full=(double)gameImage.Width/gameImage.Height<=3.6;
        using(var band=Band(gameImage,false))using(var mask=Mask(band,out ink))
        using(var wide=full?Band(gameImage,true):null)using(var tall=wide==null?null:Mask(wide,out ext)) {
            var engine=Engine(lang);var layout=await Evaluate(gameImage,mask,ink,tall,ext,engine,match,slots==0?4:slots).ConfigureAwait(false);
            if(slots!=0)return layout.Names.ToArray();
            var odd=await Evaluate(gameImage,mask,ink,tall,ext,engine,match,3).ConfigureAwait(false);
            if(odd.Score==layout.Score)return new string[0]; // no independent winner
            var names=(odd.Score>layout.Score?odd:layout).Names;
            while(names.Count>=2 && names[0]=="" && names[names.Count-1]==""){names.RemoveAt(names.Count-1);names.RemoveAt(0);}
            return names.Any(t=>t!="")?names.ToArray():new string[0];
        }
    }
    public static async Task<bool> IsRewardAsync(Bitmap gameImage,string lang) {
        if(gameImage==null) throw new ArgumentNullException("gameImage");
        // Title or status UI is independent from item names. A cropped strip is not
        // itself sufficient evidence for automatic recognition.
        if((double)gameImage.Width/gameImage.Height>3.6) return false;
        var engine=Engine(lang); float w=Math.Min(gameImage.Width,gameImage.Height*.94f);
        foreach(var range in new[]{new[]{.035f,.16f},new[]{.202f,.045f},new[]{.592f,.096f}}) {
            using(var patch=Crop(gameImage,new RectangleF((gameImage.Width-w)/2,gameImage.Height*range[0],w,gameImage.Height*range[1]),1200,(int)(1200*gameImage.Height*range[1]/w))) {
                var recognized=await Recognize(patch,engine).ConfigureAwait(false);
                string t=Clean(recognized).Replace(" ","");
                if(range[0]<.25f && recognized.Lines.Any(l=>Regex.IsMatch(JoinKey(l.Text),@"^(遗物奖励|relicrewards?)$",RegexOptions.IgnoreCase))) return true;
                if(Regex.IsMatch(t,@"选择.{0,5}奖励|额外奖励|select.{0,5}reward|bonusreward",RegexOptions.IgnoreCase)) return true;
                if(Regex.IsMatch(t,@"已拥有|已制造|owned|crafted",RegexOptions.IgnoreCase)) {
                    var names=await ReadAsync(gameImage,lang).ConfigureAwait(false);
                    return names.Any(s=>Regex.IsMatch(s,@"prime|蓝图|forma|blueprint",RegexOptions.IgnoreCase));
                }
            }
        }
        return false;
    }
    internal static OcrEngine Engine(string lang) {
        var ocr = OcrEngine.TryCreateFromLanguage(new Language(lang));
        if (ocr == null) throw new InvalidOperationException("Windows OCR language not installed: " + lang);
        return ocr;
    }
    internal static async Task<OcrResult> Recognize(Bitmap b, OcrEngine engine) {
        var rect = new Rectangle(0,0,b.Width,b.Height);
        using(var writer = new Windows.Storage.Streams.DataWriter()) {
            var data=b.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try { var pixels=new byte[b.Width*b.Height*4]; for(int y=0;y<b.Height;y++) System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),pixels,y*b.Width*4,b.Width*4); writer.WriteBytes(pixels); } finally { b.UnlockBits(data); }
            using(var sb=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,b.Width,b.Height,BitmapAlphaMode.Ignore)) {
                var op=engine.RecognizeAsync(sb);
                try { while(op.Status==Windows.Foundation.AsyncStatus.Started) await Task.Delay(10).ConfigureAwait(false); return op.GetResults(); } finally { op.Close(); }
            }
        }
    }
 }
}
