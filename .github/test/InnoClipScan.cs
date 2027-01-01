using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Compiled implementation of check-inno-checkbox-clip.ps1. Same scan and rules.
public static class InnoClipScan
{
    static int[] px;
    static int w, h;
    static int C(int x, int y) { return px[y * w + x]; }
    static int R(int c) { return (c >> 16) & 255; }
    static int G(int c) { return (c >> 8) & 255; }
    static int B(int c) { return c & 255; }
    static bool IsBg(int c) {
        int r=R(c),g=G(c),b=B(c);
        if(r>220 && g>220 && b>220) return true;
        return b>200 && g>180 && r>150 && b>r && Math.Abs(g-b)<40;
    }
    static bool IsBox(int c) {
        int r=R(c),g=G(c),b=B(c);
        if(b>=150 && r<=80 && g<=180 && b-r>=70) return true;
        return r>=70 && r<=180 && g>=70 && g<=180 && b>=70 && b<=180 &&
            Math.Abs(r-g)<25 && Math.Abs(g-b)<25 && r<230;
    }
    static bool IsBoxAa(int c) {
        if(IsBox(c)) return true;
        if(IsBg(c)) return false;
        int r=R(c),g=G(c),b=B(c);
        if(b>=160 && b-r>=40 && g>=80 && r<=160) return true;
        return r>=160 && r<=230 && g>=160 && g<=230 && b>=160 && b<=230 &&
            Math.Abs(r-g)<20 && Math.Abs(g-b)<20;
    }
    static int EdgeX(int x,int width,int yy,bool fromLeft,bool useAa) {
        if(yy<0 || yy>=h) return -1;
        if(fromLeft) {
            for(int xx=Math.Max(0,x-3);xx<=Math.Min(w-1,x+width+8);xx++) {
                int c=C(xx,yy); if(useAa?IsBoxAa(c):IsBox(c)) return xx;
            }
        } else {
            for(int xx=Math.Min(w-1,x+width+8);xx>=Math.Max(0,x-3);xx--) {
                int c=C(xx,yy); if(useAa?IsBoxAa(c):IsBox(c)) return xx;
            }
        }
        return -1;
    }
    static string Bool(bool b) { return b?"True":"False"; }
    public static string[] Scan(string path, out int clips) {
        var output=new List<string>();
        clips=0;
        using(var bmp=new Bitmap(path)) {
            w=bmp.Width;h=bmp.Height;
            px=new int[w*h];
            var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                for(int y=0;y<h;y++)
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64()+(long)y*data.Stride),px,y*w,w);
            } finally { bmp.UnlockBits(data); }
        }
        output.Add("CLIPSCAN "+path+" "+w+"x"+h);
        int candidates=0;
        bool[] visited=new bool[w*h];
        for(int y=1;y<h-1;y++) {
            for(int x=1;x<w-2;x++) {
                if(visited[y*w+x]) continue;
                if(!IsBox(C(x,y))) continue;
                if(!IsBg(C(x-1,y))) continue;
                int y2=y;
                while(y2+1<h) {
                    if(!IsBox(C(x,y2+1))) break;
                    if(!IsBg(C(x-1,y2+1))) break;
                    y2++;
                }
                int coreH=y2-y+1;
                if(coreH<10 || coreH>64) continue;
                for(int yy=y;yy<=y2;yy++) visited[yy*w+x]=true;
                if(x<=2 || x>=w-4) continue;
                int uy=y+Math.Max(2,Convert.ToInt32(coreH/5.0));
                if(uy>y2) uy=y+(int)Math.Floor(coreH/2.0);
                int x2=x;
                while(x2+1<w && IsBox(C(x2+1,uy))) {
                    if(x2-x+1>coreH+10) break;
                    x2++;
                }
                int width=x2-x+1;
                if(width<10 || width>coreH+10) continue;
                int gap=0;
                for(int xx=x2+1;xx<Math.Min(w,x2+9);xx++) {
                    if(IsBg(C(xx,uy))) gap++; else break;
                }
                if(gap<2) continue;
                int top=y;
                while(top-1>=1) {
                    if(EdgeX(x,width,top-1,true,true)<0) break;
                    top--;
                }
                int bot=y2;
                while(bot+1<=h-2) {
                    if(EdgeX(x,width,bot+1,true,true)<0) break;
                    bot++;
                }
                int visH=bot-top+1;
                if(visH>width*3 || visH>coreH+24) continue;
                int a=EdgeX(x,width,uy,true,false);
                int b=EdgeX(x,width,uy,false,false);
                int baa=EdgeX(x,width,uy,false,true);
                if(a<0) continue;
                int lm=a,rm=b;
                if(baa>rm) rm=baa;
                if(rm<0) continue;
                int same=0,n=0;
                for(int yy=y;yy<=y2;yy++) {
                    int le=EdgeX(x,width,yy,true,false);
                    if(le>=0) { n++; if(le==lm) same++; }
                }
                bool hardLeft=n>0 && same>=Convert.ToInt32(0.85*n);
                int la0=EdgeX(x,width,top,true,true);
                int ra0=EdgeX(x,width,top,false,true);
                int firstL=-1,firstR=-1;
                if(la0>=0) firstL=la0-lm;
                if(ra0>=0) firstR=rm-ra0;
                int t1=Math.Min(bot,top+2);
                int topL=0,topR=0;
                for(int yy=top;yy<=t1;yy++) {
                    int la=EdgeX(x,width,yy,true,true);
                    int ra=EdgeX(x,width,yy,false,true);
                    if(la>=0) topL=Math.Max(topL,la-lm);
                    if(ra>=0) topR=Math.Max(topR,rm-ra);
                }
                candidates++;
                bool clipped=hardLeft && firstL==0 && firstR>=1;
                string verdict=clipped?"CLIP":"ok";
                output.Add("CAND "+verdict+" at ("+x+","+y+") "+width+"x"+coreH+" coreH="+coreH+" vis=("+top+".."+bot+" h="+visH+") lm="+lm+" rm="+rm+" hardLeft="+Bool(hardLeft)+" gap="+gap+" firstL="+firstL+" firstR="+firstR+" topL="+topL+" topR="+topR+" uy="+uy);
                if(clipped) {
                    clips++;
                    output.Add("FAIL checkbox clipped in "+path+" at ("+x+","+y+") "+width+"x"+coreH+" firstL="+firstL+" firstR="+firstR+" vis=("+top+".."+bot+")");
                }
            }
        }
        output.Add("INNO_CHECKBOX_CLIP="+clips+" candidates="+candidates+" file="+path);
        return output.ToArray();
    }
}
