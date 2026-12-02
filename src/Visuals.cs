using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;

namespace Yxrvis {
    internal static class UI {
        internal static SolidColorBrush Brush(string hex) {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b;
        }
        internal static readonly Brush Ink=Brush("#EBF1EE"), Soft=Brush("#ADBBB4"), Mint=Brush("#A0E8BF"), Panel=Brush("#192225"), Line=Brush("#31403F");
        internal static TextBlock Text(string s, double size, Brush color, bool bold=false) {
            return new TextBlock { Text=s, FontSize=size, Foreground=color, FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping=TextWrapping.Wrap, VerticalAlignment=VerticalAlignment.Center };
        }
        internal static Border Card(UIElement child, Thickness pad) {
            return new Border { Background=Panel, BorderBrush=Line, BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(11), Padding=pad, Child=child };
        }
        internal static Button Button(string label, Action action, bool primary=false) {
            var b = new Button { Content=label, HorizontalAlignment=HorizontalAlignment.Left };
            if (primary) { b.Background=Mint; b.Foreground=Brush("#11271D"); }
            b.Click += (o,e)=>action(); return b;
        }
        internal static Path Icon(string name, Brush ink, double size) {
            string path;
            switch(name) {
                case "Summaries": path="M4,3 L18,3 18,8 M4,3 L4,18 9,18 M8,7 L21,7 21,21 8,21 Z M11,12 L18,12 M11,16 L16,16"; break;
                case "Assistant": path="M12,2 L14.6,9.4 22,12 14.6,14.6 12,22 9.4,14.6 2,12 9.4,9.4 Z"; break;
                case "Tasks": path="M4,5 L20,5 20,21 4,21 Z M7,12 L10,15 17,8"; break;
                case "Notes": path="M5,3 L17,3 20,6 20,21 5,21 Z M8,10 L16,10 M8,14 L16,14"; break;
                case "Reminders": path="M3,17 C6,15 6,13 6,10 C6,2 18,2 18,10 C18,13 18,15 21,17 Z M10,20 Q12,23 14,20"; break;
                case "Model": path="M6,6 L18,6 18,18 6,18 Z M9,2 L9,5 M15,2 L15,5 M9,19 L9,22 M15,19 L15,22 M2,9 L5,9 M2,15 L5,15 M19,9 L22,9 M19,15 L22,15 M10,10 L14,10 14,14 10,14 Z"; break;
                case "Mic": path="M9,6 C9,2 15,2 15,6 L15,11 C15,16 9,16 9,11 Z M5,11 C5,21 19,21 19,11 M12,18 L12,22 M9,22 L15,22"; break;
                case "Stop": path="M5,5 L19,5 19,19 5,19 Z"; break;
                case "Send": path="M12,20 L12,3 M5,10 L12,3 19,10"; break;
                default: path="M3,12 L21,12 M15,6 L21,12 15,18"; break;
            }
            return new Path { Data=Geometry.Parse(path), Width=size, Height=size, Stretch=Stretch.Uniform, Stroke=ink,
                StrokeThickness=1.65, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round, StrokeLineJoin=PenLineJoin.Round };
        }
        internal static void Name(DependencyObject o, string name) { AutomationProperties.SetName(o,name); }
    }

    // A static acoustic globe drawn once, without an animation timer or bitmap asset.
    internal sealed class Orb : FrameworkElement {
        static readonly DrawingImage Image = Make();
        protected override void OnRender(DrawingContext dc) {
            double size = Math.Min(ActualWidth, ActualHeight);
            dc.DrawImage(Image, new Rect((ActualWidth-size)/2,(ActualHeight-size)/2,size,size));
        }
        static DrawingImage Make() {
            var group = new DrawingGroup();
            using (var dc=group.Open()) {
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,240,240));
                var center = new Point(120,120);
                var halo = new RadialGradientBrush(Color.FromArgb(55,79,187,138), Color.FromArgb(0,42,110,78));
                dc.DrawEllipse(halo,null,center,119,119);
                dc.DrawEllipse(null,new Pen(UI.Brush("#314D44"),0.6),center,99,99);
                var levels = new SolidColorBrush[40];
                for(int i=0;i<levels.Length;i++){
                    byte v=(byte)(i*5+55);
                    levels[i]=new SolidColorBrush(Color.FromRgb((byte)(v*.77),v,(byte)(v*.85)));
                    levels[i].Freeze();
                }
                for(int row=0;row<=62;row++){
                    double lat = -Math.PI/2 + Math.PI*row/62;
                    int count=Math.Max(1,(int)(155*Math.Cos(lat)));
                    for(int col=0;col<count;col++) {
                        double a=2*Math.PI*(col+.5*(row%2))/count;
                        double x=Math.Cos(lat)*Math.Cos(a), z=Math.Cos(lat)*Math.Sin(a), y=Math.Sin(lat);
                        double wave=1+.047*Math.Sin(5*lat+3*a+.7)*Math.Cos(2*lat)+.023*Math.Sin(8*a-2*lat);
                        double twist=.34+.4*y;
                        double xx=x*Math.Cos(twist)+y*Math.Sin(twist), yy=y*Math.Cos(twist)-x*Math.Sin(twist);
                        double bright=Math.Max(0,Math.Min(1,(.6+.4*z)*(.73+.25*Math.Sin(11*lat+3*a)) + Math.Max(0,-xx)*.11));
                        double rad=(z<0?.44:.72) + bright*.26;
                        dc.DrawEllipse(levels[(int)(bright*39)],null,new Point(120+xx*80*wave,120+yy*80*wave),rad,rad);
                    }
                }
                var pen=new Pen(UI.Brush("#5A8271"),.85);
                for(int i=0;i<60;i++){double a=i*Math.PI/30; double end=i%5==0?106:103;
                    dc.DrawLine(pen,new Point(120+101*Math.Cos(a),120+101*Math.Sin(a)),new Point(120+end*Math.Cos(a),120+end*Math.Sin(a)));
                }
            }
            group.Freeze(); var image=new DrawingImage(group); image.Freeze(); return image;
        }
    }
}
