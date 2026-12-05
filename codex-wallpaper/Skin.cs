using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class Skin {
    internal static readonly Color Paper=Color.FromArgb(236,242,236), Ink=Color.FromArgb(29,53,46),
        Pine=Color.FromArgb(33,92,73), Muted=Color.FromArgb(70,96,85),
        Mist=Color.FromArgb(250,252,247), Line=Color.FromArgb(183,203,191), Selected=Color.FromArgb(209,229,214);
    internal static GraphicsPath Round(RectangleF r,float radius) {
        var p=new GraphicsPath();
        float d=Math.Max(1,Math.Min(radius*2,Math.Min(r.Width,r.Height)));
        p.AddArc(r.X,r.Y,d,d,180,90); p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.X,r.Bottom-d,d,d,90,90);
        p.CloseFigure(); return p;
    }
    internal static void Clip(Control control,int radius) {
        if(control.Width<2 || control.Height<2) return;
        using(var path=Round(control.ClientRectangle,radius)) {
            var old=control.Region; control.Region=new Region(path); if(old!=null)old.Dispose();
        }
    }
}
internal sealed class Capsule : Button {
    bool hover,pressed;
    internal bool Primary,Dots;
    internal Capsule() { SetStyle(ControlStyles.UserPaint|ControlStyles.SupportsTransparentBackColor|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true); Cursor=Cursors.Hand; }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e); hover=true; Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e); hover=pressed=false; Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e); pressed=true; Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e); pressed=false; Invalidate();}
    protected override void OnPaint(PaintEventArgs e) {
        if(Dots) {
            DotSurface.DrawDots(e.Graphics,ClientSize);
            if(Focused && ShowFocusCues) e.Graphics.DrawEllipse(Pens.DarkSlateGray,Width/2-3,Height/2-3,6,6);
            return;
        }
        var g=e.Graphics; g.Clear(Parent==null?Skin.Paper:Parent.BackColor); g.SmoothingMode=SmoothingMode.AntiAlias;
        var r=new RectangleF(1,1,Width-3,Height-3);
        var fill=Primary?Skin.Pine:(hover||pressed?Skin.Selected:Skin.Mist);
        if(Primary && hover) fill=Color.FromArgb(44,110,87);
        using(var path=Skin.Round(r,r.Height/2))
        using(var brush=new SolidBrush(fill))
        using(var edge=new Pen(Focused && ShowFocusCues?Skin.Pine:Skin.Line,Focused && ShowFocusCues?2:1)) {
            g.FillPath(brush,path); g.DrawPath(edge,path);
        }
        TextRenderer.DrawText(g,Text,Font,ClientRectangle,Enabled?(Primary?Color.White:Skin.Ink):Skin.Muted,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
    }
}
internal sealed class SlideSwitch : CheckBox {
    internal SlideSwitch() { SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true); Cursor=Cursors.Hand; }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.Clear(Parent==null?Skin.Paper:Parent.BackColor); g.SmoothingMode=SmoothingMode.AntiAlias;
        int y=(Height-18)/2;
        using(var path=Skin.Round(new RectangleF(1,y,31,18),9))
        using(var b=new SolidBrush(Checked?Skin.Pine:Color.FromArgb(128,148,137))) g.FillPath(b,path);
        g.FillEllipse(Brushes.White,Checked?17:4,y+3,12,12);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(38,0,Width-38,Height),Skin.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}

