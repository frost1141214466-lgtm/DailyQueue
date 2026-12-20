using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Collections.Generic;
class Brand {
    static void Main() {
        var sizes=new int[]{16,24,32,48,64,128,256};
        var frames=new List<byte[]>();
        foreach(int size in sizes) {
            using(var pic=new Bitmap(size,size,PixelFormat.Format32bppArgb))
            using(var g=Graphics.FromImage(pic))
            using(var stream=new MemoryStream()) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(size/48f,size/48f);
                var box=new GraphicsPath();
                for(int i=0;i<4;i++)box.AddArc(new int[]{1,23,23,1}[i],new int[]{1,1,23,23}[i],24,24,i*90-180,90);
                box.CloseFigure();
                g.FillPath(new SolidBrush(Color.FromArgb(40,109,226)),box);
                var line=new Pen(Color.FromArgb(215,235,255),3.4f){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawLine(line,11,13,35,13);
                g.DrawLine(line,11,24,22,24);
                g.DrawLine(line,11,35,16,35);
                var tick=new Pen(Color.White,3.7f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
                g.DrawLines(tick,new Point[]{new Point(23,31),new Point(28,36),new Point(39,22)});
                pic.Save(stream,ImageFormat.Png);frames.Add(stream.ToArray());
            }
        }
        using(var w=new BinaryWriter(File.Create("daily.ico"))) {
            w.Write((short)0);w.Write((short)1);w.Write((short)frames.Count);
            int pos=6+16*frames.Count;
            for(int i=0;i<frames.Count;i++) {
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);w.Write(frames[i].Length);w.Write(pos);
                pos+=frames[i].Length;
            }
            foreach(var f in frames)w.Write(f);
        }
    }
}
