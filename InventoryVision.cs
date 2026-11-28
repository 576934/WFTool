using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Media.Ocr;

namespace RelicInfo {
 public sealed class StockScan { public string Raw,Slug; public bool Suggested; public int? Count; }
 public sealed class InventoryVision {
    // Calibrated to the six-column warehouse/sell UI. OCR header and centered labels
    // are independent evidence; unsupported layouts must not silently import stock.
    static Bitmap Patch(Bitmap b, int x,int y,int w,int h,int zoom) {
        var dst=new Bitmap(w*zoom,h*zoom);
        float k=b.Height/1440f, offset=(b.Width-2560*k)/2;
        using(var g=Graphics.FromImage(dst)){g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(b,new Rectangle(0,0,dst.Width,dst.Height),new RectangleF(offset+x*k,y*k,w*k,h*k),GraphicsUnit.Pixel);}return dst;
    }
    bool gold;
    private InventoryVision() {}
    // Tick theme foreground is #BEA966. Its antialiased edges retain the
    // same hue against the dark background. Scale brightness to the red mask.
    static bool GoldHue(Color p) {
        return Math.Abs(190*p.G-169*p.R)<190*8 && Math.Abs(190*p.B-102*p.R)<190*11;
    }
    bool Ink(Color p,int t){
        if(gold) return p.R>t*190/255 && GoldHue(p);
        return p.R>t && p.R-p.G>t*.35 && p.R-p.B>t*.29;}
    bool BadgeInk(Color p,int t) {
        if(!gold) return Ink(p,t);
        return p.R>Math.Max(150,t*190/255) && Math.Abs(190*p.G-169*p.R)<190*3 && Math.Abs(190*p.B-102*p.R)<190*4;
    }
    Bitmap Mask(Bitmap src,int t){var b=new Bitmap(src.Width,src.Height);for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)b.SetPixel(x,y,Ink(src.GetPixel(x,y),t)?Color.Black:Color.White);return b;}
    static async Task<string> Read(Bitmap b,OcrEngine e){var r=await Vision.Recognize(b,e).ConfigureAwait(false);return String.Join(" ",r.Lines.OrderBy(l=>l.Words.Min(w=>w.BoundingRect.Y)).Select(l=>l.Text)).Trim();}
    static string Compact(string s){return Regex.Replace(s,@"\s+","");}
    // Reflow both actual ink rows; do not supply a predicted suffix to OCR.
    static Bitmap Reflow(Bitmap mask,out int split){split=0;var line=new Bitmap(1100,88);using(var g=Graphics.FromImage(line)){g.Clear(Color.White);int dst=12;
        for(int i=0;i<2;i++){if(i==1)split=dst-3;int top=i==0?7:36,h=i==0?29:29,left=mask.Width,right=-1;
            for(int x=0;x<mask.Width;x++)for(int y=top;y<top+h;y++)if(mask.GetPixel(x,y).R==0){left=Math.Min(left,x);right=Math.Max(right,x);break;}
            if(right<left)continue;
            // Artwork can extend behind labels. Only discard a separated side
            // fragment when the remaining text block is centered on the card.
            int last=-1;for(int x=left;x<=right;x++){bool on=false;for(int y=top;y<top+h;y++)if(mask.GetPixel(x,y).R==0){on=true;break;}if(!on)continue;
                if(last>=0&&x-last>32){if(Math.Abs((x+right-mask.Width)/2)<12)left=x;else if(Math.Abs((left+last-mask.Width)/2)<12){right=last;break;}}last=x;}
            int w=right-left+1;g.DrawImage(mask,new Rectangle(dst,12,2*w,2*h),new Rectangle(left,top,w,h),GraphicsUnit.Pixel);dst+=2*w+6;
        }}return line;}
    static void RememberSuggestion(Market market,string text,Dictionary<string,string> candidates){
        string slug=market.SuggestStock(text);
        if(slug!=null)candidates[slug]=text;
    }
    static string Match(Market m,string s){return m.Match(s);}
    async Task<int?> Number(Bitmap badge,OcrEngine en,int threshold){
        using(var line=new Bitmap(330,96))using(var f=new Font("Arial",44,GraphicsUnit.Pixel)){
            using(var g=Graphics.FromImage(line)){g.Clear(Color.White);g.DrawString("Qty",f,Brushes.Black,2,18);}
            int end=119;for(int x=49,last=-1;x<119;x++){int n=0;for(int y=12;y<48;y++)if(BadgeInk(badge.GetPixel(x,y),threshold))n++;if(n==0)continue;
                if(last==-1&&x>61)return null;if(last>=0&&x-last>18){if(BadgePixels(badge,new Rectangle(x,12,119-x,36),threshold)>8)return null;end=x;break;}last=x;}
            for(int y=12;y<48;y++)for(int x=49;x<end;x++)if(BadgeInk(badge.GetPixel(x,y),threshold)){
                if(!BadgeInk(badge.GetPixel(x-1,y),threshold)&&!BadgeInk(badge.GetPixel(x+1,y),threshold)&&!BadgeInk(badge.GetPixel(x,y-1),threshold)&&!BadgeInk(badge.GetPixel(x,y+1),threshold))continue;
                if(x==49||x==118||y==12||y==47)return null;
                for(int dx=0;dx<2;dx++)for(int dy=0;dy<2;dy++)line.SetPixel(88+2*(x-49)+dx,10+2*(y-12)+dy,Color.Black);
            }
            if(gold)using(var g=Graphics.FromImage(line))g.DrawString("pcs",f,Brushes.Black,230,18);
            var val=Compact(await Read(line,en).ConfigureAwait(false));var m=Regex.Match(val,gold?@"^Qty([1-9][0-9]{0,5})pcs$":@"^Qty([1-9][0-9]{0,5})$",RegexOptions.IgnoreCase);return m.Success?(int?)Int32.Parse(m.Groups[1].Value):null;
        }
    }
    // The built-blueprint microscope has a thin eyepiece and a wide base.
    // Occupied 4x4 cells measured on the 1440p badge patches in dist.
    static readonly string[] MicroscopeShape = {
        "...#...", "...#...", "..###..", ".####..", "######.",
        ".##..#.", "#.#..#.", "#..####", "#######"
    };
    static readonly string[] GoldMicroscopeShape = {
        ".......", "...#...", "..##...", ".####..", "###....",
        "..#..#.", "..#..#.", "....##.", "....###"
    };
    bool Microscope(Bitmap badge,out int top) {
        top=0;
        // Veto even faint/partial numbers before accepting the icon as one.
        if (BadgePixels(badge,new Rectangle(49,12,70,36),130)>4) return false;
        int left=48, right=-1, bottom=-1, ink=0;
        // Anchor at the base so strokes above the eyepiece stay in the number ROI.
        for (int y=53;y>=36 && bottom<0;y--)
            if (BadgePixels(badge,new Rectangle(10,y,38,1),155)>0) bottom=y;
        top=bottom-36;
        if(top<6 || top>16) return false;
        for (int y=top;y<=bottom;y++) for (int x=10;x<48;x++) {
            if (!BadgeInk(badge.GetPixel(x,y),155)) continue;
            left=Math.Min(left,x); right=Math.Max(right,x);
            ink++;
        }
        if (ink<(gold?295:360) || ink>500 || left<13 || left>20 ||
            right-left<25 || right-left>30) return false;
        var shape=gold?GoldMicroscopeShape:MicroscopeShape;
        int mismatches=0;
        for (int row=0;row<MicroscopeShape.Length;row++) for (int col=0;col<7;col++) {
            var cell=new Rectangle(left+4*col,top+4*row,4,4);
            if ((BadgePixels(badge,cell,155)>=7)!=(shape[row][col]=='#')) mismatches++;
        }
        return mismatches<=8;
    }
    async Task<int?> MicroscopeCount(Bitmap image,int x,int y,int top,OcrEngine en) {
        // The scrolling viewport can hide the number while leaving the icon visible.
        if (y-30<255) return null;
        using(var above=Patch(image,x+8,y-30,80,30+top,1)) {
            int left=above.Width,right=-1,first=above.Height,last=-1;
            for(int v=0;v<above.Height;v++) for(int u=0;u<above.Width;u++) {
                if(!BadgeInk(above.GetPixel(u,v),130)) continue;
                left=Math.Min(left,u); right=Math.Max(right,u);
                first=Math.Min(first,v); last=Math.Max(last,v);
            }
            if(right<0) return 1;
            // Only a complete, digit-height run starting above the icon qualifies.
            int width=right-left+1,height=last-first+1;
            if(en==null || left==0 || left>35 || right==above.Width-1 || first==0 ||
                last==above.Height-1 || height<19 || height>28 || width<5 || width>61) return null;
            using(var normalized=new Bitmap(120,56)) {
                using(var g=Graphics.FromImage(normalized)) g.DrawImageUnscaled(above,54-left,17-first);
                int? a=await Number(normalized,en,130).ConfigureAwait(false);
                int? b=await Number(normalized,en,gold?220:145).ConfigureAwait(false);
                return a==b && a>1?a:null;
            }
        }
    }
    static bool VisibleCorner(Bitmap b){var colors=new HashSet<int>();for(int y=12;y<47;y+=3)for(int x=12;x<103;x+=3)colors.Add(b.GetPixel(x,y).ToArgb());return colors.Count>=12;}
    int BadgePixels(Bitmap b,Rectangle area,int t){int n=0;for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++)if(BadgeInk(b.GetPixel(x,y),t))n++;return n;}
    bool HasLabelInk(Bitmap name) {
        int count=0;
        for(int y=0;y<name.Height;y++)for(int x=0;x<name.Width;x++)
            if(Ink(name.GetPixel(x,y),155) && ++count>=180)return true;
        return false;
    }
    // Fold accent pixels across repeated card rows to recover the scroll offset.
    int FirstCardTop(Bitmap image) {
        const int pitch=296;
        var ink=new int[pitch];
        using(var grid=Patch(image,96,270,1640,1000,1))
            for(int y=0;y<grid.Height;y++)for(int x=4;x<grid.Width;x+=5)
                if(Ink(grid.GetPixel(x,y),185)) ink[(y+270)%pitch]++;
        int bestPhase=260,bestScore=0;
        for(int phase=0;phase<pitch;phase++) {
            int score=0;
            for(int d=0;d<58;d++) {
                int n=phase+194+d;
                score+=2*ink[n%pitch]-ink[(n+60)%pitch]-ink[(n+pitch-60)%pitch];
            }
            if(score>bestScore){bestScore=score;bestPhase=phase;}
        }
        if(Math.Abs(bestPhase-260)<5)bestPhase=260;
        if(bestPhase+187<255)bestPhase+=pitch;
        return bestPhase;
    }
    public static Task<List<StockScan>> Scan(Bitmap image,string lang,Market market){
        return new InventoryVision().ScanImage(image,lang,market);
    }
    async Task<List<StockScan>> ScanImage(Bitmap image,string lang,Market market){
        if(image==null||market==null)throw new ArgumentNullException(image==null?"image":"market");var result=new List<StockScan>();
        if(image.Height<720 || image.Width<image.Height*1.55)return result;
        var e=Vision.Engine(lang);OcrEngine en=null;try{en=Vision.Engine("en-US");}catch(InvalidOperationException){}
        using(var header=Patch(image,95,40,680,145,1)){string h=Compact(await Read(header,e).ConfigureAwait(false));if(!Regex.IsMatch(h,@"仓库|倉庫|inventory",RegexOptions.IgnoreCase)||!Regex.IsMatch(h,@"prime",RegexOptions.IgnoreCase))return result;
            int goldPixels=0,redPixels=0;
            for(int y=0;y<header.Height;y+=2)for(int x=0;x<header.Width;x+=2){
                Color p=header.GetPixel(x,y);
                if(p.R>145 && GoldHue(p))goldPixels++;
                if(Ink(p,155))redPixels++;
            }
            gold=goldPixels>=100 && goldPixels>redPixels;
        }
        var unmarked=new List<StockScan>();bool calibrated=false;
        for(int y=FirstCardTop(image);y+256<=1314;y+=296)for(int col=0;col<6;col++){
            int x=96+277*col;
            using(var name=Patch(image,x-5,y+187,269,69,1))using(var badge=Patch(image,x,y,120,56,1)){
                if(!HasLabelInk(name))continue;
                var guesses=new Dictionary<string,string>(); var hits=new Dictionary<string,string>();string raw="";
                foreach(int t in new[]{145,185})using(var mask=Mask(name,t))using(var large=new Bitmap(mask,mask.Width*2,mask.Height*2)){
                    var block=await Vision.Recognize(large,e).ConfigureAwait(false);
                    string s=String.Join(" ",block.Lines.OrderBy(l=>l.Words.Min(w=>w.BoundingRect.Y)).Select(l=>l.Text));RememberSuggestion(market,s,guesses);if(s.Length>raw.Length)raw=s;string slug=Match(market,s);if(slug!=null)hits[slug]=s;
                    int split;using(var joined=Reflow(mask,out split)){var r=await Vision.Recognize(joined,e).ConfigureAwait(false);string j=r.Text;RememberSuggestion(market,j,guesses);if(j.Length>raw.Length)raw=j;slug=Match(market,j);if(slug!=null)hits[slug]=j;
                        // Join alternate reads only at the measured physical line break.
                        // Every suffix word must be wholly inside the second-row pixels.
                        if(split>12){
                            var words=r.Lines.SelectMany(l=>l.Words).ToList();if(!words.Any(w=>w.BoundingRect.Left<split&&w.BoundingRect.Right>split)){
                                string tail=String.Join(" ",words.Where(w=>w.BoundingRect.Left>=split).Select(w=>w.Text));
                                var lines=block.Lines.Where(l=>l.Words.All(w=>w.BoundingRect.Top+w.BoundingRect.Height/2<72)).ToList();
                                if(lines.Count==1&&tail.Length>0){string full=lines[0].Text+" "+tail;slug=Match(market,full);if(slug!=null)hits[slug]=full;}
                            }
                        }
                    }
                }
                // Three wrapped lines share the same lower baseline as shorter labels.
                // Include the preceding line and require a complete catalog name.
                if(hits.Count==0){
                    using(var extended=Patch(image,x-5,y+154,269,103,1)){
                        foreach(int threshold in new[]{145,185}){
                            using(var binary=Mask(extended,threshold))
                            using(var enlarged=new Bitmap(binary,binary.Width*2,binary.Height*2)){
                                string title=await Read(enlarged,e).ConfigureAwait(false);
                                string slug=Match(market,title);
                                var prefixRead=Regex.Match(title,@"^\s*([A-Za-z]{6,})\s+Prime\b",RegexOptions.IgnoreCase);
                                if(slug==null && prefixRead.Success && !String.IsNullOrWhiteSpace(raw)){
                                    string stem=prefixRead.Groups[1].Value;
                                    // Only one Latin substitution is allowed. The whole part suffix must match.
                                    for(int pos=0;pos<stem.Length;pos++)for(char replacement='a';replacement<='z';replacement++){
                                        string candidate=stem.Substring(0,pos)+replacement+stem.Substring(pos+1)+" Prime "+raw;
                                        string guess=Match(market,candidate);
                                        if(guess!=null)guesses[guess]=prefixRead.Value+" "+raw;
                                    }
                                }
                                if(slug==null && en!=null){
                                    var english=await Vision.Recognize(enlarged,en).ConfigureAwait(false);
                                    var words=english.Lines.SelectMany(l=>l.Words).ToList();
                                    for(int wi=1;wi<words.Count;wi++){
                                        if(!String.Equals(words[wi].Text,"Prime",StringComparison.OrdinalIgnoreCase))continue;
                                        string combined=words[wi-1].Text+" Prime "+raw;
                                        slug=Match(market,combined);
                                        if(slug!=null){title=combined;break;}
                                    }
                                }
                                if(slug!=null){hits[slug]=title;raw=title;}
                            }
                        }
                    }
                }
                // Retry unresolved titles with their original anti-aliased pixels. A hard
                // threshold can remove the fine strokes that distinguish Chinese suffixes.
                if(hits.Count==0 && raw.Length>0){
                    foreach(int dx in new[]{0,-3,4})foreach(int t in new[]{105,165,205,225})
                    using(var patch=Patch(image,x-5,y+187+dx,269,69,1))using(var binary=Mask(patch,t)){
                        int split;using(var joined=Reflow(binary,out split)){
                            string title=await Read(joined,e).ConfigureAwait(false);RememberSuggestion(market,title,guesses);string key=Match(market,title);if(key!=null)hits[key]=title;
                        }
                    }
                    foreach(int zoom in new[]{2,3})using(var retry=new Bitmap(name.Width*zoom+32,name.Height*zoom+32)){
                        using(var g=Graphics.FromImage(retry)){g.Clear(Color.Black);g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(name,16,16,name.Width*zoom,name.Height*zoom);}
                        string title=await Read(retry,e).ConfigureAwait(false);RememberSuggestion(market,title,guesses);string key=Match(market,title);if(key!=null)hits[key]=title;
                    }
                }
                if(raw.Length==0)continue;var item=new StockScan{Raw=raw};if(hits.Count==1){item.Slug=hits.Keys.First();item.Raw=hits.Values.First();}else if(hits.Count==0&&guesses.Count==1){item.Suggested=true;item.Slug=guesses.Keys.First();item.Raw=guesses.Values.First();}result.Add(item);
                if(y<255)continue; // the stack corner is outside the scrolling viewport
                int markCols=0;for(int u=10;u<48;u++)if(BadgePixels(badge,new Rectangle(u,11,1,36),155)>0)markCols++;
                int mark=BadgePixels(badge,new Rectangle(10,11,38,36),155),digit=BadgePixels(badge,new Rectangle(49,12,70,36),145);
                int microscopeTop;
                if(en!=null&&mark>130&&digit>30){int? a=await Number(badge,en,130).ConfigureAwait(false),b=await Number(badge,en,gold?220:145).ConfigureAwait(false);if(a==b&&a>1){item.Count=a;calibrated=true;}}
                else if (digit<=4 && mark>130 && Microscope(badge,out microscopeTop))
                    item.Count=await MicroscopeCount(image,x,y,microscopeTop,en).ConfigureAwait(false);
                // Empty is not OCR failure: both reserved regions must be free of
                // accent ink, and at least one sibling must prove the badge layout.
                else if((mark<6||markCols<=2)&&digit<=4&&item.Slug!=null&&VisibleCorner(badge))unmarked.Add(item);
            }
        }
        // All-single pages have no numeric stack marker to calibrate against.
        // Multiple readable cards with clear, textured corners validate that layout.
        if(calibrated || unmarked.Count>=3)foreach(var item in unmarked)item.Count=1;
        return result;
    }
 }
}
