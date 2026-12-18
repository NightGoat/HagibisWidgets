using System;
using System.IO;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
class SettingsTest {
 static BindingFlags inst=BindingFlags.NonPublic|BindingFlags.Instance;
 static void Check(bool ok){if(!ok)throw new Exception("Failed");}
 public static void Run(){
  var dir=Directory.CreateDirectory("checks-"+Guid.NewGuid()).FullName;
  string json=Path.Combine(dir,"settings.json"),link=Path.Combine(dir,"test.lnk");
  var flags=BindingFlags.NonPublic|BindingFlags.Static;
  var settingsField=typeof(Options).GetField("file",flags);
  var startupField=typeof(Options).GetField("link",flags);
  var originalSettings=settingsField.GetValue(null);
  var originalStartup=startupField.GetValue(null);
  try{
   settingsField.SetValue(null,json);
   startupField.SetValue(null,link);
   VerifySettings(dir,json,link);
  }finally{
   settingsField.SetValue(null,originalSettings);
   startupField.SetValue(null,originalStartup);
   foreach(var file in Directory.GetFiles(dir))File.Delete(file);
   Directory.Delete(dir);
  }
 }
 static void VerifySettings(string dir,string json,string link){
  var o=new Options{Night=true,Interval=8};
  Check(o.Dim(0)&&o.Dim(1320)&&!o.Dim(420)&&!o.Dim(720));
  o.Save(true);Check(Options.Auto&&Options.Load().Interval==8);
  File.WriteAllText(json,File.ReadAllText(json).Replace("\"Language\":\"auto\",",""));
  Check(Options.Load().Language=="auto"&&Options.Load().Interval==8);
  File.WriteAllText(json,"invalid settings");
  Check(Options.Load().Interval==new Options().Interval);
  Check(Ui.Resolve("auto",CultureInfo.GetCultureInfo("sv-FI")).Code=="sv");
  Check(Ui.Resolve("auto",CultureInfo.GetCultureInfo("ru-RU")).Code=="ru");
  Check(Ui.Resolve("auto",CultureInfo.GetCultureInfo("de-DE")).Code=="en");
  Check(Ui.Resolve("invalid",CultureInfo.GetCultureInfo("sv-SE")).Code=="sv");
  Check(Ui.Resolve("en",CultureInfo.GetCultureInfo("sv-SE")).Code=="en");
  o.Save(false);Check(!File.Exists(link));File.Delete(json);
  Console.WriteLine("Persistence, startup and night OK");
  using(var dash=(Dashboard)Activator.CreateInstance(typeof(Dashboard),true))
  using(var b=new Bitmap(960,640))using(var g=Graphics.FromImage(b)){
   for(int i=1;i<32;i++){
    o.Enabled=Enumerable.Range(0,5).Select(n=>(i&(1<<n))!=0).ToArray();
    typeof(Dashboard).GetMethod("Configure",inst).Invoke(dash,new object[]{o});
    typeof(Dashboard).GetMethod("DrawBoard",inst).Invoke(dash,new object[]{g,DateTime.Now});
    typeof(Dashboard).GetMethod("Overlay",inst).Invoke(dash,new object[]{g,1000L});
   }
  }
  Console.WriteLine("31 layouts drawn");
  using(var dash=(Dashboard)Activator.CreateInstance(typeof(Dashboard),true))
  using(var form=new Preferences(new Options{Language="en"},x=>typeof(Dashboard).GetMethod("Configure",inst).Invoke(dash,new object[]{x}))){
   form.ShowInTaskbar=false;form.Location=new Point(-16000,-16000);
   form.Show();
   var tabs=form.Controls.OfType<TabControl>().First();
   for(int i=0;i<5;i++){
    tabs.SelectedIndex=i;Application.DoEvents();
    using(var b=new Bitmap(form.Width,form.Height)){
     form.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
     b.Save(Path.Combine(dir,"tab"+i+".png"));
    }
   }
   var picker=form.Controls.OfType<ComboBox>().Single();
   Check(form.Text.EndsWith("Settings")&&picker.SelectedIndex==2);
   picker.SelectedIndex=3;
   form.Controls.OfType<Button>().Single(button=>button.Text=="Save").PerformClick();
   Check(Options.Load().Language=="sv"&&dash.ContextMenuStrip.Items[0].Text=="Inställningar…");
  }
  using(var form=new Preferences(Options.Load(),x=>{}))
   Check(form.Text.EndsWith("Inställningar")&&form.Controls.OfType<ComboBox>().Single().SelectedIndex==3);
  Console.WriteLine("Language detection, selection and persistence OK");
 }
}
