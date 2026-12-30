using System;
using System.Drawing;
using System.Windows.Forms;

namespace UsageSessions
{
    internal abstract class MailGuide : ShareForm
    {
        protected static readonly Color TextInk=Color.FromArgb(32,40,68);
        protected static readonly Color Indigo=Color.FromArgb(81,73,216);
        protected static readonly Color Dim=Color.FromArgb(88,101,132);
        protected static readonly Color Tint=Color.FromArgb(244,246,251);
        protected static readonly Color Border=Color.FromArgb(221,226,240);
        protected static readonly Color Problem=Color.FromArgb(151,52,38);
        protected MailGuide(string title):base(title,810,610)
        {
            BackColor=Color.White;ForeColor=TextInk;
        }

        protected Label Copy(string text,int x,int y,int w,int h,Font font=null)
        {
            var label=L(text,x,y,w,h,font);
            label.ForeColor=font==null?Dim:TextInk;
            return label;
        }
        protected void Step(string marker,string title,int y,int width)
        {
            var n=Copy(marker,24,y,27,27,Strong);
            n.TextAlign=ContentAlignment.MiddleCenter;
            n.BackColor=Color.FromArgb(235,234,255);n.ForeColor=Indigo;
            Copy(title,62,y,width,27,Strong);
        }
        protected void Rule(int y){Copy("",24,y,762,1).BackColor=Border;}
        protected Label Band(string text,int y,int h)
        {
            var label=Copy(text,24,y,762,h);
            label.BackColor=Tint;
            label.Padding=new Padding(D(11),0,D(9),0);
            return label;
        }
        protected Button ActionButton(string text,int x,int y,int width,Action action,bool primary=false)
        {
            var b=B(text,x,y,width,action);
            b.UseVisualStyleBackColor=false;
            b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(68,60,196):Tint;
            b.FlatAppearance.MouseDownBackColor=primary?Color.FromArgb(54,47,175):Border;
            Action paint=delegate{
                b.BackColor=primary?(b.Enabled?Indigo:Border):Color.White;
                b.FlatAppearance.BorderColor=primary && b.Enabled?Indigo:Border;
                b.ForeColor=b.Enabled?(primary?Color.White:Indigo):Dim;
            };
            b.EnabledChanged+=delegate{paint();};
            paint();return b;
        }
    }
}
