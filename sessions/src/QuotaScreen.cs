using System;
using System.Text;
using System.Globalization;

namespace UsageSessions
{
    // Text-only VT display. Never pass application-supplied strings back to the terminal.
    internal sealed class QuotaScreen
    {
        const int W=132, H=44;
        const string Esc="\x1b[";
        sealed class Page
        {
            internal string[][] Rows=new string[H][];
            internal int X,Y,SaveX,SaveY,Top,Bottom=H-1;
            internal bool Wrap;
            internal Page() { for(int i=0;i<H;i++) Rows[i]=new string[W]; }
        }
        Page page=new Page(), normal;
        readonly StringBuilder seq=new StringBuilder(), replies=new StringBuilder();
        enum Mode { Text, Escape, Csi, SkipCsi, String, StringEsc, Charset }
        Mode mode;
        char high;
        bool autowrap=true, insert, origin, newline;
        string last;
        static int Clamp(int n,int lo,int hi) { return n<lo ? lo : n>hi ? hi : n; }
        internal string Text
        {
            get
            {
                var b=new StringBuilder();
                for(int y=0;y<H;y++)
                {
                    if(y!=0) b.Append('\n');
                    int start=b.Length;
                    foreach(var cell in page.Rows[y]) b.Append(cell??" ");
                    while(b.Length>start && b[b.Length-1]==' ') b.Length--;
                }
                return b.ToString();
            }
        }
        internal string Reply() { string s=replies.ToString(); replies.Length=0; return s; }
        void Answer(string s) { if(replies.Length+s.Length<=4096) replies.Append(s); }

