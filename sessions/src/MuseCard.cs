using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading;
using AsyncStatus=Windows.Foundation.AsyncStatus;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Rectangle=System.Drawing.Rectangle;

namespace UsageSessions
{
    // The Microsoft Store Muse UI may expose only an empty XAML pane to UIA.
    // Read just a fixed section of the General settings panel in memory.
    internal static class MuseCard
    {
        [StructLayout(LayoutKind.Sequential)] struct Bounds {internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Bounds rect);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
        [DllImport("gdi32.dll")] static extern int IntersectClipRect(IntPtr dc,int l,int t,int r,int b);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("gdi32.dll")] static extern int ExcludeClipRect(IntPtr dc,int l,int t,int r,int b);
        internal static Quota Read(IntPtr h,out string status){
            status="Muse の設定 → 一般を開いてください";
            var was=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try{
                Bounds rect;
                if(!GetWindowRect(h,out rect))return null;
                double scale=GetDpiForWindow(h)/96.0;
                int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;
                if(scale<0.8 || scale>4 || width<815*scale || height<620*scale)return null;
                var title=new Rectangle(width/2-(int)(395*scale),height/2-(int)(283*scale),(int)(352*scale),(int)(52*scale));
                var area=new Rectangle(width/2-(int)(158*scale),height/2-(int)(152*scale),
                    (int)(542*scale),(int)(190*scale));
                if((long)width*height>16000000)return null;
                using(var pic=new Bitmap(width,height,PixelFormat.Format32bppRgb)){
                    using(var g=Graphics.FromImage(pic)){
                        var dc=g.GetHdc();
                        try{
                            // Request a render of the verified app, not the desktop. Exclude
                            // the space between the title and card, including the account row.
                            if(IntersectClipRect(dc,title.Left,title.Top,area.Right,area.Bottom)<2 ||
                               ExcludeClipRect(dc,title.Left,title.Bottom,area.Right,area.Top)<2 ||
                               ExcludeClipRect(dc,title.Right,title.Top,area.Right,title.Bottom)<2 ||
                               ExcludeClipRect(dc,title.Left,area.Top,area.Left,area.Bottom)<2 ||
                               !PrintWindow(h,dc,2))return null;
                        }finally{g.ReleaseHdc(dc);}
                    }
                    var utc=DateTime.UtcNow;
                    var languages=OcrEngine.AvailableRecognizerLanguages.Select(a=>a.LanguageTag)
                        .Where(l=>l=="ja" || l.StartsWith("ja-") || l=="en" || l.StartsWith("en-")).Take(4).ToList();
                    if(languages.Count==0){status="Windows の日本語または英語の文字認識が必要です";return null;}
                    using(var header=pic.Clone(title,PixelFormat.Format32bppRgb))
                    foreach(var language in languages){
                        if(!Muse.Settings(Text(header,language,2)))continue;
                        status="Muse の「一般」で利用状況を表示してください";
                        using(var card=pic.Clone(area,PixelFormat.Format32bppRgb)){
                            var values=new List<Quota>();
                            foreach(int zoom in new[]{2,4,3}){
                                var q=Muse.Parse(Text(card,language,zoom),utc);
                                if(q==null)continue;
                                if(values.Any(v=>Muse.Agree(v,q)))return q;
                                values.Add(q);
                            }
                        }
                    }
                    return null;
                }
            }finally{if(was!=IntPtr.Zero)SetThreadDpiAwarenessContext(was);}
        }
        internal static string[] Text(Bitmap pic,string language,int zoom){
            var engine=OcrEngine.TryCreateFromLanguage(new Language(language));
            if(engine==null)return new string[0];
            int units=(double)pic.Width/pic.Height>5?352:542;
            int w=units*zoom,h=(int)Math.Round((double)pic.Height*w/pic.Width);
            using(var scaled=new Bitmap(w,h,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(scaled)){
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(pic,new Rectangle(0,0,w,h));
                }
                var bytes=new byte[w*h*4];
                var data=scaled.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try{Marshal.Copy(data.Scan0,bytes,0,bytes.Length);}
                finally{scaled.UnlockBits(data);}
                using(var writer=new DataWriter()){
                    writer.WriteBytes(bytes);
                    using(var bmp=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Ignore)){
                        var read=engine.RecognizeAsync(bmp);
                        try{
                            for(int i=0;i<125 && read.Status==AsyncStatus.Started;i++)Thread.Sleep(20);
                            if(read.Status!=AsyncStatus.Completed){read.Cancel();return new string[0];}
                            var lines=new List<string>();
                            foreach(var line in read.GetResults().Lines)lines.Add(line.Text);
                            return lines.ToArray();
                        }finally{read.Close();}
                    }
                }
            }
        }
    }
}
