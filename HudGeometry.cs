using System;
using System.Drawing;

namespace RelicInfo {
// One entry per physical reward, in OCR order. A null entry is still a slot.
internal sealed class HudCard {
    internal readonly string Name, Quote;
    internal HudCard(string name,string quote) { Name=SingleLine(name,"未读出"); Quote=CompactQuote(quote); }
    static string SingleLine(string value,string fallback) {
        if(String.IsNullOrWhiteSpace(value))return fallback;
        return value.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
    }
    static string CompactQuote(string value) {
        string text=SingleLine(value,"暂无报价");
        // Make room for both sides. Never display a stale quote with its warning ellipsized away.
        if(!text.StartsWith("最低卖价：",StringComparison.Ordinal))return text;
        int stale=text.IndexOf("（旧缓存",StringComparison.Ordinal);
        if(stale>=0)text=text.Substring(0,stale);
        text=text.Replace("最低卖价：","卖 ").Replace("　最高买价：","  /  买 ").Replace(" 白金","p").Replace("暂无在线单","—");
        return (stale>=0?"旧 · ":"")+text;
    }
}

internal static class HudGeometry {
    // Full game client geometry from Vision.Band/Evaluate, not the debug image crops.
    // Slot width = 320/1280 of min(client width, .896*height); fewer cards center as a group.
    internal static Rectangle[] Place(Rectangle area,int count,int offsetX,int offsetY) {
        if(count<0 || count>4)throw new ArgumentOutOfRangeException("count");
        if(count==0 || area.Width<count || area.Height<=0)return new Rectangle[0];
        double scale=area.Height/1080.0;
        double pitch=Math.Min(area.Width,area.Height*.896)/4;
        if(pitch<1)return new Rectangle[0];
        int gap=Math.Max(2,(int)Math.Round(8*scale));
        int width=Math.Max(1,(int)Math.Floor(pitch)-gap);
        // Labels end above the reward artwork/name area; position is user-adjustable.
        int height=Math.Min(area.Height,Math.Max(28,(int)Math.Round(58*scale)));
        int y=(int)Math.Round(Math.Max(0,Math.Min(area.Height-height,area.Height*.245-height+offsetY*scale)));
        double firstLeft=area.Width/2.0-(count-1)*pitch/2-width/2.0;
        double shift=Math.Max(-firstLeft,Math.Min(area.Width-width-firstLeft-(count-1)*pitch,offsetX*scale));
        var result=new Rectangle[count];
        for(int i=0;i<count;i++) result[i]=new Rectangle(area.X+(int)Math.Round(firstLeft+shift+i*pitch,MidpointRounding.AwayFromZero),area.Y+y,width,height);
        return result;
    }
}
}
