using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using System.Collections.Generic;

// Use the banner's cloud contour directly. The underlying drawing uses a 96-unit square.
static class CloudIconBuilder {
    static Color C(string s){return (Color)ColorConverter.ConvertFromString(s);}
    static readonly int[] Sizes={16,20,24,32,40,48,64,96,128,256};
    static byte[] Draw(int n, Geometry cloud){
        const int aa=6;
        int size=n*aa;
        double zoom=size/96.0;
        var visual=new DrawingVisual();
        using(var d=visual.RenderOpen()){
            d.PushTransform(new ScaleTransform(zoom,zoom));
            double margin=n<=24?0:2;
            var tile=new Rect(margin,margin,96-2*margin,96-2*margin);
            var ink=new LinearGradientBrush(C("#316FCE"),C("#102B59"),new Point(0.25,0),new Point(0.68,1));
            ink.GradientStops.Add(new GradientStop(C("#174591"),.62));
            d.DrawRoundedRectangle(ink,null,tile,21,21);
            if(n>=40){
                var edge=new Rect(2.75,2.75,90.5,90.5);
                d.DrawRoundedRectangle(null,new Pen(new SolidColorBrush(C("#414BB2FF")),1.5),edge,20.5,20.5);
            }
            double width=n<=16?8.0:n<=24?7.2:n<=32?6.4:5.5;
            var wire=new SolidColorBrush(C(n<=24?"#92E7FF":"#75D9FF"));
            var pen=new Pen(wire,width*.9){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            double y=n<=24?75:73.5;
            d.DrawLine(pen,new Point(48,55),new Point(48,y));
            d.DrawLine(pen,new Point(28,y),new Point(68,y));
            double r=n<=24?7.8:6.6;
            foreach(int x in new[]{28,68})d.DrawEllipse(new SolidColorBrush(C("#A6EAFF")),null,new Point(x,y),r,r);
            d.PushTransform(new TranslateTransform(-340,-5));
            d.DrawGeometry(null,new Pen(new SolidColorBrush(C("#F0FAFF")),width){LineJoin=PenLineJoin.Round},cloud);
            d.Pop();d.Pop();
        }
        var target=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);target.Render(visual);
        var samples=new byte[size*size*4];target.CopyPixels(samples,size*4,0);
        var rgba=new byte[n*n*4];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            int j=4*(y*n+x);
            int[] sum=new int[4];
            for(int dy=0;dy<aa;dy++)for(int dx=0;dx<aa;dx++){
                int pos=((y*aa+dy)*size+x*aa+dx)*4;
                for(int k=0;k<4;k++)sum[k]+=samples[pos+k];
            }
            int a=sum[3];rgba[j+3]=(byte)((a+aa*aa/2)/(aa*aa));
            if(rgba[j+3]!=0)for(int k=0;k<3;k++)rgba[j+k]=(byte)Math.Min(255,(sum[k]*255+a/2)/a);
        }
        return rgba;
    }
    static byte[] Png(byte[] pixels,int n){
        var bitmap=BitmapSource.Create(n,n,96,96,PixelFormats.Bgra32,null,pixels,n*4);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var s=new MemoryStream()){png.Save(s);return s.ToArray();}
    }
    static byte[] Dib(byte[] p,int n){
        int stride=((n+31)/32)*4;var mask=new byte[stride*n];
        using(var ms=new MemoryStream())using(var w=new BinaryWriter(ms)){
            w.Write(40);w.Write(n);w.Write(n*2);w.Write((short)1);w.Write((short)32);
            w.Write(0);w.Write(n*n*4);w.Write(new byte[16]);
            for(int y=n-1;y>=0;y--){
                w.Write(p,y*n*4,n*4);
                for(int x=0;x<n;x++)if(p[4*(y*n+x)+3]==0)mask[(n-1-y)*stride+x/8]|=(byte)(128>>(x%8));
            }
            w.Write(mask);return ms.ToArray();
        }
    }
    [STAThread] static void Main(string[] args){
        var document=XDocument.Load(args[0]);
        string path=document.Descendants().Where(e=>e.Name.LocalName=="Path").Select(e=>(string)e.Attribute("Data")).Single(s=>s!=null && s.StartsWith("M371,61 "));
        Geometry cloud=Geometry.Parse(path.Substring(0,path.IndexOf('Z')+1));
        var blobs=new List<byte[]>();
        string output=args[1];Directory.CreateDirectory(output);
        foreach(int n in Sizes){
            var pixels=Draw(n,cloud);
            var png=Png(pixels,n);
            blobs.Add(n==256?png:Dib(pixels,n));
            if(n==128) File.WriteAllBytes(Path.Combine(output,"icon.png"),png);
        }
        using(var w=new BinaryWriter(File.Open(Path.Combine(output,"app.ico"),FileMode.CreateNew))){
            w.Write((short)0);w.Write((short)1);w.Write((short)Sizes.Length);
            int offset=6+16*Sizes.Length;
            for(int i=0;i<Sizes.Length;i++){
                byte n=(byte)(Sizes[i]%256); w.Write(n);w.Write(n);w.Write((short)0);w.Write((short)1);w.Write((short)32);
                w.Write(blobs[i].Length);w.Write(offset);offset+=blobs[i].Length;
            }
            foreach(var b in blobs)w.Write(b);
        }
        Console.WriteLine("Icon sizes: "+string.Join(", ",Sizes));
    }
}
