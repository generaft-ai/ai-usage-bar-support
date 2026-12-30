using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace UsageSessions {
 internal static class PaintKit {
    internal static readonly Color Night=Color.FromArgb(29,35,64), Accent=Color.FromArgb(81,73,216),
        Ink=Color.FromArgb(32,40,68), Pale=Color.FromArgb(244,246,251),Muted=Color.FromArgb(88,101,132),
        Stroke=Color.FromArgb(221,226,239),Soft=Color.FromArgb(235,234,255);
    internal static GraphicsPath Curve(RectangleF z,float radius){
        float d=Math.Max(1,Math.Min(radius*2,Math.Min(z.Width,z.Height)));
        var path=new GraphicsPath();
        path.AddArc(z.Left,z.Top,d,d,180,90);path.AddArc(z.Right-d,z.Top,d,d,270,90);
        path.AddArc(z.Right-d,z.Bottom-d,d,d,0,90);path.AddArc(z.Left,z.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }
    internal static void Box(Graphics g,RectangleF z,float radius,Color fill,Color edge){
        if(z.Width<2 || z.Height<2)return;
        using(var path=Curve(z,radius))
        using(var b=new SolidBrush(fill)){
            g.FillPath(b,path);
            if(edge.A>0)using(var p=new Pen(edge))g.DrawPath(p,path);
        }
    }
    internal static void Icon(Graphics g,string code,int x,int y,float size,Color color){
        if(String.IsNullOrEmpty(code))return;
        var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;g.TranslateTransform(x,y);g.ScaleTransform(size/24f,size/24f);
        using(var p=new Pen(color,1.85f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
        using(var b=new SolidBrush(color)){
            Action<int,int,int,int> l=(a,c,d,e)=>g.DrawLine(p,a,c,d,e);
            Action<int,int,int,int> r=(a,c,d,e)=>{using(var z=Curve(new RectangleF(a,c,d,e),2))g.DrawPath(p,z);};
            switch(code){
              case "brand":
                Box(g,new RectangleF(0,0,24,24),6,Color.FromArgb(109,98,249),Color.Transparent);
                for(int i=0;i<3;i++)Box(g,new RectangleF(5+i*5,13-3*i,3,6+3*i),1.4f,i==2?Color.FromArgb(116,246,208):Color.White,Color.Transparent);
                break;
              case "home":g.DrawLines(p,new[]{new Point(2,11),new Point(12,3),new Point(22,11),new Point(20,11),new Point(20,21),new Point(14,21),new Point(14,14),new Point(10,14),new Point(10,21),new Point(4,21),new Point(4,11),new Point(2,11)});break;
              case "plus":l(4,12,20,12);l(12,4,12,20);break;
              case "back":l(4,12,20,12);l(4,12,11,5);l(4,12,11,19);break;
              case "search":g.DrawEllipse(p,3,3,13,13);l(15,15,21,21);break;
              case "files":g.DrawLines(p,new[]{new Point(3,19),new Point(3,5),new Point(10,5),new Point(13,8),new Point(21,8),new Point(21,19),new Point(3,19)});l(3,11,21,11);break;
              case "team":g.DrawEllipse(p,5,4,7,7);g.DrawArc(p,2,14,13,11,180,180);g.DrawArc(p,13,4,6,7,-65,140);g.DrawArc(p,12,14,10,10,-80,80);break;
              case "add":g.DrawEllipse(p,5,4,7,7);g.DrawArc(p,2,14,13,11,180,180);l(15,10,22,10);l(18,6,18,14);break;
              case "meter":g.DrawArc(p,3,4,18,18,145,250);l(12,13,17,9);g.FillEllipse(b,10,11,4,4);break;
              case "money":g.DrawEllipse(p,2,2,20,20);l(8,7,12,12);l(16,7,12,12);l(12,12,12,17);l(8,12,16,12);l(8,15,16,15);break;
              case "bell":g.DrawArc(p,6,5,12,12,180,180);l(6,11,6,14);l(18,11,18,14);l(6,14,4,17);l(18,14,20,17);l(4,17,20,17);g.DrawArc(p,10,18,4,3,10,160);l(12,3,12,4);break;
              case "receipt":r(5,3,14,18);l(8,8,16,8);l(8,12,16,12);l(8,16,12,16);break;
              case "report":l(3,20,21,20);l(6,16,6,11);l(12,16,12,4);l(18,16,18,8);break;
              case "history":g.DrawArc(p,4,4,16,16,-155,305);l(3,4,3,9);l(3,9,8,9);l(12,8,12,13);l(12,13,15,15);break;
              case "link":g.DrawArc(p,3,7,10,10,45,270);g.DrawArc(p,11,7,10,10,-135,270);l(8,12,16,12);break;
              case "filter":l(3,5,21,5);l(6,12,18,12);l(10,19,14,19);break;
              case "more":for(int n=4;n<=20;n+=8)g.FillEllipse(b,n-2,10,4,4);break;
              case "refresh":g.DrawArc(p,4,4,16,16,40,280);l(19,3,19,9);l(13,9,19,9);break;
              case "hide":r(3,4,18,16);l(7,15,17,15);break;
              case "check":l(5,12,10,17);l(10,17,19,7);break;
              case "next":l(4,12,20,12);l(20,12,14,6);l(20,12,14,18);break;
              case "chat":r(3,4,18,14);l(6,18,6,21);l(6,21,11,18);l(8,9,16,9);l(8,13,13,13);break;
              case "edit":l(4,17,16,5);l(16,5,20,9);l(20,9,8,21);l(8,21,3,21);l(3,21,4,17);l(13,8,17,12);break;
              case "help":g.DrawEllipse(p,2,2,20,20);g.DrawArc(p,9,6,6,6,190,245);l(12,12,12,14);g.FillEllipse(b,11,16,2,2);break;
            }
        }
        g.Restore(state);
    }
 }
 internal sealed class PaintedButton:Button {
    internal string Symbol="";
    internal bool Rail,Active,Main,Quiet,Compact;
    bool over,down;
    internal PaintedButton(){DoubleBuffered=true;UseMnemonic=false;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
        Cursor=Cursors.Hand;UseVisualStyleBackColor=false;}
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);down=over=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;float k=g.DpiX/96f;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var bg=Parent==null?PaintKit.Pale:Parent.BackColor;
        g.Clear(bg);
        Color c=BackColor,fg=ForeColor,edge=FlatAppearance.BorderSize>0?FlatAppearance.BorderColor:Color.Transparent;
        if(Rail){
            c=Main?Color.FromArgb(101,88,239):Active?Color.FromArgb(56,62,105):bg;
            fg=Main||Active?Color.White:Color.FromArgb(208,216,237);edge=Color.Transparent;
        }
        if(Quiet){c=bg;edge=Color.Transparent;}
        if(!Enabled){fg=Rail?Color.FromArgb(146,154,184):Color.FromArgb(119,131,153);c=Rail?bg:Color.FromArgb(234,237,245);edge=Color.Transparent;}
        else if(over||down){
            if(Rail&&!Main)c=Color.FromArgb(65,72,119);
            else if(c.GetBrightness()<.73f)c=ControlPaint.Dark(c,.08f);
            else {c=PaintKit.Soft;edge=Color.FromArgb(198,197,248);}
        }
        PaintKit.Box(g,new RectangleF(.5f,.5f,Width-1.5f,Height-1.5f),Math.Min(Height/3f,8*k),c,edge);
        var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
        int symbol=String.IsNullOrEmpty(Symbol)?0:(int)(k*(Rail?20:17)),gap=symbol==0?0:(int)(k*(Rail?11:6));
        int tw=TextRenderer.MeasureText(g,Text,Font,new Size(1000,1000),flags).Width;
        int x=Rail&&!Main?(int)(12*k):Math.Max((int)(3*k),(Width-tw-symbol-gap)/2);
        if(Compact)x=(Width-symbol)/2;
        if(symbol!=0){
            PaintKit.Icon(g,Symbol,x,(Height-symbol)/2,symbol,Active&&Rail?Color.FromArgb(161,238,217):fg);
            x+=symbol+gap;
        }
        if(!Compact)TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Math.Max(1,Width-x-2),Height),fg,flags);
        if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(3,3,Width-6,Height-6),fg,c);
    }
 }
 internal sealed class DeskPanel:Panel { internal DeskPanel(){DoubleBuffered=true;ResizeRedraw=true;} }
}
