using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
class PhotoTest {
 public static void Run(){
  var dir=Directory.CreateDirectory("test-"+Guid.NewGuid()).FullName;
  string one=Path.Combine(dir,"1.PNG"),two=Path.Combine(dir,"2.jpg"),bad=Path.Combine(dir,"0.jpg");
  try{
   using(var a=new PhotoAlbum(dir)){
    if(!a.ShouldScan(0) || a.ShouldScan(1) || !a.ShouldScan(30))
     throw new Exception("Photo scan scheduling");
    if(a.Scan(0)!=null)throw new Exception("Empty photo directory");
    File.WriteAllText(bad,"invalid");
    using(var b=new Bitmap(700,300))using(var g=Graphics.FromImage(b)){
     g.Clear(Color.Red);b.Save(one,ImageFormat.Png);
     a.Apply(a.Scan(3),3000);
     g.Clear(Color.Blue);b.Save(two,ImageFormat.Jpeg);
    }
    using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
     if(a.Scan(302)!=null || !a.Draw(g,30000)||b.GetPixel(800,400).R<250)throw new Exception("first");
     if(b.GetPixel(760,20).R<250 || b.GetPixel(760,620).R<250 || b.GetPixel(580,310).R!=0)throw new Exception("frame");
     a.Apply(a.Scan(303),303000);
     a.Draw(g,304500);
     if(Math.Abs(b.GetPixel(800,400).R-128)>3)throw new Exception("blend");
     a.Draw(g,306000);
     if(b.GetPixel(800,400).B<250)throw new Exception("second");
     File.Delete(two);a.Apply(a.Scan(307),307000);
     File.Delete(one);a.Apply(a.Scan(308),308000);
     if(a.Draw(g,308000))throw new Exception("empty");
    }
   }
  }finally{
   File.Delete(one);
   File.Delete(two);
   File.Delete(bad);
   Directory.Delete(dir);
  }
  Console.WriteLine("Photo scanning, rotation, blending and removal OK");
 }
}