        void Position(int x,int y)
        {
            page.X=Clamp(x,0,W-1);
            page.Y=Clamp(y,origin?page.Top:0,origin?page.Bottom:H-1);
            page.Wrap=false;
        }
        void Scroll(int first,int lastRow,int n,bool down)
        {
            int size=lastRow-first+1;
            if(size<1) return;
            n=Clamp(n,1,size);
            var rows=page.Rows;
            Array.Copy(rows,down?first:first+n,rows,down?first+n:first,size-n);
            for(int i=0;i<n;i++) rows[down?first+i:lastRow-i]=new string[W];
        }
        void Step(bool reverse)
        {
            if(page.Y==(reverse?page.Top:page.Bottom)) Scroll(page.Top,page.Bottom,1,reverse);
            else page.Y=Clamp(page.Y+(reverse?-1:1),0,H-1);
            page.Wrap=false;
        }
        // Each wide glyph has a nonempty lead and a zero-length continuation.
        static void Cut(string[] row,int x)
        {
            if(x>=0 && x<W && row[x]=="")
            {
                row[x]=null;
                if(x>0) row[x-1]=null;
            }
        }
        static void Erase(string[] row,int start,int end)
        {
            Cut(row,start); Cut(row,end);
            Array.Clear(row,start,end-start);
        }
        void Shift(int n,bool right)
        {
            int x=page.X;
            var row=page.Rows[page.Y];
            n=Math.Min(n,W-x);
            Cut(row,x); Cut(row,right?W-n:x+n);
            Array.Copy(row,right?x:x+n,row,right?x+n:x,W-x-n);
            Array.Clear(row,right?x:W-n,n);
        }
        static int Width(int cp,string glyph)
        {
            if(cp<127) return 1;
            var kind=CharUnicodeInfo.GetUnicodeCategory(glyph,0);
            if(kind==UnicodeCategory.NonSpacingMark || kind==UnicodeCategory.EnclosingMark ||
               kind==UnicodeCategory.Format || (cp>=0x1f3fb && cp<=0x1f3ff)) return 0;
            return (cp>=0x1100 && cp<=0x115f) || cp==0x2329 || cp==0x232a ||
                (cp>=0x2e80 && cp<=0xa4cf && cp!=0x303f) || (cp>=0xac00 && cp<=0xd7a3) ||
                (cp>=0xf900 && cp<=0xfaff) || (cp>=0xfe10 && cp<=0xfe19) ||
                (cp>=0xfe30 && cp<=0xfe6f) || (cp>=0xff01 && cp<=0xff60) ||
                (cp>=0xffe0 && cp<=0xffe6) || (cp>=0x1f300 && cp<=0x1faff) ||
                (cp>=0x20000 && cp<=0x3fffd) ? 2 : 1;
        }
        void Put(string glyph)
        {
            int width=Width(Char.ConvertToUtf32(glyph,0),glyph);
            var row=page.Rows[page.Y];
            int prev=page.Wrap?page.X:page.X-1;
            if(prev>=0 && row[prev]=="") prev--;
            if(width==0 || (prev>=0 && row[prev]!=null && row[prev].EndsWith("\u200d",StringComparison.Ordinal)))
            {
                if(prev>=0 && row[prev]!=null && row[prev].Length<24) row[prev]+=glyph;
                return;
            }
            if(autowrap && (page.Wrap || page.X+width>W))
            {
                page.X=0; Step(false);
                row=page.Rows[page.Y];
            }
            if(page.X+width>W) return;
            if(insert) Shift(width,true);
            Erase(row,page.X,page.X+width);
            row[page.X]=last=glyph;
            if(width==2) row[page.X+1]="";
            page.X+=width;
            page.Wrap=page.X==W && autowrap;
            if(page.X==W) page.X--;
        }
        void Save() { page.SaveX=page.X; page.SaveY=page.Y; }
        void Restore() { Position(page.SaveX,page.SaveY); }
        void SetMode(bool dec,int code,bool on)
        {
            if(!dec)
            {
                if(code==4) insert=on;
                else if(code==20) newline=on;
                return;
            }
            if(code==7) { autowrap=on; page.Wrap=false; }
            else if(code==6) { origin=on; Position(0,origin?page.Top:0); }
            else if(code==1048) { if(on) Save(); else Restore(); }
            else if(code==47 || code==1047 || code==1049)
            {
                if(on && normal==null) { normal=page; page=new Page(); }
                else if(!on && normal!=null) { page=normal; normal=null; }
            }
        }
        static int Number(string field)
        {
            int n;
            return Int32.TryParse(field,NumberStyles.None,CultureInfo.InvariantCulture,out n)?Math.Min(n,9999):0;
        }
        void Csi(char action)
        {
            if(action=='m') return;
            string raw=seq.ToString();
            bool dec=raw.StartsWith("?",StringComparison.Ordinal);
            bool secondary=raw.StartsWith(">",StringComparison.Ordinal);
            if(dec || secondary) raw=raw.Substring(1);
            if(dec && action=='p' && raw.EndsWith("$",StringComparison.Ordinal))
            {
                int code=Number(raw.Substring(0,raw.Length-1));
                Answer(Esc+"?"+code+";"+(code==7?(autowrap?"1":"2"):"0")+"$y");
                return;
            }
            if((dec && "hln".IndexOf(action)<0) || (secondary && action!='c')) return;
            foreach(char c in raw) if((c<'0'||c>'9') && c!=';') return;
            string[] p=raw.Split(';');
            int first=Number(p[0]), n=Math.Max(first,1), second=p.Length>1?Number(p[1]):0;
            int x=page.X, y=page.Y, home=origin?page.Top:0;
            var row=page.Rows[y];
            switch(action)
            {
                case 'A': Position(x,Math.Max(y>=page.Top?page.Top:0,y-n)); break;
                case 'B': case 'e': Position(x,Math.Min(y<=page.Bottom?page.Bottom:H-1,y+n)); break;
                case 'C': case 'a': Position(x+n,y); break;
                case 'D': Position(x-n,y); break;
                case 'E': Position(0,y+n); break;
                case 'F': Position(0,y-n); break;
                case 'G': case '\x60': Position(n-1,y); break;
                case 'd': Position(x,home+n-1); break;
                case 'H': case 'f': Position(Math.Max(second,1)-1,home+n-1); break;
                case 'I': Position((x/8+n)*8,y); break;
                case 'Z': Position(((x+7)/8-n)*8,y); break;
                case 'J':
                    if(first<=2)
                    {
                        for(int i=first==0?y:0;i<=(first==1?y:H-1);i++)
                            Erase(page.Rows[i],i==y && first==0?x:0,i==y && first==1?x+1:W);
                        page.Wrap=false;
                    }
                    break;
                case 'K': if(first<=2) Erase(row,first==0?x:0,first==1?x+1:W); page.Wrap=false; break;
                case 'X': Erase(row,x,Math.Min(W,x+n)); break;
                case 'P': case '@': Shift(n,action=='@'); break;
                case 'S': case 'T': Scroll(page.Top,page.Bottom,n,action=='T'); break;
                case 'M': case 'L': if(y>=page.Top && y<=page.Bottom) Scroll(y,page.Bottom,n,action=='L'); break;
                case 'r':
                    if(second==0) second=H;
                    if(n<second && second<=H) { page.Top=n-1; page.Bottom=second-1; Position(0,origin?page.Top:0); }
                    break;
                case 's': Save(); break;
                case 'u': if(raw.Length==0) Restore(); break;
                case 'b': if(last!=null) for(int k=0;k<Math.Min(n,H*W);k++) Put(last); break;
                case 'h': case 'l': foreach(string v in p) SetMode(dec,Number(v),action=='h'); break;
                case 'n':
                    if(first==6) Answer(Esc+(dec?"?":"")+(y+1-home)+";"+(x+1)+"R");
                    else if(first==5 && !dec) Answer(Esc+"0n");
                    break;
                case 'c': if(first==0) Answer(secondary?Esc+">0;0;0c":Esc+"?1;2c"); break;
                case 't': if(first==18) Answer(Esc+"8;44;132t"); break;
            }
        }
        internal void Feed(string text)
        {
            if(String.IsNullOrEmpty(text)) return;
            foreach(char c in text)
            {
                if(c=='\x18' || c=='\x1a') { mode=Mode.Text; high='\0'; continue; }
                if(mode==Mode.String || mode==Mode.StringEsc)
                {
                    if(c=='\a' || c=='\x9c' || (mode==Mode.StringEsc && c=='\\')) mode=Mode.Text;
                    else mode=c=='\x1b'?Mode.StringEsc:Mode.String;
                    continue;
                }
                if(high!='\0')
                {
                    char h=high; high='\0';
                    if(Char.IsLowSurrogate(c)) { Put(new string(new[]{h,c})); continue; }
                    Put("\ufffd");
                }
                if(c=='\x1b') { mode=Mode.Escape; continue; }
                if(c=='\x9b') { mode=Mode.Csi; seq.Length=0; continue; }
                if(c=='\x90'||c=='\x9d'||c=='\x9e'||c=='\x9f') { mode=Mode.String; continue; }
                if(c<' ' || (c>=127 && c<160))
                {
                    switch(c)
                    {
                        case '\r': Position(0,page.Y); break;
                        case '\n': case '\v': case '\f': if(newline) page.X=0; Step(false); break;
                        case '\b': Position(page.X-1,page.Y); break;
                        case '\t': Position((page.X/8+1)*8,page.Y); break;
                    }
                    continue;
                }
                if(mode==Mode.Escape)
                {
                    mode=Mode.Text;
                    switch(c)
                    {
                        case '[': seq.Length=0; mode=Mode.Csi; break;
                        case ']': case 'P': case '_': case '^': case 'X': mode=Mode.String; break;
                        case '(': case ')': case '*': case '+': case '#': case '%': mode=Mode.Charset; break;
                        case '7': Save(); break;
                        case '8': Restore(); break;
                        case 'D': Step(false); break;
                        case 'E': page.X=0; Step(false); break;
                        case 'M': Step(true); break;
                        case 'c': page=new Page(); normal=null; insert=origin=newline=false; autowrap=true; last=null; break;
                    }
                }
                else if(mode==Mode.Charset) mode=Mode.Text;
                else if(mode==Mode.Csi || mode==Mode.SkipCsi)
                {
                    if(c>='@' && c<='~')
                    {
                        if(mode==Mode.Csi) Csi(c);
                        mode=Mode.Text;
                    }
                    else if(seq.Length<160) seq.Append(c); else mode=Mode.SkipCsi;
                }
                else if(Char.IsHighSurrogate(c)) high=c;
                else Put(Char.IsLowSurrogate(c)?"\ufffd":c.ToString());
            }
        }
    }
}
